# 관리센터 판 내기: 빌드 → Releases 'v<판>' 에 CoreDotSetup.exe · 정리.ps1 올리기 → 올린 파일의 SHA-256 확인 → catalog.json 의 manager 갱신
#
#   새 판:   src\Program.cs 의 Version 을 올린 뒤
#            powershell -ExecutionPolicy Bypass -File tools\publish-manager.ps1 -Notes "바뀐 점"
#            → 새 릴리스 v<판> (--latest)
#   수정판:  판 번호는 그대로 두고 (작은 고침을 같은 판으로 다시 낼 때)
#            powershell -ExecutionPolicy Bypass -File tools\publish-manager.ps1 -Patch -Notes "고친 점"
#            → 있는 릴리스 v<판> 의 CoreDotSetup.exe 를 바꿔 올리고 (--clobber) 본문 끝에 '수정판 <때> (빌드 <빌드>): <고친 점>' 을 붙인다.
#              catalog.json 은 sha256 · size · build 만 바뀐다 — 깔린 관리센터는 같은 판이라도 파일이 다르면 '수정판' 으로 스스로 바꾼다
#   그 다음 catalog.json 을 직접 커밋 · 푸시 (이 스크립트는 git 을 건드리지 않는다)
#
# 정리.ps1 (예전 설치 정리)은 이름에 한글이 있어 GitHub 가 파일 이름을 바꾸므로 'CoreDotCleanup.ps1' 로 올린다 (화면 이름 '정리.ps1').
param([string]$Notes = '', [switch]$Patch)
$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 은 바깥 프로그램(gh · git) 출력을 코드 페이지 949 로 읽어 한글이 깨진다 — UTF-8 로 (lib.ps1 에서도)
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { }
$OutputEncoding = New-Object Text.UTF8Encoding $false
. (Join-Path $PSScriptRoot 'lib.ps1')

$cleanupSrc = Join-Path $Root 'tools\정리.ps1'
$cleanupName = 'CoreDotCleanup.ps1'
if (-not (Test-Path $cleanupSrc)) { throw "tools\정리.ps1 이 없습니다" }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
$program = [IO.File]::ReadAllText((Join-Path $Root 'src\Program.cs'), [Text.Encoding]::UTF8)
$ver = [regex]::Match($program, 'Version = "([^"]+)"').Groups[1].Value
$series = [int][regex]::Match($program, 'Series = (\d+);').Groups[1].Value
$build = [regex]::Match([IO.File]::ReadAllText((Join-Path $Root 'src\BuildInfo.cs'), [Text.Encoding]::UTF8), 'build = "([^"]+)"').Groups[1].Value
if (-not $ver -or -not $series -or -not $build) { throw "판 · 묶음 · 빌드 시각을 읽지 못했습니다 ($ver / $series / $build)" }
$tag = "v$ver"
$exe = Join-Path $Root 'dist\CoreDotSetup.exe'
$exeSha = Get-Sha256 $exe
$cleanupSha = Get-Sha256 $cleanupSrc

# 한 번 서명한 판을 냈으면 그 뒤로도 서명해야 한다 — 서명된 관리센터는 서명 없는 · 서명자가 다른 새 판으로 바꾸지 않는다
# (src\Signing.cs). 그대로 올리면 모든 PC 가 스스로 업데이트를 못 한다. 서명은 build.ps1 (tools\sign.ps1) 이 한다.
$sig = Get-AuthenticodeSignature $exe
$isSigned = $sig.Status -eq 'Valid'
$prev = Read-Catalog
$prevSigned = ($prev.manager.PSObject.Properties.Name -contains 'signed') -and $prev.manager.signed
if ($prevSigned -and -not $isSigned) {
    throw "지금 catalog.json 의 관리센터는 서명된 판인데 이번 빌드는 서명이 없습니다 ($($sig.Status)) — CODESIGN_PFX 또는 CODESIGN_THUMBPRINT 를 정하고 다시 빌드하세요"
}
if ($prevSigned -and $isSigned -and $prev.manager.PSObject.Properties.Name -contains 'signer' -and $prev.manager.signer -ne $sig.SignerCertificate.Subject) {
    throw "서명자가 바뀌었습니다 ($($prev.manager.signer) → $($sig.SignerCertificate.Subject)) — 설치된 관리센터가 새 판을 거절합니다"
}

function Write-NotesFile([string]$text) {
    $f = [IO.Path]::GetTempFileName()
    [IO.File]::WriteAllText($f, $text, (New-Object Text.UTF8Encoding $false))
    $f
}

$exeAsset = "$exe#CoreDotSetup.exe"
$cleanupTmp = Join-Path ([IO.Path]::GetTempPath()) $cleanupName
Copy-Item -LiteralPath $cleanupSrc -Destination $cleanupTmp -Force
$cleanupAsset = "$cleanupTmp#정리.ps1 (예전 설치 정리)"
$stamp = Get-Date -Format 'yyyy-MM-dd HH:mm'

