# 코드서명 (Authenticode) — 인증서가 있을 때만. 없으면 건너뛰고 알린다 (지금은 인증서가 없다 — 사지도 만들지도 않는다).
#   build.ps1 이 빌드 뒤에 부른다:  . tools\sign.ps1;  Invoke-CodeSign dist\CoreDotSetup.exe
# 인증서 (둘 중 하나):
#   $env:CODESIGN_PFX       = 'C:\keys\coredot.pfx'      PFX 파일 (+ $env:CODESIGN_PASSWORD)
#   $env:CODESIGN_THUMBPRINT = 'AB12…'                    인증서 저장소(CurrentUser\My 또는 LocalMachine\My)의 지문
#                                                          — EV · 하드웨어 토큰 인증서는 이쪽
# 타임스탬프 (RFC 3161, 인증서가 만료돼도 서명이 유효하게): $env:CODESIGN_TIMESTAMP_URL (기본 http://timestamp.digicert.com)
# signtool: $env:SIGNTOOL 또는 PATH 또는 Windows SDK (Windows Kits\10\bin\<판>\x64\signtool.exe)
#
# 한 번 서명한 판을 내면 그 뒤로는 계속 서명해야 한다 — 서명된 관리센터는 서명 없는 · 서명자가 다른 새 판으로 스스로
# 바꾸지 않는다 (src\Signing.cs). publish-manager.ps1 이 catalog.json 의 manager.signed 로 이것을 지킨다.

function Find-SignTool {
    if ($env:SIGNTOOL -and (Test-Path $env:SIGNTOOL)) { return $env:SIGNTOOL }
    $c = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path $kits) {
        $found = Get-ChildItem $kits -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^\d+\.' } |
            Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' } | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($found) { return $found }
        $old = Join-Path $kits 'x64\signtool.exe'
        if (Test-Path $old) { return $old }
    }
    return $null
}

# 서명할 인증서가 있나 — 없으면 이유 글, 있으면 signtool 인자 (서명 대상 · 타임스탬프 빼고)
function Get-SignArgs {
    if ($env:CODESIGN_PFX) {
        if (-not (Test-Path $env:CODESIGN_PFX)) { return @{ Error = "CODESIGN_PFX 파일이 없습니다: $env:CODESIGN_PFX" } }
        $a = @('/f', $env:CODESIGN_PFX)
        if ($env:CODESIGN_PASSWORD) { $a += @('/p', $env:CODESIGN_PASSWORD) }
        return @{ Args = $a; What = "PFX $(Split-Path $env:CODESIGN_PFX -Leaf)" }
    }
    if ($env:CODESIGN_THUMBPRINT) {
        $tp = ($env:CODESIGN_THUMBPRINT -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
        foreach ($store in 'CurrentUser', 'LocalMachine') {
            $cert = Get-ChildItem "Cert:\$store\My" -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $tp } | Select-Object -First 1
            if ($cert) {
                $a = @('/sha1', $tp, '/s', 'My')
                if ($store -eq 'LocalMachine') { $a += '/sm' }
                return @{ Args = $a; What = "저장소 $store\My · $($cert.Subject)" }
            }
        }
        return @{ Error = "지문 $tp 인 인증서가 저장소(CurrentUser\My · LocalMachine\My)에 없습니다" }
    }
    return @{ Skip = '인증서 없음 (CODESIGN_PFX 또는 CODESIGN_THUMBPRINT 를 정하면 서명)' }
}

# 서명했으면 $true, 건너뛰었으면 $false. 인증서를 정했는데 못 찾거나 서명이 실패하면 멈춘다 (서명 없는 판이 나가지 않게).
function Invoke-CodeSign([string]$Path) {
    $s = Get-SignArgs
    if ($s.Error) { throw "코드서명 설정이 잘못되었습니다: $($s.Error)" }   # 정했는데 못 쓰면 서명 없는 판이 나가지 않게 멈춤
    if ($s.Skip) { Write-Host "코드서명 건너뜀: $($s.Skip)" -ForegroundColor Yellow; return $false }
    $tool = Find-SignTool
    if (-not $tool) { throw "인증서는 있는데 signtool.exe 를 찾지 못했습니다 — Windows SDK 를 깔거나 `$env:SIGNTOOL 을 정하세요" }
    $ts = if ($env:CODESIGN_TIMESTAMP_URL) { $env:CODESIGN_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }
    $desc = '코어닷 관리센터'
    Write-Host "코드서명: $($s.What) · 타임스탬프 $ts"
    & $tool sign /fd SHA256 /td SHA256 /tr $ts /d $desc @($s.Args) $Path
    if ($LASTEXITCODE -ne 0) { throw "코드서명 실패 (signtool 코드 $LASTEXITCODE)" }
    & $tool verify /pa /q $Path
    if ($LASTEXITCODE -ne 0) { throw "서명 확인 실패 (signtool verify 코드 $LASTEXITCODE)" }
    $sig = Get-AuthenticodeSignature $Path
    Write-Host "서명됨: $($sig.SignerCertificate.Subject) · 타임스탬프 $($sig.TimeStamperCertificate.Subject)"
    return $true
}
