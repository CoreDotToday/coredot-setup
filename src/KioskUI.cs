// 키오스크 설정 창 (사용자 권한) · 자동 로그인 창 (--autologon, 관리자 권한으로 한 번만 뜨는 창)
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CoreDot
{
    class KioskForm : Form
    {
        readonly Panel body;
        readonly Label foot;
        readonly int w;
        int y;
        bool busy;
        readonly List<Button> all = new List<Button>();
        Label powerSt, wuSt, notifySt, autoSt, centralSt;
        Button powerSet, powerUndo, wuSet, wuUndo, pauseSet, pauseUndo, notifySet, notifyUndo, autoSet, autoUndo, centralSave;
        TextBox centralBox;
        KioskUser.State state;
        public Size Want;   // 바라는 안쪽 크기 (창 그림 점검이 화면보다 큰 크기를 흉내 낼 때)

        public KioskForm()
        {
            Text = "코어닷 관리센터 — 키오스크 설정";
            Font = UI.Base;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            w = UI.Room(640) - 40;                        // 글을 쓰는 너비 (100% 기준) — 넓은 화면은 600

            body = new Panel();
            body.Dock = DockStyle.Fill;
            body.AutoScroll = true;
            body.BackColor = SystemColors.Window;
            var bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.FlowDirection = FlowDirection.RightToLeft;
            bottom.Height = UI.S(44);
            bottom.Padding = new Padding(UI.S(14), UI.S(8), UI.S(14), 0);
            bottom.Controls.Add(UI.Btn("닫기", delegate { Close(); }));
            foot = new Label();
            foot.AutoSize = false;
            foot.Size = new Size(UI.S(w - 100), UI.S(24));
            foot.ForeColor = UI.Muted;
            foot.AutoEllipsis = true;
            foot.Margin = new Padding(0, UI.S(6), UI.S(8), 0);
            foot.TextAlign = ContentAlignment.MiddleRight;
            bottom.Controls.Add(foot);
            Controls.Add(body);
            Controls.Add(bottom);

            y = UI.S(12);
            powerSt = Section("절전 · 화면 꺼짐 끔",
                "전원이 연결돼 있을 때(AC) 화면 꺼짐 · 절전 · 최대 절전을 '안 함' 으로, USB 절전을 끔으로 바꿉니다. PC 가 늘 켜져 있어 전기를 더 씁니다. 이 PC 의 모든 사용자에게 적용됩니다.",
                out powerSet, "적용", delegate { System_("power.set", "절전 · 화면 꺼짐을 끕니다. 계속할까요?"); },
                out powerUndo, "되돌리기", delegate { System_("power.undo", "전원 설정을 바꾸기 전으로(없으면 윈도우 기본으로) 되돌립니다. 계속할까요?"); });
            wuSt = Section("행사 중 윈도우 업데이트 재시작 막기",
                "로그인해 있는 동안 업데이트 때문에 저절로 다시 시작하지 않게 하고, 사용 시간을 6시~24시로 둡니다. 업데이트는 계속 받습니다. Windows Home 에서는 '재시작 막기' 정책이 적용되지 않고 사용 시간만 적용됩니다. [7일 멈추기] 는 업데이트 받기를 7일 쉽니다 (설정 앱의 일시 중지와 같음 · 7일에 한 번, 이어서 35일까지). 행사가 끝나면 되돌리고 PC 를 한 번 다시 시작해 업데이트를 마치세요.",
                out wuSet, "적용", delegate { System_("wu.set", "업데이트 뒤 저절로 다시 시작하는 것을 막습니다. 계속할까요?"); },
                out wuUndo, "되돌리기", delegate { System_("wu.undo", "업데이트 설정을 바꾸기 전으로 되돌립니다. 계속할까요?"); },
                out pauseSet, "7일 멈추기", delegate { System_("wupause.set", "윈도우 업데이트를 7일 동안 받지 않습니다. 보안 업데이트도 늦어집니다. 계속할까요?"); },
                out pauseUndo, "멈춤 풀기", delegate { System_("wupause.undo", "업데이트 멈춤을 풀어 다시 받게 합니다. 계속할까요?"); });
            notifySt = Section("알림 끄기",
                "지금 로그인한 사용자(" + Environment.UserName + ")의 알림 팝업을 끕니다. 다른 사용자에는 적용되지 않습니다. 다시 로그인해야 모두 적용될 수 있습니다.",
                out notifySet, "적용", delegate { User_(true); },
                out notifyUndo, "되돌리기", delegate { User_(false); });
            autoSt = Section("자동 로그인",
                "켜면 PC 를 켜자마자 이 계정으로 들어갑니다 — PC 앞에 있는 누구나 이 계정을 쓸 수 있습니다. [켜기] 를 누르면 관리자 확인 창이 뜨고, 그 창에 윈도우 비밀번호를 적습니다. 비밀번호는 윈도우 보안 저장소(LSA)에만 넣고 파일 · 로그에는 남기지 않습니다.",
                out autoSet, "켜기…", delegate { AutoLogonOn(); },
                out autoUndo, "되돌리기", delegate { System_("autologon.undo", "자동 로그인을 끄고 저장한 비밀번호를 지웁니다. 계속할까요?"); });
            CentralSection();

            int want = y + UI.S(12) + bottom.Height;
            int maxH = UI.S(UI.RoomH(1000));
            Want = new Size(UI.S(w + 40) + SystemInformation.VerticalScrollBarWidth, Math.Min(want, maxH - (Height - ClientSize.Height)));
            ClientSize = Want;
            MinimumSize = new Size(Width, Math.Min(Height, UI.S(300)));
        }

        Label Section(string title, string warn, out Button b1, string t1, EventHandler c1, out Button b2, string t2, EventHandler c2)
        {
            Button x, z;
            return Section(title, warn, out b1, t1, c1, out b2, t2, c2, out x, null, null, out z, null, null);
        }

        Label Section(string title, string warn, out Button b1, string t1, EventHandler c1, out Button b2, string t2, EventHandler c2,
            out Button b3, string t3, EventHandler c3, out Button b4, string t4, EventHandler c4)
        {
            var t = new Label { Text = title, Font = UI.Bold, AutoEllipsis = true };
            t.SetBounds(UI.S(20), y, UI.S(w), UI.S(24));
            body.Controls.Add(t);
            y = t.Bottom + UI.S(2);
            var st = new Label { Text = "읽는 중…", ForeColor = UI.Muted, AutoEllipsis = true };
            st.SetBounds(UI.S(20), y, UI.S(w), UI.S(42));   // 두 줄까지
            body.Controls.Add(st);
            y = st.Bottom + UI.S(2);
            var wl = UI.Wrap(warn, 20, y, w, UI.Small);
            wl.ForeColor = UI.Warn;
            body.Controls.Add(wl);
            y = wl.Bottom + UI.S(6);
            var flow = new FlowLayoutPanel();
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = true;
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.MaximumSize = new Size(UI.S(w + 4), 0);
            flow.Location = new Point(UI.S(16), y);
            b1 = Add(flow, t1, c1); b2 = Add(flow, t2, c2); b3 = Add(flow, t3, c3); b4 = Add(flow, t4, c4);
            body.Controls.Add(flow);
            y = flow.Bottom + UI.S(10);
            Line();
            return st;
        }

        Button Add(FlowLayoutPanel f, string text, EventHandler click)
        {
            if (text == null) return null;
            var b = UI.Btn(text, click);
            b.Margin = new Padding(UI.S(4), 0, UI.S(4), UI.S(4));
            b.Enabled = false;   // 상태를 읽은 뒤에
            f.Controls.Add(b);
            all.Add(b);
            return b;
        }

        void Line()
        {
            var l = new Label { BorderStyle = BorderStyle.Fixed3D };
            l.SetBounds(UI.S(12), y, UI.S(w + 16), UI.S(2));
            body.Controls.Add(l);
            y += UI.S(12);
        }

        void CentralSection()
        {
            var t = new Label { Text = "코어닷프린터 중앙 주소", Font = UI.Bold, AutoEllipsis = true };
            t.SetBounds(UI.S(20), y, UI.S(w), UI.S(24));
            body.Controls.Add(t);
            y = t.Bottom + UI.S(2);
            centralSt = new Label { Text = "읽는 중…", ForeColor = UI.Muted, AutoEllipsis = true };
            centralSt.SetBounds(UI.S(20), y, UI.S(w), UI.S(42));
            body.Controls.Add(centralSt);
            y = centralSt.Bottom + UI.S(4);
            centralSave = UI.Btn("저장", delegate { SaveCentral(); });
            centralSave.Enabled = false;
            all.Add(centralSave);
            body.Controls.Add(centralSave);
            centralBox = new TextBox();
            centralBox.Font = UI.Base;
            int bw = centralSave.PreferredSize.Width;
            centralBox.SetBounds(UI.S(20), y + UI.S(1), UI.S(w) - bw - UI.S(8), centralBox.PreferredHeight);
            centralSave.Location = new Point(UI.S(20 + w) - bw, y);
            body.Controls.Add(centralBox);
            y = Math.Max(centralBox.Bottom, centralSave.Bottom) + UI.S(6);
            var wl = UI.Wrap("예: 192.168.0.10:8000 — 비우고 저장하면 같은 망의 중앙을 저절로 찾습니다. 코어닷프린터가 켜져 있으면 닫고 저장한 뒤 다시 켭니다. 다른 설정은 그대로 둡니다.", 20, y, w, UI.Small);
            wl.ForeColor = UI.Muted;
            body.Controls.Add(wl);
            y = wl.Bottom + UI.S(10);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Refresh_(null);
        }

        void Post(MethodInvoker m)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(m); } catch (InvalidOperationException) { }
        }

        void SetBusy(bool on, string text)
        {
            busy = on;
            foot.Text = text ?? "";
            if (on) foreach (var b in all) b.Enabled = false;
            UseWaitCursor = on;
        }

        /// <summary>지금 상태를 다시 읽어 칸과 단추에 쓴다 (사용자 권한으로 읽기만).</summary>
        void Refresh_(string done)
        {
            SetBusy(true, "읽는 중…");
            var t = new Thread(delegate()
            {
                KioskUser.State s = null; PrinterConfig.Central c = null; string err = null, cerr = null;
                try { s = KioskUser.Read(); } catch (Exception ex) { err = ex.Message; }
                try { c = PrinterConfig.Read(); } catch (Exception ex) { cerr = ex.Message; }
                Post(delegate { ShowState(s, err, c, cerr); SetBusy(false, done); });
            });
            t.IsBackground = true;
            t.Start();
        }

        static void Put(Label l, string text, Color c) { l.Text = text; l.ForeColor = c; }

        void ShowState(KioskUser.State s, string err, PrinterConfig.Central c, string cerr)
        {
            state = s;
            if (s == null)
            {
                foreach (var l in new[] { powerSt, wuSt, notifySt, autoSt }) Put(l, "읽지 못했습니다: " + err, UI.Bad);
            }
            else
            {
                Put(powerSt, (s.Power == true ? "✔ 적용됨" : s.Power == false ? "적용 안 됨" : "지금 값을 읽지 못함") + (string.IsNullOrEmpty(s.PowerText) ? "" : "  ·  " + s.PowerText),
                    s.Power == true ? UI.Ok : UI.Muted);
                powerSet.Enabled = s.Power != true; powerUndo.Enabled = true;
                Put(wuSt, (s.Wu ? "✔ 적용됨 (사용 시간 6시~24시)" : "적용 안 됨")
                    + (s.PausedUntil != null ? "  ·  업데이트 멈춤 " + s.PausedUntil.Value.ToLocalTime().ToString("M월 d일 HH:mm") + " 까지" : ""),
                    s.Wu ? UI.Ok : UI.Muted);   // 멈춤만 있으면 '적용 안 됨' 이므로 초록이 아니다
                wuSet.Enabled = !s.Wu; wuUndo.Enabled = true;
                pauseSet.Enabled = true; pauseUndo.Enabled = s.PausedUntil != null;
                Put(notifySt, s.Notify ? "✔ 적용됨 (알림 팝업 끔)" : "적용 안 됨", s.Notify ? UI.Ok : UI.Muted);
                notifySet.Enabled = !s.Notify; notifyUndo.Enabled = s.Notify;
                // 둘째 줄은 알릴 것이 있을 때만 (칸은 두 줄 높이 — 줄을 직접 나눠 말 중간에서 끊기지 않게)
                string note = s.PlainPassword ? "레지스트리에 비밀번호가 그대로 있음 — [켜기…] 로 다시 저장하면 지움"
                    : s.PasswordLess ? "Windows Hello 전용 로그인이 켜져 있음 — [켜기…] 창에서 끌 수 있음" : null;
                Put(autoSt, (s.AutoLogon ? "✔ 켜짐  ·  " + (s.AutoUser ?? "?") : "꺼짐") + (note != null ? "\r\n" + note : ""),
                    note != null ? UI.Warn : s.AutoLogon ? UI.Ok : UI.Muted);
                autoSet.Enabled = File.Exists(Paths.ManagerExe); autoUndo.Enabled = s.AutoLogon;
            }
            if (c == null) Put(centralSt, "읽지 못했습니다: " + cerr, UI.Bad);
            else if (c.File == null) Put(centralSt, "코어닷프린터 설정이 아직 없습니다 — 코어닷프린터를 한 번 켠 뒤에 바꿀 수 있습니다", UI.Muted);
            else
            {
                Put(centralSt, "지금: " + (c.Url == "" ? "(비움 — 저절로 찾기)" : c.Url) + "  ·  중앙제어 " + (c.Enabled ? "켜짐" : "꺼짐 (코어닷프린터 [중앙제어] 에서 켭니다)"),
                    c.Enabled ? UI.Ok : UI.Muted);
                if (!centralBox.Focused) centralBox.Text = c.Url;
            }
            centralSave.Enabled = c != null && c.File != null;
        }

        /// <summary>SYSTEM 서비스에 정해 둔 동작 하나를 맡기고 끝나길 기다린다.</summary>
        void System_(string op, string ask)
        {
            if (busy) return;
            if (MessageBox.Show(this, ask, "키오스크 설정", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            SetBusy(true, "적용하는 중…");
            var t = new Thread(delegate()
            {
                string msg; bool ok = false;
                try
                {
                    Core.Log("키오스크 설정 요청: " + op);
                    string rid = ServiceClient.Request("kiosk", new List<string> { op });
                    var until = DateTime.Now.AddSeconds(120);
                    msg = "응답이 없습니다. 잠시 뒤 다시 해 보세요.";
                    while (DateTime.Now < until)
                    {
                        Thread.Sleep(700);
                        var st = ServiceClient.ReadStatus();
                        if (st == null || Core.Str(st, "request") != rid || !(st["done"] is bool && (bool)st["done"])) continue;
                        string e = Core.Str(st, "error");
                        ok = e == null;
                        msg = e ?? Core.Str(st, "message") ?? "적용했습니다";
                        break;
                    }
                }
                catch (Exception e) { msg = e.Message; }
                Core.Log("키오스크 설정 " + op + ": " + msg);
                bool ok2 = ok; string m2 = msg;
                Post(delegate
                {
                    if (!ok2) MessageBox.Show(this, m2, "키오스크 설정", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Refresh_(ok2 ? "✔ " + m2 : null);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void User_(bool on)
        {
            if (busy) return;
            try { if (on) KioskUser.NotifySet(); else KioskUser.NotifyUndo(); }
            catch (Exception e) { MessageBox.Show(this, "바꾸지 못했습니다: " + e.Message, "키오스크 설정"); }
            Refresh_(on ? "✔ 알림을 껐습니다" : "✔ 알림을 되돌렸습니다");
        }

        /// <summary>관리센터를 관리자 권한으로 한 번 더 띄운다 (--autologon). 비밀번호는 그 창에서 받고 그 프로세스가 바로 LSA 에 넣는다.
        /// Program Files 의 exe 만 띄운다 (사용자가 바꿀 수 없는 자리).</summary>
        void AutoLogonOn()
        {
            if (busy) return;
            if (!File.Exists(Paths.ManagerExe)) { MessageBox.Show(this, "설치된 관리센터에서만 할 수 있습니다.", "키오스크 설정"); return; }
            Process p;
            try
            {
                var psi = new ProcessStartInfo(Paths.ManagerExe, "--autologon");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                p = Process.Start(psi);
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode != 1223) MessageBox.Show(this, "관리자 창을 띄우지 못했습니다: " + e.Message, "키오스크 설정");
                return;   // 1223 = 관리자 확인에서 [아니요]
            }
            SetBusy(true, "자동 로그인 창에서 마저 해 주세요…");
            var t = new Thread(delegate()
            {
                int code = -1;
                try { using (p) { p.WaitForExit(); code = p.ExitCode; } } catch { }
                int c2 = code;
                Post(delegate { Refresh_(c2 == 0 ? "✔ 자동 로그인을 켰습니다" : null); });
            });
            t.IsBackground = true;
            t.Start();
        }

        void SaveCentral()
        {
            if (busy) return;
            string err;
            string url = KioskLogic.NormalizeCentralUrl(centralBox.Text, out err);
            if (url == null) { MessageBox.Show(this, err, "중앙 주소", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            bool running = PrinterRollback.AppCount() > 0;
            if (running && MessageBox.Show(this, "코어닷프린터가 켜져 있습니다. 닫고 저장한 뒤 다시 켭니다.\r\n인쇄 중이 아닐 때 하세요. 계속할까요?",
                "중앙 주소", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            SetBusy(true, "저장하는 중…");
            var t = new Thread(delegate()
            {
                string msg = null;
                try
                {
                    if (running) Core.StopApp(15000);
                    if (PrinterRollback.AppCount() > 0) throw new Exception("코어닷프린터를 닫지 못했습니다. 코어닷프린터를 직접 닫은 뒤 다시 저장해 주세요.");
                    PrinterConfig.WriteUrl(url);
                }
                catch (Exception e) { msg = e.Message; Core.Log("중앙 주소 저장 실패: " + e.Message); }
                if (running) { try { Core.StartApp(false); } catch (Exception e) { Core.Log("다시 켜기 실패: " + e.Message); } }
                string m2 = msg;
                Post(delegate
                {
                    if (m2 != null) MessageBox.Show(this, "저장하지 못했습니다: " + m2, "중앙 주소", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else if (!running) MessageBox.Show(this, "저장했습니다. 코어닷프린터를 켜면 이 주소를 씁니다.", "중앙 주소");
                    centralBox.Text = url;
                    Refresh_(m2 == null ? "✔ 중앙 주소를 저장했습니다" : null);
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // ================================================================== 자동 로그인 켜기 (--autologon, 관리자 권한)
    public static class AutoLogon
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WTSQuerySessionInformation(IntPtr server, int session, int infoClass, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);

        /// <summary>이 화면(세션)에 로그인한 사용자 — 다른 관리자 계정으로 승격해도 키오스크 사용자를 고르게.</summary>
        public static string SessionValue(int infoClass)
        {
            IntPtr buf; int n;
            if (!WTSQuerySessionInformation(IntPtr.Zero, -1, infoClass, out buf, out n)) return null;
            try { return Marshal.PtrToStringUni(buf); } finally { WTSFreeMemory(buf); }
        }

        /// <summary>비밀번호 확인 — 0 = 맞음, 1326 = 틀림, 그 밖은 확인하지 못함(윈도우 오류 번호).</summary>
        public static int Check(string user, string domain, string password)
        {
            IntPtr tok;
            if (LogonUser(user, string.IsNullOrEmpty(domain) ? "." : domain, password, 2, 0, out tok)) { CloseHandle(tok); return 0; }
            return Marshal.GetLastWin32Error();
        }

        public static int RunElevated()
        {
            Core.LogFile = Path.Combine(Paths.DataDir, @"logs\kiosk.log");
            if (!SetupMode.IsAdmin()) { Core.Log("자동 로그인: 관리자 권한이 아니라 그만둠"); return 3; }
            using (var f = new AutoLogonForm())
                return f.ShowDialog() == DialogResult.OK ? 0 : 2;
        }

        /// <summary>전 값을 적어 두고 LSA 에 비밀번호를 넣은 뒤 Winlogon 을 켠다 (KioskSystem.AutoLogonEnable). 비밀번호는 로그에 적지 않는다.</summary>
        public static void Enable(string user, string domain, string password, bool pwlessOff)
        {
            KioskSystem.AutoLogonEnable(user, domain, password, pwlessOff);
            Core.Log("자동 로그인 켬: " + (string.IsNullOrEmpty(domain) ? "" : domain + "\\") + user + " (비밀번호는 LSA)" + (pwlessOff ? " · Windows Hello 전용 로그인 끔" : ""));
        }
    }

    class AutoLogonForm : Form
    {
        readonly TextBox user, domain, pw, pw2;
        readonly CheckBox pwless;

        public AutoLogonForm()
        {
            Text = "코어닷 관리센터 — 자동 로그인";
            Font = UI.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            int w = UI.Room(520) - 40;
            int lw = 110;

            var title = new Label { Text = "자동 로그인 켜기", Font = UI.Title, AutoEllipsis = true };
            UI.Place(title, 20, 16, w, 30);
            Controls.Add(title);
            var warn = UI.Wrap("PC 를 켜면 아래 계정으로 바로 들어갑니다. PC 앞에 있는 누구나 이 계정을 쓸 수 있으니 키오스크 전용 계정에만 쓰세요. 비밀번호는 윈도우 보안 저장소(LSA)에만 넣습니다.", 20, UI.S(52), w, UI.Small);
            warn.ForeColor = UI.Warn;
            Controls.Add(warn);
            int yy = warn.Bottom + UI.S(10);
            user = Field("사용자", SessionUser(), lw, w, ref yy);
            domain = Field("PC · 도메인", AutoLogon.SessionValue(7) ?? Environment.MachineName, lw, w, ref yy);
            pw = Field("비밀번호", "", lw, w, ref yy); pw.UseSystemPasswordChar = true;
            pw2 = Field("한 번 더", "", lw, w, ref yy); pw2.UseSystemPasswordChar = true;
            bool hello = false;
            try { hello = KioskSystem.PasswordLessOn(); } catch { }
            if (hello)
            {
                // 몰래 바꾸지 않는다 — 보이게 묻고, 되돌리기 때 함께 되돌린다
                var hw = UI.Wrap("이 PC 는 'Microsoft 계정에 Windows Hello 로그인만 허용' 이 켜져 있어 자동 로그인이 무시됩니다. (설정 → 계정 → 로그인 옵션)", 20, yy, w, UI.Small);
                hw.ForeColor = UI.Warn;
                Controls.Add(hw);
                yy = hw.Bottom + UI.S(4);
                pwless = new CheckBox { Text = "그 설정도 끄기 (자동 로그인을 되돌리면 다시 켬)", Checked = true, AutoSize = false };
                pwless.SetBounds(UI.S(20), yy, UI.S(w), UI.S(26));
                Controls.Add(pwless);
                yy = pwless.Bottom + UI.S(4);
            }

            var cancel = UI.Btn("취소", delegate { DialogResult = DialogResult.Cancel; Close(); });
            var ok = UI.Btn("켜기", delegate { Save(); });
            ok.Font = UI.Bold;
            var bar = new FlowLayoutPanel();
            bar.FlowDirection = FlowDirection.RightToLeft;
            bar.SetBounds(UI.S(20), yy + UI.S(6), UI.S(w), UI.S(40));
            bar.Controls.Add(cancel);
            bar.Controls.Add(ok);
            Controls.Add(bar);
            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(UI.S(w + 40), bar.Bottom + UI.S(8));
            Shown += delegate { Activate(); pw.Focus(); };
        }

        static string SessionUser()
        {
            string u = null;
            try { u = AutoLogon.SessionValue(5); } catch { }
            return string.IsNullOrEmpty(u) ? Environment.UserName : u;
        }

        TextBox Field(string label, string value, int lw, int w, ref int yy)
        {
            var l = new Label { Text = label, AutoEllipsis = true };
            l.SetBounds(UI.S(20), yy + UI.S(3), UI.S(lw), UI.S(24));
            Controls.Add(l);
            var t = new TextBox { Text = value, Font = UI.Base };
            t.SetBounds(UI.S(20 + lw), yy, UI.S(w - lw), t.PreferredHeight);
            Controls.Add(t);
            yy = Math.Max(l.Bottom, t.Bottom) + UI.S(6);
            return t;
        }

        void Save()
        {
            string u = user.Text.Trim(), d = domain.Text.Trim();
            string bad = KioskLogic.CheckUserName(u);
            if (bad != null) { MessageBox.Show(this, bad, Text); return; }
            if (pw.Text != pw2.Text) { MessageBox.Show(this, "두 비밀번호가 다릅니다.", Text); pw2.Focus(); return; }
            if (pw.Text.Length == 0 && MessageBox.Show(this, "비밀번호가 비어 있습니다. 비밀번호 없는 계정이면 [예].", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            int chk = AutoLogon.Check(u, d, pw.Text);
            if (chk == 1326) { MessageBox.Show(this, "사용자 이름이나 비밀번호가 틀립니다.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); pw.SelectAll(); pw.Focus(); return; }
            if (chk != 0 && MessageBox.Show(this, "비밀번호를 확인하지 못했습니다 (" + new Win32Exception(chk).Message + ").\r\n그래도 저장할까요? 틀리면 PC 를 켤 때 로그인 화면에서 멈춥니다.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { AutoLogon.Enable(u, d, pw.Text, pwless != null && pwless.Checked); }
            catch (Exception e) { Core.Log("자동 로그인 켜기 실패: " + e.Message); MessageBox.Show(this, "저장하지 못했습니다: " + e.Message, Text); return; }
            finally { pw.Text = ""; pw2.Text = ""; }
            MessageBox.Show(this, "자동 로그인을 켰습니다. 다음에 PC 를 켤 때부터 " + u + " 로 바로 들어갑니다.", Text);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
