# USB(오프라인) 설치 꾸러미 만들기 → <Out>\CoreDotOffline\  (이동식 드라이브의 맨 위에 그대로 복사)
#   powershell -ExecutionPolicy Bypass -File tools\make-offline.ps1                    # GitHub main 의 catalog.json 기준, dist\CoreDotOffline
#   powershell -ExecutionPolicy Bypass -File tools\make-offline.ps1 -Out E:\ -Items idp-smart32,dotnet-desktop-9
#   -Catalog <파일>   GitHub 대신 이 catalog.json (예: 저장소의 것 — 아직 푸시 안 한 판이면 PC 가 '확인 안 됨' 으로 봄)
#   -NoPrinter        코어닷프린터 빼기
#
# 만드는 것 (관리센터 src\Offline.cs 가 읽는 모양):
#   CoreDotOffline\catalog.json                 쓴 목록 그대로 (바꾸지 않음 — PC 가 GitHub · 받아 둔 목록과 SHA256 으로 견준다)
#   CoreDotOffline\packages\<url 의 파일 이름>   드라이버 zip · 설치 exe — 저장소 packages\ 에 SHA256 이 맞는 것이 있으면 복사, 없으면 받음
#   CoreDotOffline\CoreDotSetup.exe             관리센터 (catalog 의 manager) — USB 에서 바로 실행하는 설치기
#   CoreDotOffline\CoreDotPrinter-<tag>.exe + printer.json {tag, sha256, size, file}
# 모든 파일은 catalog · GitHub 의 SHA256 과 맞는지 확인한다. 틀리면 멈춘다.
#
# 쓰는 법: 키오스크에 USB 를 꽂고 CoreDotOffline\CoreDotSetup.exe 실행 (또는 관리센터 [USB 에서 설치]) → 관리자 확인.
# 인터넷이 안 되면 그 PC 가 전에 받아 둔 목록과 같은 파일만 바로 쓰고, 나머지는 관리자에게 SHA256 을 보여 주고 묻는다.
param([string]$Out = '', [string]$Catalog = '', [string[]]$Items = @(), [switch]$NoPrinter)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib.ps1')
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'

if (-not $Out) { $Out = Join-Path $Root 'dist' }
$dir = Join-Path $Out 'CoreDotOffline'
$pkgDir = Join-Path $dir 'packages'
New-Item -ItemType Directory -Force $pkgDir | Out-Null
$Items = @($Items | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

if ($Catalog) { $json = [IO.File]::ReadAllText((Resolve-Path $Catalog), [Text.Encoding]::UTF8) }
else {
    $json = (Invoke-WebRequest -UseBasicParsing -Headers @{ 'Cache-Control' = 'no-cache' } "https://raw.githubusercontent.com/$Repo/main/catalog.json?t=$([DateTime]::UtcNow.Ticks)").Content
}
$cat = $json | ConvertFrom-Json
[IO.File]::WriteAllText((Join-Path $dir 'catalog.json'), $json, (New-Object Text.UTF8Encoding $false))

function Get-Verified([string]$url, [string]$sha, [long]$size, [string]$dest) {
    $sha = $sha.ToLowerInvariant()
    $name = Split-Path $dest -Leaf
    if ((Test-Path $dest) -and (Get-Sha256 $dest) -eq $sha) { Write-Host "  이미 있음: $name"; return }
    # 받거나 복사한 것은 .part 로 두고 확인한 뒤에만 제자리에 (틀리면 있던 파일은 그대로)
    $part = "$dest.part"
    $local = Join-Path $Root "packages\$name"
    if ((Test-Path $local) -and (Get-Sha256 $local) -eq $sha) { Copy-Item $local $part -Force; Write-Host "  복사: $name" }
    else {
        Write-Host ("  받는 중: {0} ({1:N1} MB)" -f $name, ($size / 1MB))
        Invoke-WebRequest -UseBasicParsing $url -OutFile $part
    }
    $got = Get-Sha256 $part
    if ($got -ne $sha) { Remove-Item $part -Force; throw "$name 의 SHA256 이 맞지 않습니다 ($got ≠ $sha)" }
    if ($size -gt 0 -and (Get-Item $part).Length -ne $size) { Remove-Item $part -Force; throw "$name 의 크기가 맞지 않습니다" }
    Move-Item $part $dest -Force
}

function Get-UrlName([string]$url) { [Uri]::UnescapeDataString(($url -split '[?#]')[0].Split('/')[-1]) }

foreach ($it in $cat.items) {
    if ($Items.Count -gt 0 -and $Items -notcontains $it.id) { continue }
    if (-not $it.url -or -not $it.sha256) { Write-Warning "$($it.id): url · sha256 없음 — 건너뜀"; continue }
    Write-Host "$($it.id) $($it.version)"
    Get-Verified $it.url $it.sha256 $it.size (Join-Path $pkgDir (Get-UrlName $it.url))
}

if ($cat.manager -and $cat.manager.url -and $cat.manager.sha256) {
    Write-Host "관리센터 $($cat.manager.version)"
    Get-Verified $cat.manager.url $cat.manager.sha256 $cat.manager.size (Join-Path $dir (Get-UrlName $cat.manager.url))
}

if (-not $NoPrinter) {
    $rel = Invoke-RestMethod -Headers @{ 'User-Agent' = 'CoreDotManager'; 'Accept' = 'application/vnd.github+json' } 'https://api.github.com/repos/CoreDotToday/coredot-printer-v2/releases/latest'
    $asset = $rel.assets | Where-Object { $_.name -like 'CoreDotPrinter*.exe' } | Select-Object -First 1
    if (-not $asset) { throw "코어닷프린터 최신 릴리스($($rel.tag_name))에 exe 가 없습니다" }
    if (-not ($asset.PSObject.Properties.Name -contains 'digest') -or $asset.digest -notlike 'sha256:*') { throw '코어닷프린터 릴리스 파일에 GitHub SHA256 digest 가 없습니다 — 확인할 수 없어 넣지 않음' }
    $psha = $asset.digest.Substring(7).ToLowerInvariant()
    $pfile = "CoreDotPrinter-$($rel.tag_name).exe"
    Write-Host "코어닷프린터 $($rel.tag_name)"
    Get-Verified $asset.browser_download_url $psha $asset.size (Join-Path $dir $pfile)
    $pj = [ordered]@{ tag = $rel.tag_name; sha256 = $psha; size = [long]$asset.size; file = $pfile }
    [IO.File]::WriteAllText((Join-Path $dir 'printer.json'), ($pj | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
}

$total = (Get-ChildItem $dir -Recurse -File | Measure-Object Length -Sum).Sum
Write-Host ("완료: {0}  ({1:N0} MB) — 이 폴더를 USB 의 맨 위에 복사하세요" -f $dir, ($total / 1MB))
