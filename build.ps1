# 코어닷 관리센터 빌드 → dist\CoreDotSetup.exe
#   powershell -ExecutionPolicy Bypass -File build.ps1
# 필요한 것: 윈도우 기본 .NET Framework 4 (csc.exe) — 따로 설치할 것 없음
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe 를 찾지 못했습니다 (.NET Framework 4 필요)' }
New-Item -ItemType Directory -Force $dist | Out-Null

$out = Join-Path $dist 'CoreDotSetup.exe'
# 빌드 시각 — 컴파일하는 동안만 src\BuildInfo.cs 를 두고 끝나면 지운다 (git · 테스트 빌드에 섞이지 않게). 창 위 'v1.0.0 · 12-17 21:30',
# summary.json 의 manager_build. 빌드 시각은 dist\CoreDotSetup.build.txt 에도 적는다 (publish-manager.ps1 이 읽음)
# (같은 판 번호의 수정판도 SHA-256 이 달라지고, 어느 빌드인지 화면에서 바로 보이게 — src\BuildStamp.cs)
$build = Get-Date -Format 'yyyy-MM-dd HH:mm'
$stamp = "// build.ps1 이 만든 파일 — 고치지 말 것 (git 에 안 올림)`r`nnamespace CoreDot`r`n{`r`n    static partial class BuildInfo`r`n    {`r`n        static partial void Stamp(ref string build) { build = `"$build`"; }`r`n    }`r`n}`r`n"
$stampFile = Join-Path $src 'BuildInfo.cs'
$buildTxt = Join-Path $dist 'CoreDotSetup.build.txt'
Remove-Item -LiteralPath $buildTxt -ErrorAction SilentlyContinue
$refs = 'System.dll', 'System.Core.dll', 'Microsoft.CSharp.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Web.Extensions.dll', 'System.Management.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll' |
        ForEach-Object { "/r:$_" }
$files = Get-ChildItem $src -Filter *.cs | Where-Object { $_.Name -ne 'BuildInfo.cs' } | ForEach-Object { $_.FullName }
# 켤 때 화면 그림 (코어닷프린트와 같은 파일 — 색 · 모양 그대로) 을 exe 안에 넣는다 → 파일 하나 그대로
$res = Get-ChildItem (Join-Path $src 'assets\splash') -Filter *.png | ForEach-Object { "/resource:$($_.FullName),CoreDot.splash.$($_.Name)" }
if (@($res).Count -lt 2) { throw 'src\assets\splash 의 background.png · logo.png 가 없습니다' }
$cargs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
           "/win32manifest:$(Join-Path $src 'app.manifest')", "/out:$out") + $refs + $res + $files
[IO.File]::WriteAllText($stampFile, $stamp, (New-Object Text.UTF8Encoding $false))
try {
    & $csc @cargs ($stampFile)
    if ($LASTEXITCODE -ne 0) { throw '컴파일 실패' }
}
finally { Remove-Item -LiteralPath $stampFile -ErrorAction SilentlyContinue }
[IO.File]::WriteAllText($buildTxt, $build, (New-Object Text.UTF8Encoding $false))
# 코드서명 — 인증서(CODESIGN_PFX · CODESIGN_THUMBPRINT)가 있을 때만, 없으면 건너뜀 (tools\sign.ps1)
. (Join-Path $root 'tools\sign.ps1')
$signed = Invoke-CodeSign $out
$ver = [regex]::Match((Get-Content (Join-Path $src 'Program.cs') -Raw -Encoding UTF8), 'Version = "([^"]+)"').Groups[1].Value
Write-Host ("완료: {0}  ({1:N0} KB, 관리센터 {2} · 빌드 {4}{3})" -f $out, ((Get-Item $out).Length / 1KB), $ver, $(if ($signed) { ', 서명됨' } else { ', 서명 없음' }), $build)
