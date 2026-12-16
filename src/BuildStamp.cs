// 빌드 시각 — build.ps1 이 컴파일하는 동안만 src\BuildInfo.cs 를 만들어 Stamp 를 채우고 끝나면 지운다 (dist\CoreDotSetup.build.txt 에도 적음).
// 그 파일이 없으면 (테스트 · 손으로 csc) Stamp 가 없는 것으로 컴파일되어 Build = "" — 소스만으로도 컴파일된다.
// 같은 판 번호로 다시 낸 수정판을 구별하는 데 쓴다 (창 위 'v1.0.0 · 12-17 21:30', summary.json 의 manager_build,
// catalog.json 의 manager.build — 목록의 빌드가 이 PC 의 것보다 앞이면 '수정판' 으로 내려 깔지 않는다)
namespace CoreDot
{
    static partial class BuildInfo
    {
        static partial void Stamp(ref string build);

        /// <summary>'YYYY-MM-DD HH:MM' (빌드한 PC 의 시각). 모르면 ""</summary>
        public static string Build
        {
            get
            {
                string b = "";
                Stamp(ref b);
                return b ?? "";
            }
        }

        /// <summary>'12-17 21:30' — 판 번호 옆에 짧게. 모르면 ""</summary>
        public static string Short
        {
            get
            {
                string b = Build;
                return b.Length >= 16 ? b.Substring(5, 11) : b;
            }
        }
    }
}
