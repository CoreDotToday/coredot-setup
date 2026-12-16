// 코어닷프린터 이전 버전으로 되돌리기 · 중앙 주소 설정 · 로그 내보내기 · PC 정보 (모두 사용자 권한 — 관리센터 창 · 자동 확인)
//
// 이전 버전: 업데이트할 때마다 바꾸기 전 exe 를 C:\CoreDotPrinter\CoreDotPrinter.prev.exe 로 두고, 그 판 · SHA256 을 version.txt 의
//        prev_tag · prev_sha256 에 적는다. [이전 버전으로] 는 SHA256 이 맞을 때만 바꾸고, 되돌린 (문제 있는) 판의 SHA256 을
//        version.txt 의 rolled_back_sha256 에 적는다. 업데이트 방식은 그대로 둔다 — 확인 · 관리센터는 최신 릴리스 파일의 SHA256 이
//        그것과 같을 때만 건너뛰고, 다른 파일(고친 판)이 나오면 그 표를 지우고 평소처럼 업데이트한다 (Skip).
//        자동 업데이트 뒤 60초 안에 앱이 꺼지면 저절로 되돌린다.
// 중앙 주소: 코어닷프린터 설정(%LOCALAPPDATA%\CoreDotPrinter\config.json — 못 쓰는 PC 는 exe 옆)의 맨 윗단 "central_url" 한 칸만
//        고친다 (나머지 글자는 그대로). 켜져 있으면 닫고 저장한 뒤 다시 켠다 — 켜 둔 채 고치면 앱이 저장할 때 덮어쓴다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace CoreDot
{
    public static class PrinterRollback
    {
        public const string PrevName = "CoreDotPrinter.prev.exe";
        public static string Exe { get { return Path.Combine(Core.AppDir, Core.ExeName); } }
        public static string Prev { get { return Path.Combine(Core.AppDir, PrevName); } }

        public class Before { public string Tag, Sha, OldPrevTag, OldPrevSha; }

        /// <summary>바꾸기 바로 전에 — 지금 exe 의 판 · 해시와 이미 적힌 이전 버전.</summary>
        public static Before BeforeReplace()
        {
            try
            {
                if (!File.Exists(Exe)) return null;
                var st = Core.ReadState(Core.AppDir);
                var b = new Before();
                b.Tag = Core.InstalledVersion();
                b.Sha = Core.Sha256Of(Exe);
                st.TryGetValue("prev_tag", out b.OldPrevTag);
                st.TryGetValue("prev_sha256", out b.OldPrevSha);
                return b;
            }
            catch (Exception e) { Core.Log("이전 버전 기록 준비 실패: " + e.Message); return null; }
        }

        /// <summary>바꾸고 version.txt 를 새로 쓴 뒤 — 옛 exe(.bak)를 prev.exe 로 두고 그 판을 적는다. 같은 판을 다시 깐 것이면
        /// 전에 적힌 이전 버전을 그대로 이어 적는다.</summary>
        public static void AfterReplace(Before b, string newSha)
        {
            if (b == null) return;
            try
            {
                string tag = b.OldPrevTag, sha = b.OldPrevSha;
                if (!string.Equals(b.Sha, newSha, StringComparison.OrdinalIgnoreCase))
                {
                    string bak = Exe + ".bak";
                    if (!File.Exists(bak) || Core.Sha256Of(bak) != b.Sha) { Core.Log("이전 버전 보관 건너뜀: .bak 이 옛 exe 와 다름"); return; }
                    File.Copy(bak, Prev, true);
                    tag = b.Tag; sha = b.Sha;
                    Core.Log("이전 버전 보관: " + PrevName + " (" + tag + ")");
                }
                if (string.IsNullOrEmpty(sha) || !File.Exists(Prev)) return;
                File.AppendAllText(Path.Combine(Core.AppDir, Core.StateName), "prev_tag=" + tag + "\r\nprev_sha256=" + sha + "\r\n", Encoding.UTF8);
            }
            catch (Exception e) { Core.Log("이전 버전 보관 실패: " + e.Message); }
        }

        /// <summary>되돌릴 이전 버전 (판 이름). 없으면 null.</summary>
        public static string PrevTag()
        {
            try
            {
                if (!File.Exists(Prev)) return null;
                var st = Core.ReadState(Core.AppDir);
                string tag, sha, cur;
                if (!st.TryGetValue("prev_sha256", out sha) || string.IsNullOrEmpty(sha)) return null;
                if (st.TryGetValue("sha256", out cur) && string.Equals(cur, sha, StringComparison.OrdinalIgnoreCase)) return null;
                return st.TryGetValue("prev_tag", out tag) && !string.IsNullOrEmpty(tag) ? tag : "이전 버전";
            }
            catch { return null; }
        }

        /// <summary>되돌린 뒤 적은 표 ("manual" · "auto") — 없으면 null.</summary>
        public static string RolledBack()
        {
            string v;
            return Core.ReadState(Core.AppDir).TryGetValue("rolled_back", out v) && !string.IsNullOrEmpty(v) ? v : null;
        }

        public static int AppCount()
        {
            var l = Core.FindAppProcesses();
            foreach (var p in l) p.Dispose();
            return l.Count;
        }

        /// <summary>최신 릴리스를 건너뛸까: "skip" = 되돌린 그 파일 (SHA256 같음), "clear" = 다른 파일이 나왔으니 표를 지울 때, null = 할 것 없음.
        /// 릴리스에 SHA256 이 없으면 판 이름(tag)이 되돌린 판과 같을 때만 건너뛴다.</summary>
        public static string Decide(string rolledBackSha, string rolledBackFrom, string latestSha, string latestTag)
        {
            if (string.IsNullOrEmpty(rolledBackSha)) return null;
            if (string.IsNullOrEmpty(latestSha)) return !string.IsNullOrEmpty(rolledBackFrom) && rolledBackFrom == latestTag ? "skip" : null;
            return string.Equals(rolledBackSha, latestSha, StringComparison.OrdinalIgnoreCase) ? "skip" : "clear";
        }

        /// <summary>(사용자 쪽 — 확인 · 관리센터) 최신 r 을 건너뛸까. 다른 파일이 나왔으면 version.txt 의 되돌림 표를 지우고 false.</summary>
        public static bool Skip(ReleaseInfo r, bool mayClear)
        {
            if (r == null) return false;
            var st = Core.ReadState(Core.AppDir);
            string sha, from;
            st.TryGetValue("rolled_back_sha256", out sha);
            st.TryGetValue("rolled_back_from", out from);
            string d = Decide(sha, from, r.Sha256, r.Tag);
            if (d == "skip") return true;
            if (d == "clear" && mayClear)
            {
                try
                {
                    string file = Path.Combine(Core.AppDir, Core.StateName);
                    var keep = new StringBuilder();
                    foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                        if (!line.StartsWith("rolled_back", StringComparison.Ordinal)) keep.AppendLine(line);
                    Core.WriteAtomic(file, keep.ToString(), Encoding.UTF8);
                    Core.Log("코어닷프린터 새 파일 " + r.Tag + " — 되돌림 표를 지우고 평소처럼 업데이트");
                }
                catch (Exception e) { Core.Log("되돌림 표 지우기 실패: " + e.Message); }
            }
            return false;
        }

        /// <summary>이전 버전으로: 해시 확인 → 닫기 → 바꾸기 → version.txt (rolled_back_sha256 = 되돌린 판) → prev 지움 → (켜져 있었으면 · start) 다시 켜기.
        /// 업데이트 방식은 바꾸지 않는다.</summary>
        public static string Rollback(Action<string> say, string reason, bool start)
        {
            var st = Core.ReadState(Core.AppDir);
            string prevTag, prevSha, curTag;
            if (!File.Exists(Prev) || !st.TryGetValue("prev_sha256", out prevSha) || string.IsNullOrEmpty(prevSha)) throw new Exception("되돌릴 이전 버전이 없습니다");
            st.TryGetValue("prev_tag", out prevTag);
            st.TryGetValue("tag", out curTag);
            if (say != null) say("이전 버전 확인 중…");
            if (!string.Equals(Core.Sha256Of(Prev), prevSha, StringComparison.OrdinalIgnoreCase)) throw new Exception("이전 버전 파일이 바뀌었거나 손상되어 되돌리지 않습니다");
            string badSha = File.Exists(Exe) ? Core.Sha256Of(Exe) : null;
            if (say != null) say("코어닷프린터를 닫는 중…");
            bool was = Core.StopApp(15000);
            string tmp = Exe + ".rollback";
            File.Copy(Prev, tmp, true);
            Exception last = null;
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    if (File.Exists(Exe)) File.Replace(tmp, Exe, Exe + ".bak", true); else File.Move(tmp, Exe);
                    last = null; break;
                }
                catch (Exception e) { last = e; Thread.Sleep(1000); if (i == 4) Core.StopApp(3000); }
            }
            if (last != null)
            {
                Core.TryDelete(tmp);
                if (was) { try { Core.StartApp(false); } catch { } }
                throw new Exception("파일을 바꾸지 못했습니다: " + last.Message);
            }
            var sb = new StringBuilder();
            sb.AppendLine("tag=" + (prevTag ?? ""));
            sb.AppendLine("sha256=" + prevSha);
            sb.AppendLine("asset=" + PrevName);
            sb.AppendLine("asset_updated_at=");
            sb.AppendLine("installed_at=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("rolled_back=" + reason);
            sb.AppendLine("rolled_back_from=" + (curTag ?? ""));
            if (!string.IsNullOrEmpty(badSha)) sb.AppendLine("rolled_back_sha256=" + badSha);
            Core.WriteAtomic(Path.Combine(Core.AppDir, Core.StateName), sb.ToString(), Encoding.UTF8);
            Core.TryDelete(Prev);
            Core.Log("코어닷프린터 이전 버전으로 되돌림 (" + reason + "): " + curTag + " → " + prevTag + " · 이 파일(" + badSha + ")은 다시 받지 않음");
            if (was || start) { try { Core.StartApp(false); } catch (Exception e) { Core.Log("다시 켜기 실패: " + e.Message); } }
            return prevTag;
        }

        /// <summary>자동 업데이트 뒤: 60초 동안 살아 있나 — 아니면 이전 버전으로 되돌리고 켠다. 되돌렸으면 true.</summary>
        public static bool WatchAfterAutoUpdate(string newTag)
        {
            bool up = KioskLogic.StaysUp(AppCount, 60, 2, delegate(int s) { Thread.Sleep(s * 1000); });
            if (up) { Core.Log("업데이트 뒤 60초 동안 코어닷프린터가 잘 돌았음 (" + newTag + ")"); return false; }
            Core.Log("업데이트 뒤 코어닷프린터가 60초 안에 꺼짐 (" + newTag + ") — 이전 버전으로 되돌림");
            if (PrevTag() == null) { Core.Log("  되돌릴 이전 버전이 없음"); return false; }
            try { Rollback(null, "auto", true); return true; }
            catch (Exception e) { Core.Log("  자동 되돌리기 실패: " + e.Message); return false; }
        }
    }

    // ================================================================== 코어닷프린터 설정 (중앙 주소)
    public static class PrinterConfig
    {
        public const string KeyUrl = "central_url", KeyEnabled = "central_enabled", KeyBlocked = "_fixed_blocked";
        public static string FixedPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"CoreDotPrinter\config.json"); } }
        public static string BesidePath { get { return Path.Combine(Core.AppDir, "config.json"); } }

        /// <summary>코어닷프린터가 읽을 설정 파일 고르기 (app/config.py _choose 와 같게): 고정 자리에 있으면 그것 — 단 exe 옆이 더 새것이고
        /// '고정 자리를 못 써서 여기 적음' 표가 있으면 exe 옆. 고정 자리에 없으면 exe 옆. 둘 다 없으면 null (한 번 켜서 만들어야 함 —
        /// 여기서 새로 만들면 앱이 예전 설정을 이어받지 못한다).</summary>
        public static string Choose(bool fixedExists, bool besideExists, bool besideNewerMarked)
        {
            if (fixedExists) return besideExists && besideNewerMarked ? "beside" : "fixed";
            return besideExists ? "beside" : null;
        }

        public static string File_()
        {
            bool f = File.Exists(FixedPath), b = File.Exists(BesidePath);
            bool marked = false;
            if (f && b && File.GetLastWriteTimeUtc(BesidePath) > File.GetLastWriteTimeUtc(FixedPath))
            {
                try { marked = KioskLogic.JsonGetTopRaw(File.ReadAllText(BesidePath, Encoding.UTF8), KeyBlocked) == "true"; } catch { }
            }
            string c = Choose(f, b, marked);
            return c == "fixed" ? FixedPath : c == "beside" ? BesidePath : null;
        }

        public class Central { public string File, Url; public bool Enabled; }

        public static Central Read()
        {
            var r = new Central();
            r.File = File_();
            if (r.File == null) return r;
            string text = File.ReadAllText(r.File, Encoding.UTF8);
            r.Url = KioskLogic.JsonGetTopString(text, KeyUrl) ?? "";
            r.Enabled = KioskLogic.JsonGetTopRaw(text, KeyEnabled) == "true";
            return r;
        }

        /// <summary>central_url 한 칸만 바꿔 쓴다 (url 은 KioskLogic.NormalizeCentralUrl 을 거친 것). 쓰기 전 사본은 config.json.manager.bak.</summary>
        public static void WriteUrl(string url)
        {
            string file = File_();
            if (file == null) throw new Exception("코어닷프린터 설정 파일이 아직 없습니다. 코어닷프린터를 한 번 켠 뒤 다시 해 주세요.");
            string text = File.ReadAllText(file, Encoding.UTF8);
            string next = KioskLogic.JsonSetTopRaw(text, KeyUrl, KioskLogic.JsonString(url));
            Core.ParseJson(next.TrimStart('\uFEFF'));   // 고친 글이 JSON 인지 한 번 더
            Core.WriteAtomic(file, next, new UTF8Encoding(false), file + ".manager.bak");
            Core.Log("코어닷프린터 중앙 주소 = " + (url == "" ? "(자동 찾기)" : url) + " (" + file + ")");
        }
    }

    // ================================================================== PC 정보 (관리센터 창 위)
    public static class PcInfo
    {
        public static string Windows()
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k == null) return Environment.OSVersion.VersionString;
                    int build;
                    int.TryParse(k.GetValue("CurrentBuildNumber", "") as string, out build);
                    string dv = k.GetValue("DisplayVersion", null) as string ?? k.GetValue("ReleaseId", null) as string;
                    return KioskLogic.WindowsName(k.GetValue("ProductName", null) as string, build, dv);
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }

        public static string LanIp()
        {
            try
            {
                var list = new List<KioskLogic.Nic>();
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    var props = ni.GetIPProperties();
                    bool gw = false;
                    foreach (var g in props.GatewayAddresses) if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)) gw = true;
                    foreach (var a in props.UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        list.Add(new KioskLogic.Nic
                        {
                            Name = ni.Name, Description = ni.Description, Ip = a.Address.ToString(),
                            Up = ni.OperationalStatus == OperationalStatus.Up,
                            Loopback = ni.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                            Tunnel = ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel,
                            Wireless = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                            Gateway = gw
                        });
                    }
                }
                return KioskLogic.PickLanIp(list);
            }
            catch { return null; }
        }

        /// <summary>'PC이름 · Windows 11 Pro 24H2 · 192.168.0.12'</summary>
        public static string Line()
        {
            string ip = LanIp();
            return Environment.MachineName + "  ·  " + Windows() + "  ·  " + (ip ?? "IP 없음");
        }
    }

    // ================================================================== 로그 내보내기 (바탕 화면 zip)
    public static class LogExport
    {
        const long MaxFile = 20L * 1024 * 1024;   // 이보다 크면 끝 20MB 만

        /// <summary>바탕 화면에 zip 을 만든다. 비밀(토큰 · 연결 키 · 비밀번호)은 가린다. 만든 파일 경로.</summary>
        public static string Export(Action<string> say)
        {
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string zipPath = Path.Combine(desk, "코어닷-로그-" + Environment.MachineName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            var notes = new List<string>();
            using (var fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                if (say != null) say("관리센터 로그");
                AddLogs(zip, "manager", Path.GetDirectoryName(Paths.UserLog), notes);
                AddLogs(zip, "service", Path.GetDirectoryName(Paths.ServiceLog), notes);
                AddText(zip, "manager/catalog.json", Paths.CatalogCache, false, notes);
                AddText(zip, "manager/prefs.json", Prefs.File_, false, notes);
                AddText(zip, "manager/autoupdate.json", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"CoreDot\autoupdate.json"), false, notes);
                AddText(zip, "manager/kiosk-backup.json", Path.Combine(Paths.DataDir, "kiosk-backup.json"), false, notes);
                if (say != null) say("코어닷프린터 로그");
                AddText(zip, "coredotprinter/version.txt", Path.Combine(Core.AppDir, Core.StateName), false, notes);
                AddLogs(zip, "coredotprinter/logs", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"CoreDotPrinter\logs"), notes);
                foreach (var n in new[] { "startup.log", "startup.log.1", "error.log", "error.log.1", "server.log", "server.log.1", "server.log.2", "server.log.3" })
                    if (File.Exists(Path.Combine(Core.AppDir, n))) AddText(zip, "coredotprinter/beside-exe/" + n, Path.Combine(Core.AppDir, n), true, notes);
                AddText(zip, "coredotprinter/config.json", PrinterConfig.FixedPath, true, notes, true);
                AddText(zip, "coredotprinter/beside-exe/config.json", PrinterConfig.BesidePath, true, notes, true);
                if (say != null) say("PC 정보");
                Put(zip, "system.txt", SystemInfo(notes));
            }
            Core.Log("로그 내보내기: " + zipPath);
            return zipPath;
        }

        static void AddLogs(ZipArchive zip, string prefix, string dir, List<string> notes)
        {
            try
            {
                if (!Directory.Exists(dir)) { notes.Add("없음: " + dir); return; }
                foreach (var f in Directory.GetFiles(dir))
                {
                    string n = Path.GetFileName(f).ToLowerInvariant();
                    if (n.Contains(".log") || n.EndsWith(".txt")) AddText(zip, prefix + "/" + Path.GetFileName(f), f, true, notes);
                }
            }
            catch (Exception e) { notes.Add("읽지 못함: " + dir + " (" + e.Message + ")"); }
        }

        static void AddText(ZipArchive zip, string name, string file, bool redact, List<string> notes, bool json = false)
        {
            try
            {
                if (!File.Exists(file)) return;
                string text = ReadShared(file);
                if (json) text = KioskLogic.RedactJsonText(text);
                else if (redact) text = KioskLogic.RedactText(text);
                Put(zip, name, text);
            }
            catch (Exception e) { notes.Add("읽지 못함: " + file + " (" + e.Message + ")"); }
        }

        static string ReadShared(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length > MaxFile) fs.Seek(-MaxFile, SeekOrigin.End);
                using (var sr = new StreamReader(fs, Encoding.UTF8, true)) return sr.ReadToEnd();
            }
        }

        static void Put(ZipArchive zip, string name, string text)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(true))) w.Write(text);
        }

        static string SystemInfo(List<string> notes)
        {
            var sb = new StringBuilder();
            sb.AppendLine("코어닷 관리센터 로그 — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("PC 이름: " + Environment.MachineName);
            sb.AppendLine("사용자: " + Environment.UserName);
            sb.AppendLine("Windows: " + PcInfo.Windows() + " (" + Environment.OSVersion.Version + ", " + (Environment.Is64BitOperatingSystem ? "64비트" : "32비트") + ")");
            sb.AppendLine("IP: " + (PcInfo.LanIp() ?? "없음"));
            sb.AppendLine("관리센터: " + Program.VersionLabel);
            try { sb.AppendLine("코어닷프린터: " + (Core.InstalledVersion() ?? "설치 안 됨") + (PrinterRollback.PrevTag() != null ? " (이전 버전 " + PrinterRollback.PrevTag() + " 있음)" : "")); } catch { }
            sb.AppendLine();
            sb.AppendLine("[디스크]");
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    sb.AppendLine("  " + d.Name + " 남은 " + DiskSpace.Gb(d.AvailableFreeSpace) + " / " + DiskSpace.Gb(d.TotalSize));
                }
            }
            catch (Exception e) { sb.AppendLine("  읽지 못함: " + e.Message); }
            sb.AppendLine();
            sb.AppendLine("[프린터]");
            try { foreach (var p in Catalog.Printers()) sb.AppendLine("  " + p.Name + " · " + p.Driver + " · " + p.Port + (p.Offline ? " · 연결 안 됨" : "")); }
            catch (Exception e) { sb.AppendLine("  읽지 못함: " + e.Message); }
            sb.AppendLine();
            sb.AppendLine("[키오스크 설정]");
            try { sb.Append(KioskUser.Describe(KioskUser.Read())); } catch (Exception e) { sb.AppendLine("  읽지 못함: " + e.Message); }
            sb.AppendLine();
            sb.AppendLine("[코어닷프린터 중앙 주소]");
            try { var c = PrinterConfig.Read(); sb.AppendLine("  " + (c.File == null ? "설정 파일 없음" : (c.Url == "" ? "(자동 찾기)" : c.Url) + " · 중앙제어 " + (c.Enabled ? "켜짐" : "꺼짐") + " · " + c.File)); }
            catch (Exception e) { sb.AppendLine("  읽지 못함: " + e.Message); }
            if (notes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[못 넣은 것]");
                foreach (var n in notes) sb.AppendLine("  " + n);
            }
            return sb.ToString();
        }


    }
}
