// 시계 맞추기 — 시계가 틀리면 HTTPS(인증서 유효 기간) · 인쇄 기록 시각 · 중앙 연결이 어긋난다.
//  - 서비스(SYSTEM)의 고정 동작 'timesync': w32time 서비스를 '자동' 으로 · 켜고, NTP 서버를 time.windows.com · time.google.com 으로
//    맞춘 뒤 w32tm /resync. 사용자에게서 받는 것은 동작 이름뿐이다 (서버 이름 · 인자는 여기 고정).
//  - 크게 틀린 시계 (1시간 넘게): 도메인에 들지 않은 PC 의 w32time 은 15시간쯤 넘게 틀리면 맞추기를 거절한다 (MaxPos/NegPhaseCorrection).
//    그 설정은 건드리지 않고, NTP 서버에서 직접 잰 값(두 서버가 10초 안으로 맞을 때만)으로 SetSystemTime 을 한 번 부른다 —
//    사용자가 적은 시각은 절대 쓰지 않는다. 그 뒤 w32tm 이 잘게 맞춘다.
//  - 하루에 한 번: 서비스가 시작할 때 마지막으로 맞춘 지 24시간이 지났으면 먼저 맞추고, 자동 확인(3시간마다)도 24시간이 지났으면
//    서비스에 'timesync' 를 부탁한다 (서비스는 부를 때만 돌기 때문).
//  - 시계 차이: NTP(SNTP, UDP 123 — time.windows.com · time.google.com)를 직접 묻고 가운데 값. 둘 다 안 되면 HTTP Date 머리글
//    (www.google.com · www.microsoft.com, HEAD · 캐시 없이)의 가운데 값 — 1초 단위라 ±1초로 보고, 5초 아래는 '맞음' 으로 본다.
//    (예전엔 api.github.com 의 Date 를 썼는데 CDN 이 16초쯤 묵은 값을 줘 '15초 빠름' 이라 잘못 알렸다.)
//    부호: 양수 = 이 PC 시계가 빠름 (PC - 기준).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace CoreDot
{
    public static class TimeSync
    {
        public const string Peers = "time.windows.com,0x9 time.google.com,0x9";
        public static readonly string[] NtpServers = { "time.windows.com", "time.google.com" };
        public static readonly string[] HttpServers = { "https://www.google.com/", "https://www.microsoft.com/" };
        public static readonly string Marker = Path.Combine(Paths.DataDir, "timesync.txt");   // SYSTEM 이 쓴다 (사용자는 읽기만)
        static readonly TimeSpan Every = TimeSpan.FromHours(24);
        public const double SetClockOver = 3600;   // 이보다 많이 틀리면 NTP 값으로 바로 맞춘다
        public const double HttpQuiet = 5;          // HTTP Date 만으로 잰 차이는 이 아래면 '맞음'

        /// <summary>잰 값: Offset(초, NaN = 못 잼) · Ntp(NTP 로 잼 — 아니면 HTTP Date, ±1초) · 잰 곳 수 · NTP 끼리 맞나.</summary>
        public class Reading
        {
            public double Offset = double.NaN;
            public bool Ntp;
            public int Sources;
            public bool Agree = true;   // 잰 값들이 10초 안으로 맞나
        }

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

        static string MarkerValue(string key)
        {
            try
            {
                if (!File.Exists(Marker)) return null;
                foreach (var line in File.ReadAllLines(Marker)) if (line.StartsWith(key + "=")) return line.Substring(key.Length + 1);
            }
            catch { }
            return null;
        }

        public static DateTime? LastSync()
        {
            DateTime t;
            string v = MarkerValue("at");
            if (v != null && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
            return null;
        }

        /// <summary>마지막 기록의 시계 차이(초). 없으면 NaN.</summary>
        public static double LastOffset()
        {
            double v;
            string s = MarkerValue("offset");
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
        }

        /// <summary>마지막 기록이 NTP 로 잰 것인가 (기록이 없거나 옛 기록이면 true).</summary>
        public static bool LastPrecise() { return MarkerValue("precise") != "0"; }

        /// <summary>(SYSTEM) 크게 틀렸으면 NTP 값으로 바로 맞추고, w32time 을 자동 · 켜기 · NTP 서버 · 다시 맞추기. 결과 글. 실패해도 예외 없이.
        /// 끝난 뒤 잰 값을 돌려준다.</summary>
        public static Reading Run()
        {
            var sb = new StringBuilder();
            try
            {
                var first = MeasureEx();
                if (ShouldSetClock(first))
                {
                    if (SetClock(first.Offset)) sb.Append("시계가 " + Format(first.Offset) + " — NTP 값으로 바로 맞춤 · ");
                    else sb.Append("시계를 바로 맞추지 못함 · ");
                }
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
            var after = MeasureEx();
            if (!double.IsNaN(after.Offset)) sb.Append(" · 차이 " + Format(after.Offset, after.Ntp));
            try
            {
                File.WriteAllText(Marker, "at=" + DateTime.UtcNow.ToString("o") + "\r\noffset=" + (double.IsNaN(after.Offset) ? "" : after.Offset.ToString("0.###", CultureInfo.InvariantCulture))
                    + "\r\nprecise=" + (after.Ntp ? "1" : "0") + "\r\nresult=" + sb + "\r\n", Encoding.UTF8);
            }
            catch (Exception e) { Core.Log("시계 기록 실패: " + e.Message); }
            Core.Log("시계: " + sb);
            return after;
        }

        /// <summary>바로 맞출까: NTP 로 잰 값이고(HTTP Date 만이면 안 함), 잰 값끼리 맞고, 1시간 넘게 틀렸을 때만.</summary>
        public static bool ShouldSetClock(Reading r)
        {
            return r != null && r.Ntp && r.Agree && !double.IsNaN(r.Offset) && Math.Abs(r.Offset) > SetClockOver;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEMTIME { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetSystemTime(ref SYSTEMTIME t);

        static bool SetClock(double offset)
        {
            try
            {
                Privilege.Enable("SeSystemtimePrivilege");
                var t = DateTime.UtcNow.AddSeconds(-offset);
                var st = new SYSTEMTIME
                {
                    Year = (ushort)t.Year, Month = (ushort)t.Month, DayOfWeek = (ushort)t.DayOfWeek, Day = (ushort)t.Day,
                    Hour = (ushort)t.Hour, Minute = (ushort)t.Minute, Second = (ushort)t.Second, Milliseconds = (ushort)t.Millisecond
                };
                if (!SetSystemTime(ref st)) { Core.Log("SetSystemTime 실패: " + Marshal.GetLastWin32Error()); return false; }
                Core.Log("시계를 NTP 값으로 바로 맞춤 (차이 " + offset.ToString("0.###", CultureInfo.InvariantCulture) + "초)");
                return true;
            }
            catch (Exception e) { Core.Log("시계 바로 맞추기 실패: " + e.Message); return false; }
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

        /// <summary>시계 차이(초, 양수 = PC 가 빠름). 못 재면 NaN.</summary>
        public static double Measure() { return MeasureEx().Offset; }

        /// <summary>NTP 두 곳 → 가운데 값. 하나도 안 되면 HTTP Date 두 곳 → 가운데 값 (±1초). NTP 가 되면 HTTP 는 섞지 않는다
        /// (1초 단위 값이 ms 단위 값을 흐리게 하지 않게).</summary>
        public static Reading MeasureEx()
        {
            var ntp = new List<double>();
            foreach (var s in NtpServers) { double v = Sntp(s, 3000); if (!double.IsNaN(v)) ntp.Add(v); }
            if (ntp.Count > 0) return Combine(ntp, true);
            var http = new List<double>();
            foreach (var u in HttpServers) { double v = HttpDateOffset(u); if (!double.IsNaN(v)) http.Add(v); }
            return Combine(http, false);
        }

        public static Reading Combine(List<double> values, bool ntp)
        {
            var r = new Reading();
            r.Ntp = ntp && values.Count > 0;
            r.Sources = values.Count;
            r.Offset = Median(values);
            if (values.Count >= 2)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var v in values) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                r.Agree = hi - lo <= 10;
            }
            return r;
        }

        public static double Median(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            var l = new List<double>(values);
            l.Sort();
            int n = l.Count;
            return n % 2 == 1 ? l[n / 2] : (l[n / 2 - 1] + l[n / 2]) / 2;
        }

        // ---------------------------------------------------------------- SNTP (RFC 4330) — 한 번 묻고 답 하나
        /// <summary>NTP 서버에 직접 묻는다 (UDP 123). PC - 서버 (초). 못 재면 NaN.</summary>
        public static double Sntp(string host, int timeoutMs)
        {
            try
            {
                IPAddress addr = null;
                foreach (var a in Dns.GetHostAddresses(host)) if (a.AddressFamily == AddressFamily.InterNetwork) { addr = a; break; }
                if (addr == null) return double.NaN;
                using (var u = new UdpClient(AddressFamily.InterNetwork))
                {
                    u.Client.ReceiveTimeout = timeoutMs;
                    u.Client.SendTimeout = timeoutMs;
                    u.Connect(addr, 123);
                    var req = new byte[48];
                    req[0] = 0x23;   // LI 0 · 버전 4 · 모드 3 (클라이언트)
                    var t1 = DateTime.UtcNow;
                    u.Send(req, req.Length);
                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    var resp = u.Receive(ref ep);
                    var t4 = DateTime.UtcNow;
                    return SntpOffset(resp, t1, t4);
                }
            }
            catch (Exception e) { Core.Log("NTP 시계 차이 실패 (" + host + "): " + e.Message); return double.NaN; }
        }

        static readonly DateTime Era0 = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly DateTime Era1 = new DateTime(2036, 2, 7, 6, 28, 16, DateTimeKind.Utc);

        /// <summary>SNTP 답 → PC - 서버 (초). t1 = 보낸 때, t4 = 받은 때 (이 PC 시계). 답이 이상하면 NaN.</summary>
        public static double SntpOffset(byte[] r, DateTime t1, DateTime t4)
        {
            if (r == null || r.Length < 48) return double.NaN;
            int li = r[0] >> 6, mode = r[0] & 7, stratum = r[1];
            if (li == 3 || mode != 4 || stratum == 0 || stratum > 15) return double.NaN;
            DateTime? t2 = NtpTime(r, 32), t3 = NtpTime(r, 40);
            if (t2 == null || t3 == null) return double.NaN;
            double serverMinusPc = ((t2.Value - t1).TotalSeconds + (t3.Value - t4).TotalSeconds) / 2;
            return Math.Round(-serverMinusPc, 3);
        }

        static DateTime? NtpTime(byte[] b, int o)
        {
            ulong sec = ((ulong)b[o] << 24) | ((ulong)b[o + 1] << 16) | ((ulong)b[o + 2] << 8) | b[o + 3];
            ulong frac = ((ulong)b[o + 4] << 24) | ((ulong)b[o + 5] << 16) | ((ulong)b[o + 6] << 8) | b[o + 7];
            if (sec == 0 && frac == 0) return null;
            var baseT = (sec & 0x80000000UL) != 0 ? Era0 : Era1;   // 맨 윗 비트가 0 이면 2036 년 넘어 한 바퀴 돈 값
            return baseT.AddTicks((long)sec * TimeSpan.TicksPerSecond + (long)((frac * (ulong)TimeSpan.TicksPerSecond) >> 32));
        }

        /// <summary>시험용: 서버가 t2 에 받고 t3 에 보낸 SNTP 답.</summary>
        public static byte[] SntpReply(DateTime t2, DateTime t3)
        {
            var b = new byte[48];
            b[0] = 0x24; b[1] = 2;   // LI 0 · 버전 4 · 모드 4 (서버) · 층 2
            PutNtp(b, 32, t2); PutNtp(b, 40, t3);
            return b;
        }

        static void PutNtp(byte[] b, int o, DateTime t)
        {
            var baseT = t >= Era1 ? Era1 : Era0;
            long ticks = (t - baseT).Ticks;
            ulong sec = (ulong)(ticks / TimeSpan.TicksPerSecond);
            ulong frac = (((ulong)(ticks % TimeSpan.TicksPerSecond)) << 32) / (ulong)TimeSpan.TicksPerSecond;
            for (int i = 0; i < 4; i++) { b[o + i] = (byte)(sec >> (24 - 8 * i)); b[o + 4 + i] = (byte)(frac >> (24 - 8 * i)); }
        }

        /// <summary>w32tm /stripchart /dataonly 출력 "12:34:56, +00.0123456s" 의 마지막 값 → PC - 서버 (초). w32tm 은 NTP 관례대로
        /// '서버 - PC' 를 적으므로 부호를 뒤집는다. 못 읽으면 NaN. (재기는 이제 SNTP 를 직접 — 로그를 읽을 때 쓰려고 남겨 둠)</summary>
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

        /// <summary>HTTP 응답의 Date 머리글로 잰다 (1초 단위라 ±1초). 캐시를 거치지 않게 부탁하고, 캐시에서 온 답(Age)은 버린다.</summary>
        public static double HttpDateOffset(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.UserAgent = Core.UserAgent;
                req.Timeout = 10000;
                req.AllowAutoRedirect = false;
                req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                req.Headers["Cache-Control"] = "no-cache";
                req.Headers["Pragma"] = "no-cache";
                var t0 = DateTime.UtcNow;
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException we) { resp = we.Response as HttpWebResponse; if (resp == null) throw; }
                using (resp)
                {
                    var t1 = DateTime.UtcNow;
                    string age = resp.Headers["Age"];
                    if (!string.IsNullOrEmpty(age) && age.Trim() != "0") return double.NaN;
                    return OffsetFromDate(resp.Headers["Date"], t0, t1);
                }
            }
            catch (Exception e) { Core.Log("HTTP 시계 차이 실패 (" + url + "): " + e.Message); return double.NaN; }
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

        public static string Format(double s) { return Format(s, true); }

        /// <summary>precise = NTP 로 잰 값. 아니면(HTTP Date, ±1초) 5초 아래는 '맞음' 으로.</summary>
        public static string Format(double s, bool precise)
        {
            if (double.IsNaN(s)) return "알 수 없음";
            double a = Math.Abs(s);
            if (!precise)
            {
                if (a < HttpQuiet) return "맞음 (±1초)";
                string m = a < 3600 ? Math.Round(a).ToString("0") + "초" : (a / 3600).ToString("0.0") + "시간";
                return m + (s > 0 ? " 빠름" : " 느림") + " (±1초)";
            }
            string mag = a < 10 ? a.ToString("0.0") + "초" : a < 3600 ? Math.Round(a).ToString("0") + "초" : (a / 3600).ToString("0.0") + "시간";
            if (a < 0.5) return "맞음 (" + mag + ")";
            return mag + (s > 0 ? " 빠름" : " 느림");
        }

        /// <summary>경고할 만큼 틀렸나 (1분 넘게). HTTP Date 만으로 잰 5초 아래는 아예 '맞음'.</summary>
        public static bool Warn(double s, bool precise)
        {
            if (double.IsNaN(s)) return false;
            if (!precise && Math.Abs(s) < HttpQuiet) return false;
            return Math.Abs(s) > 60;
        }
    }

    /// <summary>이 프로세스 토큰의 권한 하나를 켠다 (SYSTEM 이 SetSystemTime 할 때).</summary>
    static class Privilege
    {
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct LUID_AND_ATTRIBUTES { public long Luid; public uint Attributes; }
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct TOKEN_PRIVILEGES { public uint Count; public LUID_AND_ATTRIBUTES P; }
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, uint len, IntPtr prev, IntPtr ret);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public static void Enable(string name)
        {
            IntPtr tok;
            if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8, out tok)) return;   // ADJUST_PRIVILEGES · QUERY
            try
            {
                long luid;
                if (!LookupPrivilegeValue(null, name, out luid)) return;
                var tp = new TOKEN_PRIVILEGES { Count = 1, P = new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = 2 } };   // SE_PRIVILEGE_ENABLED
                AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
            finally { CloseHandle(tok); }
        }
    }
}
