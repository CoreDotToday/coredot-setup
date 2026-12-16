// 이 PC 요약 — 코어닷프린터(V2)가 읽어 중앙으로 보낸다. SYSTEM 서비스가 직접 만들어 쓴다:
//   C:\ProgramData\CoreDot\summary.json   (요약만, SYSTEM · 관리자만 쓰기)
//   C:\ProgramData\CoreDot\status.json    (설치 요청 상태 — 같은 요약 필드를 위에 덧붙여 둔다)
// 자동 확인(사용자 권한, 3시간마다)은 끝날 때 서비스에 고정 동작 'status' 를 부탁할 뿐 아무 값도 넘기지 않는다 — 서비스는 요청 파일에서
// 동작 이름 말고는 읽지 않는다. 요약은 서비스가 GitHub 목록 · 이 PC 의 설치 상태를 직접 보고 만든다.
//
// 필드 (모두 덧붙인 것 — 기존 request · done · reboot · error · items{id:{state,message}} 는 그대로):
//   manager_version  "1.0.0"                    서비스로 돈 관리센터 판
//   manager_build    "2026-12-17 14:30"         그 관리센터의 빌드 시각 (같은 판 번호의 수정판 구별, 모르면 "")
//   checked_at       "2026-12-17T03:00:00Z"     요약을 만든 때 (UTC)
//   check_result     ok | update | error | running   (running = 설치 요청 처리 중)
//   check_error      글 (check_result 가 error 일 때)
//   pending_reboot   true/false                 Windows 재부팅 대기 · 우리 설치가 재부팅을 요구하고 아직 재부팅 안 함
//   disk_free_gb     12.3                       ProgramData 드라이브 빈 공간 (못 읽으면 -1)
//   clock_offset_s   0.4 | null                 PC - 기준 시각 (초, 양수 = PC 가 빠름)
//   clock_source     "ntp" | "http" | null    http = HTTP Date 로만 잼 (±1초 — 5초 아래는 맞음으로 볼 것)
//   inventory        { id: { name, version, latest, state } }   state: ok | update | missing | error
//                    (id 는 catalog id · "manager" · "coredotprinter". version 은 깔린 판, 없으면 null)
//   status.json 의 items[id] 에도 name · version(목표 판) 을 덧붙인다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CoreDot
{
    public static class Summary
    {
        public static readonly string FilePath = Path.Combine(Paths.DataDir, "summary.json");
        public static readonly string[] Keys = { "manager_version", "manager_build", "checked_at", "check_result", "check_error", "pending_reboot", "disk_free_gb", "clock_offset_s", "clock_source", "inventory" };

        /// <summary>깔린 판 · 최신 판 · 마지막 설치 오류로 항목 상태를 정한다 (테스트용 순수 함수).</summary>
        public static string ItemState(string installed, string latest, string lastError)
        {
            if (!string.IsNullOrEmpty(lastError)) return "error";
            if (installed == null) return "missing";
            if (installed == "설치됨" || string.IsNullOrEmpty(latest)) return "ok";
            return Core.CompareVersions(installed, latest) < 0 ? "update" : "ok";
        }

        /// <summary>항목 상태들 → 전체 결과. 목록을 못 받았으면 error. 깔린 것 중 update 나 error 가 있으면 그것.
        /// 안 깐 것(missing)은 '일부러 안 깐 것' 일 수 있어 결과에 넣지 않는다.</summary>
        public static string Overall(bool catalogOk, IEnumerable<string> states)
        {
            if (!catalogOk) return "error";
            bool upd = false;
            foreach (var s in states) { if (s == "error") return "error"; if (s == "update") upd = true; }
            return upd ? "update" : "ok";
        }

        static Dictionary<string, object> Load()
        {
            try { if (File.Exists(FilePath)) return Core.ParseJson(File.ReadAllText(FilePath, Encoding.UTF8)); }
            catch (Exception e) { Core.Log("요약 읽기 실패: " + e.Message); }
            return new Dictionary<string, object>();
        }

        static void Save(Dictionary<string, object> d)
        {
            try
            {
                Core.WriteAtomic(FilePath, Core.ToJson(d), Encoding.UTF8);
            }
            catch (Exception e) { Core.Log("요약 쓰기 실패: " + e.Message); }
        }

        /// <summary>status.json 에 쓰기 전에 요약 필드를 덧붙인다 (Service.WriteStatus).</summary>
        public static void MergeInto(Dictionary<string, object> status)
        {
            var s = Load();
            foreach (var k in Keys) if (s.ContainsKey(k)) status[k] = s[k];
        }

        /// <summary>설치 요청을 시작 · 끝낼 때: running 표시 · 항목 오류 기록 (다음 요약에서 error 로).</summary>
        public static void MarkRunning()
        {
            var s = Load();
            s["check_result"] = "running";
            s["manager_version"] = Program.Version;
            s["manager_build"] = BuildInfo.Build;
            Save(s);
        }

        public static void RecordResults(Dictionary<string, object> items, bool reboot)
        {
            var s = Load();
            var errs = s.ContainsKey("_errors") ? s["_errors"] as Dictionary<string, object> : null;
            if (errs == null) errs = new Dictionary<string, object>();
            foreach (var kv in items)
            {
                var d = kv.Value as Dictionary<string, object>;
                string st = Core.Str(d, "state");
                if (st == "error") errs[kv.Key] = Core.Str(d, "message") ?? "실패";
                else if (st == "done") errs.Remove(kv.Key);
            }
            s["_errors"] = errs;
            if (reboot) s["_reboot_at"] = DateTime.UtcNow.ToString("o");
            Save(s);
        }

        public static Dictionary<string, object> Refresh(CatalogData cat) { return Refresh(cat, null); }

        /// <summary>(SYSTEM) 요약을 새로 만든다. cat 이 null 이면 목록을 받는다. clock 이 있으면 (이번에 시계를 맞추며 잰 값) 다시 재지 않는다.</summary>
        public static Dictionary<string, object> Refresh(CatalogData cat, TimeSync.Reading clock)
        {
            var s = Load();
            var errs = s.ContainsKey("_errors") ? s["_errors"] as Dictionary<string, object> : null;
            if (errs == null) errs = new Dictionary<string, object>();
            string catErr = null;
            if (cat == null)
            {
                try { cat = Catalog.Fetch(); } catch (Exception e) { catErr = e.Message; }
            }
            if (cat != null && cat.FromCache) catErr = "인터넷 연결 안 됨 — 마지막으로 받은 목록";
            ReleaseInfo printer = null;
            try { printer = Core.GetLatestPrinter(); } catch (Exception e) { Core.Log("요약: 코어닷프린터 확인 실패: " + e.Message); }

            var inv = new Dictionary<string, object>();
            var states = new List<string>();
            Action<string, string, string, string> add = delegate(string id, string name, string have, string latest)
            {
                string err = errs.ContainsKey(id) ? Convert.ToString(errs[id]) : null;
                string st = ItemState(have, latest, err);
                var d = new Dictionary<string, object>();
                d["name"] = name;
                d["version"] = have;
                d["latest"] = latest;
                d["state"] = st;
                if (err != null) d["message"] = err;
                inv[id] = d;
                if (have != null || st == "error") states.Add(st);
            };
            {
                // 관리센터: 판 숫자만 견주지 않는다 — 옛 번호 목록(1.0.7)은 새 판으로 보지 않고, 같은 판의 수정판(파일이 다름)은 update (Catalog.ManagerUpdate)
                var mp = cat == null ? null : Catalog.ManagerUpdate(cat, Program.Version, Program.InstalledSha256(), BuildInfo.Build);
                string err = errs.ContainsKey("manager") ? Convert.ToString(errs["manager"]) : null;
                var d = new Dictionary<string, object>();
                d["name"] = "코어닷 관리센터";
                d["version"] = Program.Version;
                d["latest"] = cat == null ? null : mp != null ? mp.To : Program.Version;
                d["state"] = err != null ? "error" : mp != null ? "update" : "ok";
                if (err != null) d["message"] = err;
                inv["manager"] = d;
                states.Add((string)d["state"]);
            }
            if (cat != null) foreach (var it in cat.Items) add(it.Id, it.Name, Catalog.InstalledVersion(it), it.Version);
            {
                // 코어닷프린터는 사용자 쪽이 깐다 — 서비스는 깔린 exe 의 해시를 GitHub 최신과 견준다 (같은 번호로 다시 낸 판도 update)
                string have = null, latest = printer == null ? null : printer.Tag;
                try { have = Core.InstalledVersion(); } catch { }
                bool upd = have != null && printer != null && !SafeUpToDate(printer) && !PrinterRollback.Skip(printer, false);   // 되돌린 파일은 건너뜀 (SYSTEM 은 표를 지우지 않는다)
                if (upd && have == printer.Tag) latest = printer.Tag + " (수정판)";
                var d = new Dictionary<string, object>();
                d["name"] = "코어닷프린터";
                d["version"] = have;
                d["latest"] = latest;
                d["state"] = have == null ? "missing" : upd ? "update" : "ok";
                inv["coredotprinter"] = d;
                if (have != null) states.Add((string)d["state"]);
            }

            s["manager_version"] = Program.Version;
            s["manager_build"] = BuildInfo.Build;
            s["checked_at"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            s["check_result"] = Overall(catErr == null && cat != null, states);
            if (catErr != null) s["check_error"] = catErr; else s.Remove("check_error");
            s["pending_reboot"] = PendingReboot(s);
            s["disk_free_gb"] = DiskSpace.FreeGb();
            var rd = clock ?? TimeSync.MeasureEx();
            double off = rd.Offset;
            bool precise = rd.Ntp;
            if (double.IsNaN(off)) { off = TimeSync.LastOffset(); precise = TimeSync.LastPrecise(); }
            s["clock_offset_s"] = double.IsNaN(off) ? null : (object)Math.Round(off, 1);
            s["clock_source"] = double.IsNaN(off) ? null : precise ? "ntp" : "http";   // http = ±1초 (5초 아래는 맞음으로 볼 것)
            s["inventory"] = inv;
            Save(s);
            Core.Log("요약: " + s["check_result"] + " · 재부팅 " + s["pending_reboot"] + " · 빈 공간 " + s["disk_free_gb"] + "GB · 시계 " + TimeSync.Format(off, precise));
            return s;
        }

        /// <summary>시계를 맞춘 뒤 — 요약의 시계 차이만 고친다.</summary>
        public static void SetClockOffset(double off)
        {
            var s = Load();
            s["clock_offset_s"] = double.IsNaN(off) ? null : (object)Math.Round(off, 1);
            s["clock_source"] = double.IsNaN(off) ? null : TimeSync.LastPrecise() ? "ntp" : "http";
            Save(s);
        }

        static bool SafeUpToDate(ReleaseInfo r)
        {
            try { return Core.IsUpToDate(r); } catch { return true; }
        }

        /// <summary>Windows 가 재부팅을 기다리나 · 우리 설치가 재부팅을 요구한 뒤 아직 재부팅 안 했나.</summary>
        static bool PendingReboot(Dictionary<string, object> s)
        {
            try
            {
                using (var hk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                {
                    using (var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) if (k != null) return true;
                    using (var k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) if (k != null) return true;
                }
            }
            catch { }
            DateTime at;
            string ra = Core.Str(s, "_reboot_at");
            if (ra != null && DateTime.TryParse(ra, null, DateTimeStyles.RoundtripKind, out at))
            {
                DateTime boot = LastBootUtc();
                if (boot != DateTime.MinValue && at.ToUniversalTime() > boot) return true;
            }
            return false;
        }

        static DateTime LastBootUtc()
        {
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
                using (var r = q.Get())
                    foreach (System.Management.ManagementObject o in r)
                        using (o) return System.Management.ManagementDateTimeConverter.ToDateTime(o["LastBootUpTime"] as string).ToUniversalTime();
            }
            catch { }
            return DateTime.MinValue;
        }
    }
}
