// 시계 맞추기 — 시계가 틀리면 HTTPS(인증서 유효 기간) · 인쇄 기록 시각 · 중앙 연결이 어긋난다.
//  - 서비스(SYSTEM)의 고정 동작 'timesync': w32time 서비스를 '자동' 으로 · 켜고, NTP 서버를 time.windows.com · time.google.com 으로
//    맞춘 뒤 w32tm /resync. 사용자에게서 받는 것은 동작 이름뿐이다 (서버 이름 · 인자는 여기 고정).
//  - 하루에 한 번: 서비스가 시작할 때 마지막으로 맞춘 지 24시간이 지났으면 먼저 맞추고, 자동 확인(3시간마다)도 24시간이 지났으면
//    서비스에 'timesync' 를 부탁한다 (서비스는 부를 때만 돌기 때문).
//  - 시계 차이: w32tm /stripchart 한 번 (NTP), 안 되면 api.github.com 의 HTTP Date 머리글 (1초 단위).
//    부호: 양수 = 이 PC 시계가 빠름 (PC - 기준).
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CoreDot
{
    public static class TimeSync
    {
        public const string Peers = "time.windows.com,0x9 time.google.com,0x9";
        public static readonly string Marker = Path.Combine(Paths.DataDir, "timesync.txt");   // SYSTEM 이 쓴다 (사용자는 읽기만)
        static readonly TimeSpan Every = TimeSpan.FromHours(24);

        /// <summary>마지막으로 맞춘 지 24시간이 지났나 (기록이 없으면 true). 사용자 · SYSTEM 모두 읽을 수 있다.</summary>
        public static bool Due()
        {
            return Due(LastSync(), DateTime.UtcNow);
        }

        public static bool Due(DateTime? last, DateTime nowUtc)
        {
            if (last == null) return true;
            var d = nowUtc - last.Value;
            return d >= Every || d < TimeSpan.FromHours(-1);   // 시계가 크게 뒤로 갔으면(기록이 미래) 다시
        }

        public static DateTime? LastSync()
        {
            try
            {
                if (!File.Exists(Marker)) return null;
                foreach (var line in File.ReadAllLines(Marker))
                {
                    DateTime t;
                    if (line.StartsWith("at=") && DateTime.TryParse(line.Substring(3), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
                }
            }
            catch { }
            return null;
        }

        /// <summary>마지막 기록의 시계 차이(초). 없으면 NaN.</summary>
        public static double LastOffset()
        {
            try
            {
                if (!File.Exists(Marker)) return double.NaN;
                foreach (var line in File.ReadAllLines(Marker))
                {
                    double v;
                    if (line.StartsWith("offset=") && double.TryParse(line.Substring(7), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
                }
            }
            catch { }
            return double.NaN;
        }

        /// <summary>(SYSTEM) w32time 을 자동 · 켜기 · NTP 서버 · 다시 맞추기. 결과 글을 돌려준다. 실패해도 예외 없이 글로.</summary>
        public static string Run()
        {
            var sb = new StringBuilder();
            try
            {
                string sc = Engine.Sys32("sc.exe"), w32tm = Engine.Sys32("w32tm.exe"), net = Engine.Sys32("net.exe");
                Engine.Run(sc, "config w32time start= auto", 60000);
                int code = Engine.Run(net, "start w32time", 60000);   // 이미 켜져 있으면 2 — 괜찮음
                if (code != 0 && code != 2) sb.Append("w32time 켜기 코드 " + code + " · ");
                if (PartOfDomain())
                {
                    sb.Append("도메인 PC — 서버 설정은 그대로 · ");
                    Core.Log("도메인에 든 PC — NTP 서버는 도메인 설정을 따른다");
                }
                else
                {
                    Engine.Run(w32tm, "/config /manualpeerlist:\"" + Peers + "\" /syncfromflags:manual /reliable:no /update", 60000);
                }
                int r = Engine.Run(w32tm, "/resync /force", 60000);
                if (r != 0)
                {
                    System.Threading.Thread.Sleep(5000);   // 서비스를 막 켰으면 첫 시도는 '시간 데이터 없음' 으로 실패한다
                    r = Engine.Run(w32tm, "/resync /force", 60000);
                }
                sb.Append(r == 0 ? "시계를 맞췄습니다" : "다시 맞추기 실패 (코드 " + r + ")");
            }
            catch (Exception e) { sb.Append("시계 맞추기 실패: " + e.Message); }
            double off = Measure();
            if (!double.IsNaN(off)) sb.Append(" · 차이 " + Format(off));
            try
            {
                File.WriteAllText(Marker, "at=" + DateTime.UtcNow.ToString("o") + "\r\noffset=" + (double.IsNaN(off) ? "" : off.ToString("0.###", CultureInfo.InvariantCulture)) + "\r\nresult=" + sb + "\r\n", Encoding.UTF8);
            }
            catch (Exception e) { Core.Log("시계 기록 실패: " + e.Message); }
            Core.Log("시계: " + sb);
            return sb.ToString();
        }

        static bool PartOfDomain()
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT PartOfDomain FROM Win32_ComputerSystem"))
                using (var r = s.Get())
                    foreach (System.Management.ManagementObject o in r) using (o) return o["PartOfDomain"] is bool && (bool)o["PartOfDomain"];
            }
            catch { }
            return false;
        }

        /// <summary>시계 차이(초, 양수 = PC 가 빠름). NTP(w32tm /stripchart) → 안 되면 HTTP Date. 둘 다 안 되면 NaN.</summary>
        public static double Measure()
        {
            double v = Stripchart("time.windows.com");
            if (double.IsNaN(v)) v = HttpDateOffset("https://api.github.com/");
            return v;
        }

        static double Stripchart(string server)
        {
            try
            {
                var psi = new ProcessStartInfo(Engine.Sys32("w32tm.exe"), "/stripchart /computer:" + server + " /samples:1 /dataonly");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                using (var p = Process.Start(psi))
                {
                    var read = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return double.NaN; }
                    if (!read.Wait(2000)) return double.NaN;
                    return ParseStripchart(read.Result);
                }
            }
            catch (Exception e) { Core.Log("w32tm 시계 차이 실패: " + e.Message); return double.NaN; }
        }

        /// <summary>w32tm /stripchart /dataonly 출력 "12:34:56, +00.0123456s" 의 마지막 값 → PC - 서버 (초). w32tm 은 NTP 관례대로
        /// '서버 - PC' 를 적으므로 부호를 뒤집는다. 못 읽으면 NaN.</summary>
        public static double ParseStripchart(string output)
        {
            if (string.IsNullOrEmpty(output)) return double.NaN;
            double found = double.NaN;
            foreach (Match m in Regex.Matches(output, @",\s*([+-]?\d+(?:\.\d+)?)s\s*$", RegexOptions.Multiline))
            {
                double v;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) found = -v;
            }
            return found;
        }

        /// <summary>HTTP 응답의 Date 머리글로 잰다 (1초 단위라 ±0.5초 오차).</summary>
        public static double HttpDateOffset(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.UserAgent = Core.UserAgent;
                req.Timeout = 10000;
                var t0 = DateTime.UtcNow;
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException we) { resp = we.Response as HttpWebResponse; if (resp == null) throw; }
                using (resp)
                {
                    var t1 = DateTime.UtcNow;
                    return OffsetFromDate(resp.Headers["Date"], t0, t1);
                }
            }
            catch (Exception e) { Core.Log("HTTP 시계 차이 실패: " + e.Message); return double.NaN; }
        }

        /// <summary>PC - 서버 (초). 서버 Date 는 초 아래를 버리므로 +0.5초, 보낸 · 받은 시각의 가운데와 비교.</summary>
        public static double OffsetFromDate(string dateHeader, DateTime sentUtc, DateTime recvUtc)
        {
            DateTime server;
            if (string.IsNullOrEmpty(dateHeader) || !DateTime.TryParseExact(dateHeader, "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out server)) return double.NaN;
            var mid = sentUtc.AddTicks((recvUtc - sentUtc).Ticks / 2);
            return Math.Round((mid - server.AddMilliseconds(500)).TotalSeconds, 1);
        }

        public static string Format(double s)
        {
            if (double.IsNaN(s)) return "알 수 없음";
            double a = Math.Abs(s);
            string mag = a < 10 ? a.ToString("0.0") + "초" : a < 3600 ? Math.Round(a).ToString("0") + "초" : (a / 3600).ToString("0.0") + "시간";
            if (a < 0.5) return "맞음 (" + mag + ")";
            return mag + (s > 0 ? " 빠름" : " 느림");
        }
    }
}
