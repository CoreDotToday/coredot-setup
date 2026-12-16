// 받기: 디스크 공간 확인 · 이어 받기(HTTP Range) · 다시 시도 · SHA256 확인 — SYSTEM 서비스(드라이버 · 프로그램 · 관리센터)와
// 사용자 쪽(코어닷프린터)이 같이 쓴다 (Core.DownloadFile).
//
//  - 받는 중인 파일은 <dest>.part, 그 옆 <dest>.part.json 에 무엇을 받던 중인지(주소 · 크기 · SHA256)를 적는다. 다음에 같은 것을
//    받을 때만 이어 받고, 다르면 처음부터. 서비스의 .part 는 SYSTEM · 관리자만 쓸 수 있는 cache 에 있다.
//  - 서버가 Range 를 받아 주면(206) 이어 붙이고, 무시하면(200) 처음부터 다시 쓴다. GitHub 릴리스 파일은 다른 주소로 넘겨 주는데
//    (302 → objects.githubusercontent.com) 넘겨받은 쪽도 Range 를 받아 준다.
//  - 끊기면 최대 3번 더 (2초 · 5초 · 15초 쉬고). 끝나면 크기 · SHA256 을 확인하고, 틀리면 지운다.
//  - 오프라인(USB) 설치 중이면 LocalSource 가 같은 파일(SHA256 이 맞는 것)을 주고, 그러면 받지 않고 복사한다 — 관리자가 직접 연
//    설치 창에서만 켜진다 (서비스는 절대 켜지 않는다 — Offline.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

namespace CoreDot
{
    public static class DiskSpace
    {
        public const long Reserve = 500L * 1024 * 1024;   // 설치 프로그램이 풀어 놓는 것 · 로그 · Windows 여유

        /// <summary>받고 설치하는 데 필요한 빈 공간: 파일 크기 × 2 (받은 파일 + 풀거나 설치한 것) + 500MB.
        /// 이미 디스크에 있는 만큼(.part · 받아 둔 파일)은 뺀다. 크기를 모르면 500MB 만.</summary>
        public static long Required(long size, long alreadyOnDisk)
        {
            if (size < 0) size = 0;
            if (alreadyOnDisk < 0) alreadyOnDisk = 0;
            if (alreadyOnDisk > size) alreadyOnDisk = size;
            return size * 2 + Reserve - alreadyOnDisk;
        }

        /// <summary>모자라면 null 아닌 오류 글 (테스트용 — 남은 공간을 받아서 판단만).</summary>
        public static string Shortage(long required, long free)
        {
            if (free >= required) return null;
            return "디스크 공간이 모자랍니다 (필요 " + Gb(required) + ", 남음 " + Gb(free) + ")";
        }

        public static string Gb(long bytes)
        {
            double gb = bytes / 1024.0 / 1024.0 / 1024.0;
            return gb >= 10 ? gb.ToString("0") + "GB" : gb.ToString("0.0") + "GB";
        }

