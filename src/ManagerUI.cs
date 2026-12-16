// 관리센터 창 · 설치 진행 창 · 설치/업데이트 공용 (사용자 권한)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CoreDot
{
    static class UI
    {
        public static readonly Font Base = new Font("맑은 고딕", 10f);
        public static readonly Font Bold = new Font("맑은 고딕", 10f, FontStyle.Bold);
        public static readonly Font Title = new Font("맑은 고딕", 13f, FontStyle.Bold);
        public static readonly Font Small = new Font("맑은 고딕", 9f);
        public static readonly Color Ok = Color.FromArgb(0, 120, 60);
        public static readonly Color Warn = Color.FromArgb(170, 95, 0);
        public static readonly Color Bad = Color.Firebrick;
        public static readonly Color Muted = Color.DimGray;

        /// <summary>화면 배율 (100% = 1). 이 프로그램은 dpiAware 라 글자는 윈도우 배율만큼 커진다 — 자리 · 크기도 같이 키워야
        /// 글자와 체크 상자가 칸에 잘리지 않는다 (4K 세로 키오스크에서 글자가 잘리고 체크 표시가 안 보였다, 2026-12-08).
        /// 창의 자리 · 크기는 모두 100% 기준 숫자로 적고 S() 로 바꾼다.</summary>
        public static readonly float K = ScreenScale();

        static float ScreenScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); }
            catch { return 1f; }
        }

        public static int S(int v) { return (int)Math.Round(v * K); }

        public static void Place(Control c, int x, int y, int w, int h) { c.SetBounds(S(x), S(y), S(w), S(h)); }

        /// <summary>창 너비(100% 기준)를 화면에 들어가게 줄인다 — 세로로 세운 화면은 좁다 (4K 세로 300% 면 720).</summary>
        public static int Room(int want)
        {
            int avail = (int)(WorkArea.Width / K) - 40;
            return Math.Max(360, Math.Min(want, avail));
        }

        /// <summary>창 높이(100% 기준)를 화면에 들어가게 줄인다 — 1366×768 125% 면 작업 영역이 580 쯤이라 640 이 넘친다.</summary>
        public static int RoomH(int want)
        {
            int avail = (int)(WorkArea.Height / K) - 20;
            return Math.Max(300, Math.Min(want, avail));
        }

        /// <summary>화면 작업 영역. FakeWork 는 창 그림 점검(render-ui)이 다른 화면 크기를 흉내 낼 때만 쓴다.</summary>
        public static Rectangle? FakeWork = null;
        public static Rectangle WorkArea { get { return FakeWork ?? Screen.PrimaryScreen.WorkingArea; } }

        /// <summary>너비를 정하고 줄을 바꿔 쓰는 글 — 높이는 글 길이와 배율대로 (y 는 이미 바꾼 픽셀: 앞 글의 Bottom 등).
        /// 글꼴은 여기서 정한다 — 창에 넣기 전엔 창의 글꼴을 물려받지 않아 높이가 틀린다.</summary>
        public static Label Wrap(string text, int x, int y, int w, Font font = null)
        {
            var l = new Label();
            l.Font = font ?? Base;
            l.MaximumSize = new Size(S(w), 0);
            l.AutoSize = true;
            l.Text = text;
            l.Location = new Point(S(x), y);
            return l;
        }

        public static Button Btn(string text, EventHandler click)
        {
            var b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(S(6), S(2), S(6), S(2));
            b.Margin = new Padding(S(4), 0, 0, 0);
            b.Click += click;
            return b;
        }

        /// <summary>업데이트 방식 고르는 상자 (자동 업데이트 · 알림만 · 업데이트 안 함). changed 는 고를 때마다.</summary>
        public static ComboBox ModeBox(string mode, Action<string> changed)
        {
            var c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var m in Prefs.Modes) c.Items.Add(Prefs.Label(m));
            c.SelectedIndex = Math.Max(0, Array.IndexOf(Prefs.Modes, mode));
            c.Width = S(126);
            c.Margin = new Padding(S(4), S(2), 0, 0);
            c.SelectedIndexChanged += delegate { if (changed != null) changed(Prefs.Modes[c.SelectedIndex]); };
            return c;
        }

        public static void Open(string file, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args ?? "");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception e) { MessageBox.Show("열지 못했습니다: " + file + "\r\n" + e.Message, "코어닷 관리센터"); }
        }
    }

    // ================================================================== 설치 · 업데이트 (창 있이 · 없이 같이 씀)
    /// <summary>시스템 항목은 SYSTEM 서비스에, 코어닷프린터는 이 프로세스(사용자 권한)에서 설치한다.
    /// 진행 창(ProgressForm)과 자동 업데이트(--check, 창 없음)가 같이 쓴다.</summary>
    static class Updater
    {
        public class Result
        {
            public int Fails;
            public bool Reboot, ManagerUpdated;
            public Dictionary<string, string> Messages = new Dictionary<string, string>();   // 항목마다 서비스가 남긴 마지막 말
        }

        /// <param name="set">(id, state, message) — 창이 없으면 null</param>
        /// <param name="interactive">false 면 서비스를 못 부를 때 관리자 확인 창을 띄우지 않는다 (자동 업데이트)</param>
        /// <param name="catalog">방금 받은 목록 (없으면 마지막으로 받아 둔 것) — 무엇을 닫고 다시 켤지 여기서 본다</param>
        public static Result Install(List<Catalog.Pending> jobs, ReleaseInfo printer, Action<string, string, string> set, bool interactive = true, CatalogData catalog = null)
        {
            var r = new Result();
            Action<string, string, string> Set = delegate(string id, string st, string msg)
            {
                if (set != null) set(id, st, msg);
            };
            var sys = new List<string>();
            foreach (var j in jobs) if (j.Id != "coredotprinter") sys.Add(j.Id);
            var cat = catalog ?? Catalog.LoadCached();
            var wasRunning = RunningBefore(cat, sys);   // 업데이트하는 것 중 지금 켜져 있는 프로그램 — 끝나고 꺼져 있으면 다시 켠다

            if (sys.Count > 0)
            {
                try
                {
                    string rid = ServiceClient.Request("install", sys, interactive);
                    var until = DateTime.Now.AddMinutes(60);
                    Dictionary<string, object> st = null;
                    while (DateTime.Now < until)
                    {
                        Thread.Sleep(700);
                        st = ServiceClient.ReadStatus();
                        if (st == null || Core.Str(st, "request") != rid) continue;
                        var items = st["items"] as Dictionary<string, object>;
                        if (items != null)
                            foreach (var kv in items)
                            {
                                var d = kv.Value as Dictionary<string, object>;
                                Set(kv.Key, Core.Str(d, "state"), Core.Str(d, "message"));
                            }
                        if (st["done"] is bool && (bool)st["done"]) break;
                    }
                    if (st == null || Core.Str(st, "request") != rid || !(st["done"] is bool && (bool)st["done"]))
                        throw new Exception("설치 서비스가 응답하지 않습니다.");
                    if (Core.Str(st, "error") != null) throw new Exception(Core.Str(st, "error"));
                    r.Reboot = st["reboot"] is bool && (bool)st["reboot"];
                    var its = st["items"] as Dictionary<string, object>;
                    foreach (var id in sys)
                    {
                        var d = its != null && its.ContainsKey(id) ? its[id] as Dictionary<string, object> : null;
                        string s = Core.Str(d, "state");
                        r.Messages[id] = Core.Str(d, "message");
                        if (s != "done") { r.Fails++; if (s != "error") Set(id, "error", "설치되지 않음"); }
                        // 관리센터는 실제로 파일을 바꿨을 때만 (서비스가 '이미 최신' 이라 하면 다시 열지 않는다)
                        else if (id == "manager" && !(Core.Str(d, "message") ?? "").StartsWith(Engine.AlreadyCurrent)) r.ManagerUpdated = true;
                    }
                }
                catch (Exception e)
                {
                    Core.Log("설치 요청 실패: " + e);
                    foreach (var id in sys) Set(id, "error", e.Message);
                    r.Fails += sys.Count;
                }
                // 서비스(SYSTEM)는 사용자 화면에 못 띄운다 — 로그인 전까지 기다리지 않게 여기서 켠다 (예: IDP Watchman)
                Engine.StartAutostarts(Catalog.LoadCached(), false);
                Relaunch(wasRunning);
            }

            foreach (var j in jobs)
            {
                if (j.Id != "coredotprinter") continue;
                try
                {
                    var pr = printer ?? Core.GetLatestPrinter();
                    bool runningBefore = PrinterRollback.AppCount() > 0;
                    bool changed = Core.UpdatePrinterApp(pr, false, delegate(string s) { Set("coredotprinter", "installing", s); });
                    // 자동 업데이트로 다시 켠 새 판이 60초 안에 꺼지면 이전 버전으로 되돌린다 (그 파일은 다시 받지 않음 — 다른 파일이 나오면 다시)
                    if (changed && !interactive && runningBefore && PrinterRollback.WatchAfterAutoUpdate(pr.Tag))
                    {
                        Set("coredotprinter", "error", pr.Tag + " 이 켜지지 않아 이전 버전으로 되돌림");
                        r.Fails++;
                    }
                    else Set("coredotprinter", "done", pr.Tag + " 설치 완료");
                }
                catch (Exception e)
                {
                    Core.Log("코어닷프린터 업데이트 실패: " + e);
                    Set("coredotprinter", "error", e.Message);
                    r.Fails++;
                }
            }
            return r;
        }

        public class RemoveResult { public int Fails; public bool Reboot; public List<string> Manual = new List<string>(); }

        /// <summary>지우기 — 서비스(SYSTEM)에 id 만 넘긴다. 코어닷프린터는 여기(사용자 권한)에서 닫고 exe 를 지운 뒤(PrinterApp),
        /// 서비스에는 공용 바로 가기만 맡긴다. 지운 항목은 여기서 '업데이트 안 함' 으로 둔다 (prefs 는 SYSTEM 이 쓰지 않는다).</summary>
        public static RemoveResult Uninstall(List<Catalog.Pending> jobs, Action<string, string, string> set)
        {
            var r = new RemoveResult();
            Action<string, string, string> Set = delegate(string id, string st, string msg) { if (set != null) set(id, st, msg); };
            var ids = new List<string>();
            foreach (var j in jobs) ids.Add(j.Id);
            if (ids.Contains("coredotprinter"))
            {
                try { PrinterApp.RemoveForUser(delegate(string m) { Set("coredotprinter", "removing", m); }); }
                catch (Exception e)
                {
                    Core.Log("코어닷프린터 지우기 실패: " + e);
                    Set("coredotprinter", "error", e.Message);
                    r.Fails++;
                    ids.Remove("coredotprinter");   // exe 가 남았으면 바로 가기도 남긴다
                }
            }
            if (ids.Count == 0) return r;
            try
            {
                Core.Log("삭제 요청: " + string.Join(", ", ids.ToArray()));
                string rid = ServiceClient.Request("uninstall", ids, true);
                var until = DateTime.Now.AddMinutes(60);
                Dictionary<string, object> st = null;
                while (DateTime.Now < until)
                {
                    Thread.Sleep(700);
                    st = ServiceClient.ReadStatus();
                    if (st == null || Core.Str(st, "request") != rid) continue;
                    var items = st["items"] as Dictionary<string, object>;
                    if (items != null)
                        foreach (var kv in items)
                        {
                            var d = kv.Value as Dictionary<string, object>;
                            Set(kv.Key, Core.Str(d, "state"), Core.Str(d, "message"));
                        }
                    if (st["done"] is bool && (bool)st["done"]) break;
                }
                if (st == null || Core.Str(st, "request") != rid || !(st["done"] is bool && (bool)st["done"]))
                    throw new Exception("설치 서비스가 응답하지 않습니다.");
                if (Core.Str(st, "error") != null) throw new Exception(Core.Str(st, "error"));
                r.Reboot = st["reboot"] is bool && (bool)st["reboot"];
                var its = st["items"] as Dictionary<string, object>;
                foreach (var id in ids)
                {
                    var d = its != null && its.ContainsKey(id) ? its[id] as Dictionary<string, object> : null;
                    string s = Core.Str(d, "state");
                    Core.Log("삭제 결과 " + id + ": " + s + " " + Core.Str(d, "message"));
                    if (s == "manual") r.Manual.Add(id);
                    else if (s != "done") { r.Fails++; if (s != "error") Set(id, "error", "지워지지 않음"); }
                    else if (Prefs.Set(id, Prefs.Off)) Core.Log("[" + id + "] 업데이트 방식 = 업데이트 안 함 (지웠으므로)");
                }
            }
            catch (Exception e)
            {
                Core.Log("삭제 요청 실패: " + e);
                foreach (var id in ids) Set(id, "error", e.Message);
                r.Fails += ids.Count;
            }
            return r;
        }

        /// <summary>서비스가 조용히 지우는 방법을 모르는 프로그램 — 제어판에 적힌 제거 명령을 이 사용자 화면에 그대로 띄운다
        /// (필요하면 Windows 가 관리자 확인을 묻는다). 명령은 HKLM(관리자만 쓰기)에서 읽는다. 띄운 개수를 돌려준다.</summary>
        public static int OpenManualUninstall(Item it)
        {
            int n = 0;
            var entries = UninstallLogic.Entries(it.Detect ?? it.Name);
            string many = UninstallLogic.SingleEntryProblem(entries, it.Detect ?? it.Name);
            if (many != null) { Core.Log("[" + it.Id + "] " + many); return 0; }
            foreach (var e in entries)
            {
                var plan = UninstallLogic.Plan(e.QuietUninstallString, e.UninstallString);
                if (plan == null || plan.Silent || string.IsNullOrEmpty(plan.File)) continue;
                try
                {
                    var psi = new ProcessStartInfo(plan.File, plan.Args ?? "");
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    n++;
                    Core.Log("[" + it.Id + "] 제거 창 띄움 (사용자 화면): " + e.UninstallString);
                }
                catch (Exception ex) { Core.Log("[" + it.Id + "] 제거 창 띄우기 실패: " + ex.Message); }
            }
            if (n > 0 && Prefs.Set(it.Id, Prefs.Off)) Core.Log("[" + it.Id + "] 업데이트 방식 = 업데이트 안 함 (지우는 중)");
            return n;
        }

        /// <summary>서비스에 '맞추기'(자동 실행 · SysWOW64 사본)만 시키고 끝나길 기다린 뒤, 닫힌 자동 실행 프로그램을 사용자 화면에 켠다.
        /// 성공하면 true.</summary>
        public static bool Ensure(CatalogData cat)
        {
            try
            {
                string rid = ServiceClient.Request("ensure", new List<string>(), false);
                var until = DateTime.Now.AddMinutes(5);
                while (DateTime.Now < until)
                {
                    Thread.Sleep(1000);
                    var st = ServiceClient.ReadStatus();
                    if (st != null && Core.Str(st, "request") == rid && st["done"] is bool && (bool)st["done"])
                    {
                        Engine.StartAutostarts(cat, false);
                        return Core.Str(st, "error") == null;
                    }
                }
                Core.Log("맞추기 요청: 서비스가 응답하지 않음");
            }
            catch (Exception e) { Core.Log("맞추기 요청 실패: " + e.Message); }
            Engine.StartAutostarts(cat, false);
            return false;
        }

        static bool IsRunning(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            int session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
                using (p) if (p.SessionId == session) return true;
            return false;
        }

        static List<Tool> RunningBefore(CatalogData cat, List<string> ids)
        {
            var list = new List<Tool>();
            if (cat == null) return list;
            foreach (var id in ids)
            {
                var it = cat.Find(id);
                if (it == null) continue;
                foreach (var t in it.WatchedPrograms()) if (IsRunning(t.Path)) { list.Add(t); Core.Log("업데이트 전 실행 중: " + t.Path); }
            }
            return list;
        }

        static void Relaunch(List<Tool> list)
        {
            foreach (var t in list)
            {
                try
                {
                    if (IsRunning(t.Path) || !File.Exists(t.Path)) continue;
                    var psi = new ProcessStartInfo(t.Path, t.Args ?? "");
                    psi.WorkingDirectory = Path.GetDirectoryName(t.Path);
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    Core.Log("업데이트 뒤 다시 켬: " + t.Path);
                }
                catch (Exception e) { Core.Log("다시 켜기 실패 " + t.Path + ": " + e.Message); }
            }
        }
    }

    // ================================================================== 설치 진행 창
    /// <summary>시스템 항목은 SYSTEM 서비스에, 코어닷프린터는 이 프로세스(사용자 권한)에서 설치하고 진행을 보여 준다.</summary>
    class ProgressForm : Form
    {
        readonly List<Catalog.Pending> jobs;
        readonly ReleaseInfo printer;
        readonly CatalogData cat;
        readonly Dictionary<string, Label> states = new Dictionary<string, Label>();
        readonly Label head;
        readonly Button close;
        bool finished;
        readonly bool remove;
        public bool ManagerUpdated;
        public List<string> Manual = new List<string>();   // remove: 사용자 화면에서 지워야 하는 항목

        /// <param name="remove">true 면 설치 대신 지운다 ([삭제])</param>
        public ProgressForm(List<Catalog.Pending> jobs, ReleaseInfo printer, CatalogData cat = null, bool remove = false)
        {
            this.jobs = jobs; this.printer = printer; this.cat = cat; this.remove = remove;
            Text = remove ? "코어닷 관리센터 — 삭제" : "코어닷 관리센터 — 설치";
            Font = UI.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;

            int w = UI.Room(600) - 40;                    // 글을 쓰는 너비 (100% 기준) — 넓은 화면은 560
            int stateW = Math.Max(140, w - 304), nameW = w - stateW - 4;

            head = new Label();
            head.Text = remove ? "지우는 중입니다… 창을 닫지 마세요." : "설치하는 중입니다… 창을 닫지 마세요.";
            head.Font = UI.Title;
            head.AutoEllipsis = true;
            UI.Place(head, 20, 16, w, 30);
            Controls.Add(head);

            int y = 58;
            foreach (var j in jobs)
            {
                var n = new Label();
                n.Text = j.Title + "  " + (remove ? j.From + " 삭제" : j.IsNew ? "(새로 추가) " + j.To : j.From + " → " + j.To);
                UI.Place(n, 20, y, nameW, 24);
                n.AutoEllipsis = true;
                Controls.Add(n);
                var s = new Label();
                s.Text = "기다리는 중";
                s.ForeColor = UI.Muted;
                UI.Place(s, 24 + nameW, y, stateW, 24);
                s.AutoEllipsis = true;
                Controls.Add(s);
                states[j.Id] = s;
                y += 28;
            }
            close = UI.Btn("닫기", delegate { Close(); });
            close.Enabled = false;
            close.Location = new Point(UI.S(20 + w) - close.PreferredSize.Width, UI.S(y + 14));
            Controls.Add(close);
            ClientSize = new Size(UI.S(w + 40), UI.S(y + 60));
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (!finished) e.Cancel = true; };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var t = new Thread(Work);
            t.IsBackground = true;
            t.Start();
        }

        void Set(string id, string state, string msg)
        {
            Label l;
            if (!states.TryGetValue(id, out l)) return;
            BeginInvoke((MethodInvoker)delegate
            {
                l.Text = (state == "done" ? "✔ " : state == "error" ? "✘ " : state == "manual" ? "! " : "… ") + msg;
                l.ForeColor = state == "done" ? UI.Ok : state == "error" ? UI.Bad : state == "manual" ? UI.Warn : UI.Muted;
            });
        }

        void Work()
        {
            if (remove) { WorkRemove(); return; }
            var r = Updater.Install(jobs, printer, Set, true, cat);
            int fails = r.Fails;
            bool reboot = r.Reboot;
            ManagerUpdated = r.ManagerUpdated;

            BeginInvoke((MethodInvoker)delegate
            {
                finished = true;
                close.Enabled = true;
                AcceptButton = close;
                if (fails == 0)
                {
                    head.Text = reboot ? "설치 완료 — PC 를 다시 시작해 주세요" : "설치가 끝났습니다";
                    head.ForeColor = UI.Ok;
                    if (!reboot)
                    {
                        var timer = new System.Windows.Forms.Timer();
                        timer.Interval = 4000;
                        timer.Tick += delegate { timer.Stop(); Close(); };
                        timer.Start();
                    }
                }
                else
                {
                    head.Text = fails + "개 항목을 설치하지 못했습니다";
                    head.ForeColor = UI.Bad;
                }
            });
        }

        void WorkRemove()
        {
            var r = Updater.Uninstall(jobs, Set);
            BeginInvoke((MethodInvoker)delegate
            {
                finished = true;
                Manual = r.Manual;
                close.Enabled = true;
                AcceptButton = close;
                if (r.Fails > 0) { head.Text = r.Fails + "개 항목을 지우지 못했습니다"; head.ForeColor = UI.Bad; }
                else if (r.Manual.Count > 0) { head.Text = "제거 창에서 마저 지워 주세요"; head.ForeColor = UI.Warn; }
                else
                {
                    head.Text = r.Reboot ? "지웠습니다 — PC 를 다시 시작해 주세요" : "지웠습니다";
                    head.ForeColor = UI.Ok;
                    if (!r.Reboot)
                    {
                        var timer = new System.Windows.Forms.Timer();
                        timer.Interval = 3000;
                        timer.Tick += delegate { timer.Stop(); Close(); };
                        timer.Start();
                    }
                }
            });
        }
    }

    // ================================================================== 업데이트 알림 (--check, '알림만' 으로 고른 항목만)
    class PopupForm : Form
    {
        readonly List<Catalog.Pending> pending;
        readonly List<CheckBox> checks = new List<CheckBox>();
        public List<Catalog.Pending> Chosen = new List<Catalog.Pending>();

        public PopupForm(List<Catalog.Pending> pending)
        {
            this.pending = pending;
            Text = "코어닷 관리센터";
            Font = UI.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;   // 키오스크 전체 화면 위로
            ShowInTaskbar = true;

            int w = UI.Room(560) - 40;                    // 글을 쓰는 너비 (100% 기준) — 넓은 화면은 520

            var title = new Label();
            title.Text = "업데이트가 있습니다";
            title.Font = UI.Title;
            UI.Place(title, 20, 16, w, 30);
            Controls.Add(title);

            int y = 58;
            foreach (var p in pending)
            {
                var c = new CheckBox();
                c.Checked = true;
                c.Text = p.Title + "  —  " + p.From + " → " + p.To;
                c.AutoEllipsis = true;
                UI.Place(c, 24, y, w - 10, 26);
                c.Tag = p;
                checks.Add(c);
                Controls.Add(c);
                y += 28;
            }
            var warn = UI.Wrap("업데이트하면 그 프로그램이 잠깐 꺼졌다 다시 켜집니다. 인쇄 중이 아닐 때 눌러 주세요.", 20, UI.S(y + 8), w);
            warn.ForeColor = UI.Warn;
            Controls.Add(warn);
            var hint = UI.Wrap("'알림만' 으로 고른 항목입니다. 관리센터 창에서 자동 업데이트로 바꿀 수 있습니다.", 20, warn.Bottom + UI.S(8), w, UI.Small);
            hint.ForeColor = UI.Muted;
            Controls.Add(hint);

            var later = UI.Btn("나중에", delegate { DialogResult = DialogResult.Cancel; Close(); });
            var ok = UI.Btn("지금 설치", delegate
            {
                foreach (var c in checks) if (c.Checked) Chosen.Add((Catalog.Pending)c.Tag);
                DialogResult = Chosen.Count > 0 ? DialogResult.OK : DialogResult.Cancel;
                Close();
            });
            ok.Font = UI.Bold;
            var bar = new FlowLayoutPanel();
            bar.FlowDirection = FlowDirection.RightToLeft;
            bar.SetBounds(UI.S(20), hint.Bottom + UI.S(4), UI.S(w), UI.S(40));
            bar.Controls.Add(later);
            bar.Controls.Add(ok);
            Controls.Add(bar);
            AcceptButton = ok;
            CancelButton = later;
            ClientSize = new Size(UI.S(w + 40), bar.Bottom + UI.S(8));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
        }
    }

    // ================================================================== 관리센터 창
    class HubForm : Form
    {
        readonly Panel rows;
        readonly Label info, pc, info2;   // info2 = 둘째 줄 (USB 설치 파일 · 시계) — 첫 줄 끝에 붙이면 좁은 창에서 잘린다
        readonly FlowLayoutPanel bottom;
        string netHint, usbHint, clockText;
        CatalogData cat;
        string prevTag, rolledBack;
        bool skipped;   // 최신 코어닷프린터가 되돌린 그 파일이라 건너뜀
        ReleaseInfo printer;
        List<Catalog.Pending> pending = new List<Catalog.Pending>();
        bool busy;

        public HubForm()
        {
            Text = "코어닷 관리센터 " + Program.VersionLabel;
            Font = UI.Base;
            StartPosition = FormStartPosition.CenterScreen;
            int w = UI.Room(1100);                        // 세로 화면이면 좁게 — 넓은 화면은 1100
            int h = UI.RoomH(640);                        // 낮은 화면(1366×768 125%)이면 낮게 — 목록은 스크롤, 아래 '문제 해결' 줄은 늘 보이게
            MinimumSize = new Size(UI.S(Math.Min(1060, w)), UI.S(Math.Min(480, h)));
            Size = new Size(UI.S(w), UI.S(h));

            // 좁은 화면(세로로 세운 4K 등)은 위 단추를 둘째 줄로 내려 안내 글이 한 줄을 다 쓰게
            bool narrow = w < 900;
            var top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = UI.S(narrow ? 104 : 64);
            var title = new Label();
            title.Text = "코어닷 관리센터";
            title.Font = UI.Title;
            UI.Place(title, 18, 12, 300, 28);
            title.Width = TextRenderer.MeasureText(title.Text, UI.Title).Width + UI.S(4);
            top.Controls.Add(title);
            // PC 이름 · Windows · 랜 IP — 제목 옆 (전화 · 원격으로 도울 때 바로 읽어 주게)
            pc = new Label();
            pc.ForeColor = UI.Muted;
            pc.Font = UI.Small;
            pc.AutoEllipsis = true;
            pc.SetBounds(title.Right + UI.S(8), UI.S(18), UI.S((narrow ? w - 36 : w - 500)) - title.Right - UI.S(8), UI.S(20));
            try { pc.Text = PcInfo.Line(); } catch { }
            top.Controls.Add(pc);
            info = new Label();
            info.ForeColor = UI.Muted;
            info.Font = UI.Small;
            info.AutoEllipsis = true;
            UI.Place(info, 20, 40, narrow ? w - 40 : w - 520, 20);
            top.Controls.Add(info);
            // 둘째 줄은 위 단추 아래 창 너비 전체 (인터넷 · USB 설치 파일 · 시계 — 첫 줄 끝에 붙이면 좁은 창에서 잘렸다)
            var line2 = new Panel();
            line2.Dock = DockStyle.Top;
            line2.Height = UI.S(24);
            line2.Padding = new Padding(UI.S(20), 0, UI.S(20), UI.S(2));
            info2 = new Label();
            info2.ForeColor = UI.Muted;
            info2.Font = UI.Small;
            info2.AutoEllipsis = true;
            info2.Dock = DockStyle.Fill;
            line2.Controls.Add(info2);
            // 판 · 빌드 시각 ('v1.0.0 · 12-17 21:30') — 둘째 줄 맨 앞. 같은 판 번호로 다시 낸 수정판도 어느 빌드인지 바로 보이게.
            // (제목 옆에 두면 넓은 창에서 PC 이름 · IP 줄이 잘렸다 — 이 줄은 창 너비 전체를 쓴다)
            var ver = new Label();
            ver.Text = Program.VersionLabel;
            ver.ForeColor = UI.Muted;
            ver.Font = UI.Small;
            ver.Dock = DockStyle.Left;
            ver.Width = TextRenderer.MeasureText(ver.Text, UI.Small).Width + UI.S(16);   // 뒤 글과 띄움
            line2.Controls.Add(ver);   // 나중에 넣은 것이 먼저 붙는다 — 왼쪽에 판, 나머지를 info2
            var actions = new FlowLayoutPanel();
            actions.FlowDirection = FlowDirection.RightToLeft;
            if (narrow)
            {
                actions.Dock = DockStyle.Bottom;
                actions.Height = UI.S(42);
                actions.Padding = new Padding(0, UI.S(2), UI.S(14), 0);
            }
            else
            {
                actions.Dock = DockStyle.Right;
                actions.Width = UI.S(480);
                actions.Padding = new Padding(0, UI.S(16), UI.S(14), 0);
            }
            actions.Controls.Add(UI.Btn("모두 설치 · 업데이트", delegate { InstallAll(); }));
            actions.Controls.Add(UI.Btn("새 버전 확인", delegate { Reload(); }));
            actions.Controls.Add(UI.Btn("키오스크 설정", delegate { using (var f = new KioskForm()) f.ShowDialog(this); }));
            top.Controls.Add(actions);

            // 아래 '문제 해결' 줄 — 좁은 창이면 두 줄로 접히고 높이가 늘어난다 (FitBottom)
            bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.WrapContents = true;
            bottom.Height = UI.S(44);
            bottom.SizeChanged += delegate { FitBottom(); };
            bottom.Padding = new Padding(UI.S(14), UI.S(8), UI.S(14), 0);
            var tl = new Label();
            tl.Text = "문제 해결:";
            tl.AutoSize = true;
            tl.ForeColor = UI.Muted;
            tl.Margin = new Padding(0, UI.S(6), UI.S(4), 0);
            bottom.Controls.Add(tl);
            bottom.Controls.Add(UI.Btn("프린터 설정 열기", delegate { UI.Open("ms-settings:printers", null); }));
            bottom.Controls.Add(UI.Btn("인쇄 대기열 비우기", delegate { ClearSpool(); }));
            bottom.Controls.Add(UI.Btn("로그 폴더", delegate { UI.Open("explorer.exe", "\"" + Path.GetDirectoryName(Paths.ServiceLog) + "\""); }));
            bottom.Controls.Add(UI.Btn("로그 내보내기", delegate { ExportLogs(); }));
            bottom.Controls.Add(UI.Btn("USB 에서 설치", delegate { SetupMode.Elevate("--setup /offline"); }));   // 관리자 확인 → 설치 창 (Offline.cs)

            rows = new Panel();
            rows.Dock = DockStyle.Fill;
            rows.AutoScroll = true;
            rows.BackColor = SystemColors.Window;
            rows.ClientSizeChanged += delegate { FitRows(); };

            Controls.Add(rows);
            Controls.Add(bottom);
            Controls.Add(line2);
            Controls.Add(top);
            FitBottom();
        }

        void FitBottom()
        {
            if (bottom == null || bottom.Width <= 0) return;
            int h = bottom.GetPreferredSize(new Size(bottom.Width, 0)).Height;
            h = Math.Max(UI.S(44), h + UI.S(2));
            if (bottom.Height != h) bottom.Height = h;
        }

        /// <summary>둘째 줄: USB 설치 파일 안내 · 시계 차이.</summary>
        void ShowInfo2()
        {
            var parts = new List<string>();
            if (netHint != null) parts.Add(netHint);
            if (usbHint != null) parts.Add(usbHint);
            if (clockText != null) parts.Add(clockText);
            info2.Text = string.Join("  ·  ", parts.ToArray());
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Reload();
        }

        void Reload()
        {
            if (busy) return;
            busy = true;
            info.Text = "확인하는 중…";
            netHint = null; usbHint = null; clockText = null; info2.Text = "";
            var t = new Thread(delegate()
            {
                string err = null;
                try { cat = Catalog.Fetch(); } catch (Exception ex) { err = ex.Message; cat = null; }
                try { printer = Core.GetLatestPrinter(); } catch (Exception ex) { Core.Log("코어닷프린터 확인 실패: " + ex.Message); printer = null; }
                var p = Catalog.ComputePending(cat, printer, Program.Version);
                var printers = Catalog.Printers();
                var have = new Dictionary<string, string>();
                if (cat != null) foreach (var it in cat.Items) have[it.Id] = Catalog.InstalledVersion(it);
                string app = Core.InstalledVersion();
                bool running = PrinterRollback.AppCount() > 0;
                string prev = PrinterRollback.PrevTag(), rb = app == null ? null : PrinterRollback.RolledBack();
                bool sk = false;
                try { sk = app != null && printer != null && !Core.IsUpToDate(printer) && PrinterRollback.Skip(printer, false); } catch { }
                string line = null;
                try { line = PcInfo.Line(); } catch { }
                Post(delegate
                {
                    busy = false;
                    pending = p;
                    prevTag = prev; rolledBack = rb; skipped = sk;
                    if (line != null) pc.Text = line;
                    Build(have, printers, app, running);
                    if (err != null) info.Text = err;
                    else info.Text = (p.Count == 0 ? "모두 최신입니다" : p.Count + "개 항목을 설치하거나 업데이트할 수 있습니다")
                        + "  ·  " + DateTime.Now.ToString("HH:mm") + " 확인";
                    info.ForeColor = err != null ? UI.Bad : p.Count == 0 ? UI.Ok : UI.Warn;
                    if (err == null && cat != null && cat.FromCache) netHint = "인터넷 연결 안 됨 — 마지막으로 받은 목록";
                    if ((err != null || (cat != null && cat.FromCache)) && OfflinePackage.Find() != null) usbHint = "USB 설치 파일 있음 → [USB 에서 설치]";
                    ShowInfo2();
                    ShowClock();
                    Splash.Close();   // 첫 목록이 그려졌다 (1초 안이면 채우고 닫음 · 5초가 지나면 이미 닫혔음)
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>시계 차이를 따로 재서(몇 초 걸림) 둘째 줄에 쓴다. 1분 넘게 틀리면 경고 색 (HTTP Date 로만 쟀으면 ±1초 · 5초 아래는 '맞음').</summary>
        void ShowClock()
        {
            var t = new Thread(delegate()
            {
                var r = TimeSync.MeasureEx();
                if (double.IsNaN(r.Offset)) return;
                Post(delegate
                {
                    if (busy) return;   // 그 사이 다시 확인 중
                    clockText = "시계 " + TimeSync.Format(r.Offset, r.Ntp);
                    ShowInfo2();
                    info2.ForeColor = TimeSync.Warn(r.Offset, r.Ntp) ? UI.Warn : UI.Muted;
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>일하는 스레드에서 창으로 — 그 사이 창이 닫혔으면 버린다 (닫힌 창에 BeginInvoke 하면 예외).</summary>
        void Post(MethodInvoker m)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(m); }
            catch (InvalidOperationException) { }   // ObjectDisposedException 포함
        }

        Catalog.Pending PendingFor(string id)
        {
            foreach (var p in pending) if (p.Id == id) return p;
            return null;
        }

        /// <summary>깔린 항목 줄에 붙는 업데이트 방식 상자 — 바꾸면 바로 저장.</summary>
        Control ModeFor(string id, Dictionary<string, string> prefs)
        {
            string mode;
            if (!prefs.TryGetValue(id, out mode)) mode = Prefs.Auto;
            return UI.ModeBox(mode, delegate(string m)
            {
                if (!Prefs.Set(id, m))
                    MessageBox.Show(this, "설정을 저장하지 못했습니다. 관리센터가 한 번 업데이트(또는 다시 설치)된 뒤에 바꿀 수 있습니다.", "코어닷 관리센터");
            });
        }

        void Build(Dictionary<string, string> have, List<Catalog.PrinterInfo> printers, string app, bool running)
        {
            var prefs = Prefs.Load();
            rows.SuspendLayout();
            rows.Controls.Clear();
            built.Clear();

            // 코어닷프린터
            {
                var p = PendingFor("coredotprinter");
                string status, sub = app == null ? "설치 안 됨" : app + (rolledBack != null ? "  (되돌림)" : "");
                Color col;
                if (app == null) { status = "설치 안 됨"; col = UI.Bad; }
                else if (skipped) { status = "새 버전 " + (printer == null ? "" : printer.Tag + " ") + (rolledBack == "auto" ? "이 켜지지 않아 건너뜀" : "건너뜀 (되돌린 파일)"); col = UI.Warn; }
                else if (p != null) { status = "업데이트 있음 → " + p.To; col = UI.Warn; }
                else { status = running ? "최신 · 실행 중" : "최신 · 꺼져 있음"; col = UI.Ok; }
                var btns = new List<Control>();
                if (app != null) btns.Add(ModeFor("coredotprinter", prefs));
                if (app != null) btns.Add(UI.Btn("열기", delegate { Core.StartApp(false); }));
                if (app != null && prevTag != null) { string pt = prevTag; btns.Add(UI.Btn("이전 버전으로", delegate { RollbackPrinter(app, pt); })); }
                btns.Add(ActionButton("coredotprinter", app == null ? "설치" : p != null ? "업데이트" : null, "코어닷프린터", app, printer == null ? null : printer.Tag));
                if (app != null) btns.Add(RemoveButton("coredotprinter", "코어닷프린터", app, have));
                AddRow("코어닷프린터", sub, status, col, btns);
            }

            if (cat != null)
            {
                foreach (var it in cat.Items)
                {
                    string v = have.ContainsKey(it.Id) ? have[it.Id] : null;
                    var p = PendingFor(it.Id);
                    string status;
                    Color col;
                    var btns = new List<Control>();
                    if (v != null) btns.Add(ModeFor(it.Id, prefs));
                    var mine = new List<Catalog.PrinterInfo>();
                    foreach (var pr in printers) foreach (var dn in it.Printers) if (string.Equals(pr.Driver, dn, StringComparison.OrdinalIgnoreCase)) mine.Add(pr);

                    if (v == null) { status = "설치 안 됨"; col = UI.Bad; }
                    else if (p != null) { status = "업데이트 있음 → " + p.To; col = UI.Warn; }
                    else if (it.Kind == "driver" || it.Printers.Length > 0)   // 드라이버가 든 프로그램(예: Evolis Premium Suite)도
                    {
                        int on = 0;
                        foreach (var pr in mine) if (!pr.Offline) on++;
                        if (mine.Count == 0) { status = "설치됨 · USB 를 꽂으면 프린터가 생김"; col = UI.Muted; }
                        else if (on == mine.Count) { status = "프린터 " + on + "대 연결됨"; col = UI.Ok; }
                        else { status = "프린터 " + mine.Count + "대 중 " + on + "대 연결됨"; col = UI.Warn; }
                    }
                    else { status = "최신"; col = UI.Ok; }

                    if (mine.Count > 0)
                    {
                        var first = mine[0].Name;
                        if (mine.Count == 1) btns.Add(UI.Btn("인쇄 설정", delegate { UI.Open("rundll32.exe", "printui.dll,PrintUIEntry /e /n \"" + first + "\""); }));
                        else btns.Add(UI.Btn("프린터 " + mine.Count + "대", delegate { UI.Open("ms-settings:printers", null); }));
                    }
                    if (!string.IsNullOrEmpty(it.Open) && File.Exists(it.Open)) { string o = it.Open; btns.Add(UI.Btn("열기", delegate { UI.Open(o, null); })); }
                    foreach (var tool in it.Tools)
                    {
                        if (string.IsNullOrEmpty(tool.Path) || !File.Exists(tool.Path)) continue;
                        var tt = tool;
                        btns.Add(UI.Btn(tt.Label ?? "도구", delegate { UI.Open(tt.Path, tt.Args); }));
                    }
                    btns.Add(ActionButton(it.Id, v == null ? "설치" : p != null ? "업데이트" : "다시 설치", it.Name, v, it.Version));
                    if (v != null) btns.Add(RemoveButton(it.Id, it.Name, v, have));
                    string sub = (it.Kind == "driver" ? "드라이버 " : "") + (v ?? "—") + (v != null && it.Version != null && p == null ? "" : "  (최신 " + it.Version + ")");
                    AddRow(it.Name, sub, status, col, btns);
                }
            }

            {
                var p = PendingFor("manager");
                if (p != null)
                    AddRow("코어닷 관리센터", Program.VersionLabel, "업데이트 있음 → " + p.To, UI.Warn,
                        new List<Control> { ActionButton("manager", "업데이트", "코어닷 관리센터", Program.Version, p.To) });
            }
            LayoutRows();
            rows.ResumeLayout();
        }

        Button ActionButton(string id, string text, string title, string from, string to)
        {
            if (text == null) text = "다시 받기";
            return UI.Btn(text, delegate
            {
                var job = new Catalog.Pending { Id = id, Title = title, From = from, To = to };
                if (id == "coredotprinter" && text == "다시 받기")
                {
                    MessageBox.Show(this, "코어닷프린터는 이미 최신입니다.", "코어닷 관리센터");
                    return;
                }
                RunJobs(new List<Catalog.Pending> { job });
            });
        }

        /// <summary>[삭제] — 다른 깔린 항목에 필요하면 거절, 아니면 확인을 받고 서비스에 id 만 넘겨 지운다.</summary>
        Button RemoveButton(string id, string name, string from, Dictionary<string, string> have)
        {
            return UI.Btn("삭제", delegate
            {
                if (busy) return;
                if (cat != null)
                {
                    var need = UninstallLogic.RequiredBy(cat, id, delegate(Item x) { return have.ContainsKey(x.Id) && have[x.Id] != null; });
                    if (need.Count > 0)
                    {
                        string who = UninstallLogic.Names(need);
                        Core.Log("삭제 거절 " + id + ": " + who + " 에 필요");
                        MessageBox.Show(this, name + " 은(는) " + who + " 에 필요해서 지울 수 없습니다.\r\n먼저 " + who + " 을(를) 지우세요.",
                            "코어닷 관리센터", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                }
                if (MessageBox.Show(this, name + " 을(를) 지웁니다. 계속할까요?", "코어닷 관리센터",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var jobs = new List<Catalog.Pending> { new Catalog.Pending { Id = id, Title = name, From = from } };
                List<string> manual;
                using (var f = new ProgressForm(jobs, printer, cat, true))
                {
                    f.ShowDialog(this);
                    manual = f.Manual;
                }
                foreach (var mid in manual)
                {
                    var it = cat == null ? null : cat.Find(mid);
                    if (it == null) continue;
                    MessageBox.Show(this, it.Name + " 은(는) 조용히 지울 수 없어 제거 창을 띄웁니다.\r\n창의 안내대로 지운 뒤 [새 버전 확인] 을 눌러 주세요.",
                        "코어닷 관리센터", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    if (Updater.OpenManualUninstall(it) == 0)
                        MessageBox.Show(this, "제거 창을 띄우지 못했습니다. 설정 › 앱 에서 " + it.Name + " 을(를) 지워 주세요.", "코어닷 관리센터");
                }
                Reload();
            });
        }

        class RowSpec { public Panel Row; public FlowLayoutPanel Flow; public string Name, Sub, Status; public Color Col; public Label N, S, St, Line; }
        readonly List<RowSpec> built = new List<RowSpec>();
        bool wideRows, fitting;
        int nameCol;

        /// <summary>줄을 넣고 단추 묶음 너비를 잰다. 글 · 자리는 모든 줄을 넣은 뒤 LayoutRows 가 한 번에 정한다.</summary>
        public void AddRow(string name, string sub, string status, Color col, List<Control> btns)
        {
            // 단추 묶음은 오른쪽에 붙여(Dock) 제 너비만큼 — 너비는 줄을 목록에 넣은 뒤에 잰다(창에 들어가야 글꼴 ·
            // 크기가 정해진다. 미리 재면 모자라 단추가 창 밖으로 나갔다)
            var row = new Panel();
            row.SetBounds(0, 0, rows.ClientSize.Width, UI.S(58));
            row.Padding = new Padding(0, UI.S(13), UI.S(14), 0);
            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.RightToLeft;
            flow.WrapContents = false;
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.Dock = DockStyle.Right;
            for (int i = btns.Count - 1; i >= 0; i--) flow.Controls.Add(btns[i]);
            row.Controls.Add(flow);   // 먼저 넣어 맨 위에 — 글이 단추를 덮지 않게
            rows.Controls.Add(row);
            row.PerformLayout();
            built.Add(new RowSpec { Row = row, Flow = flow, Name = name, Sub = sub, Status = status, Col = col });
        }

        /// <summary>상태 글 자리를 창 하나에 한 번만 정한다 — 단추가 가장 많은 줄에도 상태 칸(160)이 남으면 모두 가운데 칸,
        /// 아니면 모두 셋째 줄 (줄마다 다르면 들쭉날쭉했다). 가운데 칸이면 이름 칸 너비도 모든 줄이 같다.</summary>
        public void LayoutRows()
        {
            int width = rows.ClientSize.Width;
            int minFlowX = width, need = 0;
            foreach (var r in built)
            {
                minFlowX = Math.Min(minFlowX, width - UI.S(14) - r.Flow.Width);
                need = Math.Max(need, Math.Max(TextRenderer.MeasureText(r.Name ?? "", UI.Bold).Width, TextRenderer.MeasureText(r.Sub ?? "", UI.Small).Width) + UI.S(4));
            }
            // 가운데 칸: 이름 칸은 가장 긴 이름만큼 (적어도 230) — 그래도 모든 줄에 상태 칸 160 이 남을 때만.
            // 스크롤 막대가 생길 만큼 줄이 많으면 그 너비도 빼고 잰다 (생기고 나서 모자라지 않게)
            nameCol = Math.Max(UI.S(230), need);
            int bar = built.Count * UI.S(58) > rows.ClientSize.Height ? SystemInformation.VerticalScrollBarWidth : 0;
            wideRows = minFlowX - bar - (UI.S(18 + 6 + 8) + nameCol) >= UI.S(160);
            foreach (var r in built)
            {
                r.N = new Label { Text = r.Name, Font = UI.Bold, AutoEllipsis = true };
                r.S = new Label { Text = r.Sub, Font = UI.Small, ForeColor = UI.Muted, AutoEllipsis = wideRows };   // 셋째 줄 배치면 줄을 바꿔 다 보이게
                r.St = new Label { Text = r.Status, ForeColor = r.Col, AutoEllipsis = true };
                r.Line = new Label { BorderStyle = BorderStyle.Fixed3D };
                r.Row.Controls.Add(r.N);
                r.Row.Controls.Add(r.S);
                r.Row.Controls.Add(r.St);
                r.Row.Controls.Add(r.Line);
            }
            FitRows();
        }

        /// <summary>줄의 자리 · 크기를 모두 여기서 정한다 — 처음 그릴 때, 스크롤 막대가 생기거나 창 크기가 바뀔 때마다.
        /// Anchor 에 맡기지 않는다: 스크롤되는 목록 안에서는 막대가 생겼다 없어질 때 Anchor 가 너비를 두 번 줄여 줄 끝이 어긋났다.</summary>
        void FitRows()
        {
            if (fitting || built.Count == 0 || built[0].N == null) return;
            fitting = true;
            try
            {
                for (int pass = 0; pass < 2; pass++)   // 줄 높이가 바뀌어 스크롤 막대가 생기면(너비가 줆) 한 번 더
                {
                    int w = rows.ClientSize.Width;
                    int y = rows.AutoScrollPosition.Y;
                    foreach (var r in built)
                    {
                        if (r.Row.IsDisposed) continue;
                        int flowX = w - UI.S(14) - r.Flow.Width;
                        int nameW = wideRows ? nameCol : Math.Max(UI.S(120), flowX - UI.S(18 + 8));
                        r.N.SetBounds(UI.S(18), UI.S(8), nameW, UI.S(22));
                        int subH = UI.S(20);
                        if (!wideRows)
                        {
                            int h2 = TextRenderer.MeasureText(r.Sub ?? "", UI.Small, new Size(nameW, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
                            subH = Math.Max(subH, h2 + UI.S(2));
                        }
                        r.S.SetBounds(UI.S(18), UI.S(31), nameW, subH);
                        int h;
                        if (wideRows)
                        {
                            int statusX = UI.S(18 + 6) + nameCol;
                            r.St.SetBounds(statusX, UI.S(18), Math.Max(UI.S(40), flowX - statusX - UI.S(8)), UI.S(22));
                            h = UI.S(58);
                        }
                        else
                        {
                            int sy = UI.S(31) + subH + UI.S(3);   // 부제가 한 줄이면 54 (예전과 같음)
                            r.St.SetBounds(UI.S(18), sy, w - UI.S(36), UI.S(22));
                            h = sy + UI.S(22 + 6);
                        }
                        r.Row.SetBounds(0, y, w, h);
                        r.Line.SetBounds(UI.S(12), h - UI.S(2), w - UI.S(24), UI.S(2));
                        y += h;
                    }
                    if (rows.ClientSize.Width == w) break;
                }
            }
            finally { fitting = false; }
        }

        void InstallAll()
        {
            if (pending.Count == 0) { MessageBox.Show(this, "모두 최신입니다.", "코어닷 관리센터"); return; }
            RunJobs(new List<Catalog.Pending>(pending));
        }

        void RunJobs(List<Catalog.Pending> jobs)
        {
            // [삭제] 가 '업데이트 안 함' 으로 둔 것을 다시 깔면 자동 업데이트로 되돌린다 (README: [설치] 하면 그때부터 자동 업데이트 대상)
            foreach (var j in jobs)
                if (j.IsNew && j.Id != "manager" && Prefs.Get(j.Id) == Prefs.Off && Prefs.Set(j.Id, Prefs.Auto))
                    Core.Log("[" + j.Id + "] 다시 설치 — 업데이트 방식을 자동으로 되돌림");
            using (var f = new ProgressForm(jobs, printer, cat))
            {
                f.ShowDialog(this);
                if (f.ManagerUpdated)
                {
                    MessageBox.Show(this, "관리센터가 새 버전으로 바뀌었습니다. 다시 엽니다.", "코어닷 관리센터");
                    Process.Start(Paths.ManagerExe);
                    Close();
                    return;
                }
            }
            Reload();
        }

        /// <summary>[이전 버전으로] — 사용자 권한으로 (코어닷프린터는 사용자 쪽에서 바꾼다). 업데이트 방식은 그대로, 되돌린 파일만 건너뛴다.</summary>
        void RollbackPrinter(string cur, string prev)
        {
            if (busy) return;
            if (MessageBox.Show(this, "코어닷프린터를 " + cur + " 에서 이전 버전 " + prev + " 으로 되돌립니다.\r\n켜져 있으면 잠깐 닫았다가 다시 켭니다. 인쇄 중이 아닐 때 하세요.\r\n\r\n"
                + "업데이트 방식은 그대로 둡니다. 지금의 " + cur + " 파일은 다시 받지 않고, 고친 새 파일이 나오면 평소처럼 업데이트합니다.\r\n계속할까요?",
                "이전 버전으로", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true;
            info.Text = "이전 버전으로 되돌리는 중…";
            var t = new Thread(delegate()
            {
                string err = null, tag = null;
                try { tag = PrinterRollback.Rollback(delegate(string s) { Post(delegate { info.Text = s; }); }, "manual", false); }
                catch (Exception e) { err = e.Message; Core.Log("이전 버전으로 되돌리기 실패: " + e); }
                Post(delegate
                {
                    busy = false;
                    if (err != null) MessageBox.Show(this, "되돌리지 못했습니다: " + err, "이전 버전으로", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else MessageBox.Show(this, "코어닷프린터를 " + tag + " 으로 되돌렸습니다.\r\n\r\n되돌린 파일은 다시 받지 않고, 고친 새 파일이 나오면 업데이트 방식대로 바뀝니다.", "이전 버전으로");
                    Reload();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>[로그 내보내기] — 바탕 화면에 zip (비밀은 가림).</summary>
        void ExportLogs()
        {
            if (busy) return;
            busy = true;
            info.Text = "로그를 모으는 중…";
            var t = new Thread(delegate()
            {
                string zip = null, err = null;
                try { zip = LogExport.Export(delegate(string s) { Post(delegate { info.Text = "로그를 모으는 중… " + s; }); }); }
                catch (Exception e) { err = e.Message; Core.Log("로그 내보내기 실패: " + e); }
                Post(delegate
                {
                    busy = false;
                    info.Text = err == null ? "바탕 화면에 로그 파일을 만들었습니다" : "로그 내보내기 실패";
                    if (err != null) { MessageBox.Show(this, "로그를 내보내지 못했습니다: " + err, "로그 내보내기"); return; }
                    MessageBox.Show(this, "바탕 화면에 만들었습니다:\r\n" + Path.GetFileName(zip) + "\r\n\r\n토큰 · 연결 키 · 비밀번호는 *** 로 가렸습니다.", "로그 내보내기");
                    UI.Open("explorer.exe", "/select,\"" + zip + "\"");
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void ClearSpool()
        {
            if (MessageBox.Show(this, "인쇄 대기 중인 문서를 모두 지우고 인쇄 서비스를 다시 시작합니다.\r\n인쇄 중이 아닐 때 하세요. 계속할까요?",
                "인쇄 대기열 비우기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                string rid = ServiceClient.Request("clear-spool", new List<string>());
                var until = DateTime.Now.AddSeconds(90);
                while (DateTime.Now < until)
                {
                    Thread.Sleep(700);
                    var st = ServiceClient.ReadStatus();
                    if (st != null && Core.Str(st, "request") == rid && st["done"] is bool && (bool)st["done"])
                    {
                        MessageBox.Show(this, Core.Str(st, "error") ?? "인쇄 대기열을 비웠습니다.", "코어닷 관리센터");
                        return;
                    }
                }
                MessageBox.Show(this, "응답이 없습니다. 잠시 뒤 다시 해 보세요.", "코어닷 관리센터");
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, "코어닷 관리센터"); }
        }
    }
}
