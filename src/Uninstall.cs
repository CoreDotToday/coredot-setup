// 항목 지우기 ([삭제]) — 사용자 쪽은 '이 id 지워 줘' 만 requests 에 적고, SYSTEM 서비스가 이 PC 의 정보로 지운다.
//
//  - exe · app : detect 로 찾은 HKLM 제거 항목의 QuietUninstallString → 없으면 UninstallString 에 아는 조용히 옵션
//                (MSI: /X{GUID} /qn · Inno unins000.exe: /VERYSILENT …) → 그것도 모르면 서비스는 손대지 않고 'manual' —
//                관리센터 창이 사용자 화면에 제거 창을 띄운다 (SYSTEM 화면은 아무도 못 봐서 멈춘다)
//  - driver    : printers 의 프린터 대기열 · 인쇄 드라이버를 지우고, pnputil /enum-drivers 에서 원래 이름이 inf 인
//                oemNN.inf 를 찾아 pnputil /delete-driver oemNN.inf /uninstall
//  - 코어닷프린터: 사용자 쪽(관리센터 창, 사용자 권한)이 앱을 닫고 C:\CoreDotPrinter 의 exe · 판 기록 · 자기 HKCU 자동 실행을
//                지운다 — C:\CoreDotPrinter 는 Users 가 고칠 수 있는 폴더라 SYSTEM 은 거기서 아무것도 지우지 않는다 (연결을
//                심어 SYSTEM 이 엉뚱한 파일을 지우게 할 수 있다). 서비스는 관리자만 쓰는 공용 바로 가기 두 개만 지운다.
//                설정(config.json) · 로그 · 중앙제어 데이터는 exe 옆과 사용자 폴더에 그대로 둔다
//  detect 에 맞는 제거 항목이 여럿이면(예: .NET 9.* 이 두 판) 지우지 않는다 — 하나만 지운다.
//  다른 깔린 항목이 requires 로 적은 것은 지우지 않는다. 지운 뒤에는 사용자 쪽이 그 항목을 '업데이트 안 함' 으로 둔다
//  (prefs 폴더는 사용자도 쓰는 곳이라 SYSTEM 은 쓰지 않는다).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace CoreDot
{
    public class UninstallEntry
    {
        public string Key, DisplayName, DisplayVersion, UninstallString, QuietUninstallString, InstallLocation;
    }

    public class UninstallPlan
    {
        public string File, Args;
        public bool Silent;     // false 면 조용히 지우는 방법을 모른다 — 사용자 화면에 그대로 띄워야 함
        public string Kind;     // quiet · msi · inno · unknown
    }

    /// <summary>순수 로직 (시험: tests) + HKLM 제거 항목 읽기.</summary>
    public static class UninstallLogic
    {
        public static readonly string[] Actions = { "install", "uninstall", "ensure", "clear-spool", "kiosk", "timesync", "status" };
        static readonly Regex IdRx = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$");
        static readonly Regex RidRx = new Regex(@"^[A-Za-z0-9][A-Za-z0-9-]{0,63}$");

        /// <summary>요청 파일 이름(확장자 뺀 것) — 상태 파일과 넘기기에 그대로 쓰므로 숫자 · 글자 · - 만.</summary>
        public static bool ValidRequestId(string rid)
        {
            return rid != null && RidRx.IsMatch(rid);
        }

        /// <summary>지울 제거 항목은 꼭 하나 — 여럿이 맞으면 무엇을 지울지 모르므로 거절 이유를, 하나면 null.</summary>
        public static string SingleEntryProblem(List<UninstallEntry> entries, string detect)
        {
            if (entries.Count <= 1) return null;
            var n = new List<string>();
            foreach (var e in entries) n.Add(e.DisplayName + (string.IsNullOrEmpty(e.DisplayVersion) ? "" : " " + e.DisplayVersion));
            return "'" + detect + "' 에 맞는 프로그램이 " + entries.Count + "개라 지우지 않습니다 (" + string.Join(" · ", n.ToArray()) + ") — 설정 › 앱 에서 직접 지우세요";
        }

        /// <summary>그 폴더에 깔린 제거 항목 (InstallLocation 이나 제거 프로그램이 그 폴더에 있는 것). 하위 설치 프로그램이 따로 깐
        /// 프로그램(예: SMART Utility 가 띄우는 SMART Agent)을 찾을 때.</summary>
        public static List<UninstallEntry> InFolder(List<UninstallEntry> all, string folder)
        {
            var list = new List<UninstallEntry>();
            if (string.IsNullOrEmpty(folder)) return list;
            string want = folder.Trim().TrimEnd('\\');
            foreach (var e in all)
            {
                string loc = (e.InstallLocation ?? "").Trim().Trim('"').TrimEnd('\\');
                string f, a;
                SplitCommand(e.UninstallString, out f, out a);
                string udir = null;
                try { udir = string.IsNullOrEmpty(f) ? null : Path.GetDirectoryName(f).TrimEnd('\\'); } catch { }
                if (string.Equals(loc, want, StringComparison.OrdinalIgnoreCase) || string.Equals(udir, want, StringComparison.OrdinalIgnoreCase))
                    list.Add(e);
            }
            return list;
        }

        /// <summary>요청 파일 검사 — 문제가 있으면 이유, 괜찮으면 null. 사용자 쪽이 적는 것은 action 과 id 뿐이고,
        /// id 는 목록(catalog.json)에서 찾을 이름일 뿐이다 — 경로 · 명령 같은 글자는 받지 않는다.</summary>
        public static string ValidateRequest(string action, IList<string> ids)
        {
            if (string.IsNullOrEmpty(action)) return "요청에 action 이 없습니다";
            if (Array.IndexOf(Actions, action) < 0) return "모르는 요청입니다: " + action;
            if (ids == null) ids = new string[0];
            foreach (var id in ids)
                if (id == null || !IdRx.IsMatch(id)) return "잘못된 항목 id: " + (id ?? "(없음)");
            if ((action == "timesync" || action == "status") && ids.Count > 0) return action + " 요청에는 항목 id 를 받지 않습니다";
            if (action == "uninstall")
            {
                if (ids.Count == 0) return "지울 항목이 없습니다";
                foreach (var id in ids) if (id == "manager") return "관리센터는 제어판 › 프로그램에서 지웁니다";
            }
            if (action == "kiosk") return KioskLogic.ValidateKiosk(ids);   // 정해 둔 id 하나 (Kiosk.cs)
            return null;
        }

        /// <summary>id 를 requires 로 적은, 지금 깔린 다른 항목들.</summary>
        public static List<Item> RequiredBy(CatalogData cat, string id, Func<Item, bool> installed)
        {
            var list = new List<Item>();
            if (cat == null) return list;
            foreach (var it in cat.Items)
            {
                if (it.Id == id || !it.Requires.Contains(id)) continue;
                if (installed(it)) list.Add(it);
            }
            return list;
        }

        public static string Names(List<Item> items)
        {
            var n = new List<string>();
            foreach (var it in items) n.Add(it.Name);
            return string.Join(", ", n.ToArray());
        }

        /// <summary>pnputil /enum-drivers 출력에서 원래 이름이 inf 인 꾸러미의 게시 이름(oemNN.inf)들. 윈도우 언어마다 머리말이
        /// 다르므로(Published Name · 게시된 이름 …) 값만 본다: 빈 줄로 나뉜 묶음마다 'oem숫자.inf' 값과 inf 와 같은 값이 둘 다 있으면.</summary>
        public static List<string> FindOemInf(string enumText, string inf)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(enumText) || string.IsNullOrEmpty(inf)) return found;
            var oemRx = new Regex(@"^oem\d+\.inf$", RegexOptions.IgnoreCase);
            string published = null;
            bool match = false;
            Action flush = delegate
            {
                if (published != null && match && !found.Contains(published)) found.Add(published);
                published = null;
                match = false;
            };
            foreach (var raw in enumText.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) { flush(); continue; }
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string v = line.Substring(c + 1).Trim();
                if (oemRx.IsMatch(v))
                {
                    if (published != null) flush();   // 빈 줄 없이 다음 꾸러미가 시작된 경우
                    published = v.ToLowerInvariant();
                }
                else if (string.Equals(v, inf.Trim(), StringComparison.OrdinalIgnoreCase)) match = true;
            }
            flush();
            return found;
        }

        /// <summary>명령 줄을 실행 파일과 인자로 나눈다. "…" 로 묶였으면 그 안, 아니면 첫 '.exe' 까지 (따옴표 없는 Program Files 경로).</summary>
        public static void SplitCommand(string cmd, out string file, out string args)
        {
            file = null; args = "";
            if (string.IsNullOrEmpty(cmd)) return;
            string s = cmd.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end < 0) { file = s.Trim('"'); return; }
                file = s.Substring(1, end - 1);
                args = s.Substring(end + 1).Trim();
            }
            else
            {
                int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                int cut = exe >= 0 ? exe + 4 : s.IndexOf(' ');
                if (cut < 0 || cut >= s.Length) { file = s; return; }
                file = s.Substring(0, cut);
                args = s.Substring(cut).Trim();
            }
            file = Environment.ExpandEnvironmentVariables(file);
        }

        /// <summary>어떻게 지울지. 둘 다 비었으면 null.</summary>
        public static UninstallPlan Plan(string quiet, string uninstall)
        {
            string f, a;
            if (!string.IsNullOrEmpty(quiet) && quiet.Trim().Length > 0)
            {
                SplitCommand(quiet, out f, out a);
                return new UninstallPlan { File = f, Args = a, Silent = true, Kind = "quiet" };
            }
            if (string.IsNullOrEmpty(uninstall) || uninstall.Trim().Length == 0) return null;
            SplitCommand(uninstall, out f, out a);
            string name = Path.GetFileName(f ?? "").ToLowerInvariant();
            if (name == "msiexec" || name == "msiexec.exe")
            {
                var g = Regex.Match(a ?? "", @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}");
                if (g.Success) return new UninstallPlan { File = "msiexec.exe", Args = "/X" + g.Value + " /qn /norestart", Silent = true, Kind = "msi" };
                return new UninstallPlan { File = f, Args = a, Silent = false, Kind = "unknown" };
            }
            if (Regex.IsMatch(name, @"^unins\d{3}\.exe$"))   // Inno Setup 제거 프로그램
            {
                string add = "";
                foreach (var sw in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART" })
                    if ((a ?? "").IndexOf(sw, StringComparison.OrdinalIgnoreCase) < 0) add += " " + sw;
                return new UninstallPlan { File = f, Args = ((a ?? "") + add).Trim(), Silent = true, Kind = "inno" };
            }
            return new UninstallPlan { File = f, Args = a, Silent = false, Kind = "unknown" };
        }

        /// <summary>catalog 의 detect 와 같은 규칙 (* 는 아무 글자나).</summary>
        public static Regex DetectRegex(string name)
        {
            return new Regex("^" + Regex.Escape(name.Trim()).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
        }

        /// <summary>HKLM 제어판 프로그램 목록에서 detect 에 맞는 항목들 (Catalog.UninstallVersion 과 같은 규칙 — 숨은 하위 항목 제외).</summary>
        public static List<UninstallEntry> Entries(string detect)
        {
            return Entries(DetectRegex(detect));
        }

        /// <summary>rx 가 null 이면 숨은 것 빼고 전부.</summary>
        public static List<UninstallEntry> Entries(Regex rx)
        {
            var list = new List<UninstallEntry>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var un = hk.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (un == null) continue;
                    foreach (var sub in un.GetSubKeyNames())
                    {
                        using (var k = un.OpenSubKey(sub))
                        {
                            var dn = k == null ? null : k.GetValue("DisplayName") as string;
                            if (dn == null || (rx != null && !rx.IsMatch(dn.Trim()))) continue;
                            if (k.GetValue("SystemComponent") is int && (int)k.GetValue("SystemComponent") == 1) continue;
                            var e = new UninstallEntry
                            {
                                Key = sub, DisplayName = dn.Trim(), DisplayVersion = k.GetValue("DisplayVersion") as string,
                                UninstallString = k.GetValue("UninstallString") as string, QuietUninstallString = k.GetValue("QuietUninstallString") as string,
                                InstallLocation = k.GetValue("InstallLocation") as string
                            };
                            bool dup = false;   // 64 · 32 비트 보기가 같은 키를 보여 주는 경우
                            foreach (var x in list) if (x.Key == e.Key && x.UninstallString == e.UninstallString) dup = true;
                            if (!dup) list.Add(e);
                        }
                    }
                }
            }
            return list;
        }
    }

    public partial class Engine
    {
        /// <summary>항목 하나를 지운다 (SYSTEM 서비스). 상태는 Report 로: done · manual(사용자 화면에서 지워야 함) · error.</summary>
        public bool Uninstall(CatalogData cat, string id)
        {
            try
            {
                Core.Log("[" + id + "] ---- 삭제 시작");
                if (id == "coredotprinter") { RemovePrinterShortcuts(); return true; }   // exe 등은 사용자 쪽이 이미 지웠다 (PrinterApp)
                if (id == "manager") throw new Exception("관리센터는 제어판 › 프로그램에서 지웁니다");
                var it = cat == null ? null : cat.Find(id);
                if (it == null) throw new Exception("목록에 없는 항목입니다: " + id);
                var need = UninstallLogic.RequiredBy(cat, id, delegate(Item x) { return Catalog.InstalledVersion(x) != null; });
                if (need.Count > 0)
                    throw new Exception(UninstallLogic.Names(need) + " 에 필요해서 지울 수 없습니다 — 먼저 " + UninstallLogic.Names(need) + " 을(를) 지우세요");
                if (Catalog.InstalledVersion(it) == null)
                {
                    Core.Log("[" + id + "] 이미 설치되어 있지 않음");
                    Say(id, "done", "설치되어 있지 않음");
                    return true;
                }
                bool manual = it.Kind == "driver" ? UninstallDriver(it) : UninstallExe(it);
                if (manual) { Say(id, "manual", "조용히 지우는 방법을 몰라 제거 창을 띄워야 합니다"); return true; }
                Say(id, "done", "지움");
                return true;
            }
            catch (Exception e)
            {
                Core.Log("[" + id + "] 삭제 실패: " + e);
                Say(id, "error", e.Message);
                return false;
            }
        }

        /// <returns>true 면 사용자 화면에서 지워야 하는 항목이 남음</returns>
        bool UninstallExe(Item it)
        {
            StopPrograms(it, false, delegate(string m) { Say(it.Id, "removing", m); });
            RemoveAutostart(it);
            var entries = UninstallLogic.Entries(it.Detect ?? it.Name);
            Core.Log("[" + it.Id + "] 제거 항목 " + entries.Count + "개 (detect: " + (it.Detect ?? it.Name) + ")");
            string many = UninstallLogic.SingleEntryProblem(entries, it.Detect ?? it.Name);
            if (many != null) throw new Exception(many);
            bool manual = false;
            int lastCode = 0;
            var ran = new List<string>();   // 조용히 돌린 제거 항목 (키)
            foreach (var e in entries)
            {
                var plan = UninstallLogic.Plan(e.QuietUninstallString, e.UninstallString);
                Core.Log("[" + it.Id + "] " + e.DisplayName + " " + e.DisplayVersion + " — Quiet: " + (e.QuietUninstallString ?? "(없음)") + " · Uninstall: " + (e.UninstallString ?? "(없음)")
                    + " → " + (plan == null ? "방법 없음" : plan.Kind + (plan.Silent ? " 조용히" : " 사용자 화면에서")));
                if (plan == null || !plan.Silent) { manual = true; continue; }
                string file = plan.Kind == "msi" ? Sys32("msiexec.exe") : plan.File;
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) throw new Exception("제거 프로그램이 없습니다: " + file);
                Say(it.Id, "removing", e.DisplayName + " 지우는 중");
                lastCode = Run(file, plan.Args, 30 * 60 * 1000);
                if (lastCode == 3010 || lastCode == 1641) NeedReboot = true;
                ran.Add(e.Key);
            }
            // Inno 등은 자신을 임시 폴더로 복사해 다시 띄우고 곧바로 끝난다 — 돌린 항목이 제어판 목록에서 사라질 때까지 (최대 10분) 기다린다
            var until = DateTime.Now.AddMinutes(10);
            while (ran.Count > 0 && StillListed(it, ran) && DateTime.Now < until)
            {
                Say(it.Id, "removing", "끝나기를 기다리는 중");
                Thread.Sleep(2000);
            }
            string have = Catalog.InstalledVersion(it);
            if (have == null) { Core.Log("[" + it.Id + "] 제어판 목록에서 사라짐 — 삭제 완료"); RemoveCompanion(it); return false; }
            if (manual && !StillListed(it, ran)) return true;   // 조용히 돌린 것은 지워졌고, 남은 것은 사용자 화면에서
            throw new Exception("지우지 못했습니다 (아직 " + have + " 이(가) 있음, 종료 코드 " + lastCode + ")");
        }

        static bool StillListed(Item it, List<string> keys)
        {
            foreach (var e in UninstallLogic.Entries(it.Detect ?? it.Name)) if (keys.Contains(e.Key)) return true;
            return false;
        }

        /// <returns>늘 false (드라이버는 사용자 화면이 필요 없다)</returns>
        bool UninstallDriver(Item it)
        {
            StopPrograms(it, false, delegate(string m) { Say(it.Id, "removing", m); });
            RemoveAutostart(it);
            string ps = Sys32(@"WindowsPowerShell\v1.0\powershell.exe");
            if (it.Printers.Length > 0)
            {
                Say(it.Id, "removing", "프린터 · 인쇄 드라이버 지우는 중");
                var q = new List<string>();
                foreach (var n in it.Printers) q.Add("'" + n.Trim().Replace("'", "''") + "'");
                string names = "$n=@(" + string.Join(",", q.ToArray()) + "); ";
                string removeDrivers = "Get-PrinterDriver | Where-Object { $n -contains $_.Name } | ForEach-Object { Write-Output ('driver ' + $_.Name + ' ' + $_.PrinterEnvironment); $_ | Remove-PrinterDriver -ErrorAction Continue }; ";
                string cmd = names +
                    "Get-Printer | Where-Object { $n -contains $_.DriverName } | ForEach-Object { Write-Output ('printer ' + $_.Name); $_ | Remove-Printer -ErrorAction Continue }; " +
                    removeDrivers +
                    // 스풀러가 드라이버를 쥐고 있으면 다시 시작한 뒤 한 번 더
                    "if (@(Get-PrinterDriver | Where-Object { $n -contains $_.Name }).Count -gt 0) { Write-Output 'restart spooler'; Restart-Service Spooler -Force; Start-Sleep 3; " + removeDrivers + "}";
                Run(ps, "-NoProfile -ExecutionPolicy Bypass -Command \"" + cmd + "\"", 10 * 60 * 1000);
            }
            if (string.IsNullOrEmpty(it.Inf)) throw new Exception("목록에 inf 가 없어 드라이버 꾸러미를 찾을 수 없습니다");
            Say(it.Id, "removing", "드라이버 꾸러미 찾는 중");
            var outText = new StringBuilder();
            Run(Sys32("pnputil.exe"), "/enum-drivers", 5 * 60 * 1000, null, outText, true);
            var oems = UninstallLogic.FindOemInf(outText.ToString(), it.Inf);
            Core.Log("[" + it.Id + "] " + it.Inf + " 꾸러미: " + (oems.Count == 0 ? "(없음)" : string.Join(", ", oems.ToArray())));
            foreach (var oem in oems)
            {
                Say(it.Id, "removing", "드라이버 지우는 중 (" + oem + ")");
                int code = Run(Sys32("pnputil.exe"), "/delete-driver " + oem + " /uninstall", 10 * 60 * 1000);
                if (code == 3010) NeedReboot = true;
                else if (code != 0) Core.Log("[" + it.Id + "] " + oem + " 지우기 코드 " + code);
            }
            string left = Catalog.DriverStoreVersion(it.Inf);
            if (left != null)
                throw new Exception("드라이버 " + left + " 을(를) 다 지우지 못했습니다 — 프린터를 뽑고 PC 를 다시 시작한 뒤 다시 해 보세요");
            Core.Log("[" + it.Id + "] 드라이버 저장소에서 " + it.Inf + " 사라짐 — 삭제 완료");
            return false;
        }

        /// <summary>EnsureAutostart 가 HKLM Run 에 적은 값을 지운다 (우리가 적은 값과 같을 때만).</summary>
        static void RemoveAutostart(Item it)
        {
            var a = it.Autostart;
            if (a == null) return;
            try
            {
                using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var run = hk.OpenSubKey(RunKey, true))
                {
                    var cur = run == null ? null : run.GetValue(a.Name) as string;
                    if (cur == null) return;
                    if (string.Equals(cur, a.Command, StringComparison.OrdinalIgnoreCase) || cur.IndexOf(a.Path, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        run.DeleteValue(a.Name, false);
                        Core.Log("[" + it.Id + "] 자동 실행 지움: " + a.Name + " = " + cur);
                    }
                    else Core.Log("[" + it.Id + "] 자동 실행 '" + a.Name + "' 은 다른 값이라 그대로 둠: " + cur);
                }
            }
            catch (Exception e) { Core.Log("[" + it.Id + "] 자동 실행 지우기 실패: " + e.Message); }
        }

        /// <summary>하위 설치 프로그램(children)이 따로 깐 자동 실행 프로그램 (예: SMART Utility → SMART Agent) 도 지운다 — 그 프로그램
        /// 폴더에 깔린 제거 항목이 꼭 하나이고 조용히 지울 수 있을 때만. 아니면 로그만 남긴다.</summary>
        void RemoveCompanion(Item it)
        {
            if (it.Children.Count == 0 || it.Autostart == null || string.IsNullOrEmpty(it.Autostart.Path)) return;
            string folder;
            try { folder = Path.GetDirectoryName(Path.GetFullPath(it.Autostart.Path)); } catch { return; }
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (folder.StartsWith(win, StringComparison.OrdinalIgnoreCase)) { Core.Log("[" + it.Id + "] 자동 실행이 Windows 폴더라 따로 지우지 않음: " + folder); return; }
            var found = UninstallLogic.InFolder(UninstallLogic.Entries((Regex)null), folder);
            if (found.Count == 0) { Core.Log("[" + it.Id + "] " + folder + " 에 깔린 제거 항목 없음 — 따로 지울 것 없음 (자동 실행 프로그램은 본 프로그램과 함께 지워졌거나 남아 있음)"); return; }
            if (found.Count > 1) { Core.Log("[" + it.Id + "] " + folder + " 에 제거 항목이 " + found.Count + "개라 따로 지우지 않음"); return; }
            var e = found[0];
            var plan = UninstallLogic.Plan(e.QuietUninstallString, e.UninstallString);
            Core.Log("[" + it.Id + "] 함께 깔린 " + e.DisplayName + " " + e.DisplayVersion + " (" + folder + ") → " + (plan == null ? "방법 없음" : plan.Kind));
            if (plan == null || !plan.Silent) { Core.Log("[" + it.Id + "] " + e.DisplayName + " 은(는) 조용히 지울 수 없어 남김 — 설정 › 앱 에서 지우세요"); return; }
            string file = plan.Kind == "msi" ? Sys32("msiexec.exe") : plan.File;
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) { Core.Log("[" + it.Id + "] 제거 프로그램이 없음: " + file); return; }
            Say(it.Id, "removing", e.DisplayName + " 지우는 중");
            int code = Run(file, plan.Args, 30 * 60 * 1000);
            if (code == 3010 || code == 1641) NeedReboot = true;
            var ran = new List<string> { e.Key };
            var until = DateTime.Now.AddMinutes(10);
            while (DateTime.Now < until && UninstallLogic.InFolder(UninstallLogic.Entries((Regex)null), folder).Exists(delegate(UninstallEntry x) { return ran.Contains(x.Key); }))
                Thread.Sleep(2000);
            Core.Log("[" + it.Id + "] " + e.DisplayName + " 지우기 끝 (종료 코드 " + code + ")");
        }

        /// <summary>코어닷프린터 (SYSTEM 쪽): 관리자만 쓰는 공용 폴더의 바로 가기 두 개만 지운다. C:\CoreDotPrinter 는 건드리지 않는다.</summary>
        void RemovePrinterShortcuts()
        {
            const string id = "coredotprinter";
            foreach (var lnk in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "코어닷프린터.lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), @"코어닷\코어닷프린터.lnk"),
            })
            {
                try
                {
                    if (!File.Exists(lnk)) continue;
                    if (SafePath.IsReparse(lnk) || SafePath.IsReparse(Path.GetDirectoryName(lnk))) { Core.Log("[" + id + "] [보안] 연결이라 건드리지 않음: " + lnk); continue; }
                    File.Delete(lnk);
                    Core.Log("[" + id + "] 공용 바로 가기 지움: " + lnk);
                }
                catch (Exception e) { Core.Log("[" + id + "] 바로 가기 지우기 실패 " + lnk + ": " + e.Message); }
            }
            Say(id, "done", "지움 (설정 · 데이터는 남김)");
        }
    }

    /// <summary>코어닷프린터 지우기 — 사용자 쪽(관리센터 창, 사용자 권한)에서. C:\CoreDotPrinter 는 사용자가 고칠 수 있는 폴더라
    /// 여기서 사용자 권한으로 지운다 (SYSTEM 이 지우면 연결을 심어 다른 파일을 지우게 할 수 있다).</summary>
    public static class PrinterApp
    {
        /// <summary>앱을 닫고 exe · 백업 · 받다 만 파일 · 판 기록 · 이 사용자의 HKCU 자동 실행을 지운다.
        /// 설정(config.json) · 로그 · 중앙제어 폴더는 남긴다. 실패하면 예외.</summary>
        public static void RemoveForUser(Action<string> say)
        {
            if (say != null) say("코어닷프린터 닫는 중");
            Core.StopApp(15000);
            string exe = Path.Combine(Core.AppDir, Core.ExeName);
            foreach (var f in new[] { exe, exe + ".bak", exe + ".download", PrinterRollback.Prev, Path.Combine(Core.AppDir, Core.StateName) })
            {
                if (!File.Exists(f)) continue;
                Exception last = null;
                for (int i = 0; i < 10; i++)
                {
                    try { File.Delete(f); last = null; break; }
                    catch (Exception e) { last = e; Thread.Sleep(1000); if (i == 4) Core.StopApp(3000); }
                }
                if (last != null) throw new Exception("지우지 못했습니다: " + f + " (" + last.Message + ")");
                Core.Log("[coredotprinter] 지움: " + f);
            }
            try
            {
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    var v = run == null ? null : run.GetValue(SetupMode.PrinterRunName) as string;
                    if (v != null && v.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        run.DeleteValue(SetupMode.PrinterRunName, false);
                        Core.Log("[coredotprinter] 자동 실행 지움 (이 사용자): " + v);
                    }
                    else if (v != null) Core.Log("[coredotprinter] 자동 실행은 다른 exe 라 그대로 둠: " + v);
                }
            }
            catch (Exception e) { Core.Log("[coredotprinter] 자동 실행 지우기 실패: " + e.Message); }
            Core.Log("[coredotprinter] 남김: " + Core.AppDir + " 의 설정 · 로그 · 중앙제어, 사용자 AppData");
        }
    }
}
