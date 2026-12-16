// 코드서명 (Authenticode) — 지금은 인증서가 없어 서명하지 않는다. 언젠가 서명한 판이 나가면 그때부터는 서명이 유지되게:
// 지금 돌고 있는 관리센터가 서명되어 있으면, 스스로 업데이트할 새 판도 '유효한 서명 + 같은 서명자(인증서 주체 DN)' 여야 바꾼다.
// (catalog.json 의 SHA256 은 GitHub 저장소를 믿는 것 — 서명은 저장소가 털려도 우리 인증서 없이는 관리센터를 못 바꾸게 하는 둘째 자물쇠.)
// 서명자 비교는 인증서 지문이 아니라 주체 DN 전체 — 인증서를 갱신하면 지문은 바뀌지만 주체는 같다. 공인 CA 가 같은 주체로 남에게
// 내주지는 않는다. 서명 안 된 관리센터(지금 판)는 무엇이든 받는다 (예전과 같음).
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace CoreDot
{
    public class SignerInfo
    {
        public bool Signed;     // 서명이 붙어 있음
        public bool Valid;      // WinVerifyTrust 통과 (믿는 루트까지 · 파일이 안 바뀜)
        public string Subject, Thumbprint;
        public override string ToString()
        {
            return !Signed ? "서명 없음" : (Valid ? "" : "(유효하지 않음) ") + Subject + " [" + Thumbprint + "]";
        }
    }

    public static class Signing
    {
        public static SignerInfo Read(string file)
        {
            var s = new SignerInfo();
            try
            {
                var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
                s.Signed = true;
                s.Subject = c.Subject;
                s.Thumbprint = c.Thumbprint;
            }
            catch { return s; }   // 서명 없음
            s.Valid = Verify(file) == 0;
            return s;
        }

        /// <summary>바꿔도 되나. 안 되면 이유 글, 되면 null. current 가 서명 없으면 늘 null (지금처럼).</summary>
        public static string Refuse(SignerInfo current, SignerInfo next)
        {
            if (current == null || !current.Signed) return null;
            if (next == null || !next.Signed) return "새 관리센터에 코드서명이 없습니다 (지금 판은 서명됨) — 바꾸지 않습니다";
            if (!next.Valid) return "새 관리센터의 코드서명이 유효하지 않습니다 — 바꾸지 않습니다";
            if (!string.Equals(Normalize(current.Subject), Normalize(next.Subject), StringComparison.OrdinalIgnoreCase))
                return "새 관리센터의 서명자가 다릅니다 (" + next.Subject + ") — 바꾸지 않습니다";
            return null;
        }

        static string Normalize(string dn)
        {
            return (dn ?? "").Replace(", ", ",").Trim();
        }

        /// <summary>관리센터 스스로 업데이트 전에: 돌고 있는 exe 가 서명되어 있으면 새 파일도 같은 서명자여야 한다. 아니면 예외.</summary>
        public static void EnsureSameSigner(string runningExe, string newFile)
        {
            var cur = Read(runningExe);
            if (!cur.Signed) return;
            var nxt = Read(newFile);
            string why = Refuse(cur, nxt);
            Core.Log("서명 확인: 지금 " + cur + " · 새 판 " + nxt + (why == null ? " — 통과" : " — 거절"));
            if (why != null) throw new Exception(why);
        }

        // ---------------------------------------------------------------- WinVerifyTrust
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, IntPtr data);

        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        const uint WTD_UI_NONE = 2, WTD_REVOKE_NONE = 0, WTD_CHOICE_FILE = 1, WTD_STATEACTION_VERIFY = 1, WTD_STATEACTION_CLOSE = 2;
        const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;   // 인터넷이 없는 키오스크에서도 (폐기 목록을 받으러 가지 않음)

        /// <summary>0 이면 유효.</summary>
        public static int Verify(string file)
        {
            var fi = new WINTRUST_FILE_INFO();
            fi.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
            fi.pcwszFilePath = file;
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            IntPtr pData = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(fi, pFile, false);
                var wd = new WINTRUST_DATA();
                wd.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
                wd.dwUIChoice = WTD_UI_NONE;
                wd.fdwRevocationChecks = WTD_REVOKE_NONE;
                wd.dwUnionChoice = WTD_CHOICE_FILE;
                wd.pFile = pFile;
                wd.dwStateAction = WTD_STATEACTION_VERIFY;
                wd.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;
                pData = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_DATA)));
                Marshal.StructureToPtr(wd, pData, false);
                int r = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);
                wd = (WINTRUST_DATA)Marshal.PtrToStructure(pData, typeof(WINTRUST_DATA));
                wd.dwStateAction = WTD_STATEACTION_CLOSE;
                Marshal.StructureToPtr(wd, pData, true);
                WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, pData);
                return r;
            }
            finally
            {
                Marshal.DestroyStructure(pFile, typeof(WINTRUST_FILE_INFO));
                Marshal.FreeHGlobal(pFile);
                if (pData != IntPtr.Zero) Marshal.FreeHGlobal(pData);
            }
        }
    }
}
