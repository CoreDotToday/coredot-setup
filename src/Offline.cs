// USB(오프라인) 설치 — 인터넷이 안 되는 곳에서 'CoreDotOffline' 폴더의 파일로 설치한다.
//
// 폴더 (이동식 드라이브의 맨 위 또는 exe 옆, tools\make-offline.ps1 이 만든다):
//   CoreDotOffline\catalog.json                  만든 때의 GitHub catalog.json 그대로
//   CoreDotOffline\packages\<id>-<판>.zip|.exe   catalog 의 url 마지막 이름 그대로 (publish-packages 의 packages\ 와 같음)
//   CoreDotOffline\CoreDotSetup.exe              관리센터 (manager.url 의 이름)
//   CoreDotOffline\CoreDotPrinter-<tag>.exe + printer.json {tag, sha256, size}
//
// 믿을 수 있나 — USB 를 꽂은 사람이 아무 catalog.json 이나 넣을 수 있다:
//  - SYSTEM 서비스는 이 폴더를 절대 보지 않는다. 오프라인 설치는 관리자가 직접 연(UAC 확인) 설치 창에서만 한다
//    (CoreDotManager.exe --setup /offline). 받은 목록(ProgramData\CoreDot\catalog.json)도 이 목록으로 덮어쓰지 않는다 —
//    서비스가 인터넷이 끊겼을 때 쓰는 목록이라, 덮어쓰면 USB 목록이 SYSTEM 으로 실행된다.
//  - 인터넷이 되면: GitHub 목록이 기준. USB 파일은 그 목록의 SHA256 과 같을 때만 '받기 대신 복사' 로 쓴다 (USB 목록은 안 씀).
//  - 인터넷이 안 되면: 이 PC 가 전에 GitHub 에서 받아 둔 목록(SYSTEM · 관리자만 쓰기)과 id · SHA256 이 같은 항목만 '확인됨'.
//    나머지(처음 설치하는 PC · 판이 다른 것)는 '확인 안 됨' — 관리자에게 목록과 SHA256 을 보여 주고 [예] 를 받아야 설치한다.
//    관리센터 자신(manager)은 USB 목록으로 바꾸지 않는다 (설치 창 exe 를 그대로 깐다 — 관리자가 고른 exe).
//  - 어느 쪽이든 파일은 복사한 뒤 SHA256 을 다시 확인하고, SYSTEM · 관리자만 쓸 수 있는 cache 에서 실행한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CoreDot
{
    public enum Trust { Online, Cached, Unverified }

    public class OfflineEntry
    {
        public string Id, Name, Version, Sha256, File;   // File: 폴더 안 실제 파일 (없으면 null)
        public long Size;
        public Trust Trust;
        public string Note;   // 확인 안 됨 · 빠짐 이유
    }

    public class OfflineDecision
    {
        public CatalogData Catalog;                                   // 설치에 쓸 목록 (확인된 것 + 관리자가 받아들인 것)
        public List<OfflineEntry> Entries = new List<OfflineEntry>();
        public bool Online;                                           // GitHub 목록이 기준
        public List<OfflineEntry> Unverified { get { return Entries.FindAll(delegate(OfflineEntry e) { return e.Trust == Trust.Unverified && e.File != null; }); } }
    }

    public class OfflinePackage : ILocalSource
    {
        public const string FolderName = "CoreDotOffline";
        public string Root;
        public string CatalogJson;
        public ReleaseInfo Printer;          // printer.json (없으면 null)
        public string PrinterFile;

        /// <summary>이동식 드라이브의 맨 위, 그다음 exe 옆에서 CoreDotOffline\catalog.json 을 찾는다. 없으면 null.</summary>
        public static OfflinePackage Find()
        {
            var dirs = new List<string>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try { if (d.DriveType == DriveType.Removable && d.IsReady) dirs.Add(Path.Combine(d.RootDirectory.FullName, FolderName)); }
                    catch { }
                }
            }
            catch { }
            try { dirs.Add(Path.Combine(Path.GetDirectoryName(SetupMode.SelfPath()), FolderName)); } catch { }
            foreach (var dir in dirs)
            {
                try { if (File.Exists(Path.Combine(dir, "catalog.json"))) return Load(dir); }
                catch (Exception e) { Core.Log("USB 꾸러미 읽기 실패 " + dir + ": " + e.Message); }
            }
            return null;
        }

        public static OfflinePackage Load(string dir)
        {
            var p = new OfflinePackage();
            p.Root = Path.GetFullPath(dir);
            p.CatalogJson = File.ReadAllText(Path.Combine(dir, "catalog.json"), Encoding.UTF8);
            string pj = Path.Combine(dir, "printer.json");
            if (File.Exists(pj))
            {
                var o = Core.ParseJson(File.ReadAllText(pj, Encoding.UTF8));
                var r = new ReleaseInfo();
                r.Tag = Core.Str(o, "tag");
                r.Sha256 = (Core.Str(o, "sha256") ?? "").ToLowerInvariant();
                r.Size = Core.Num(o, "size");
                r.AssetName = Core.Str(o, "file") ?? ("CoreDotPrinter-" + r.Tag + ".exe");
                r.Url = "offline:" + r.AssetName;
                string f = p.Inside(r.AssetName);
                if (r.Tag != null && r.Sha256.Length == 64 && f != null) { p.Printer = r; p.PrinterFile = f; }
            }
            return p;
        }

        /// <summary>폴더 안의 파일 (이름만 받는다 — ..\ 같은 것으로 밖을 가리키지 못하게). packages\ 먼저, 그다음 맨 위.</summary>
        public string Inside(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            name = Path.GetFileName(name.Replace('/', '\\'));
            if (name.Length == 0) return null;
            foreach (var f in new[] { Path.Combine(Root, "packages", name), Path.Combine(Root, name) })
                if (File.Exists(f)) return f;
            return null;
        }

        public static string FileNameOf(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) url = url.Substring(0, q);
            int s = url.LastIndexOf('/');
            return Uri.UnescapeDataString(s >= 0 ? url.Substring(s + 1) : url);
        }

        // 받은 것(sha) → 폴더 파일. Downloader 가 받기 대신 복사할 때 묻는다 (복사본을 다시 확인한다).
        readonly Dictionary<string, string> bySha = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> checkedFiles = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public void Allow(string sha256, string file)
        {
            if (!string.IsNullOrEmpty(sha256) && file != null) bySha[sha256] = file;
        }

        public string Find(string url, long size, string sha256)
        {
            string f;
            if (string.IsNullOrEmpty(sha256) || !bySha.TryGetValue(sha256, out f) || !File.Exists(f)) return null;
            bool ok;
            if (!checkedFiles.TryGetValue(f, out ok)) checkedFiles[f] = ok = Downloader.Matches(f, size, sha256);
            return ok ? f : null;
        }

        // ---------------------------------------------------------------- 믿을 수 있나
        /// <summary>online: 지금 GitHub 에서 받은 목록 (없으면 null). cached: 이 PC 가 전에 받아 둔 목록 (없으면 null).
        /// 파일 해시는 여기서 보지 않는다 — 복사할 때 본다. 순수 판단이라 테스트한다.</summary>
        public OfflineDecision Decide(CatalogData online, CatalogData cached)
        {
            var dec = new OfflineDecision();
            CatalogData usb = null;
            try { usb = Catalog.Parse(CatalogJson); } catch (Exception e) { Core.Log("USB 목록 읽기 실패: " + e.Message); }

            if (online != null)
            {
                // GitHub 목록이 기준 — USB 목록은 '어느 파일이 있나' 를 찾는 데만 쓴다 (이름 · 해시 모두 GitHub 것으로)
                dec.Online = true;
                dec.Catalog = online;
                foreach (var it in online.Items)
                {
                    var e = new OfflineEntry { Id = it.Id, Name = it.Name, Version = it.Version, Sha256 = it.Sha256, Size = it.Size, Trust = Trust.Online };
                    e.File = Inside(FileNameOf(it.Url));
                    if (e.File == null) e.Note = "USB 에 없음 — 인터넷으로 받음";
                    dec.Entries.Add(e);
                    if (e.File != null) Allow(it.Sha256, e.File);
                }
                return dec;
            }

            dec.Catalog = new CatalogData();
            dec.Catalog.FromCache = true;
            if (cached != null)
            {
                dec.Catalog.ManagerVersion = cached.ManagerVersion;   // 관리센터는 USB 목록으로 바꾸지 않는다
                dec.Catalog.ManagerUrl = cached.ManagerUrl;
                dec.Catalog.ManagerSha256 = cached.ManagerSha256;
                dec.Catalog.ManagerSize = cached.ManagerSize;
                dec.Catalog.ManagerSeries = cached.ManagerSeries;
                dec.Catalog.ManagerBuild = cached.ManagerBuild;
            }
            if (usb == null) return dec;
            foreach (var it in usb.Items)
            {
                var known = cached == null ? null : cached.Find(it.Id);
                var e = new OfflineEntry { Id = it.Id, Name = it.Name, Version = it.Version, Sha256 = it.Sha256, Size = it.Size };
                e.File = Inside(FileNameOf(it.Url));
                if (string.IsNullOrEmpty(it.Sha256) || it.Sha256.Length != 64) { e.Trust = Trust.Unverified; e.File = null; e.Note = "SHA256 없음 — 쓰지 않음"; }
                else if (known != null && string.Equals(known.Sha256, it.Sha256, StringComparison.OrdinalIgnoreCase) && known.Size == it.Size)
                {
                    // 전에 GitHub 에서 받은 목록과 같은 파일 — 그 목록의 항목(설치 인자 · 감지 이름 등)을 쓴다
                    e.Trust = Trust.Cached;
                    e.Name = known.Name;
                    dec.Catalog.Items.Add(known);
                }
                else
                {
                    e.Trust = Trust.Unverified;
                    e.Note = known == null ? "이 PC 가 모르는 항목" : "이 PC 가 아는 판(" + known.Version + ")과 다름";
                }
                if (e.File == null && e.Note == null) e.Note = "USB 에 파일 없음";
                dec.Entries.Add(e);
            }
            foreach (var e in dec.Entries) if (e.Trust == Trust.Cached && e.File != null) Allow(e.Sha256, e.File);
            return dec;
        }

        /// <summary>관리자가 '확인 안 됨' 항목도 설치하겠다고 했을 때 — USB 목록의 그 항목을 설치 목록에 넣는다 (파일이 있는 것만).</summary>
        public void AcceptUnverified(OfflineDecision dec)
        {
            CatalogData usb = Catalog.Parse(CatalogJson);
            foreach (var e in dec.Unverified)
            {
                var it = usb.Find(e.Id);
                if (it == null || dec.Catalog.Find(e.Id) != null) continue;
                dec.Catalog.Items.Add(it);
                Allow(e.Sha256, e.File);
            }
        }

        /// <summary>코어닷프린터: 인터넷이 되면 GitHub 최신과 SHA256 이 같을 때만 USB 파일을 쓴다 (latest 를 그대로 돌려줌).
        /// 안 되면 printer.json 은 확인할 길이 없으므로 '확인 안 됨' (관리자 [예] 필요). 쓸 것이 없으면 null.</summary>
        public ReleaseInfo PrinterFor(ReleaseInfo latest, out bool verified)
        {
            verified = false;
            if (latest != null)
            {
                verified = true;
                if (Printer != null && string.Equals(latest.Sha256, Printer.Sha256, StringComparison.OrdinalIgnoreCase)) Allow(Printer.Sha256, PrinterFile);
                return latest;
            }
            if (Printer == null) return null;
            return Printer;
        }

        public void AllowPrinter()
        {
            if (Printer != null) Allow(Printer.Sha256, PrinterFile);
        }

        public static string Describe(OfflineEntry e)
        {
            return e.Name + " " + e.Version + "  (SHA256 " + (e.Sha256 ?? "").Substring(0, Math.Min(16, (e.Sha256 ?? "").Length)) + "…)" + (e.Note != null ? " — " + e.Note : "");
        }
    }
}