        public static long FreeBytes(string path)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path));
            return new DriveInfo(root).AvailableFreeSpace;
        }

        /// <summary>받을 자리의 드라이브와 ProgramData 드라이브(설치 프로그램 · 서비스 cache · 로그)에 공간이 있는지. 모자라면 예외.
        /// 두 곳이 같은 드라이브면 한 번만 본다. 드라이브를 못 읽으면(네트워크 경로 등) 건너뛴다.</summary>
        public static void Ensure(string dest, long size, long alreadyOnDisk)
        {
            long need = Required(size, alreadyOnDisk);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in new[] { dest, Paths.DataDir })
            {
                string root;
                long free;
                try { root = Path.GetPathRoot(Path.GetFullPath(p)); if (!seen.Add(root)) continue; free = FreeBytes(root); }
                catch (Exception e) { Core.Log("디스크 공간 확인 못 함 (" + p + "): " + e.Message); continue; }
                string err = Shortage(need, free);
                if (err != null)
                {
                    Core.Log(err + " — " + root);
                    throw new DiskFullException(err + " — " + root.TrimEnd('\\') + " 드라이브");
                }
            }
        }

        /// <summary>시스템(ProgramData) 드라이브의 빈 공간, GB (요약용). 못 읽으면 -1.</summary>
        public static double FreeGb()
        {
            try { return Math.Round(FreeBytes(Paths.DataDir) / 1024.0 / 1024.0 / 1024.0, 1); }
            catch { return -1; }
        }
    }

    public class DiskFullException : Exception
    {
        public DiskFullException(string msg) : base(msg) { }
    }

    /// <summary>오프라인 꾸러미 — 주소 · 크기 · SHA256 이 맞는 로컬 파일을 찾아 준다 (없으면 null).</summary>
    public interface ILocalSource
    {
        string Find(string url, long size, string sha256);
    }

    public static class Downloader
    {
        public const string MismatchText = "크기 또는 SHA256 불일치";
        public const string TooBigText = "서버가 목록보다 큰 파일을 줌";

        /// <summary>받은 파일이 목록(크기 · SHA-256)과 다르다는 실패인가 — 관리센터를 같은 판으로 다시 낼 때 릴리스 파일을 바꾼 뒤
        /// catalog.json 을 푸시하기 전까지 잠깐 이렇게 된다. 자동 업데이트는 이것을 '아직 준비 안 됨' 으로 보고 실패로 세지 않는다.</summary>
        public static bool IsCatalogMismatch(string message)
        {
            return message != null && (message.Contains(MismatchText) || message.Contains(TooBigText));
        }

        public static int[] RetryDelaysMs = { 2000, 5000, 15000 };   // 끊기면 이만큼 쉬고 다시 (3번) — 테스트에서 줄인다
        public static int TimeoutMs = 30000, ReadTimeoutMs = 60000;
        public static ILocalSource LocalSource;                      // 오프라인 설치 중일 때만 (관리자 창) — 서비스는 null
        public static bool CheckDisk = true;                         // 테스트에서 끈다

        /// <summary>이어 받을 수 있나: 적어 둔 것이 지금 받을 것과 같고 .part 가 그보다 작거나 같으면 그 길이, 아니면 0 (처음부터).</summary>
        public static long ResumeFrom(long partLength, long expectedSize, string metaUrl, long metaSize, string metaSha, string url, string sha256)
        {
            if (partLength <= 0) return 0;
            if (metaSize != expectedSize) return 0;
            if (!string.IsNullOrEmpty(sha256) || !string.IsNullOrEmpty(metaSha))
            {
                // SHA256 이 있으면 그것으로 같은 파일인지 본다 (주소는 바뀔 수 있다 — 같은 파일을 다른 릴리스로 옮긴 경우)
                if (!string.Equals(metaSha ?? "", sha256 ?? "", StringComparison.OrdinalIgnoreCase)) return 0;
            }
            else if (!string.Equals(metaUrl ?? "", url ?? "", StringComparison.Ordinal)) return 0;
            if (expectedSize > 0 && partLength > expectedSize) return 0;
            return partLength;
        }

        /// <summary>다시 해 볼 만한 실패인가 — 연결 · 시간 초과 · 서버 오류(5xx · 408 · 429) · 읽다 끊김. 404 · 403 등은 다시 해도 같다.</summary>
        public static bool Transient(Exception e)
        {
            if (e is DiskFullException) return false;
            var we = e as WebException;
            if (we != null)
            {
                var r = we.Response as HttpWebResponse;
                if (r == null) return true;
                int c = (int)r.StatusCode;
                return c >= 500 || c == 408 || c == 429;
            }
            return e is IOException;
        }

        public static void Download(string url, long size, string sha256, string dest, Action<long, long> progress)
        {
            if (File.Exists(dest) && Matches(dest, size, sha256))
            {
                Core.Log("이미 받아 둔 파일 사용: " + dest);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string part = dest + ".part", meta = part + ".json";

            if (LocalSource != null && !string.IsNullOrEmpty(sha256))
            {
                string local = null;
                try { local = LocalSource.Find(url, size, sha256); } catch (Exception e) { Core.Log("USB 꾸러미 찾기 실패: " + e.Message); }
                if (local != null)
                {
                    if (CheckDisk) DiskSpace.Ensure(dest, size, 0);
                    // 복사한 뒤 복사본을 다시 확인한다 (USB 의 파일이 확인과 복사 사이에 바뀌어도 걸리게)
                    Core.TryDelete(part);
                    File.Copy(local, part, true);
                    if (!Matches(part, size, sha256)) { Core.TryDelete(part); throw new Exception("USB 의 파일이 목록과 다릅니다 — " + Path.GetFileName(local)); }
                    Core.TryDelete(dest);
                    File.Move(part, dest);
                    Core.Log("USB 꾸러미에서 복사 · 검증 통과: " + Path.GetFileName(dest) + " ← " + local);
                    return;
                }
            }

            long have = ExistingPart(part, meta, url, size, sha256);
            if (CheckDisk) DiskSpace.Ensure(dest, size, have);
            WriteMeta(meta, url, size, sha256);

            for (int attempt = 0; ; attempt++)
            {
                long start = 0;
                try
                {
                    start = File.Exists(part) ? new FileInfo(part).Length : 0;
                    if (size > 0 && start > size) { Core.TryDelete(part); start = 0; }
                    if (size <= 0 || start < size) Fetch(url, part, start, size, progress);
                    if (!Matches(part, size, sha256))
                    {
                        Core.TryDelete(part);
                        // 이어 붙인 것이 틀렸으면 (앞부분이 다른 파일이었거나 서버가 다른 것을 줌) 처음부터 한 번 더
                        if (start > 0 && attempt < RetryDelaysMs.Length) { Core.Log("이어 받은 파일이 맞지 않음 — 처음부터 다시: " + Path.GetFileName(dest)); continue; }
                        Core.TryDelete(meta);
                        throw new Exception("받은 파일이 손상되었습니다 (" + MismatchText + ") — " + Path.GetFileName(dest));
                    }
                    break;
                }
                catch (Exception e)
                {
                    if (!Transient(e) || attempt >= RetryDelaysMs.Length)
                    {
                        // .part · .part.json 은 남긴다 — 다음에 이어 받는다 (손상 · 크기 초과는 위에서 이미 지움)
                        Core.Log("받기 실패 (" + (attempt + 1) + "번째, 그만): " + e.Message);
                        throw;
                    }
                    int wait = RetryDelaysMs[attempt];
                    Core.Log("받기 끊김 (" + (attempt + 1) + "번째): " + e.Message + " — " + (wait / 1000.0) + "초 뒤 이어서 다시");
                    System.Threading.Thread.Sleep(wait);
                }
            }
            Core.TryDelete(dest);
            File.Move(part, dest);
            Core.TryDelete(meta);
            Core.Log("다운로드 · 검증 통과: " + Path.GetFileName(dest));
        }

        /// <summary>남아 있는 .part 중 이어 받을 수 있는 길이. 못 쓰는 것은 지운다.</summary>
        static long ExistingPart(string part, string meta, string url, long size, string sha256)
        {
            if (!File.Exists(part)) { Core.TryDelete(meta); return 0; }
            long len = new FileInfo(part).Length;
            string mUrl = null, mSha = null;
            long mSize = -1;
            try
            {
                var m = Core.ParseJson(File.ReadAllText(meta));
                mUrl = Core.Str(m, "url");
                mSha = Core.Str(m, "sha256");
                mSize = Core.Num(m, "size");
            }
            catch { }
            long from = ResumeFrom(len, size, mUrl, mSize, mSha, url, sha256);
            if (from == 0) { Core.TryDelete(part); Core.TryDelete(meta); }
            else Core.Log("받다 만 파일에서 이어 받기: " + Path.GetFileName(part) + " " + Core.Mb(from));
            return from;
        }

        static void WriteMeta(string meta, string url, long size, string sha256)
        {
            var d = new Dictionary<string, object>();
            d["url"] = url;
            d["size"] = size;
            d["sha256"] = (sha256 ?? "").ToLowerInvariant();
            try { File.WriteAllText(meta, Core.ToJson(d)); } catch (Exception e) { Core.Log(".part 기록 실패 (이어 받기 못 함): " + e.Message); }
        }

        /// <summary>한 번 받기: start 가 0 보다 크면 Range 로 이어 받는다. 서버가 Range 를 무시하면 처음부터 다시 쓴다.</summary>
        static void Fetch(string url, string part, long start, long size, Action<long, long> progress)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = Core.UserAgent;
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = ReadTimeoutMs;
            req.AllowAutoRedirect = true;   // GitHub 릴리스 → objects.githubusercontent.com (Range 헤더도 그대로 따라간다)
            if (start > 0) req.AddRange(start);
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException we)
            {
                var r = we.Response as HttpWebResponse;
                if (r != null && (int)r.StatusCode == 416 && start > 0)
                {
                    // 이미 다 받았거나(.part 가 전체) 서버 파일이 바뀜 — 확인은 부른 쪽이 한다. 크기가 맞으면 그대로 두고, 아니면 처음부터
                    r.Close();
                    if (size > 0 && start == size) return;
                    File.Delete(part);
                    throw new IOException("이어 받기 범위를 서버가 거절 (416) — 처음부터 다시");
                }
                throw;
            }
            using (resp)
            using (var src = resp.GetResponseStream())
            {
                bool append = start > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
                if (append)
                {
                    long got = ContentRangeStart(resp.Headers["Content-Range"]);
                    if (got != start) { append = false; Core.Log("서버가 다른 범위를 줌 (" + got + ") — 처음부터"); }
                }
                if (start > 0 && !append)
                {
                    if (resp.StatusCode == HttpStatusCode.PartialContent) throw new IOException("서버가 엉뚱한 범위를 줌 — 처음부터 다시");
                    Core.Log("서버가 이어 받기를 안 받아 줌 — 처음부터");
                    start = 0;
                }
                long total = size > 0 ? size : (resp.ContentLength > 0 ? start + resp.ContentLength : 0);
                using (var dst = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    long done = start, last = start;
                    var buf = new byte[81920];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        done += n;
                        if (size > 0 && done > size) throw new IOException(TooBigText);
                        if (progress != null && (done - last > 512 * 1024 || done == total))
                        {
                            progress(done, total);
                            last = done;
                        }
                    }
                    dst.Flush(true);
                    if (resp.ContentLength > 0 && done - start < resp.ContentLength)
                        throw new IOException("받다가 끊김 (" + Core.Mb(done) + " / " + Core.Mb(total) + ")");
                }
            }
        }

        /// <summary>"bytes 100-199/200" → 100. 못 읽으면 -1.</summary>
        public static long ContentRangeStart(string h)
        {
            if (string.IsNullOrEmpty(h)) return -1;
            var m = System.Text.RegularExpressions.Regex.Match(h, @"bytes\s+(\d+)-");
            long v;
            return m.Success && long.TryParse(m.Groups[1].Value, out v) ? v : -1;
        }

        public static bool Matches(string file, long size, string sha256)
        {
            var fi = new FileInfo(file);
            if (!fi.Exists) return false;
            if (size > 0 && fi.Length != size) return false;
            if (!string.IsNullOrEmpty(sha256) && Core.Sha256Of(file) != sha256.ToLowerInvariant()) return false;
            return true;
        }
    }
}
