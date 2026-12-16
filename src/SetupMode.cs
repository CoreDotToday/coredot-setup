// 처음 설치 (관리자 권한): 관리센터를 Program Files 에 두고, 목록의 드라이버 · 프로그램 · 코어닷프린터를 깔고,
// 백그라운드 설치 작업 · 자동 확인 작업 · 바로 가기 · 제어판 항목을 등록한다. 제거(--uninstall)도 여기.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CoreDot
{
    class SetupStep
    {
        public string Title;
        public string Id;                 // 고를 수 있는 단계: catalog id 또는 "coredotprinter"
        public bool Optional;             // true 면 설치 창에 체크 상자 (관리센터 · 등록은 늘 한다)
        public bool Selected = true;
        public string Mode = Prefs.Auto;  // 업데이트 방식 (자동 · 알림만 · 안 함) — 설치하면 prefs 에 저장
        public Action<SetupStep> Run;
        public bool Ok;
        public string Result = "";
        public Action<string> Progress;   // 창이 붙인다
    }

    static class SetupMode
    {
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CoreDotManager";
        const string CheckTask = @"\CoreDot\Check";
        public static bool NeedReboot;

        public static bool IsAdmin()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static string SelfPath()
        {
            return Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        }

        /// <summary>관리자 권한으로 자기 자신을 다시 띄운다.</summary>
        public static int Elevate(string args)
        {
            try
            {
                var psi = new ProcessStartInfo(SelfPath(), args);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return 0;
            }
            catch (System.ComponentModel.Win32Exception) { return 1; }   // 관리자 확인에서 '아니요'
        }

        // ================================================================ 설치
        /// <param name="only">고른 항목 id (null 이면 전부). 창에서는 처음 체크 상태, /silent 에서는 설치할 것.</param>
        public static int Run(bool silent, HashSet<string> only = null, bool offline = false)
        {
            EnsureDataDir();   // 로그를 쓰기 전에 — 폴더 권한부터
            Core.LogFile = Path.Combine(Paths.DataDir, @"logs\install.log");
            Core.Log("==== 코어닷 관리센터 " + Program.VersionLabel + " 설치 시작 (" + SelfPath() + ")");

            CatalogData cat = null;
            Exception fetchError = null;
            // 목록은 따로 받는다 — 켤 때 화면은 1~5초만, 그 뒤에도 못 받았으면 작은 '받는 중' 상자로 바꿔 기다린다
            var fetch = new Thread(delegate()
            {
                try { cat = Catalog.Fetch(); } catch (Exception e) { fetchError = e; }
            });
            fetch.IsBackground = true;
            fetch.Start();
            if (silent) fetch.Join();
            else
            {
                CoreDot.Splash.Show("설치를 준비하고 있습니다");
                Form wait = null;
                while (fetch.IsAlive || (CoreDot.Splash.IsOpen && CoreDot.Splash.ElapsedMs < CoreDot.Splash.MinMs))
                {
                    Application.DoEvents();
                    if (!CoreDot.Splash.IsOpen && wait == null && fetch.IsAlive)
                    {
                        wait = Splash("프로그램 목록을 받는 중…");
                        wait.Show();
                    }
                    fetch.Join(30);
                }
                fetch.Join();   // 끝난 스레드 — cat · fetchError 를 확실히 본다
                CoreDot.Splash.CloseNow();
                if (wait != null) wait.Close();
            }
            // USB(오프라인) 설치: /offline 이거나 인터넷이 안 될 때 CoreDotOffline 폴더가 있으면 (관리자 창에서만 — Offline.cs)
            if (offline || fetchError != null || (cat != null && cat.FromCache))
            {
                string why;
                var oc = UseOffline(silent, offline, fetchError != null || (cat != null && cat.FromCache) ? null : cat, cat, out why);
                if (oc != null) { cat = oc; fetchError = null; }
                else if (offline)
                {
                    Core.Log("USB 설치 안 함: " + why);
                    if (!silent && why != null) MessageBox.Show(why, "코어닷 관리센터 USB 설치", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
            }
            if (fetchError != null)
            {
                Core.Log("목록 실패: " + fetchError.Message);
                if (!silent) MessageBox.Show(fetchError.Message, "코어닷 관리센터 설치", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            var steps = BuildSteps(cat, only);
            if (silent)
            {
                SavePrefs(steps);
                bool all = RunSteps(steps, null);
                LaunchAfter(true);
                return !all ? 1 : NeedReboot ? 3010 : 0;
            }
            Application.Run(new SetupForm(steps));
            return 0;
        }

        // ---------------------------------------------------------------- USB(오프라인) 설치
        public static OfflinePackage OfflinePkg;     // 이 설치 창에서 쓰는 USB 꾸러미 (서비스는 절대 안 씀)
        public static ReleaseInfo OfflinePrinter;    // 코어닷프린터 — GitHub 최신(인터넷 됨) 또는 관리자가 받아들인 USB 판

        /// <summary>USB 꾸러미를 찾아 믿을 수 있는 것을 고르고, 확인 안 된 것은 관리자에게 묻는다. 설치에 쓸 목록, 안 쓰면 null.
        /// online: 지금 GitHub 에서 받은 목록 (없으면 null) · cached: 이 PC 가 받아 둔 목록.</summary>
        static CatalogData UseOffline(bool silent, bool asked, CatalogData online, CatalogData cached, out string why)
        {
            why = null;
            var pkg = OfflinePackage.Find();
            if (pkg == null) { why = "USB 설치 파일(" + OfflinePackage.FolderName + " 폴더)를 찾지 못했습니다.\r\n이동식 드라이브의 맨 위나 이 프로그램 옆에 두세요."; return null; }
            Core.Log("USB 꾸러미: " + pkg.Root);
            if (!asked)
            {
                if (silent) { why = "인터넷 안 됨 — 창 없는 설치는 /offline 을 붙여야 USB 를 씀"; return null; }
                if (MessageBox.Show("인터넷에 연결되지 않습니다.\r\nUSB 설치 파일(" + pkg.Root + ")로 설치할까요?", "코어닷 관리센터 설치",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;
            }
            if (cached == null) cached = Catalog.LoadCached();
            var dec = pkg.Decide(online, online == null ? cached : null);
            ReleaseInfo latest = null;
            if (online != null) { try { latest = Core.GetLatestPrinter(); } catch (Exception e) { Core.Log("코어닷프린터 확인 실패: " + e.Message); } }
            bool printerOk;
            var pr = pkg.PrinterFor(latest, out printerOk);

            var unv = dec.Unverified;
            foreach (var e in dec.Entries) Core.Log("  USB " + e.Trust + ": " + OfflinePackage.Describe(e) + (e.File != null ? " ← " + e.File : ""));
            bool askPrinter = pr != null && !printerOk;
            if (unv.Count > 0 || askPrinter)
            {
                var sb = new StringBuilder();
                sb.Append("다음은 이 PC 가 GitHub 에서 받은 목록으로 확인할 수 없습니다 (인터넷이 안 되고, 이 PC 가 모르는 판).\r\n");
                sb.Append("믿을 수 있는 사람이 만든 USB 일 때만 [예] 를 누르세요. [아니요] 면 확인된 것만 설치합니다.\r\n\r\n");
                foreach (var e in unv) sb.Append("  · " + OfflinePackage.Describe(e) + "\r\n");
                if (askPrinter) sb.Append("  · 코어닷프린터 " + pr.Tag + "  (SHA256 " + pr.Sha256.Substring(0, 16) + "…)\r\n");
                bool yes = !silent && MessageBox.Show(sb.ToString(), "코어닷 관리센터 USB 설치 — 확인 안 된 파일", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                Core.Log("확인 안 된 USB 파일 " + (unv.Count + (askPrinter ? 1 : 0)) + "개: " + (yes ? "관리자가 받아들임" : "쓰지 않음"));
                if (yes) { pkg.AcceptUnverified(dec); if (askPrinter) pkg.AllowPrinter(); }
                else if (askPrinter) pr = null;
            }
            OfflinePkg = pkg;
            OfflinePrinter = pr;
            Downloader.LocalSource = pkg;
            if (dec.Catalog.Items.Count == 0 && pr == null) { why = "USB 설치 파일에 설치할 수 있는 것이 없습니다."; OfflinePkg = null; Downloader.LocalSource = null; return null; }
            return dec.Catalog;
        }

        /// <summary>고른 항목의 업데이트 방식을 저장한다 (설치 시작할 때).</summary>
        public static void SavePrefs(List<SetupStep> steps)
        {
            var d = new Dictionary<string, string>();
            foreach (var s in steps) if (s.Optional && s.Selected && s.Id != null) d[s.Id] = s.Mode;
            if (d.Count > 0) Prefs.SetMany(d);
        }

        static List<SetupStep> BuildSteps(CatalogData cat, HashSet<string> only)
        {
            var saved = Prefs.Load();
            var steps = new List<SetupStep>();
            steps.Add(new SetupStep { Title = "코어닷 관리센터", Run = delegate(SetupStep s) { InstallManagerFiles(); s.Result = Program.Version + " 설치"; } });
            var engine = new Engine();
            foreach (var it in cat.Items)
            {
                var item = it;
                steps.Add(new SetupStep
                {
                    Id = item.Id,
                    Optional = true,
                    Mode = saved.ContainsKey(item.Id) ? saved[item.Id] : Prefs.Auto,
                    // 이미 깔린 것은 늘 체크 (빼도 지우지는 않는다 — 깔린 것은 어차피 자동 업데이트 대상)
                    Selected = only == null || only.Contains(item.Id) || Catalog.InstalledVersion(item) != null,
                    Title = item.Name + (item.Kind == "driver" ? " 드라이버" : ""),
                    Run = delegate(SetupStep s)
                    {
                        string have = Catalog.InstalledVersion(item);
                        if (have != null && (have == "설치됨" || Core.CompareVersions(have, item.Version) >= 0))
                        {
                            s.Result = "이미 설치됨 (" + have + ")";
                            engine.InstallMissingRequires(cat, item);
                            Engine.EnsureExtras(item);
                            return;
                        }
                        engine.Report = delegate(string id, string st, string msg) { if (s.Progress != null) s.Progress(msg); };
                        engine.InstallWithRequires(cat, item);
                        if (engine.NeedReboot) NeedReboot = true;
                        s.Result = item.Version + " 설치";
                    }
                });
            }
            steps.Add(new SetupStep { Title = "코어닷프린터", Id = "coredotprinter", Optional = true,
                Mode = saved.ContainsKey("coredotprinter") ? saved["coredotprinter"] : Prefs.Auto,
                Selected = only == null || only.Contains("coredotprinter") || Core.InstalledVersion() != null, Run = InstallPrinterApp });
            steps.Add(new SetupStep { Title = "자동 확인 · 바로 가기 · 제어판 등록", Run = delegate(SetupStep s) { RegisterAll(); } });
            return steps;
        }

        public static bool RunSteps(List<SetupStep> steps, Action<int, string> report)
        {
            bool all = true;
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                int idx = i;
                if (!s.Selected)
                {
                    s.Ok = true;
                    s.Result = "건너뜀";
                    if (report != null) report(i, "— 건너뜀 (관리센터 창에서 언제든 설치)");
                    Core.Log("---- " + s.Title + " — 고르지 않아 건너뜀");
                    continue;
                }
                s.Progress = delegate(string m) { if (report != null) report(idx, "… " + m); };
                if (report != null) report(i, "… 설치 중");
                Core.Log("---- " + s.Title);
                try
                {
                    s.Run(s);
                    s.Ok = true;
                    if (s.Result == "") s.Result = "완료";
                    if (report != null) report(i, "✔ " + s.Result);
                }
                catch (Exception e)
                {
                    all = false;
                    s.Ok = false;
                    s.Result = e.Message;
                    Core.Log("실패: " + e);
                    if (report != null) report(i, "✘ " + e.Message);
                }
            }
            Core.Log(all ? "==== 모두 완료" : "==== 일부 실패");
            return all;
        }

        public static void LaunchAfter(bool includePrinter)
        {
            try
            {
                if (includePrinter && File.Exists(Path.Combine(Core.AppDir, Core.ExeName)))
                {
                    Core.StopApp(10000);   // 다른 자리에서 켜 둔 예전 판이 있으면 새 자리 것이 안 뜬다 (한 PC 한 개)
                    Core.StartApp(true);
                }
                if (File.Exists(Paths.ManagerExe)) Process.Start("explorer.exe", "\"" + Paths.ManagerExe + "\"");
                Engine.StartAutostarts(Catalog.LoadCached(), true);
            }
            catch (Exception e) { Core.Log("실행 실패: " + e.Message); }
        }

        // ---------------------------------------------------------------- 관리센터 파일 · 폴더 권한
        static void InstallManagerFiles()
        {
            Engine.ReplaceManager(SelfPath());
            Core.Log("관리센터 설치: " + Paths.ManagerExe);
        }

        /// <summary>ProgramData\CoreDot 권한: SYSTEM · 관리자만 쓰기, 사용자는 읽기 — 받은 설치 파일을 사용자가 바꿔치기 못 하게.
        /// requests · prefs 만 사용자 쓰기 ('설치해 줘' · 업데이트 방식, 서비스는 requests 에서 id 만 읽는다).
        ///
        /// 권한은 방식(AclScheme)이 바뀌었을 때만 한 번 다시 건다 (acl.txt, 관리자만 쓰기). 예전 판은 서비스가 돌 때마다
        /// SYSTEM 으로 'DataDir\* /reset /T' 를 했는데, 그것은 사용자가 requests · prefs 에 둔 하드 링크 · 링크의 '대상' 파일
        /// 권한까지 바꾼다 (예: 시스템 파일을 Users 읽기로). 그래서:
        ///  - /reset /T 는 관리자만 쓰는 하위(cache · logs · 파일)에만 — 1.0.0 · 1.0.1 의 권한이 빈 install.log 도 여기서 고쳐진다
        ///  - requests · prefs 는 위에서 상속받지 않게 따로 권한을 건다 (DataDir 를 바꿔도 그 안으로 번지지 않게) —
        ///    걸기 전에 안의 링크 · 하드 링크 · 하위 폴더를 치운다 (SafePath.CleanUserDir)
        ///  - 사용자: 폴더에는 읽기 + 파일 만들기(WD)만 (폴더를 지우거나 이름을 바꾸지 못하게), 안의 파일은 고치기 · 지우기
        /// 설치기 · 서비스가 시작할 때마다 부르지만, 방식이 같으면 연결(정션) 검사만 하고 끝난다.</summary>
        public static void EnsureDataDir()
        {
            // 방식 3: 1.0.7 의 Users (OI)(CI)M 을 /remove:g 로 지움 · 잠근 뒤 치우기 · (OI)(NP)(IO)M
            const string AclScheme = "3";
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                // 사용자가 쓸 수 있는 하위 폴더가 연결(정션)로 바뀌어 있으면 연결만 지운다 — 비-재귀 RemoveDirectory 는 정션 자체만
                // 지우고 대상은 건드리지 않는다
                foreach (var d in new[] { Paths.Requests, Prefs.Dir, Paths.Cache, Path.GetDirectoryName(Paths.ServiceLog) })
                {
                    if (!SafePath.IsReparse(d)) continue;
                    try { Directory.Delete(d, false); Core.Log("[보안] 연결로 바뀐 폴더를 지움 (대상은 그대로): " + d); }
                    catch (Exception e) { Core.Log("[보안] 연결 폴더 지우기 실패 " + d + ": " + e.Message); throw; }
                }
                // 새로 만드는 사용자 폴더는 DataDir 에서 읽기만 물려받는다 — 그대로 두면 관리센터가 요청을 못 쓴다. 그래서 새로 만들었으면
                // acl.txt 와 상관없이 권한을 다시 건다
                bool fresh = !Directory.Exists(Paths.Requests) || !Directory.Exists(Prefs.Dir);
                Directory.CreateDirectory(Paths.Cache);
                Directory.CreateDirectory(Paths.Requests);
                Directory.CreateDirectory(Path.GetDirectoryName(Paths.ServiceLog));
                Directory.CreateDirectory(Prefs.Dir);   // 항목별 업데이트 방식 — 관리센터 창(사용자 권한)에서 바꾼다

                string mark = Path.Combine(Paths.DataDir, "acl.txt");
                string have = null;
                try { if (File.Exists(mark) && !SafePath.IsReparse(mark)) have = File.ReadAllText(mark).Trim(); } catch { }
                if (have == AclScheme && !fresh) return;

                Core.Log("ProgramData 권한 맞추기 (방식 " + (have ?? "없음") + " → " + AclScheme + (fresh ? ", 사용자 폴더 새로 만듦" : "") + ")");
                string icacls = Engine.Sys32("icacls.exe");
                int bad = 0;
                // 1) 사용자 폴더: 먼저 잠그고(상속 끊기 · 예전 Users 권한 지우기 · 읽기만) 안을 치운 뒤 최종 권한 — 치우는 동안 새 링크를 못 만든다.
                //    따로 떼어 두므로 그 다음 DataDir 를 바꿔도 안으로 번지지 않는다
                foreach (var d in new[] { Paths.Requests, Prefs.Dir })
                {
                    foreach (var a in UserDirAcl(d, false)) if (Engine.Run(icacls, a, 60000) != 0) bad++;
                    SafePath.CleanUserDir(d);
                    foreach (var a in UserDirAcl(d, true)) if (Engine.Run(icacls, a, 60000) != 0) bad++;
                }
                // 2) DataDir 와 관리자만 쓰는 하위
                if (Engine.Run(icacls, "\"" + Paths.DataDir + "\" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX /C /Q", 60000) != 0) bad++;
                var skip = new[] { Path.GetFullPath(Paths.Requests), Path.GetFullPath(Prefs.Dir) };
                foreach (var e in Directory.GetFileSystemEntries(Paths.DataDir))
                {
                    if (Array.IndexOf(skip, Path.GetFullPath(e)) >= 0 || SafePath.IsReparse(e)) continue;
                    bool dir = Directory.Exists(e);
                    if (Engine.Run(icacls, "\"" + e + "\" /reset" + (dir ? " /T" : "") + " /C /Q", 120000) != 0) bad++;
                }
                if (bad == 0) { File.WriteAllText(mark, AclScheme); Core.Log("ProgramData 권한 맞춤"); }
                else Core.Log("ProgramData 권한 맞추기 중 " + bad + "개 실패 — 다음에 다시");
            }
            catch (Exception e) { Core.Log("ProgramData 권한 설정 실패: " + e.Message); }
        }

        /// <summary>사용자 폴더(requests · prefs) 권한을 거는 icacls 인자. final=false: 잠그기 — 상속을 끊고(SYSTEM · 관리자 모든 권한),
        /// 예전 판이 건 Users (OI)(CI)M 같은 명시 권한을 지우고(/remove:g — /grant:r 만으로는 상속 ACE 이 아닌 다른 꼴의 Users 항목이
        /// 남았다), Users 는 읽기만. final=true: Users 에 폴더 '파일 만들기'(WD) + 바로 안의 파일만 고치기(OI)(NP)(IO)M —
        /// NP 라 하위 폴더 안으로는 번지지 않는다.</summary>
        public static string[] UserDirAcl(string d, bool final)
        {
            string q = "\"" + d + "\"";
            if (final) return new[] { q + " /grant:r *S-1-5-32-545:(RX,WD) *S-1-5-32-545:(OI)(NP)(IO)M /C /Q" };
            return new[]
            {
                q + " /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F /C /Q",
                q + " /remove:g *S-1-5-32-545 /C /Q",
                q + " /grant:r *S-1-5-32-545:(RX) /C /Q",
            };
        }

        // ---------------------------------------------------------------- 작업 · 바로 가기 · 제어판
        static void RegisterAll()
        {
            RegisterInstallerTask();
            RegisterCheckTask();
            RemoveOldUpdater();
            Shortcuts();
            WriteUninstallEntry(Program.Version);
        }

        static void RegisterInstallerTask()
        {
            string xml =
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>코어닷 관리센터 — 드라이버 · 프로그램 설치 (관리센터가 부를 때만 실행)</Description></RegistrationInfo>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
"  <Settings>\r\n" +
"    <MultipleInstancesPolicy>Queue</MultipleInstancesPolicy>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
"    <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>\r\n" +
"    <Enabled>true</Enabled>\r\n" +
"  </Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>\"" + Paths.ManagerExe + "\"</Command><Arguments>--service</Arguments></Exec></Actions>\r\n" +
"</Task>\r\n";
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            dynamic root = svc.GetFolder("\\");
            dynamic def = svc.NewTask(0);
            def.XmlText = xml;
            // 보안 설명자: SYSTEM · 관리자 = 모든 권한, 로그인한 사용자 = 읽기 + 실행(작업 시작) — 관리자 확인 없이 부를 수 있게
            root.RegisterTaskDefinition(ServiceClient.TaskPath, def, 6, "SYSTEM", Type.Missing, 5, "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;AU)");
            Core.Log("작업 등록: " + ServiceClient.TaskPath + " (SYSTEM)");
        }

        static void RegisterCheckTask()
        {
            string start = DateTime.Now.AddMinutes(10).ToString("yyyy-MM-dd'T'HH:mm:ss");
            string xml =
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>코어닷 관리센터 — 깔린 것 자동 업데이트 (로그인 때 · 3시간마다)</Description></RegistrationInfo>\r\n" +
"  <Triggers>\r\n" +
"    <LogonTrigger><Enabled>true</Enabled><Delay>PT2M</Delay></LogonTrigger>\r\n" +
"    <TimeTrigger><Repetition><Interval>PT3H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>\r\n" +
"      <StartBoundary>" + start + "</StartBoundary><Enabled>true</Enabled></TimeTrigger>\r\n" +
"  </Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><GroupId>S-1-5-32-545</GroupId><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
"  <Settings>\r\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
"    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>\r\n" +
"    <ExecutionTimeLimit>PT12H</ExecutionTimeLimit>\r\n" +
"    <Enabled>true</Enabled>\r\n" +
"  </Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>\"" + Paths.ManagerExe + "\"</Command><Arguments>--check</Arguments></Exec></Actions>\r\n" +
"</Task>\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "CoreDotCheckTask.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            int code = Engine.Run(Engine.Sys32("schtasks.exe"), "/Create /TN \"" + CheckTask + "\" /XML \"" + tmp + "\" /F", 60000);
            Core.TryDelete(tmp);
            if (code != 0) throw new Exception("자동 확인 작업 등록 실패 (코드 " + code + ")");
        }

        /// <summary>예전 설치기(코어닷프린터 전용 업데이터)가 남긴 것 — 관리센터가 대신한다.</summary>
        static void RemoveOldUpdater()
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                try { dynamic f = svc.GetFolder("\\CoreDotPrinter"); try { f.DeleteTask("Updater", 0); } catch { } root.DeleteFolder("CoreDotPrinter", 0); Core.Log("예전 업데이트 작업 지움"); } catch { }
            }
            catch { }
            foreach (var p in Process.GetProcessesByName("CoreDotUpdater")) { try { p.Kill(); } catch { } }
            Core.TryDelete(Path.Combine(Core.AppDir, "CoreDotUpdater.exe"));
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "코어닷프린터"), true); } catch { }
        }

        static void Shortcuts()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "코어닷");
            Directory.CreateDirectory(menu);
            string app = Path.Combine(Core.AppDir, Core.ExeName);
            MakeLink(Path.Combine(desktop, "코어닷 관리센터.lnk"), Paths.ManagerExe, "", Paths.ProgramDir);
            MakeLink(Path.Combine(menu, "코어닷 관리센터.lnk"), Paths.ManagerExe, "", Paths.ProgramDir);
            if (File.Exists(app))
            {
                MakeLink(Path.Combine(desktop, "코어닷프린터.lnk"), app, "", Core.AppDir);
                MakeLink(Path.Combine(menu, "코어닷프린터.lnk"), app, "", Core.AppDir);
            }
        }

        static void MakeLink(string lnk, string target, string args, string workDir)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = target;
            sc.Arguments = args;
            sc.WorkingDirectory = workDir;
            sc.Save();
        }

        public static void WriteUninstallEntry(string version)
        {
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = hk.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "코어닷 관리센터");
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "CoreDotToday");
                k.SetValue("DisplayIcon", Paths.ManagerExe);
                k.SetValue("InstallLocation", Paths.ProgramDir);
                k.SetValue("UninstallString", "\"" + Paths.ManagerExe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // ---------------------------------------------------------------- 코어닷프린터 (+ 예전 자리에서 옮겨 오기)
        static void InstallPrinterApp(SetupStep s)
        {
            Directory.CreateDirectory(Core.AppDir);
            // 사용자 권한의 관리센터가 exe 를 바꿀 수 있게 (Users = S-1-5-32-545)
            Engine.Run(Engine.Sys32("icacls.exe"), "\"" + Core.AppDir + "\" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q", 120000);
            var notes = new List<string>();
            ReleaseInfo r = OfflinePkg != null ? OfflinePrinter : null;   // USB 설치: GitHub 최신 또는 관리자가 받아들인 USB 판
            if (r == null)
            {
                try { r = Core.GetLatestPrinter(); }
                catch (Exception e) { throw new Exception("GitHub 에 닿지 못했습니다 — 인터넷 연결 후 관리센터에서 다시 설치하세요 (" + e.Message + ")"); }
            }
            if (Core.IsUpToDate(r))
            {
                notes.Add("이미 최신 (" + r.Tag + ")");
                Core.StopApp(15000);   // 중앙제어 옮기기 전에 예전 판을 닫는다 (닫힐 때 중앙도 함께 끈다)
            }
            else
            {
                string dl = Path.Combine(Core.AppDir, Core.ExeName + ".download");
                Core.DownloadFile(r.Url, r.Size, r.Sha256, dl, delegate(long d, long t) { if (s.Progress != null) s.Progress("받는 중 " + Core.Mb(d) + " / " + Core.Mb(t)); });
                Core.ApplyUpdate(r, dl, s.Progress);
                notes.Add(r.Tag + " 설치");
            }
            if (s.Progress != null) s.Progress("예전 설정 옮기는 중");
            string moved = MigrateCentral();
            if (moved != null) notes.Add(moved);
            string auto = FixAutostart();
            if (auto != null) notes.Add(auto);
            s.Result = string.Join(" · ", notes.ToArray());
        }

        // 이 PC 가 '중앙' 이었다면 중앙 데이터는 예전 exe 옆 '중앙제어\데이터' (10-28 전 판은 '중앙데이터') 에 있다.
        // 앱은 자기 exe 옆만 보므로, 새 자리에서 처음 켜면 빈 중앙을 새로 만든다 — 그 전에 옮겨 둔다 (원본은 그대로 둠).
        const string CentralFolder = "중앙제어", CentralData = "데이터", OldCentralData = "중앙데이터";

        static string MigrateCentral()
        {
            string target = Path.Combine(Core.AppDir, CentralFolder);
            if (Directory.Exists(Path.Combine(target, CentralData))) { Core.Log("중앙제어: 새 자리에 이미 있음"); return null; }
            string src = FindOldCentral(CandidateFolders(), Core.AppDir);
            if (src == null) { Core.Log("중앙제어: 예전 데이터 없음"); return null; }
            if (RunningFrom(src))
                throw new Exception("예전 자리의 중앙(central.exe)이 켜져 있어 데이터를 옮기지 못했습니다 — 대시보드에서 중앙을 끈 뒤 다시 설치하세요 (" + src + ")");
            CopyCentral(src, target);
            Core.Log("중앙제어 데이터 옮김: " + src + " → " + target);
            return "중앙제어 데이터 옮김";
        }

        static List<string> CandidateFolders()
        {
            var list = new List<string>();
            string reg = RunValue();
            if (reg != null) { try { list.Add(Path.GetDirectoryName(reg.Trim().Trim('"'))); } catch { } }
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            list.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            list.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            return list;
        }

        public static string FindOldCentral(List<string> candidates, string exclude)
        {
            string best = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (var c in candidates)
            {
                if (string.IsNullOrEmpty(c) || !Directory.Exists(c)) continue;
                if (string.Equals(Path.GetFullPath(c).TrimEnd('\\'), Path.GetFullPath(exclude).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var data in new[] { Path.Combine(c, CentralFolder, CentralData), Path.Combine(c, OldCentralData) })
                {
                    if (!Directory.Exists(data)) continue;
                    DateTime t = Newest(data);
                    if (t > bestTime) { bestTime = t; best = data; }
                    break;
                }
            }
            return best;
        }

        static DateTime Newest(string folder)
        {
            DateTime t = Directory.GetLastWriteTime(folder);
            try { foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) { var w = File.GetLastWriteTime(f); if (w > t) t = w; } }
            catch { }
            return t;
        }

        public static void CopyCentral(string data, string target)
        {
            string home = Path.GetDirectoryName(data);
            Directory.CreateDirectory(target);
            foreach (var f in new[] { "central.exe", "central.exe.json" })
            {
                string s = Path.Combine(home, f);
                if (File.Exists(s)) File.Copy(s, Path.Combine(target, f), true);
            }
            CopyTree(data, Path.Combine(target, CentralData));
        }

        static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src)) CopyTree(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        static bool RunningFrom(string data)
        {
            string home = Path.GetDirectoryName(data);
            foreach (var p in Process.GetProcesses())
            {
                try { if (p.MainModule.FileName.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) return true; }
                catch { }
            }
            return false;
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = PrinterRunName;
        public const string PrinterRunName = "코어닷투데이 프린터서버";   // 코어닷프린터 앱이 HKCU Run 에 적는 이름 (삭제 때도 씀)

        static string RunValue()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k == null ? null : k.GetValue(RunName) as string;
        }

        /// <summary>앱의 'Windows 시작 시 자동 실행' 이 켜져 있는데 예전 exe 를 가리키면 새 자리로. 꺼져 있으면 그대로.</summary>
        static string FixAutostart()
        {
            string cur = RunValue();
            if (cur == null) return null;
            string want = "\"" + Path.Combine(Core.AppDir, Core.ExeName) + "\"";
            if (string.Equals(cur.Trim(), want, StringComparison.OrdinalIgnoreCase)) return null;
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) k.SetValue(RunName, want);
            Core.Log("자동 실행 경로 변경: " + cur + " → " + want);
            return "자동 실행 경로 갱신";
        }

        // ================================================================ 제거
        public static int Uninstall()
        {
            if (!IsAdmin()) return Elevate("--uninstall");
            if (MessageBox.Show("코어닷 관리센터를 제거합니다.\r\n\r\n드라이버 · 프로그램 · 코어닷프린터는 그대로 둡니다 (각각 제어판에서 지울 수 있음).\r\n계속할까요?",
                "코어닷 관리센터 제거", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                try { dynamic f = svc.GetFolder("\\CoreDot"); try { f.DeleteTask("Installer", 0); } catch { } try { f.DeleteTask("Check", 0); } catch { } root.DeleteFolder("CoreDot", 0); } catch { }
            }
            catch { }
            Core.TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "코어닷 관리센터.lnk"));
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "코어닷"), true); } catch { }
            try { using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) hk.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { Directory.Delete(Paths.DataDir, true); } catch { }
            // 돌고 있는 자기 자신은 지울 수 없으니 잠시 뒤 지운다
            var psi = new ProcessStartInfo(Engine.Sys32("cmd.exe"), "/c ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"" + Paths.ProgramDir + "\"");
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            Process.Start(psi);
            MessageBox.Show("코어닷 관리센터를 제거했습니다.", "코어닷 관리센터");
            return 0;
        }

        static Form Splash(string text)
        {
            var f = new Form();
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.Size = new Size(UI.S(380), UI.S(90));
            f.BackColor = Color.White;
            f.TopMost = true;
            var l = new Label();
            l.Text = text;
            l.Font = new Font("맑은 고딕", 11f);
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.Dock = DockStyle.Fill;
            f.Controls.Add(l);
            return f;
        }
    }

    // ================================================================== 설치 창
    class SetupForm : Form
    {
        readonly List<SetupStep> steps;
        readonly Label[] states;
        readonly CheckBox[] picks;
        readonly ComboBox[] modes;
        readonly Label head, note;
        readonly Button go, close;
        readonly ProgressBar bar;
        bool running;
        const string NoteText = "설치할 것과 업데이트 방식(자동 · 알림만 · 안 함)을 고르세요. 관리센터는 늘 자동 업데이트됩니다. 고르지 않은 것은 알리지 않으며, 나중에 관리센터 창에서 설치 · 변경할 수 있습니다.";

        public SetupForm(List<SetupStep> steps)
        {
            this.steps = steps;
            Text = "코어닷 관리센터 설치 " + Program.VersionLabel;
            Font = UI.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            // 자리 · 크기는 100% 기준 숫자를 UI.S 로 바꾼다 — 4K 세로 키오스크(배율 300%)에서 글자가 칸에 잘리고 체크 표시가 안 보였다.
            // 세로 화면은 좁아 글 너비(w)를 화면에 맞춰 줄이고, 줄이 모자란 만큼은 상태 칸이 줄어든다
            int w = UI.Room(740) - 40;                    // 넓은 화면은 700
            // 이름 칸은 가장 긴 이름에 맞춘다 (상태 칸은 적어도 140) — 그래도 모자라면(좁은 화면) 그 줄만 두 줄로 쓴다
            int box = (int)(UI.Base.Height * 1.2) + 4;   // 체크 상자 그림 자리 (픽셀)
            int needPx = 0;
            foreach (var st in steps)
                needPx = Math.Max(needPx, TextRenderer.MeasureText(st.Title, UI.Base).Width + (st.Optional ? box : UI.S(4)) + UI.S(4));
            int nameW = Math.Max(160, Math.Min(w - 144 - 140, (int)Math.Ceiling(needPx / UI.K)));
            int stateW = w - nameW - 144;

            head = new Label();
            head.Text = "설치할 드라이버 · 프로그램을 고르세요";
            head.Font = UI.Title;
            head.AutoEllipsis = true;
            UI.Place(head, 20, 14, w, 28);
            Controls.Add(head);
            note = UI.Wrap(NoteText,
                20, UI.S(44), w, UI.Small);
            note.ForeColor = UI.Muted;
            Controls.Add(note);

            states = new Label[steps.Count];
            picks = new CheckBox[steps.Count];
            modes = new ComboBox[steps.Count];
            int y = note.Bottom + UI.S(8);   // 바꾼 픽셀
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                bool two = TextRenderer.MeasureText(step.Title, UI.Base).Width + (step.Optional ? box : UI.S(4)) > UI.S(nameW);
                int rowH = two ? 46 : 24, line = UI.S(two ? 50 : 28);
                if (step.Optional)
                {
                    var c = new CheckBox();
                    c.Text = step.Title;
                    c.Checked = step.Selected;
                    c.AutoEllipsis = !two;                // 두 줄이면 줄을 바꿔 다 보이게
                    c.TextAlign = ContentAlignment.MiddleLeft;
                    c.SetBounds(UI.S(20), y, UI.S(nameW), UI.S(rowH));
                    var mb = UI.ModeBox(step.Mode, delegate(string m) { step.Mode = m; });
                    mb.SetBounds(UI.S(24 + nameW), y - UI.S(1), UI.S(130), UI.S(24));
                    mb.Enabled = step.Selected;
                    c.CheckedChanged += delegate { step.Selected = c.Checked; mb.Enabled = c.Checked; };
                    Controls.Add(c);
                    Controls.Add(mb);
                    picks[i] = c;
                    modes[i] = mb;
                }
                else
                {
                    var n = new Label();
                    n.Text = step.Title;
                    n.SetBounds(UI.S(24), y, UI.S(nameW - 4), UI.S(rowH));
                    n.AutoEllipsis = !two;
                    Controls.Add(n);
                }
                var s = new Label();
                s.ForeColor = UI.Muted;
                s.SetBounds(UI.S(164 + nameW), y, UI.S(stateW), UI.S(24));
                s.AutoEllipsis = true;
                Controls.Add(s);
                states[i] = s;
                y += line;
            }
            bar = new ProgressBar();
            bar.SetBounds(UI.S(20), y + UI.S(10), UI.S(w), UI.S(14));
            bar.Maximum = steps.Count;
            Controls.Add(bar);

            go = UI.Btn("설치", delegate { Start(); });
            go.Font = UI.Bold;
            close = UI.Btn("닫기", delegate { Close(); });
            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.RightToLeft;
            flow.SetBounds(UI.S(20), y + UI.S(36), UI.S(w), UI.S(40));
            flow.Controls.Add(close);
            flow.Controls.Add(go);
            Controls.Add(flow);
            AcceptButton = go;
            ClientSize = new Size(UI.S(w + 40), y + UI.S(86));
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (running) e.Cancel = true; };
        }

        void Start()
        {
            running = true;
            go.Enabled = false; close.Enabled = false;
            foreach (var c in picks) if (c != null) c.Enabled = false;
            foreach (var c in modes) if (c != null) c.Enabled = false;
            SetupMode.SavePrefs(steps);
            head.Text = "설치하는 중입니다… 창을 닫지 마세요";
            head.ForeColor = SystemColors.ControlText;
            var t = new Thread(delegate()
            {
                bool all = SetupMode.RunSteps(steps, delegate(int i, string msg)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        states[i].Text = msg;
                        states[i].ForeColor = msg.StartsWith("✘") ? UI.Bad : msg.StartsWith("✔") ? UI.Ok : UI.Muted;
                        if (msg.StartsWith("✔") || msg.StartsWith("✘") || msg.StartsWith("—")) bar.Value = Math.Min(bar.Maximum, i + 1);
                    });
                });
                SetupMode.LaunchAfter(true);
                BeginInvoke((MethodInvoker)delegate
                {
                    running = false;
                    close.Enabled = true;
                    AcceptButton = close;
                    if (all)
                    {
                        note.Text = NoteText;   // [다시 시도] 로 끝까지 됐으면 빨간 안내를 되돌린다
                        note.ForeColor = UI.Muted;
                        head.Text = SetupMode.NeedReboot ? "설치 완료 — PC 를 다시 시작해 주세요" : "설치가 모두 끝났습니다";
                        head.ForeColor = UI.Ok;
                    }
                    else
                    {
                        // 제목은 짧게 (세로 화면 720 너비에서도 다 보이게), 자세한 것은 줄을 바꾸는 아래 글에
                        head.Text = "일부를 설치하지 못했습니다";
                        head.ForeColor = UI.Bad;
                        note.Text = "✘ 표시된 항목을 확인하세요. [다시 시도] 하거나, 나중에 관리센터 창에서 다시 설치할 수 있습니다.";
                        note.ForeColor = UI.Bad;
                        go.Text = "다시 시도";
                        go.Enabled = true;
                        foreach (var c in picks) if (c != null) c.Enabled = true;
                        for (int k = 0; k < modes.Length; k++) if (modes[k] != null) modes[k].Enabled = picks[k].Checked;
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