if ($Patch) {
    # 수정판은 이번 번호 묶음으로 이미 낸 그 판에만 — 옛 번호(1.0.0~1.0.7) 릴리스에 덮어쓰지 않게 catalog.json 으로 확인
    $prevSeries = if ($prev.manager.PSObject.Properties.Name -contains 'series') { [int]$prev.manager.series } else { 1 }
    if ($prev.manager.version -ne $ver -or $prevSeries -ne $series -or $prev.manager.url -notlike "*/download/$tag/*") {
        throw "-Patch 는 catalog.json 에 이미 $ver (묶음 $series, $tag) 로 낸 판에만 씁니다 — 지금 catalog.json: $($prev.manager.version) (묶음 $prevSeries) $($prev.manager.url). 먼저 -Patch 없이 내세요"
    }
    if (-not (Test-Release $tag)) { throw "릴리스 $tag 가 없습니다 — -Patch 없이 먼저 내세요" }
    if ($prev.manager.sha256 -eq $exeSha) { throw '이미 같은 파일입니다 (catalog.json 의 SHA-256 과 같음)' }
    $cur = ((gh release view $tag -R $Repo --json assets) -join "`n" | ConvertFrom-Json).assets | Where-Object { $_.name -eq 'CoreDotSetup.exe' } | Select-Object -First 1
    if ($cur -and "$($cur.digest)" -eq "sha256:$exeSha") { throw '이미 같은 파일입니다 (릴리스의 CoreDotSetup.exe 와 SHA-256 같음)' }
    $src = Get-SourceRev
    gh release upload $tag $exeAsset $cleanupAsset -R $Repo --clobber
    if ($LASTEXITCODE -ne 0) { throw '올리기 실패' }
    $body = Get-ReleaseBody $tag
    $line = "수정판 $stamp (빌드 $build · 소스 $src): $(if ($Notes) { $Notes } else { '작은 고침' })"
    $nf = Write-NotesFile ($body.TrimEnd() + "`n- " + $line + "`n")
    try { gh release edit $tag -R $Repo --notes-file $nf } finally { Remove-Item $nf -ErrorAction SilentlyContinue }
    if ($LASTEXITCODE -ne 0) { throw '릴리스 본문 고치기 실패' }
} else {
    if (Test-Release $tag) {
        throw "릴리스 $tag 가 이미 있습니다 — 같은 판을 다시 내려면 -Patch, 새 판이면 src\Program.cs 의 Version 을 올리세요 (옛 번호 릴리스라면 GitHub 에서 먼저 지우세요)"
    }
    if (-not $Notes) { $Notes = "코어닷 관리센터 $ver" }
    $nf = Write-NotesFile ("$Notes`n`n빌드 $build`n")
    try { gh release create $tag $exeAsset $cleanupAsset -R $Repo --title "코어닷 관리센터 $ver" --notes-file $nf --latest }
    finally { Remove-Item $nf -ErrorAction SilentlyContinue }
    if ($LASTEXITCODE -ne 0) { throw '올리기 실패' }
}
Remove-Item $cleanupTmp -ErrorAction SilentlyContinue

# 올라간 파일이 정말 이 파일인지 — GitHub 가 계산한 SHA-256 (asset digest) 와 견준다 (몇 초 늦게 채워질 수 있어 잠깐 기다림)
function Test-Assets {
    $j = (gh release view $tag -R $Repo --json assets) -join "`n" | ConvertFrom-Json
    $want = @{ 'CoreDotSetup.exe' = $exeSha; $cleanupName = $cleanupSha }
    $bad = @()
    foreach ($n in $want.Keys) {
        $a = $j.assets | Where-Object { $_.name -eq $n } | Select-Object -First 1
        if (-not $a) { $bad += "$n 없음"; continue }
        if ("$($a.digest)" -ne "sha256:$($want[$n])") { $bad += "$n digest '$($a.digest)' ≠ sha256:$($want[$n])" }
    }
    $bad
}
$bad = @()
for ($i = 0; $i -lt 6; $i++) {
    $bad = @(Test-Assets)
    if ($bad.Count -eq 0) { break }
    Start-Sleep -Seconds 5
}
if ($bad.Count -gt 0) { throw ("올린 파일 확인 실패 — catalog.json 은 바꾸지 않았습니다:`n  " + ($bad -join "`n  ")) }
Write-Host "올린 파일 확인: CoreDotSetup.exe $exeSha · $cleanupName $cleanupSha"

$cat = Read-Catalog
$cat.manager.version = $ver
$cat.manager.url = "https://github.com/$Repo/releases/download/$tag/CoreDotSetup.exe"
$cat.manager.sha256 = $exeSha
$cat.manager.size = (Get-Item $exe).Length
# 번호 묶음 (2 = 2026-12-17 에 1.0.0 부터 새로 셈) · 빌드 시각 — 관리센터가 옛 번호 목록을 무시하고, 더 옛 수정판으로 내리지 않게 (Catalog.ManagerUpdate)
$cat.manager | Add-Member -NotePropertyName series -NotePropertyValue $series -Force
$cat.manager | Add-Member -NotePropertyName build -NotePropertyValue $build -Force
# 서명 여부 (관리센터는 읽지 않음 — 다음 publish 때 위의 확인용)
$cat.manager | Add-Member -NotePropertyName signed -NotePropertyValue $isSigned -Force
if ($isSigned) { $cat.manager | Add-Member -NotePropertyName signer -NotePropertyValue $sig.SignerCertificate.Subject -Force }
Save-Catalog $cat
$what = if ($Patch) { "관리센터 $ver 수정판 (빌드 $build)" } else { "관리센터 $ver (빌드 $build)" }
Write-Host "$what 을 올렸습니다 — 이제 catalog.json 을 커밋 · 푸시하세요 (이 스크립트는 푸시하지 않습니다)"
Write-Host "새 PC 설치용 주소: https://github.com/$Repo/releases/latest/download/CoreDotSetup.exe"
Write-Host "예전 설치 정리:   https://github.com/$Repo/releases/latest/download/$cleanupName"
