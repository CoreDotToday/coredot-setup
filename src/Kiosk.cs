// 키오스크 설정 — 절전 · 화면 꺼짐 끔 / 행사 중 윈도우 업데이트 재시작 막기 / 알림 끔 / 자동 로그인
//
// 누가 무엇을 하나:
//  - 절전 · 업데이트 (PC 전체, HKLM · 전원 계획): SYSTEM 서비스가 정해 둔 동작만 한다. 사용자 쪽은 requests 에 action "kiosk" 와
//    아래 SystemOps 의 id 하나만 적는다 — 값 · 경로 · 레지스트리 이름은 받지 않는다 (모두 이 파일에 박혀 있다)
//  - 알림 (사용자마다, HKCU): 관리센터 창(사용자 권한)이 직접 — SYSTEM 은 그 사용자의 HKCU 를 모른다
//  - 자동 로그인 켜기: 비밀번호를 요청 파일로 넘기지 않는다. 관리센터가 자기 자신을 관리자 권한으로 한 번 띄우고(--autologon,
//    UAC 확인), 그 창에 비밀번호를 적으면 그 프로세스가 LsaStorePrivateData("DefaultPassword") 로 바로 넣는다 — 비밀번호는 파일 ·
//    명령줄 · 로그 · 다른 프로세스를 거치지 않는다. 끄기는 비밀번호가 필요 없어 SYSTEM 서비스의 정해 둔 동작(autologon.undo)
//  - 되돌리기: 바꾸기 전 값을 적어 두고(HKLM 쪽은 ProgramData\CoreDot\kiosk-backup.json — 관리자만 쓰기, 사용자 쪽은
//    LocalAppData\CoreDot\kiosk-user.json) 그대로 돌려놓는다. 적어 둔 것이 없으면 윈도우 기본값으로
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CoreDot
{
    /// <summary>레지스트리 한 칸 (계획). Value 가 null 이면 지운다. int = DWORD, string = SZ.</summary>
    public class RegOp
    {
        public string Hive, Key, Name;
        public object Value;
        public RegOp(string hive, string key, string name, object value) { Hive = hive; Key = key; Name = name; Value = value; }
        public string Id { get { return Hive + "\\" + Key + "\\" + Name; } }
        public override string ToString() { return Id + " = " + (Value == null ? "(지움)" : Value.ToString()); }
    }

    /// <summary>순수 로직 (시험: tests) — 레지스트리 · 전원 계획 · 파일을 건드리지 않는다.</summary>
    public static class KioskLogic
    {
        // ---------------------------------------------------------------- 서비스가 받는 동작 (이것뿐)
        public static readonly string[] SystemOps =
        {
            "power.set", "power.undo", "wu.set", "wu.undo", "wupause.set", "wupause.undo", "autologon.undo"
        };

        public static bool IsSystemOp(string id) { return id != null && Array.IndexOf(SystemOps, id) >= 0; }

        /// <summary>kiosk 요청 검사 — 정해 둔 id 하나만. 문제면 이유, 괜찮으면 null.</summary>
        public static string ValidateKiosk(IList<string> ids)
        {
            if (ids == null || ids.Count != 1) return "키오스크 설정은 한 번에 하나만";
            if (!IsSystemOp(ids[0])) return "모르는 키오스크 설정: " + (ids[0] ?? "(없음)");
            return null;
        }

        // ---------------------------------------------------------------- 전원 (powercfg, 전원 연결 AC 만)
        public const string UsbSub = "2a737441-1930-4402-8d77-b2bebba308a3", UsbSetting = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";
        /// <summary>{하위 그룹, 설정, 이름} — 시간은 초, USB 선택적 절전은 0 = 끔 · 1 = 켬.</summary>
        public static readonly string[][] PowerSettings =
        {
            new[] { "SUB_VIDEO", "VIDEOIDLE", "monitor" },
            new[] { "SUB_SLEEP", "STANDBYIDLE", "standby" },
            new[] { "SUB_SLEEP", "HIBERNATEIDLE", "hibernate" },
            new[] { UsbSub, UsbSetting, "usb" },
        };

        /// <summary>적어 둔 값이 없을 때 되돌릴 값 — 윈도우 '균형 조정' 기본 (화면 10분 · 절전 30분 · 최대 절전 안 함 · USB 절전 켬).</summary>
        public static int PowerDefault(string name)
        {
            return name == "monitor" ? 600 : name == "standby" ? 1800 : name == "usb" ? 1 : 0;
        }

        static readonly Regex HexRx = new Regex(@"0x([0-9a-fA-F]{1,8})\b");

        /// <summary>powercfg /q (설정 하나) 출력에서 AC(전원 연결) 값. 줄에 'AC' 가 있으면 그 줄 (영어 · 한국어 모두 AC),
        /// 없으면 끝에서 두 번째 16진수 (AC · DC 순서로 맨 끝에 나온다). 못 찾으면 null.</summary>
        public static int? ParseAcIndex(string output)
        {
            if (string.IsNullOrEmpty(output)) return null;
            var all = new List<int>();
            foreach (var raw in output.Replace("\r", "").Split('\n'))
            {
                var m = HexRx.Match(raw);
                if (!m.Success) continue;
                int v = unchecked((int)uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber));
                if (Regex.IsMatch(raw, @"(^|[^A-Za-z])AC([^A-Za-z]|$)")) return v;
                all.Add(v);
            }
            return all.Count >= 2 ? all[all.Count - 2] : (int?)null;
        }

        /// <summary>모두 꺼져 있으면(0) 적용된 것. 값을 못 읽은 칸(USB 설정이 없는 PC 등)은 따지지 않는다. 하나도 못 읽으면 null.</summary>
        public static bool? PowerIsSet(IDictionary<string, int?> cur)
        {
            int known = 0;
            foreach (var kv in cur)
            {
                if (kv.Value == null) continue;
                known++;
                if (kv.Value.Value != 0) return false;
            }
            return known == 0 ? (bool?)null : true;
        }

        public static string PowerText(IDictionary<string, int?> cur)
        {
            var parts = new List<string>();
            int? v;
            if (cur.TryGetValue("monitor", out v) && v != null) parts.Add("화면 " + Minutes(v.Value));
            if (cur.TryGetValue("standby", out v) && v != null) parts.Add("절전 " + Minutes(v.Value));
            if (cur.TryGetValue("hibernate", out v) && v != null) parts.Add("최대 절전 " + Minutes(v.Value));
            if (cur.TryGetValue("usb", out v) && v != null) parts.Add("USB 절전 " + (v.Value == 0 ? "끔" : "켬"));
            return string.Join(" · ", parts.ToArray());
        }

        static string Minutes(int sec)
        {
            if (sec <= 0) return "안 함";
            if (sec % 3600 == 0) return (sec / 3600) + "시간";
            return (sec / 60) + "분";
        }

        // ---------------------------------------------------------------- 윈도우 업데이트
        public const string PolicyWU = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        public const string PolicyAU = PolicyWU + @"\AU";
        public const string UxSettings = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        public const int ActiveStart = 6, ActiveEnd = 0;   // 6시 ~ 24시 (18시간 — 윈도우가 받는 가장 긴 사용 시간)

        /// <summary>행사 중 재시작 막기: 로그인해 있으면 자동 재시작 안 함(정책, Pro 이상) + 사용 시간 6~24시
        /// (정책 — Pro 이상, 설정 앱 값 — Home 도) + '사용 시간 자동 조정' 끔 (켜져 있으면 윈도우가 사용 시간을 제멋대로 바꾼다).
        /// AUOptions 는 건드리지 않는다 — 4(예약 설치)로 두면 오히려 정해진 시각에 설치 · 재시작을 강제한다.</summary>
        public static List<RegOp> WuSetOps()
        {
            return new List<RegOp>
            {
                new RegOp("HKLM", PolicyAU, "NoAutoRebootWithLoggedOnUsers", 1),
                new RegOp("HKLM", PolicyWU, "SetActiveHours", 1),
                new RegOp("HKLM", PolicyWU, "ActiveHoursStart", ActiveStart),
                new RegOp("HKLM", PolicyWU, "ActiveHoursEnd", ActiveEnd),
                new RegOp("HKLM", UxSettings, "SmartActiveHoursState", 0),
                new RegOp("HKLM", UxSettings, "ActiveHoursStart", ActiveStart),
                new RegOp("HKLM", UxSettings, "ActiveHoursEnd", ActiveEnd),
            };
        }

        /// <summary>PauseUpdatesStartTime 은 Windows 11 설정 앱이 쓰는 값 (10 은 Feature/Quality 쪽).</summary>
        public static readonly string[] PauseNames =
        {
            "PauseUpdatesExpiryTime", "PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
            "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime"
        };

        public const int PauseDays = 7, PauseEveryDays = 7, PauseMaxDays = 35;

        /// <summary>업데이트 멈추기 — 설정 앱의 [업데이트 일시 중지] 가 적는 값과 같다 (Home · Pro 모두, 최대 5주).
        /// 이미 멈춰 있으면 시작 시각(startUtc)은 처음 멈춘 때 그대로 둔다 (윈도우가 그때부터 35일을 센다).</summary>
        public static List<RegOp> WuPauseOps(DateTime nowUtc, int days, DateTime? startUtc = null)
        {
            string start = Iso(startUtc ?? nowUtc), end = Iso(nowUtc.AddDays(days));
            return new List<RegOp>
            {
                new RegOp("HKLM", UxSettings, "PauseUpdatesExpiryTime", end),
                new RegOp("HKLM", UxSettings, "PauseUpdatesStartTime", start),
                new RegOp("HKLM", UxSettings, "PauseFeatureUpdatesStartTime", start),
                new RegOp("HKLM", UxSettings, "PauseFeatureUpdatesEndTime", end),
                new RegOp("HKLM", UxSettings, "PauseQualityUpdatesStartTime", start),
                new RegOp("HKLM", UxSettings, "PauseQualityUpdatesEndTime", end),
            };
        }

        public static DateTime? ParseIso(object v)
        {
            var s = v as string;
            DateTime t;
            if (string.IsNullOrEmpty(s) || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return null;
            return t;
        }

        /// <summary>7일 멈추기를 해도 되나 — 7일에 한 번만, 이어서 멈춘 기간이 35일을 넘으면 안 됨. 안 되면 이유, 되면 null.
        /// lastSet = 우리가 마지막으로 멈춘 때, pausedSince = 지금 멈춰 있으면 멈추기 시작한 때 (아니면 null).</summary>
        public static string PauseRefusal(DateTime? lastSet, DateTime? pausedSince, DateTime nowUtc)
        {
            if (lastSet != null && lastSet.Value <= nowUtc.AddHours(1) && nowUtc - lastSet.Value < TimeSpan.FromDays(PauseEveryDays))
                return "업데이트 멈추기는 " + PauseEveryDays + "일에 한 번만 할 수 있습니다 (다음: " + lastSet.Value.AddDays(PauseEveryDays).ToLocalTime().ToString("M월 d일 HH:mm") + " 부터)";
            if (pausedSince != null && pausedSince.Value <= nowUtc && (nowUtc.AddDays(PauseDays) - pausedSince.Value) > TimeSpan.FromDays(PauseMaxDays))
                return "업데이트를 " + PauseMaxDays + "일 넘게 이어서 멈출 수 없습니다 (" + pausedSince.Value.ToLocalTime().ToString("M월 d일") + " 부터 멈춰 있음). 업데이트를 한 번 받은 뒤 다시 하세요.";
            return null;
        }

        public static List<RegOp> WuPauseClearOps()
        {
            var l = new List<RegOp>();
            foreach (var n in PauseNames) l.Add(new RegOp("HKLM", UxSettings, n, null));
            return l;
        }

        public static string Iso(DateTime utc) { return utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture); }

        /// <summary>PauseUpdatesExpiryTime → 언제까지 멈춤 (지났거나 없으면 null).</summary>
        public static DateTime? PausedUntil(object expiry, DateTime nowUtc)
        {
            var s = expiry as string;
            DateTime t;
            if (string.IsNullOrEmpty(s) || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return null;
            return t > nowUtc ? t : (DateTime?)null;
        }

        // ---------------------------------------------------------------- 알림 (이 사용자 HKCU)
        public static List<RegOp> NotifySetOps()
        {
            return new List<RegOp>
            {
                new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0),
                new RegOp("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings", "NOC_GLOBAL_SETTING_TOASTS_ENABLED", 0),
            };
        }

        // ---------------------------------------------------------------- 자동 로그인 (Winlogon)
        public const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

        /// <summary>켜기 — 비밀번호는 여기 없다 (LSA 비밀 'DefaultPassword'). 예전 방식의 평문 DefaultPassword · 횟수 제한은 지운다.</summary>
        public static List<RegOp> AutoLogonSetOps(string user, string domain)
        {
            return new List<RegOp>
            {
                new RegOp("HKLM", Winlogon, "AutoAdminLogon", "1"),
                new RegOp("HKLM", Winlogon, "DefaultUserName", user),
                new RegOp("HKLM", Winlogon, "DefaultDomainName", domain ?? ""),
                new RegOp("HKLM", Winlogon, "DefaultPassword", null),
                new RegOp("HKLM", Winlogon, "AutoLogonCount", null),
            };
        }

        /// <summary>적어 둔 것이 없을 때의 끄기.</summary>
        public static List<RegOp> AutoLogonUndoOps()
        {
            return new List<RegOp>
            {
                new RegOp("HKLM", Winlogon, "AutoAdminLogon", "0"),
                new RegOp("HKLM", Winlogon, "DefaultPassword", null),
                new RegOp("HKLM", Winlogon, "AutoLogonCount", null),
            };
        }

        /// <summary>켜기 전에 적어 두는 칸 — 평문 DefaultPassword 는 적어 두지 않는다 (비밀번호를 파일에 남기지 않게. 끌 때는 늘 지운다).</summary>
        public static List<RegOp> AutoLogonBackupOps()
        {
            return new List<RegOp>
            {
                new RegOp("HKLM", Winlogon, "AutoAdminLogon", null),
                new RegOp("HKLM", Winlogon, "DefaultUserName", null),
                new RegOp("HKLM", Winlogon, "DefaultDomainName", null),
                new RegOp("HKLM", Winlogon, "AutoLogonCount", null),
                PasswordLessOp(null),
            };
        }

        /// <summary>되돌리기: 적어 둔 값으로 (DefaultPassword 는 지움). 켜기 전에도 AutoAdminLogon 이 "1" 이었으면 그 비밀번호는 이미
        /// 우리가 덮어썼고 LSA 에서도 지우므로 "0" 으로 — 비밀번호 없이 켜 두면 로그인 화면에서 멈춘다.
        /// Windows Hello 전용 로그인(PasswordLess)은 우리가 끈 경우(pwlessChanged)에만 되돌린다.</summary>
        public static List<RegOp> AutoLogonRestoreOps(List<RegOp> saved, bool pwlessChanged)
        {
            var l = new List<RegOp>();
            bool sawAuto = false;
            foreach (var o in saved)
            {
                if (o.Key == PasswordLessKey) { if (pwlessChanged) l.Add(o); continue; }
                if (o.Name == "AutoAdminLogon")
                {
                    sawAuto = true;
                    l.Add(new RegOp(o.Hive, o.Key, o.Name, Same("1", o.Value) ? "0" : o.Value));
                    continue;
                }
                l.Add(o);
            }
            if (!sawAuto) l.Insert(0, new RegOp("HKLM", Winlogon, "AutoAdminLogon", "0"));
            l.Insert(0, new RegOp("HKLM", Winlogon, "DefaultPassword", null));
            // 끄는 표시를 먼저 (이름 · 도메인을 바꾸는 사이에 다시 시작해도 다른 계정으로 들어가지 않게)
            l.Sort(delegate(RegOp a, RegOp b) { return Rank(a).CompareTo(Rank(b)); });
            return l;
        }

        static int Rank(RegOp o) { return o.Name == "AutoAdminLogon" ? 0 : o.Name == "DefaultPassword" ? 1 : 2; }

        /// <summary>켤 때 Winlogon 쓰는 순서: 이름 · 도메인 · 옛 평문 지우기를 먼저, AutoAdminLogon="1" 은 맨 끝 (LSA 에 넣은 뒤).</summary>
        public static List<RegOp> AutoLogonSetOrdered(string user, string domain, bool pwlessOff)
        {
            var l = new List<RegOp>();
            RegOp auto = null;
            foreach (var o in AutoLogonSetOps(user, domain)) { if (o.Name == "AutoAdminLogon") auto = o; else l.Add(o); }
            if (pwlessOff) l.Add(PasswordLessOp(0));
            l.Add(auto);
            return l;
        }

        // Windows 11 '보안을 높이려면 이 장치에서 Microsoft 계정에 Windows Hello 로그인만 허용' — 켜져 있으면(2) 자동 로그인이 무시된다
        public const string PasswordLessKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
        public static RegOp PasswordLessOp(object v) { return new RegOp("HKLM", PasswordLessKey, "DevicePasswordLessBuildVersion", v); }
        public static bool PasswordLessOn(object v) { return v != null && Same(2, v); }

        /// <summary>윈도우 사용자 이름 검사 — 비었거나 이상한 글자면 이유.</summary>
        public static string CheckUserName(string user)
        {
            if (string.IsNullOrEmpty(user) || user.Trim().Length == 0) return "사용자 이름을 적어 주세요";
            if (user.Length > 256) return "사용자 이름이 너무 깁니다";
            foreach (char c in user) if (char.IsControl(c) || "\"/\\[]:;|=,+*?<>".IndexOf(c) >= 0 && c != '@' && c != '.') return "사용자 이름에 쓸 수 없는 글자: " + c;
            return null;
        }

        // ---------------------------------------------------------------- 되돌리기 (바꾸기 전 값)
        /// <summary>계획의 칸마다 지금 값 — 이것을 그대로 쓰면 되돌아간다 (없던 칸은 Value null = 지움).</summary>
        public static List<RegOp> Snapshot(List<RegOp> ops, Func<RegOp, object> read)
        {
            var l = new List<RegOp>();
            foreach (var o in ops) l.Add(new RegOp(o.Hive, o.Key, o.Name, Plain(read(o))));
            return l;
        }

        static object Plain(object v)
        {
            if (v == null) return null;
            if (v is int || v is string) return v;
            if (v is long || v is uint || v is decimal) return Convert.ToInt32(Convert.ToInt64(v) & 0xFFFFFFFF);
            return v.ToString();
        }

        public static bool Same(object want, object have)
        {
            if (want == null || have == null) return want == null && have == null;
            if (want is string || have is string) return string.Equals(want.ToString(), have.ToString(), StringComparison.Ordinal);
            try { return Convert.ToInt64(want) == Convert.ToInt64(have); } catch { return false; }
        }

        /// <summary>계획대로 되어 있나 (모든 칸).</summary>
        public static bool AllSet(List<RegOp> ops, Func<RegOp, object> read)
        {
            foreach (var o in ops) if (!Same(o.Value, read(o))) return false;
            return true;
        }

        public static List<object> ToJson(List<RegOp> ops)
        {
            var l = new List<object>();
            foreach (var o in ops)
            {
                var d = new Dictionary<string, object>();
                d["hive"] = o.Hive; d["key"] = o.Key; d["name"] = o.Name;
                d["kind"] = o.Value == null ? "none" : o.Value is int ? "dword" : "sz";
                d["value"] = o.Value;
                l.Add(d);
            }
            return l;
        }

        /// <summary>적어 둔 것을 다시 읽는다 — 이 프로그램이 박아 둔 칸(allowed)만 받는다 (파일이 바뀌어도 다른 곳은 안 건드림).</summary>
        public static List<RegOp> FromJson(object o, List<RegOp> allowed)
        {
            var l = new List<RegOp>();
            var arr = o as IEnumerable;
            if (arr == null || o is string) return l;
            var ok = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in allowed) ok.Add(a.Id);
            foreach (var x in arr)
            {
                var d = x as Dictionary<string, object>;
                if (d == null) continue;
                var op = new RegOp(Core.Str(d, "hive"), Core.Str(d, "key"), Core.Str(d, "name"), null);
                if (!ok.Contains(op.Id)) continue;
                string kind = Core.Str(d, "kind");
                object v = d.ContainsKey("value") ? d["value"] : null;
                if (kind == "dword" && v != null) op.Value = Convert.ToInt32(Convert.ToInt64(v) & 0xFFFFFFFF);
                else if (kind == "sz" && v != null) op.Value = v.ToString();
                l.Add(op);
            }
            return l;
        }

        /// <summary>되돌릴 계획: 적어 둔 값 + 적어 둔 것에 없는 칸(옛 판이 적은 기록에는 새로 넣은 칸이 없다)은 지움(= 윈도우 기본).</summary>
        public static List<RegOp> RestorePlan(List<RegOp> saved, List<RegOp> setOps)
        {
            var l = new List<RegOp>();
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (saved != null) foreach (var o in saved) { l.Add(o); have.Add(o.Id); }
            foreach (var o in setOps) if (!have.Contains(o.Id)) l.Add(new RegOp(o.Hive, o.Key, o.Name, null));
            return l;
        }

        // ---------------------------------------------------------------- 코어닷프린터 중앙 주소
        /// <summary>코어닷프린터(central.normalize_url)와 같게 고친다: 앞뒤 빈칸 · 끝 / 빼기, :// 없으면 http://.
        /// 비우면 "" (자동 찾기). 틀리면 null 과 이유.</summary>
        public static string NormalizeCentralUrl(string text, out string error)
        {
            error = null;
            string t = (text ?? "").Trim().TrimEnd('/');
            if (t.Length == 0) return "";
            if (t.Length > 300) { error = "주소가 너무 깁니다"; return null; }
            foreach (char c in t) if (char.IsWhiteSpace(c) || char.IsControl(c)) { error = "주소에 빈칸이 있습니다"; return null; }
            if (t.EndsWith(":")) { error = "주소 모양이 틀렸습니다 (예: 192.168.0.10:8000)"; return null; }
            if (t.IndexOf("://", StringComparison.Ordinal) < 0) t = "http://" + t;
            Uri u;
            if (!Uri.TryCreate(t, UriKind.Absolute, out u)) { error = "주소 모양이 틀렸습니다 (예: 192.168.0.10:8000)"; return null; }
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) { error = "http:// 나 https:// 주소만 됩니다"; return null; }
            if (string.IsNullOrEmpty(u.Host)) { error = "주소에 PC 이름이나 IP 가 없습니다"; return null; }
            if (!string.IsNullOrEmpty(u.UserInfo)) { error = "주소에 아이디 · 비밀번호를 넣지 마세요"; return null; }
            if (!string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) { error = "주소 뒤의 ? · # 는 뺍니다"; return null; }
            return t;
        }

        // ---------------------------------------------------------------- JSON 맨 윗단 한 칸만 고치기 (나머지는 글자 하나 안 바꿈)
        /// <summary>맨 윗단 객체에서 key 의 값 자리 [start, end). 없으면 false. objOpen = '{' 자리. JSON 이 아니면 예외.</summary>
        public static bool FindTop(string s, string key, out int start, out int end, out int objOpen, out bool hasMembers)
        {
            start = end = -1; hasMembers = false;
            int i = SkipWs(s, 0);
            if (i < s.Length && s[i] == '﻿') i = SkipWs(s, i + 1);
            if (i >= s.Length || s[i] != '{') throw new FormatException("설정 파일이 JSON 객체가 아닙니다");
            objOpen = i;
            i = SkipWs(s, i + 1);
            if (i < s.Length && s[i] == '}') return false;
            var ser = new JavaScriptSerializer();
            bool found = false;
            while (true)
            {
                if (i >= s.Length || s[i] != '"') throw new FormatException("설정 파일을 읽지 못했습니다 (이름 자리)");
                int ks = i;
                i = SkipString(s, i);
                string k = ser.Deserialize<string>(s.Substring(ks, i - ks));
                hasMembers = true;
                i = SkipWs(s, i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("설정 파일을 읽지 못했습니다 (:)");
                i = SkipWs(s, i + 1);
                int vs = i;
                i = SkipValue(s, i);
                if (k == key) { start = vs; end = i; found = true; }   // 같은 이름이 둘이면 마지막 (파이썬 json 과 같게)
                i = SkipWs(s, i);
                if (i < s.Length && s[i] == ',') { i = SkipWs(s, i + 1); continue; }
                if (i < s.Length && s[i] == '}') break;
                throw new FormatException("설정 파일을 읽지 못했습니다 (, 나 })");
            }
            return found;
        }

        static int SkipWs(string s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
            return i;
        }

        static int SkipString(string s, int i)
        {
            i++;   // "
            while (i < s.Length)
            {
                if (s[i] == '\\') { i += 2; continue; }
                if (s[i] == '"') return i + 1;
                i++;
            }
            throw new FormatException("설정 파일의 글이 끝나지 않았습니다");
        }

        static int SkipValue(string s, int i)
        {
            if (i >= s.Length) throw new FormatException("설정 파일이 중간에 끝났습니다");
            if (s[i] == '"') return SkipString(s, i);
            if (s[i] == '{' || s[i] == '[')
            {
                int depth = 0;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == '"') { i = SkipString(s, i); continue; }
                    if (c == '{' || c == '[') depth++;
                    else if (c == '}' || c == ']') { depth--; if (depth == 0) return i + 1; }
                    i++;
                }
                throw new FormatException("설정 파일의 괄호가 맞지 않습니다");
            }
            int st = i;
            while (i < s.Length && ",}] \t\r\n".IndexOf(s[i]) < 0) i++;
            if (i == st) throw new FormatException("설정 파일에 빈 값이 있습니다");
            return i;
        }

        /// <summary>맨 윗단 key 의 글 값 (없거나 글이 아니면 null).</summary>
        public static string JsonGetTopString(string json, string key)
        {
            int s, e, o; bool m;
            if (!FindTop(json, key, out s, out e, out o, out m)) return null;
            if (json[s] != '"') return null;
            return new JavaScriptSerializer().Deserialize<string>(json.Substring(s, e - s));
        }

        /// <summary>맨 윗단 key 의 값 글자 그대로 (true · 숫자 등). 없으면 null.</summary>
        public static string JsonGetTopRaw(string json, string key)
        {
            int s, e, o; bool m;
            return FindTop(json, key, out s, out e, out o, out m) ? json.Substring(s, e - s) : null;
        }

        /// <summary>맨 윗단 key 를 rawValue(JSON 글자)로 — 있으면 그 값 자리만 바꾸고, 없으면 '{' 바로 뒤에 넣는다.</summary>
        public static string JsonSetTopRaw(string json, string key, string rawValue)
        {
            int s, e, o; bool m;
            if (FindTop(json, key, out s, out e, out o, out m)) return json.Substring(0, s) + rawValue + json.Substring(e);
            string member = new JavaScriptSerializer().Serialize(key) + ": " + rawValue;
            string nl = json.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            if (m) return json.Substring(0, o + 1) + nl + "  " + member + "," + json.Substring(o + 1);
            return json.Substring(0, o + 1) + nl + "  " + member + nl + json.Substring(SkipWs(json, o + 1));
        }

        public static string JsonString(string v) { return new JavaScriptSerializer().Serialize(v ?? ""); }

        // ---------------------------------------------------------------- 로그 내보내기: 비밀 가리기
        static readonly Regex SecretKeyRx = new Regex(@"token|secret|passw|pwd|join_key|api_?key|cookie|credential|private|auth", RegexOptions.IgnoreCase);

        public static bool IsSecretKey(string key) { return key != null && SecretKeyRx.IsMatch(key); }

        /// <summary>JSON(읽은 것)에서 비밀 같은 이름의 값을 "***" 로 — 안쪽까지.</summary>
        public static object Redact(object node)
        {
            var d = node as Dictionary<string, object>;
            if (d != null)
            {
                var n = new Dictionary<string, object>();
                foreach (var kv in d) n[kv.Key] = IsSecretKey(kv.Key) ? (object)"***" : Redact(kv.Value);
                return n;
            }
            if (node is string) return node;
            var arr = node as IEnumerable;
            if (arr != null)
            {
                var l = new List<object>();
                foreach (var x in arr) l.Add(Redact(x));
                return l;
            }
            return node;
        }

        static readonly Regex TextSecretRx = new Regex(
            @"(""?[A-Za-z0-9_\-]*(?:token|secret|passw|pwd|join_key|api_?key|cookie|credential|authorization)[A-Za-z0-9_\-]*""?\s*[:=]\s*)((?:Bearer\s+)?(?:""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;&}\]]+))",
            RegexOptions.IgnoreCase);
        static readonly Regex BearerRx = new Regex(@"(\bBearer\s+)[A-Za-z0-9._~+/=\-]+", RegexOptions.IgnoreCase);

        /// <summary>로그 글에서 token=… · "password": "…" · Bearer … 같은 값을 가린다.</summary>
        public static string RedactText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = TextSecretRx.Replace(text, "$1***");
            return BearerRx.Replace(text, "$1***");
        }

        /// <summary>설정 JSON 글을 가린 사본으로. 읽지 못하면 글 그대로 가리기.</summary>
        public static string RedactJsonText(string json)
        {
            try
            {
                var ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                var o = ser.DeserializeObject((json ?? "").TrimStart('﻿'));
                return ser.Serialize(Redact(o));
            }
            catch { return RedactText(json); }
        }

        // ---------------------------------------------------------------- PC 정보
        public class Nic { public string Name, Description, Ip; public bool Up, Loopback, Tunnel, Wireless, Gateway; }

        /// <summary>랜 어댑터의 IPv4 — 켜져 있고 게이트웨이가 있는 실제 어댑터 먼저, 유선 먼저, 가상(Hyper-V · VMware · VirtualBox)은 나중.
        /// 169.254 (주소를 못 받음)는 뺀다. 없으면 null.</summary>
        public static string PickLanIp(List<Nic> nics)
        {
            Nic best = null; int bestScore = int.MinValue;
            foreach (var n in nics)
            {
                if (!n.Up || n.Loopback || n.Tunnel || string.IsNullOrEmpty(n.Ip) || n.Ip.StartsWith("169.254.") || n.Ip.StartsWith("127.")) continue;
                string d = ((n.Description ?? "") + " " + (n.Name ?? "")).ToLowerInvariant();
                bool virt = d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("virtualbox") || d.Contains("vethernet") || d.Contains("loopback") || d.Contains("wsl");
                int score = (n.Gateway ? 100 : 0) + (virt ? -50 : 0) + (n.Wireless ? 0 : 10);
                if (score > bestScore) { best = n; bestScore = score; }
            }
            return best == null ? null : best.Ip;
        }

        /// <summary>'Windows 10 Pro' 로 적힌 11 (빌드 22000 이상)을 고치고 판 이름(24H2 등)을 붙인다.</summary>
        public static string WindowsName(string product, int build, string displayVersion)
        {
            string p = string.IsNullOrEmpty(product) ? "Windows" : product.Trim();
            if (build >= 22000 && p.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase)) p = "Windows 11" + p.Substring(10);
            if (!string.IsNullOrEmpty(displayVersion)) p += " " + displayVersion.Trim();
            return p;
        }

        // ---------------------------------------------------------------- 업데이트 뒤 살아 있나
        /// <summary>seconds 동안 step 초마다 프로세스 수를 본다. 끝까지 살아 있으면 true. 3번 잇달아 없거나 마지막에 없으면 false
        /// (켜자마자 꺼짐 · 곧 꺼짐).</summary>
        public static bool StaysUp(Func<int> count, int seconds, int step, Action<int> sleep)
        {
            int gone = 0, t = 0;
            while (true)
            {
                int n = count();
                gone = n > 0 ? 0 : gone + 1;
                if (gone >= 3) return false;
                if (t >= seconds) return n > 0;
                sleep(step);
                t += step;
            }
        }
    }

    // ================================================================== 레지스트리 · 전원 계획 (실제로 바꾸는 곳)
    public static class KioskReg
    {
        static RegistryKey Base(string hive)
        {
            if (hive == "HKLM") return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (hive == "HKCU") return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            throw new ArgumentException("hive");
        }

        public static object Read(RegOp op)
        {
            try
            {
                using (var b = Base(op.Hive))
                using (var k = b.OpenSubKey(op.Key))
                    return k == null ? null : k.GetValue(op.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            }
            catch { return null; }
        }

        public static void Write(RegOp op)
        {
            using (var b = Base(op.Hive))
            {
                if (op.Value == null)
                {
                    using (var k = b.OpenSubKey(op.Key, true)) if (k != null) k.DeleteValue(op.Name, false);
                }
                else
                {
                    using (var k = b.CreateSubKey(op.Key))
                    {
                        if (op.Value is int) k.SetValue(op.Name, (int)op.Value, RegistryValueKind.DWord);
                        else k.SetValue(op.Name, op.Value.ToString(), RegistryValueKind.String);
                    }
                }
            }
            Core.Log("  레지스트리 " + op);
        }

        public static void WriteAll(List<RegOp> ops) { foreach (var o in ops) Write(o); }

        static string Powercfg { get { return Engine.Sys32("powercfg.exe"); } }

        /// <summary>지금 전원 계획의 AC 값 (초 · 0/1). 못 읽은 칸은 null. 사용자 권한으로도 된다.</summary>
        public static Dictionary<string, int?> ReadPower()
        {
            var d = new Dictionary<string, int?>();
            foreach (var s in KioskLogic.PowerSettings)
            {
                var sb = new StringBuilder();
                int code = -1;
                try { code = Engine.Run(Powercfg, "/q SCHEME_CURRENT " + s[0] + " " + s[1], 20000, null, sb, true); } catch { }
                d[s[2]] = code == 0 ? KioskLogic.ParseAcIndex(sb.ToString()) : null;
            }
            return d;
        }

        /// <summary>AC 값을 쓰고 계획을 다시 켠다 (SYSTEM 에서).</summary>
        public static void WritePower(IDictionary<string, int> values)
        {
            foreach (var s in KioskLogic.PowerSettings)
            {
                int v;
                if (!values.TryGetValue(s[2], out v)) continue;
                int code = Engine.Run(Powercfg, "/setacvalueindex SCHEME_CURRENT " + s[0] + " " + s[1] + " " + v.ToString(CultureInfo.InvariantCulture), 20000);
                if (code != 0 && s[2] != "usb" && s[2] != "hibernate") throw new Exception("전원 설정을 바꾸지 못했습니다 (" + s[2] + ", 코드 " + code + ")");
            }
            Engine.Run(Powercfg, "/setactive SCHEME_CURRENT", 20000);
        }
    }

    // ================================================================== SYSTEM 서비스 쪽 (action "kiosk")
    public static class KioskSystem
    {
        static string BackupFile { get { return Path.Combine(Paths.DataDir, "kiosk-backup.json"); } }

        static Dictionary<string, object> LoadBackup()
        {
            try { if (File.Exists(BackupFile) && !SafePath.IsReparse(BackupFile)) return Core.ParseJson(File.ReadAllText(BackupFile, Encoding.UTF8)) ?? new Dictionary<string, object>(); }
            catch (Exception e) { Core.Log("키오스크 되돌리기 기록 읽기 실패: " + e.Message); }
            return new Dictionary<string, object>();
        }

        static void SaveBackup(Dictionary<string, object> d)
        {
            Core.WriteAtomic(BackupFile, Core.ToJson(d), Encoding.UTF8);
        }

        /// <summary>정해 둔 동작 하나 (KioskLogic.SystemOps). 끝나면 알릴 말, 실패하면 예외.</summary>
        public static string Apply(string op)
        {
            if (!KioskLogic.IsSystemOp(op)) throw new Exception("모르는 키오스크 설정: " + op);
            var bk = LoadBackup();
            switch (op)
            {
                case "power.set":
                {
                    if (!bk.ContainsKey("power"))   // 처음 적용할 때만 적어 둔다 (두 번 누르면 우리 값을 적어 버린다)
                    {
                        var cur = KioskReg.ReadPower();
                        var save = new Dictionary<string, object>();
                        foreach (var kv in cur) if (kv.Value != null) save[kv.Key] = kv.Value.Value;
                        bk["power"] = save;
                        SaveBackup(bk);
                    }
                    var zero = new Dictionary<string, int>();
                    foreach (var s in KioskLogic.PowerSettings) zero[s[2]] = 0;
                    KioskReg.WritePower(zero);
                    return "절전 · 화면 꺼짐을 껐습니다";
                }
                case "power.undo":
                {
                    var saved = bk.ContainsKey("power") ? bk["power"] as Dictionary<string, object> : null;
                    var vals = new Dictionary<string, int>();
                    foreach (var s in KioskLogic.PowerSettings)
                    {
                        object v;
                        vals[s[2]] = saved != null && saved.TryGetValue(s[2], out v) && v != null ? Convert.ToInt32(v) : KioskLogic.PowerDefault(s[2]);
                    }
                    KioskReg.WritePower(vals);
                    bk.Remove("power"); SaveBackup(bk);
                    return saved != null ? "전원 설정을 전으로 되돌렸습니다" : "전원 설정을 윈도우 기본으로 되돌렸습니다";
                }
                case "wu.set": SetRegs(bk, "wu", KioskLogic.WuSetOps()); return "업데이트 재시작을 막았습니다 (6시 ~ 24시)";
                case "wu.undo": UndoRegs(bk, "wu", KioskLogic.WuSetOps()); return "업데이트 설정을 되돌렸습니다";
                case "wupause.set":
                {
                    // 사용자 쪽에서 몇 번이고 부를 수 있으므로 서비스가 직접 막는다: 7일에 한 번 · 이어서 35일까지
                    var now = DateTime.UtcNow;
                    var ux = KioskLogic.UxSettings;
                    DateTime? until = KioskLogic.PausedUntil(KioskReg.Read(new RegOp("HKLM", ux, "PauseUpdatesExpiryTime", null)), now), since = null;
                    if (until != null)
                        foreach (var n in new[] { "PauseUpdatesStartTime", "PauseQualityUpdatesStartTime", "PauseFeatureUpdatesStartTime" })
                        {
                            var t = KioskLogic.ParseIso(KioskReg.Read(new RegOp("HKLM", ux, n, null)));
                            if (t != null && (since == null || t < since)) since = t;
                        }
                    string why = KioskLogic.PauseRefusal(KioskLogic.ParseIso(bk.ContainsKey("wupause_at") ? bk["wupause_at"] : null), since, now);
                    if (why != null) throw new Exception(why);
                    var ops = KioskLogic.WuPauseOps(now, KioskLogic.PauseDays, since);
                    if (!bk.ContainsKey("wupause")) bk["wupause"] = KioskLogic.ToJson(KioskLogic.Snapshot(ops, KioskReg.Read));
                    bk["wupause_at"] = KioskLogic.Iso(now);
                    SaveBackup(bk);
                    KioskReg.WriteAll(ops);
                    return "업데이트를 " + KioskLogic.PauseDays + "일 멈췄습니다";
                }
                case "wupause.undo": UndoRegs(bk, "wupause", KioskLogic.WuPauseClearOps()); return "업데이트 멈춤을 풀었습니다";   // wupause_at 은 남긴다 (7일 세기)
                case "autologon.undo":
                {
                    var saved = bk.ContainsKey("autologon") ? KioskLogic.FromJson(bk["autologon"], KioskLogic.AutoLogonBackupOps()) : null;
                    bool pwless = bk.ContainsKey("autologon_pwless") && bk["autologon_pwless"] is bool && (bool)bk["autologon_pwless"];
                    KioskReg.WriteAll(saved != null && saved.Count > 0 ? KioskLogic.AutoLogonRestoreOps(saved, pwless) : KioskLogic.AutoLogonUndoOps());
                    Lsa.Store("DefaultPassword", null);
                    bk.Remove("autologon"); bk.Remove("autologon_pwless"); SaveBackup(bk);
                    return "자동 로그인을 껐습니다 (저장한 비밀번호도 지움" + (saved != null && saved.Count > 0 ? " · 켜기 전 계정 설정으로 되돌림" : "") + ")";
                }
            }
            throw new Exception("모르는 키오스크 설정: " + op);
        }

        /// <summary>(관리자 — --autologon 창) 자동 로그인 켜기. 순서: 전 값 적어 두기 → LSA 에 비밀번호 → Winlogon (AutoAdminLogon 은 맨 끝).
        /// Winlogon 쓰다 실패하면 적어 둔 값으로 되돌린다. pwlessOff = Windows Hello 전용 로그인도 끈다 (되돌리기에 포함).</summary>
        public static void AutoLogonEnable(string user, string domain, string password, bool pwlessOff)
        {
            var bk = LoadBackup();
            var backupOps = KioskLogic.AutoLogonBackupOps();
            var before = KioskLogic.Snapshot(backupOps, KioskReg.Read);
            if (!bk.ContainsKey("autologon")) bk["autologon"] = KioskLogic.ToJson(before);   // 이미 켠 적이 있으면 처음 값 그대로
            if (pwlessOff && KioskLogic.PasswordLessOn(KioskReg.Read(KioskLogic.PasswordLessOp(null)))) bk["autologon_pwless"] = true;
            SaveBackup(bk);

            Lsa.Store("DefaultPassword", password);   // 실패하면 여기서 예외 — Winlogon 은 아직 그대로
            var done = new List<RegOp>();
            try
            {
                foreach (var o in KioskLogic.AutoLogonSetOrdered(user, domain, pwlessOff)) { KioskReg.Write(o); done.Add(o); }
            }
            catch (Exception e)
            {
                Core.Log("자동 로그인 Winlogon 쓰기 실패 — 되돌림: " + e.Message);
                try
                {
                    bool wasOn = false;
                    foreach (var o in before) if (o.Name == "AutoAdminLogon" && KioskLogic.Same("1", o.Value)) wasOn = true;
                    var back = new List<RegOp>();
                    foreach (var o in before) if (o.Key != KioskLogic.PasswordLessKey || pwlessOff) back.Add(o);
                    back.Sort(delegate(RegOp a, RegOp b) { return (a.Name == "AutoAdminLogon" ? 0 : 1).CompareTo(b.Name == "AutoAdminLogon" ? 0 : 1); });
                    KioskReg.WriteAll(back);
                    if (!wasOn) Lsa.Store("DefaultPassword", null);   // 원래 꺼져 있었으면 넣은 비밀번호도 지운다
                    bk.Remove("autologon"); bk.Remove("autologon_pwless"); SaveBackup(bk);
                }
                catch (Exception e2) { Core.Log("  되돌리기도 실패: " + e2.Message); }
                throw;
            }
        }

        /// <summary>Windows Hello 전용 로그인이 켜져 있나 (켜져 있으면 자동 로그인이 무시된다).</summary>
        public static bool PasswordLessOn() { return KioskLogic.PasswordLessOn(KioskReg.Read(KioskLogic.PasswordLessOp(null))); }

        static void SetRegs(Dictionary<string, object> bk, string name, List<RegOp> ops)
        {
            if (!bk.ContainsKey(name)) { bk[name] = KioskLogic.ToJson(KioskLogic.Snapshot(ops, KioskReg.Read)); SaveBackup(bk); }
            KioskReg.WriteAll(ops);
        }

        static void UndoRegs(Dictionary<string, object> bk, string name, List<RegOp> setOps)
        {
            // 적어 둔 것이 있으면 그대로, 없으면 우리가 넣는 칸을 지운다 (= 윈도우 기본)
            var back = KioskLogic.RestorePlan(bk.ContainsKey(name) ? KioskLogic.FromJson(bk[name], setOps) : null, setOps);
            KioskReg.WriteAll(back);
            bk.Remove(name); SaveBackup(bk);
        }
    }

    // ================================================================== 사용자 쪽 (알림 · 지금 상태 읽기)
    public static class KioskUser
    {
        static string BackupFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"CoreDot\kiosk-user.json"); } }

        public static void NotifySet()
        {
            var ops = KioskLogic.NotifySetOps();
            if (!File.Exists(BackupFile))
            {
                var d = new Dictionary<string, object>();
                d["notify"] = KioskLogic.ToJson(KioskLogic.Snapshot(ops, KioskReg.Read));
                Directory.CreateDirectory(Path.GetDirectoryName(BackupFile));
                File.WriteAllText(BackupFile, Core.ToJson(d), Encoding.UTF8);
            }
            KioskReg.WriteAll(ops);
            Core.Log("키오스크: 알림 끔 (이 사용자)");
        }

        public static void NotifyUndo()
        {
            var ops = KioskLogic.NotifySetOps();
            List<RegOp> back = null;
            try { if (File.Exists(BackupFile)) back = KioskLogic.FromJson(Core.ParseJson(File.ReadAllText(BackupFile, Encoding.UTF8))["notify"], ops); } catch { }
            if (back == null || back.Count == 0) { back = new List<RegOp>(); foreach (var o in ops) back.Add(new RegOp(o.Hive, o.Key, o.Name, null)); }
            KioskReg.WriteAll(back);
            Core.TryDelete(BackupFile);
            Core.Log("키오스크: 알림 되돌림 (이 사용자)");
        }

        public class State
        {
            public bool? Power; public string PowerText;
            public bool Wu; public DateTime? PausedUntil;
            public bool Notify;
            public bool AutoLogon; public string AutoUser; public bool PlainPassword, PasswordLess;
        }

        /// <summary>지금 상태 — 사용자 권한으로 읽을 수 있는 것만 (HKLM 은 읽기만).</summary>
        public static State Read()
        {
            var s = new State();
            try { var p = KioskReg.ReadPower(); s.Power = KioskLogic.PowerIsSet(p); s.PowerText = KioskLogic.PowerText(p); } catch (Exception e) { Core.Log("전원 설정 읽기 실패: " + e.Message); }
            s.Wu = KioskLogic.AllSet(KioskLogic.WuSetOps(), KioskReg.Read);
            s.PausedUntil = KioskLogic.PausedUntil(KioskReg.Read(new RegOp("HKLM", KioskLogic.UxSettings, "PauseUpdatesExpiryTime", null)), DateTime.UtcNow);
            s.Notify = KioskLogic.AllSet(KioskLogic.NotifySetOps(), KioskReg.Read);
            s.AutoLogon = KioskLogic.Same("1", KioskReg.Read(new RegOp("HKLM", KioskLogic.Winlogon, "AutoAdminLogon", null)));
            var dom = KioskReg.Read(new RegOp("HKLM", KioskLogic.Winlogon, "DefaultDomainName", null)) as string;
            var usr = KioskReg.Read(new RegOp("HKLM", KioskLogic.Winlogon, "DefaultUserName", null)) as string;
            s.AutoUser = string.IsNullOrEmpty(usr) ? null : (string.IsNullOrEmpty(dom) || string.Equals(dom, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? usr : dom + "\\" + usr);
            s.PlainPassword = KioskReg.Read(new RegOp("HKLM", KioskLogic.Winlogon, "DefaultPassword", null)) != null;
            s.PasswordLess = KioskSystem.PasswordLessOn();
            return s;
        }

        public static string Describe(State s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("절전 · 화면 꺼짐 끔: " + (s.Power == true ? "적용됨" : s.Power == false ? "안 함" : "모름") + (s.PowerText != null ? " (" + s.PowerText + ")" : ""));
            sb.AppendLine("업데이트 재시작 막기: " + (s.Wu ? "적용됨" : "안 함") + (s.PausedUntil != null ? " · 업데이트 멈춤 ~" + s.PausedUntil.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : ""));
            sb.AppendLine("알림 끄기 (이 사용자): " + (s.Notify ? "적용됨" : "안 함"));
            sb.AppendLine("자동 로그인: " + (s.AutoLogon ? "켜짐 · " + s.AutoUser : "꺼짐") + (s.PlainPassword ? " · 레지스트리에 평문 비밀번호 있음" : "") + (s.PasswordLess ? " · Windows Hello 전용 로그인 켜짐" : ""));
            return sb.ToString();
        }
    }

    // ================================================================== LSA 비밀 (자동 로그인 비밀번호) — 관리자 · SYSTEM 만
    public static class Lsa
    {
        [StructLayout(LayoutKind.Sequential)]
        struct LSA_UNICODE_STRING { public ushort Length, MaximumLength; public IntPtr Buffer; }

        [StructLayout(LayoutKind.Sequential)]
        struct LSA_OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory, ObjectName; public uint Attributes; public IntPtr SecurityDescriptor, SecurityQualityOfService; }

        [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attrs, uint access, out IntPtr handle);
        [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr policy, ref LSA_UNICODE_STRING key, IntPtr data);
        [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr h);
        [DllImport("advapi32.dll")] static extern int LsaNtStatusToWinError(uint status);

        const uint POLICY_CREATE_SECRET = 0x20, POLICY_GET_PRIVATE_INFORMATION = 0x4;
        const uint STATUS_OBJECT_NAME_NOT_FOUND = 0xC0000034;

        /// <summary>비밀 하나를 넣는다 (value null 이면 지움). 비밀번호 글자는 다 쓴 뒤 메모리에서 0 으로 덮는다.</summary>
        public static void Store(string name, string value)
        {
            var attrs = new LSA_OBJECT_ATTRIBUTES();
            attrs.Length = Marshal.SizeOf(typeof(LSA_OBJECT_ATTRIBUTES));
            IntPtr policy;
            uint st = LsaOpenPolicy(IntPtr.Zero, ref attrs, POLICY_CREATE_SECRET | POLICY_GET_PRIVATE_INFORMATION, out policy);
            if (st != 0) throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(st));
            IntPtr keyBuf = Marshal.StringToHGlobalUni(name), valBuf = IntPtr.Zero, valStruct = IntPtr.Zero;
            try
            {
                var key = new LSA_UNICODE_STRING { Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2 + 2), Buffer = keyBuf };
                if (value != null)
                {
                    if (value.Length > 30000) throw new Exception("비밀번호가 너무 깁니다");
                    valBuf = Marshal.StringToHGlobalUni(value);
                    var v = new LSA_UNICODE_STRING { Length = (ushort)(value.Length * 2), MaximumLength = (ushort)(value.Length * 2 + 2), Buffer = valBuf };
                    valStruct = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(LSA_UNICODE_STRING)));
                    Marshal.StructureToPtr(v, valStruct, false);
                }
                st = LsaStorePrivateData(policy, ref key, valStruct);
                if (st != 0 && !(value == null && st == STATUS_OBJECT_NAME_NOT_FOUND)) throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(st));
            }
            finally
            {
                if (valBuf != IntPtr.Zero)
                {
                    Marshal.Copy(new byte[(value.Length + 1) * 2], 0, valBuf, (value.Length + 1) * 2);
                    Marshal.FreeHGlobal(valBuf);
                }
                if (valStruct != IntPtr.Zero) Marshal.FreeHGlobal(valStruct);
                Marshal.FreeHGlobal(keyBuf);
                LsaClose(policy);
            }
        }
    }
}
