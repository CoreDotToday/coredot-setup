// 켤 때 화면 (스플래시) — 코어닷프린트와 같은 그림 (assets\splash\background.png · logo.png, exe 안에 리소스로 넣음)
//
// 관리센터 창을 열 때 · 처음 설치를 시작할 때만 띄운다 (--check · --service · /silent 에서는 안 띄움).
// 창이 준비되면 닫는다 — 적어도 1초, 길어도 5초 (인터넷을 기다리지 않는다).
// 로고는 색을 바꾸지 않고 흰 판 없이 얹는다 (사용자 지시): 줄일 때 넓이 평균(BOX)만 쓴다 — 바이큐빅 · 란초스는 가장자리에서
// 원래 없던 밝은 색을 만든다. 배경 위에 투명도 그대로 겹친다.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CoreDot
{
    static class Splash
    {
        public const int MinMs = 1000, MaxMs = 5000;
        const int BaseW = 640, BaseH = 360;           // 100% 배율에서의 크기 (코어닷프린트와 같음)
        const float ArtW = 1280f;                     // 아래 자리 숫자는 코어닷프린트 build_release.py 처럼 1280×720 기준

        static SplashForm form;
        static DateTime shownAt;
        static Timer maxTimer, minTimer;

        public static bool IsOpen { get { return form != null && !form.IsDisposed; } }
        public static double ElapsedMs { get { return IsOpen ? (DateTime.Now - shownAt).TotalMilliseconds : double.MaxValue; } }

        /// <summary>띄운다 (UI 스레드). 그림을 못 만들면 조용히 건너뛴다.</summary>
        public static void Show(string subtitle)
        {
            try
            {
                if (IsOpen) return;
                var r = UI.WorkArea;
                Size size = PixelSize(UI.K, r.Width, r.Height);
                var bmp = Compose(subtitle, "버전 " + Program.Version, size.Width, size.Height);
                form = new SplashForm(bmp);
                shownAt = DateTime.Now;
                form.Show();
                form.Update();
                maxTimer = new Timer();
                maxTimer.Interval = MaxMs;
                maxTimer.Tick += delegate { CloseNow(); };
                maxTimer.Start();
                Core.Log("켤 때 화면: " + size.Width + "×" + size.Height + " (배율 " + UI.K + ")");
            }
            catch (Exception e) { Core.Log("켤 때 화면 실패 (건너뜀): " + e.Message); CloseNow(); }
        }

        /// <summary>창이 준비됐다 — 1초가 안 됐으면 채운 뒤 닫는다. 여러 번 불러도 된다.</summary>
        public static void Close()
        {
            if (!IsOpen) return;
            double left = MinMs - ElapsedMs;
            if (left <= 0) { CloseNow(); return; }
            if (minTimer != null) return;
            minTimer = new Timer();
            minTimer.Interval = Math.Max(1, (int)left);
            minTimer.Tick += delegate { CloseNow(); };
            minTimer.Start();
        }

        public static void CloseNow()
        {
            if (maxTimer != null) { maxTimer.Stop(); maxTimer.Dispose(); maxTimer = null; }
            if (minTimer != null) { minTimer.Stop(); minTimer.Dispose(); minTimer = null; }
            if (form != null)
            {
                try { form.Close(); form.Dispose(); } catch { }
                form = null;
            }
        }

        /// <summary>화면에 띄울 픽셀 크기 — 640×360 에 배율을 곱하고, 화면 너비 · 높이의 90% 를 넘으면 줄인다 (세로 4K 등).</summary>
        public static Size PixelSize(float k, int screenW, int screenH)
        {
            float w = BaseW * Math.Max(1f, k);
            float fit = Math.Min(1f, Math.Min(screenW * 0.9f / w, screenH * 0.9f / (w * BaseH / BaseW)));
            w *= fit;
            int iw = Math.Max(320, (int)Math.Round(w));
            return new Size(iw, (int)Math.Round(iw * (double)BaseH / BaseW));
        }

        static Bitmap Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreDot.splash." + name))
            {
                if (s == null) throw new Exception("리소스 없음: " + name);
                using (var img = Image.FromStream(s)) return new Bitmap(img);
            }
        }

        /// <summary>배경 + 글 + 로고 (오른쪽 아래) 를 w×h 로 그린다.</summary>
        public static Bitmap Compose(string subtitle, string version, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            float u = w / ArtW;
            using (var bg = Resource("background.png"))
            using (var logo = Resource("logo.png"))
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);   // 가장자리가 어두워지지 않게
                    g.DrawImage(bg, new Rectangle(0, 0, w, h), 0, 0, bg.Width, bg.Height, GraphicsUnit.Pixel, ia);
                }

                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                var fmt = StringFormat.GenericTypographic;
                using (var title = new Font("맑은 고딕", 77 * u, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sub = new Font("맑은 고딕", 28 * u, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var ver = new Font("맑은 고딕", 22 * u, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var white = new SolidBrush(Color.White))
                using (var light = new SolidBrush(Color.FromArgb(205, 212, 228)))
                using (var dim = new SolidBrush(Color.FromArgb(150, 160, 182)))
                {
                    g.DrawString("코어닷 관리센터", title, white, 88 * u, 240 * u, fmt);
                    if (!string.IsNullOrEmpty(subtitle)) g.DrawString(subtitle, sub, light, 90 * u, 366 * u, fmt);
                    g.DrawString(version, ver, dim, 90 * u, 634 * u, fmt);
                }

                int lw = Math.Max(1, (int)Math.Round(236 * u));
                int lh = Math.Max(1, (int)Math.Round(logo.Height * (double)lw / logo.Width));
                using (var small = BoxResize(logo, lw, lh))
                {
                    int x = w - (int)Math.Round(58 * u) - lw;
                    int y = (int)Math.Round(668 * u) - lh / 2 - (int)Math.Round(18 * u);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;   // 이미 그 크기 — 다시 섞지 않는다
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(small, new Rectangle(x, y, lw, lh), 0, 0, lw, lh, GraphicsUnit.Pixel);
                }
            }
            return bmp;
        }

        /// <summary>넓이 평균으로 줄인다 (PIL 의 BOX 와 같음). 투명도를 곱한 값으로 평균하므로 결과 색은 늘 원래 색들의 가중 평균 —
        /// 원래 없던 밝은 색 · 흰 테두리가 생기지 않는다.</summary>
        public static Bitmap BoxResize(Bitmap src, int dw, int dh)
        {
            int sw = src.Width, sh = src.Height;
            var sp = new byte[sw * sh * 4];
            var sd = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < sh; y++) Marshal.Copy(sd.Scan0 + y * sd.Stride, sp, y * sw * 4, sw * 4); }
            finally { src.UnlockBits(sd); }

            // 가로: sw → dw (투명도 곱한 값, float)
            var tmp = new float[dw * sh * 4];
            double sx = (double)sw / dw;
            for (int dx = 0; dx < dw; dx++)
            {
                double x0 = dx * sx, x1 = x0 + sx;
                for (int ix = (int)x0; ix < sw && ix < x1; ix++)
                {
                    float wgt = (float)((Math.Min(ix + 1, x1) - Math.Max(ix, x0)) / sx);
                    if (wgt <= 0) continue;
                    for (int y = 0; y < sh; y++)
                    {
                        int s = (y * sw + ix) * 4, t = (y * dw + dx) * 4;
                        float a = sp[s + 3];
                        tmp[t] += sp[s] * a / 255f * wgt;          // B
                        tmp[t + 1] += sp[s + 1] * a / 255f * wgt;  // G
                        tmp[t + 2] += sp[s + 2] * a / 255f * wgt;  // R
                        tmp[t + 3] += a * wgt;
                    }
                }
            }
            // 세로: sh → dh
            var dp = new byte[dw * dh * 4];
            double sy = (double)sh / dh;
            var acc = new float[4];
            for (int dy = 0; dy < dh; dy++)
            {
                double y0 = dy * sy, y1 = y0 + sy;
                for (int dx = 0; dx < dw; dx++)
                {
                    acc[0] = acc[1] = acc[2] = acc[3] = 0;
                    for (int iy = (int)y0; iy < sh && iy < y1; iy++)
                    {
                        float wgt = (float)((Math.Min(iy + 1, y1) - Math.Max(iy, y0)) / sy);
                        if (wgt <= 0) continue;
                        int t = (iy * dw + dx) * 4;
                        for (int c = 0; c < 4; c++) acc[c] += tmp[t + c] * wgt;
                    }
                    int o = (dy * dw + dx) * 4;
                    float al = acc[3];
                    dp[o + 3] = Clamp(al);
                    if (al > 0.0001f)
                        for (int c = 0; c < 3; c++) dp[o + c] = Clamp(acc[c] * 255f / al);
                }
            }
            var dst = new Bitmap(dw, dh, PixelFormat.Format32bppArgb);
            var dd = dst.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < dh; y++) Marshal.Copy(dp, y * dw * 4, dd.Scan0 + y * dd.Stride, dw * 4); }
            finally { dst.UnlockBits(dd); }
            return dst;
        }

        static byte Clamp(float v)
        {
            return (byte)(v <= 0 ? 0 : v >= 255 ? 255 : (int)Math.Round(v));
        }
    }

    /// <summary>테두리 없는 · 가운데 · 맨 위 창. 눌러도 포커스를 가져가지 않는다 (뒤에 뜨는 관리센터 · 설치 창이 받게).</summary>
    class SplashForm : Form
    {
        public SplashForm(Bitmap bmp)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = bmp.Size;
            BackgroundImage = bmp;
            BackgroundImageLayout = ImageLayout.None;   // 이미 화면 픽셀 크기로 그렸다 — 다시 늘리지 않는다
            DoubleBuffered = true;
            Text = "코어닷 관리센터";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080;   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && BackgroundImage != null) { var b = BackgroundImage; BackgroundImage = null; b.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
