// 사용자도 쓸 수 있는 폴더(ProgramData\CoreDot\requests · prefs)를 관리자 · SYSTEM 이 다룰 때의 안전 장치.
//
// 사용자는 그 폴더를 비운 뒤 정션(다른 폴더로 가는 연결)으로 바꾸거나, 안에 링크 파일을 둘 수 있다. 그러면 SYSTEM 이
// 그 이름으로 읽고 · 지우고 · 쓰는 것이 엉뚱한 곳(예: C:\Windows)에서 일어난다. 그래서:
//  - 폴더: 연결(reparse point)이 아니고, 실제 위치(GetFinalPathNameByHandle)가 ProgramData\CoreDot 바로 아래인지 본다
//  - 파일: 연결을 따라가지 않고 열어(FILE_FLAG_OPEN_REPARSE_POINT) 손잡이로 확인 — 연결 · 하드 링크(링크 수 > 1)는 거절,
//          실제 위치가 그 폴더인지 본 뒤 같은 손잡이로 읽고 지운다 (확인과 지우기 사이에 바꿔치기 못 하게)
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CoreDot
{
    public static class SafePath
    {
        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, DELETE = 0x00010000, FILE_READ_ATTRIBUTES = 0x80;
        const uint SHARE_ALL = 7, OPEN_EXISTING = 3, CREATE_NEW = 1;
        const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000, FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400, FILE_ATTRIBUTE_DIRECTORY = 0x10;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder buf, uint len, uint flags);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]   // FILETIME 은 4바이트 맞춤 — long 그대로면 뒤 칸이 밀린다
        struct BY_HANDLE_FILE_INFORMATION
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out BY_HANDLE_FILE_INFORMATION info);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, ref byte deleteFile, uint size);
        const int FileDispositionInfo = 4;

        /// <summary>그 경로 자체가 연결(정션 · 심볼릭 링크 등)인가. 없으면 false.</summary>
        public static bool IsReparse(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return false; }
        }

        /// <summary>'\\?\C:\…' · '\\?\UNC\…' 를 보통 경로로, 끝의 \ 없이.</summary>
        public static string Normalize(string p)
        {
            if (p == null) return null;
            if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p.Substring(8);
            else if (p.StartsWith(@"\\?\")) p = p.Substring(4);
            return p.TrimEnd('\\');
        }

        static string Final(SafeFileHandle h)
        {
            var sb = new StringBuilder(1024);
            uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
            if (n == 0 || n >= sb.Capacity) throw new Win32Exception(Marshal.GetLastWin32Error());
            return Normalize(sb.ToString());
        }

        /// <summary>폴더의 실제 위치 (연결을 따라간 끝).</summary>
        public static string FinalDir(string dir)
        {
            using (var h = CreateFileW(dir, FILE_READ_ATTRIBUTES, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                return Final(h);
            }
        }

        /// <summary>parent 바로 아래의 폴더 child 가 연결이 아니고 실제로도 parent 아래에 있으면 그 실제 위치, 아니면 null (이유는 로그).
        /// parent(ProgramData\CoreDot)는 관리자만 쓸 수 있으므로 믿는다 — ProgramData 를 다른 드라이브로 옮긴 PC 도 되게 parent 의 실제
        /// 위치를 기준으로 비교한다.</summary>
        public static string TrustedChildDir(string parent, string child)
        {
            try
            {
                if (!Directory.Exists(child)) { Core.Log("폴더 없음: " + child); return null; }
                if (IsReparse(child)) { Core.Log("[보안] 폴더가 연결(정션 등)이라 쓰지 않음: " + child); return null; }
                string want = FinalDir(parent) + "\\" + Path.GetFileName(child.TrimEnd('\\'));
                string got = FinalDir(child);
                if (!string.Equals(want, got, StringComparison.OrdinalIgnoreCase)) { Core.Log("[보안] 폴더의 실제 위치가 다름: " + child + " → " + got); return null; }
                return got;
            }
            catch (Exception e) { Core.Log("[보안] 폴더 확인 실패 " + child + ": " + e.Message); return null; }
        }

        /// <summary>요청 파일을 연결을 따라가지 않고 열어, 실제로 dirFinal 안에 있고 보통 파일이면(연결 · 하드 링크 아님, 64KB 이하)
        /// 내용을 읽고 같은 손잡이로 지운다. 거절하면 null — dirFinal 안의 이름이면 그 이름(링크)만 지워 다시 읽지 않게 하고,
        /// 다른 곳이면 지우지 않고 한 번만 로그.</summary>
        public static string ReadAndDelete(string file, string dirFinal)
        {
            using (var h = CreateFileW(file, GENERIC_READ | DELETE, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid) { LogOnce(file, "[보안] 요청 파일을 안전하게 열 수 없어 건너뜀 (" + Marshal.GetLastWin32Error() + "): " + file); return null; }
                // 먼저 실제 위치 — 이 폴더 안이 아니면 지우지도 않는다 (다른 곳의 파일일 수 있다)
                string fin = Final(h);
                if (!string.Equals(Path.GetDirectoryName(fin), dirFinal, StringComparison.OrdinalIgnoreCase)) { LogOnce(file, "[보안] 요청 파일의 실제 위치가 다름 — 건너뜀: " + fin); return null; }
                // 여기부터는 이 폴더 안의 이름 — 거절하는 것도 그 이름(링크)만 지워 다시 읽지 않게 한다 (대상은 그대로)
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(h, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
                string why = null;
                if ((info.Attributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0) why = "연결 · 폴더";
                else if (info.Links != 1) why = "하드 링크(" + info.Links + ")";
                else if (info.SizeHigh != 0 || info.SizeLow > MaxRequest) why = "너무 큼 (" + info.SizeLow + ")";
                string text = null;
                if (why == null)
                {
                    // 크기는 열린 뒤에도 바뀔 수 있다 — 실제로 읽는 양도 MaxRequest + 1 까지만
                    var buf = new byte[MaxRequest + 1];
                    int n = 0, k;
                    using (var fs = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Read))
                        while (n < buf.Length && (k = fs.Read(buf, n, buf.Length - n)) > 0) n += k;
                    if (n > MaxRequest) why = "너무 큼 (읽는 중 " + n + "+)";
                    else text = new UTF8Encoding(false).GetString(buf, 0, n).TrimStart('\uFEFF');
                }
                MarkDelete(h, file);
                if (why != null) { Core.Log("[보안] 요청 파일 거절하고 지움 (" + why + "): " + file); return null; }
                return text;
            }
        }

        const int MaxRequest = 64 * 1024;
        static readonly System.Collections.Generic.HashSet<string> logged = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void LogOnce(string key, string msg)
        {
            lock (logged) { if (!logged.Add(key)) return; }
            Core.Log(msg);
        }

        /// <summary>사용자 폴더 정리 (권한을 걸기 전에): 하위 폴더 · 연결 파일 · 하드 링크 이름을 지운다 — 권한 바꾸기가 그 너머의
        /// 파일로 번지지 않게. 지우는 것은 그 이름(링크)뿐이고 대상 파일은 그대로다.</summary>
        public static void CleanUserDir(string dir)
        {
            if (!Directory.Exists(dir) || IsReparse(dir)) return;
            string dirFinal = FinalDir(dir);
            foreach (var d in Directory.GetDirectories(dir))
            {
                // 재귀로 지우지 않는다 (지우는 사이에 안의 폴더가 연결로 바뀌면 따라 들어갈 수 있다). 비-재귀 RemoveDirectory 는 연결이면
                // 연결만 지우고, 보통 폴더는 비어 있을 때만 지운다 — 비어 있지 않으면 남기고 로그 (권한은 NP 라 그 안으로 번지지 않는다)
                try { Directory.Delete(d, false); Core.Log("[보안] 사용자 폴더 안의 " + (IsReparse(d) ? "연결" : "빈 폴더") + " 지움: " + d); }
                catch (Exception e) { Core.Log("[보안] 사용자 폴더 안의 폴더를 지우지 않고 둠 " + d + ": " + e.Message); }
            }
            foreach (var f in Directory.GetFiles(dir))
            {
                try
                {
                    using (var h = CreateFileW(f, DELETE | FILE_READ_ATTRIBUTES, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
                    {
                        if (h.IsInvalid) continue;
                        BY_HANDLE_FILE_INFORMATION info;
                        if (!GetFileInformationByHandle(h, out info)) continue;
                        if ((info.Attributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0 && info.Links == 1) continue;
                        if (!string.Equals(Path.GetDirectoryName(Final(h)), dirFinal, StringComparison.OrdinalIgnoreCase)) continue;
                        MarkDelete(h, f);
                        Core.Log("[보안] 사용자 폴더 안의 링크 지움 (대상은 그대로): " + f);
                    }
                }
                catch (Exception e) { Core.Log("[보안] 파일 확인 실패 " + f + ": " + e.Message); }
            }
        }

        /// <summary>root\rel\name 을 연결을 따라가지 않고 지운다. root 부터 rel 의 폴더마다 연결이 아니어야 하고, 파일은 연결 · 하드 링크가
        /// 아니며 실제 위치가 root 의 실제 위치 아래여야 한다 — 그때만 같은 손잡이로 지운다.
        /// 돌려주는 것: "deleted" · "missing"(없음) · 거절 이유.</summary>
        public static string DeleteFileUnder(string root, string rel, string name)
        {
            if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name) return "이름이 이상함";
            if (!Directory.Exists(root)) return "missing";
            if (IsReparse(root)) return "뿌리 폴더가 연결";
            string cur = root;
            foreach (var part in (rel ?? "").Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == "." || part == "..") return "경로가 이상함";
                cur = Path.Combine(cur, part);
                if (!Directory.Exists(cur)) return "missing";
                if (IsReparse(cur)) return "폴더가 연결: " + cur;
            }
            string file = Path.Combine(cur, name);
            if (!File.Exists(file) && !IsReparse(file)) return "missing";
            string rootFinal = FinalDir(root);
            using (var h = CreateFileW(file, DELETE | FILE_READ_ATTRIBUTES, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 2 || err == 3) return "missing";
                    throw new Win32Exception(err);
                }
                BY_HANDLE_FILE_INFORMATION info;
                if (!GetFileInformationByHandle(h, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if ((info.Attributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0) return "파일이 연결 · 폴더";
                if (info.Links != 1) return "하드 링크 (" + info.Links + ")";
                string fin = Final(h);
                // 기대하는 바로 그 경로여야 한다 (뿌리 아래 어딘가가 아니라) — 뿌리의 실제 위치 + 확인한 상대 경로 + 이름
                string want = rootFinal + (string.IsNullOrEmpty(rel) ? "" : "\\" + rel.Trim('\\')) + "\\" + name;
                if (!string.Equals(fin, want, StringComparison.OrdinalIgnoreCase)) return "실제 위치가 다름: " + fin;
                byte yes = 1;
                if (!SetFileInformationByHandle(h, FileDispositionInfo, ref yes, 1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                return "deleted";
            }
        }

        static void MarkDelete(SafeFileHandle h, string file)
        {
            byte yes = 1;
            if (!SetFileInformationByHandle(h, FileDispositionInfo, ref yes, 1)) Core.Log("요청 파일 지우기 실패 " + file + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        /// <summary>새 파일을 만들어 쓴다 — 이미 있으면(누가 미리 둔 링크 포함) 실패. 만든 파일의 실제 위치가 dirFinal 이 아니면
        /// 내용을 쓰기 전에 지우고 실패.</summary>
        public static void CreateNewChecked(string file, string dirFinal, string text)
        {
            using (var h = CreateFileW(file, GENERIC_WRITE | DELETE, 0, IntPtr.Zero, CREATE_NEW, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                string fin = Final(h);
                if (!string.Equals(Path.GetDirectoryName(fin), dirFinal, StringComparison.OrdinalIgnoreCase))
                {
                    MarkDelete(h, fin);
                    throw new Exception("[보안] 만든 파일의 실제 위치가 다름: " + fin);
                }
                using (var fs = new FileStream(new SafeFileHandle(h.DangerousGetHandle(), false), FileAccess.Write))
                {
                    var b = new UTF8Encoding(true).GetBytes(text);
                    fs.Write(b, 0, b.Length);
                }
            }
        }
    }
}
