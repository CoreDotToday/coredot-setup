# 정리.ps1 (GitHub 릴리스에서는 CoreDotCleanup.ps1) — 예전에 깔린 코어닷프린트 · 중앙제어 · 코어닷 관리센터를 걷어 낸다
# (GitHub 에서 새로 설치하기 전에)
#
#   받은 CoreDotCleanup.ps1 을 오른쪽 클릭 → 'PowerShell 에서 실행'  (관리자 확인 창이 뜨면 [예])
#   (관리자가 아니면 관리자 창을 띄워 끝날 때까지 기다리고 그 끝 코드로 끝난다 — 관리자 확인을 [아니요] 하면 코드 1)
#   또는:  powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\Downloads\CoreDotCleanup.ps1"
#   미리 보기 (아무것도 안 지움):  ... CoreDotCleanup.ps1 -WhatIf
#
# 관리자가 아니면 스스로 관리자 창으로 다시 뜬다 — 그때 지금 사용자(키오스크 계정)의 LOCALAPPDATA · 사용자 폴더 · SID 를 넘겨,
# 다른 관리자 계정으로 확인해도 그 사용자의 자동 실행(HKU\<SID>) · 풀린 폴더 · 보낼 줄 · 바로 가기를 본다.
# 지울 것을 다 보여 준 뒤 [Y/N] 을 한 번 묻는다. 끝나면(잘 됐든 안 됐든) 엔터를 누를 때까지 창을 열어 둔다.
#
# 남기는 것 (건드리지 않음):
#   %LOCALAPPDATA%\CoreDotPrinter  — 설정 · 보낼 줄(outbox) · 날짜별 매수 · 로그 (판 번호 이름의 옛 풀린 폴더만 지움)
#   %LOCALAPPDATA%\CoreDotKiosk · %LOCALAPPDATA%\CoreDot (키오스크 설정 사용자 쪽 되돌리기 값)
#   C:\CoreDotPrinter\중앙제어\데이터 (그리고 중앙제어 · 중앙데이터 등 모든 데이터 폴더), C:\CoreDotPrinter\config.json
#   C:\ProgramData\CoreDot\kiosk-backup.json — 키오스크 설정 되돌리기 값. 관리센터 제거가 ProgramData\CoreDot 를 통째로 지우므로
#     제거 전에 챙겨 두었다가 제거 뒤 그 자리에 돌려놓는다 (폴더는 SYSTEM · 관리자만 쓰기로)
#   프린터 드라이버 전부
# 지우는 것:
#   코어닷 관리센터 — 그 프로그램의 제거 (제어판에 적힌 UninstallString · CoreDotManager.exe --uninstall). 취소 · 실패면 다른 것은 안 지우고 멈춤
#   코어닷프린트 · 중앙(central.exe) 프로그램 끄기 (exe 자리가 맞는 것만)
#   작업 스케줄러 \CoreDot\ (· 예전 \CoreDotPrinter\) 의 작업
#   C:\CoreDotPrinter\CoreDotPrinter.exe · .exe.bak · .prev.exe · .exe.download · version.txt
#   C:\CoreDotPrinter\중앙제어\central.exe · central.exe.json (· 예전 자리 C:\CoreDotPrinter\central.exe · central.exe.json)
#   자동 실행 (그 사용자의 HKU\<SID> · HKLM) 중 CoreDotPrinter.exe 를 가리키는 것
#   바탕 화면 · 시작 메뉴의 코어닷프린터 · 코어닷 관리센터 바로 가기
#   %LOCALAPPDATA%\CoreDotPrinter\<판 번호> 옛 풀린 폴더 (예: 2.10.16.0 — 점이 둘 이상인 숫자 이름만)
#
# 끝 코드: 0 = 정리함 · 지울 것 없음 · 미리 보기, 1 = 멈춤 · 실패 (하나라도)
# -AppDir · -DataDir · -ProgramDir · -ShortcutDirs · -NoSystem · -PlanOnly · -NoPause 는 시험용 (가짜 폴더로)
param(
    [switch]$WhatIf,
    [string]$LocalAppData = $env:LOCALAPPDATA,
    [string]$UserProfile = $env:USERPROFILE,
    [string]$UserSid = '',
    [string]$AppDir = 'C:\CoreDotPrinter',
    [string]$DataDir = '',
    [string]$ProgramDir = '',
    [string[]]$ShortcutDirs = $null,
    [switch]$NoSystem,     # 프로세스 · 관리센터 제거 · 작업 · 레지스트리 · 권한은 보지 않음 (시험)
    [switch]$PlanOnly,     # 계획만 개체로 내보내고 끝 (시험)
    [switch]$NoPause,      # 끝에 엔터를 기다리지 않음 (시험)
    [switch]$Elevated      # 스스로 관리자로 다시 뜬 것 (안에서만 씀)
)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { }
$OutputEncoding = New-Object Text.UTF8Encoding $false

$DownloadUrl = 'https://github.com/CoreDotToday/coredot-setup/releases/latest/download/CoreDotSetup.exe'
if (-not $DataDir) { $DataDir = Join-Path $env:ProgramData 'CoreDot' }
if (-not $ProgramDir) { $ProgramDir = Join-Path $env:ProgramFiles 'CoreDot' }
if (-not $UserSid) { try { $UserSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value } catch { } }
$PrinterExe = Join-Path $AppDir 'CoreDotPrinter.exe'
$CentralDir = Join-Path $AppDir '중앙제어'
$PrinterLocal = if ($LocalAppData) { Join-Path $LocalAppData 'CoreDotPrinter' } else { $null }
$KeepFiles = @('kiosk-backup.json')   # ProgramData\CoreDot 의 되돌리기 값 (Kiosk.cs BackupFile) — 관리센터 제거 전후로 지킨다
$UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\CoreDotManager'
$RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run'

function Full([string]$p) { [IO.Path]::GetFullPath($p).TrimEnd('\') }
function Under([string]$p, [string]$dir) {
    if (-not $p -or -not $dir) { return $false }
    $a = Full $p; $b = Full $dir
    $a.Equals($b, [StringComparison]::OrdinalIgnoreCase) -or $a.StartsWith($b + '\', [StringComparison]::OrdinalIgnoreCase)
}
function Test-Admin {
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# 절대 지우지 않을 자리 — 계획을 만든 뒤 한 번 더 걸러 낸다 (실수로 고른 것이 있으면 멈춤)
function Test-Protected([string]$p, [string]$kind) {
    $f = Full $p
    if ($PrinterLocal -and (Under $f $PrinterLocal)) {
        # LOCALAPPDATA\CoreDotPrinter 안에서는 바로 아래 판 번호 이름의 폴더만
        $rel = $f.Substring((Full $PrinterLocal).Length).TrimStart('\')
        if ($kind -ne 'dir' -or $rel -notmatch '^\d+(\.\d+){2,3}$') { return $true }
    }
    if ($LocalAppData -and ((Under $f (Join-Path $LocalAppData 'CoreDotKiosk')) -or (Under $f (Join-Path $LocalAppData 'CoreDot')))) { return $true }
    if (Under $f $DataDir) { return $true }
    if ($kind -eq 'dir' -and (Under $AppDir $f)) { return $true }   # C:\CoreDotPrinter 자체나 그 위
    $name = [IO.Path]::GetFileName($f)
    if ($name -ieq 'config.json' -or $KeepFiles -contains $name) { return $true }
    foreach ($d in '데이터', '중앙데이터', 'outbox', 'logs', 'daycounts') {
        if ($f -match ('(^|\\)' + [regex]::Escape($d) + '(\\|$)')) { return $true }
    }
    if ($f -match '\\System32\\|\\DriverStore\\|\\spool\\') { return $true }
    return $false
}

function New-Step($kind, $target, $what, $extra) {
    [pscustomobject]@{ Kind = $kind; Target = $target; What = $what; Extra = $extra }
}

# 그 사용자의 바탕 화면 · 시작 메뉴 — HKU\<SID> 의 Shell Folders (OneDrive 로 옮긴 바탕 화면도), 없으면 사용자 폴더 아래 기본 자리
function Get-UserShellDirs {
    $out = @()
    if (-not $NoSystem -and $UserSid) {
        try {
            $hu = [Microsoft.Win32.RegistryKey]::OpenBaseKey('Users', 'Default')
            $k = $hu.OpenSubKey("$UserSid\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders")
            if ($k) { foreach ($n in 'Desktop', 'Programs') { $v = [string]$k.GetValue($n); if ($v) { $out += $v } }; $k.Close() }
            $hu.Close()
        } catch { }
    }
    if ($UserProfile) {
        $out += (Join-Path $UserProfile 'Desktop')
        $out += (Join-Path $UserProfile 'AppData\Roaming\Microsoft\Windows\Start Menu\Programs')
    }
    $out
}

function Get-Plan {
    $plan = New-Object Collections.Generic.List[object]

    # 1) 관리센터 제거 (맨 먼저 — 취소 · 실패면 아무것도 안 지우고 멈춘다)
    # (시험 -NoSystem 에서는 레지스트리는 안 보고 -ProgramDir 의 CoreDotManager.exe 만)
    if ($true) {
        $un = $null
        if (-not $NoSystem) {
            try {
                $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
                $k = $hk.OpenSubKey($UninstallKey)
                if ($k) { $un = [string]$k.GetValue('UninstallString'); $k.Close() }
                $hk.Close()
            } catch { }
        }
        $mgr = Join-Path $ProgramDir 'CoreDotManager.exe'
        $unExe = $null
        if ($un -and $un -match '^\s*"([^"]+)"') { $unExe = $Matches[1] }
        elseif ($un) { $unExe = ($un -split '\s+--')[0].Trim() }
        if (-not ($unExe -and (Test-Path -LiteralPath $unExe)) -and (Test-Path -LiteralPath $mgr)) { $unExe = $mgr }
        if ($unExe -and (Test-Path -LiteralPath $unExe)) {
            $plan.Add((New-Step 'uninstall' $unExe '코어닷 관리센터 제거 (제거 창에서 [예])' $un))
        }
    }

    # 2) 파일 (있는 것만)
    $files = @(
        $PrinterExe, "$PrinterExe.bak", (Join-Path $AppDir 'CoreDotPrinter.prev.exe'), (Join-Path $AppDir 'version.txt'),
        (Join-Path $CentralDir 'central.exe'), (Join-Path $CentralDir 'central.exe.json'), (Join-Path $CentralDir 'central.exe.new'),
        (Join-Path $AppDir 'central.exe'), (Join-Path $AppDir 'central.exe.json')
    )
    if (Test-Path -LiteralPath $AppDir) {
        $files += @(Get-ChildItem -LiteralPath $AppDir -Filter 'CoreDotPrinter.exe.download*' -File -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    }
    foreach ($f in $files) {
        if (Test-Path -LiteralPath $f -PathType Leaf) { $plan.Add((New-Step 'file' $f '파일 지우기' $null)) }
    }

    # 3) LOCALAPPDATA\CoreDotPrinter\<판 번호> — 옛 풀린 폴더
    if ($PrinterLocal -and (Test-Path -LiteralPath $PrinterLocal)) {
        Get-ChildItem -LiteralPath $PrinterLocal -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^\d+(\.\d+){2,3}$' -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
            ForEach-Object { $plan.Add((New-Step 'dir' $_.FullName '옛 풀린 폴더 지우기' $null)) }
    }

    # 4) 바로 가기
    $dirs = if ($null -ne $ShortcutDirs) { @($ShortcutDirs | ForEach-Object { $_ -split ';' } | Where-Object { $_ }) } else { $null }   # -File 로 부르면 ; 로 이어 줌
    if ($null -eq $dirs) {
        $base = @()
        foreach ($sf in 'CommonDesktopDirectory', 'CommonPrograms') { $d = [Environment]::GetFolderPath($sf); if ($d) { $base += $d } }
        $base += @(Get-UserShellDirs)
        $dirs = @()
        foreach ($d in ($base | Select-Object -Unique)) { $dirs += $d; $dirs += (Join-Path $d '코어닷'); $dirs += (Join-Path $d '코어닷프린터') }
    }
    $shell = $null
    try { $shell = New-Object -ComObject WScript.Shell } catch { }
    $seen = @{}
    foreach ($d in $dirs) {
        if (-not (Test-Path -LiteralPath $d -PathType Container)) { continue }
        foreach ($l in @(Get-ChildItem -LiteralPath $d -Filter '*.lnk' -File -Force -ErrorAction SilentlyContinue)) {
            if ($seen.ContainsKey($l.FullName.ToLowerInvariant())) { continue }
            $byName = $l.BaseName -like '코어닷프린터*' -or $l.BaseName -like '코어닷프린트*' -or $l.BaseName -like '코어닷 관리센터*'
            $target = $null
            if ($shell) { try { $target = $shell.CreateShortcut($l.FullName).TargetPath } catch { } }
            $byTarget = $target -and ((Under $target $PrinterExe) -or (Under $target (Join-Path $ProgramDir 'CoreDotManager.exe')) -or (Under $target (Join-Path $CentralDir 'central.exe')))
            if ($byName -or $byTarget) { $seen[$l.FullName.ToLowerInvariant()] = 1; $plan.Add((New-Step 'shortcut' $l.FullName '바로 가기 지우기' $target)) }
        }
    }
    foreach ($d in ($dirs | Select-Object -Unique)) {
        $leaf = Split-Path $d -Leaf
        if (($leaf -eq '코어닷' -or $leaf -eq '코어닷프린터') -and (Test-Path -LiteralPath $d -PathType Container)) {
            $plan.Add((New-Step 'menudir' $d '빈 시작 메뉴 폴더 지우기 (비었을 때만)' $null))
        }
    }

    if ($NoSystem) { return $plan }

    # 5) 돌고 있는 프로그램 — exe 자리가 지울 파일 · 풀린 폴더 · 관리센터와 맞는 것만
    $kill = @($PrinterExe, (Join-Path $AppDir 'CoreDotPrinter.prev.exe'), (Join-Path $CentralDir 'central.exe'), (Join-Path $AppDir 'central.exe'), (Join-Path $ProgramDir 'CoreDotManager.exe'))
    $verDirs = @($plan | Where-Object { $_.Kind -eq 'dir' } | ForEach-Object { $_.Target })
    foreach ($p in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
        if (-not $p.ExecutablePath -or $p.ProcessId -eq $PID) { continue }
        $m = $false
        foreach ($k in $kill) { if ($p.ExecutablePath -ieq $k) { $m = $true } }
        foreach ($vd in $verDirs) { if (Under $p.ExecutablePath $vd) { $m = $true } }
        if ($m) { $plan.Add((New-Step 'process' ([int]$p.ProcessId) "프로그램 끄기: $($p.Name)" $p.ExecutablePath)) }
    }

    # 6) 작업 스케줄러
    foreach ($tp in '\CoreDot\', '\CoreDotPrinter\') {
        foreach ($t in @(Get-ScheduledTask -TaskPath $tp -ErrorAction SilentlyContinue)) {
            $plan.Add((New-Step 'task' ($t.TaskPath + $t.TaskName) '예약 작업 지우기' $t.TaskPath))
        }
    }

    # 7) 자동 실행 (Run) 중 CoreDotPrinter.exe 를 가리키는 것 — 그 사용자(HKU\<SID>) · HKLM(64 · 32비트)
    $runs = @()
    if ($UserSid) { $runs += [pscustomobject]@{ Hive = 'Users'; View = 'Default'; Sub = "$UserSid\$RunKey"; Name = "HKU\$UserSid" } }
    $runs += [pscustomobject]@{ Hive = 'LocalMachine'; View = 'Registry64'; Sub = $RunKey; Name = 'HKLM' }
    $runs += [pscustomobject]@{ Hive = 'LocalMachine'; View = 'Registry32'; Sub = $RunKey; Name = 'HKLM (32비트)' }
    foreach ($r in $runs) {
        try {
            $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey($r.Hive, $r.View)
            $k = $hk.OpenSubKey($r.Sub)
            if ($k) {
                foreach ($n in $k.GetValueNames()) {
                    $v = [string]$k.GetValue($n)
                    if ($v -match 'CoreDotPrinter\.exe') { $plan.Add((New-Step 'run' $n "자동 실행 지우기 ($($r.Name))" ([pscustomobject]@{ Hive = $r.Hive; View = $r.View; Sub = $r.Sub; Value = $v }))) }
                }
                $k.Close()
            }
            $hk.Close()
        } catch { }
    }
    return $plan
}

# 코어닷프린트의 보낼 줄 — 아직 중앙에 못 보낸 장 (상태 .json 의 state 가 waiting · back · taking · taken · submitting).
# 폴더는 설정 옆(%LOCALAPPDATA%\CoreDotPrinter\outbox) → exe 옆(C:\CoreDotPrinter\outbox, 예전 판) → 임시 폴더\outbox (코어닷프린트 app/ledger.py)
function Get-Unsent {
    $res = @()
    $folders = @()
    if ($PrinterLocal) { $folders += (Join-Path $PrinterLocal 'outbox') }
    $folders += (Join-Path $AppDir 'outbox')
    if (-not $NoSystem -and $LocalAppData) { $folders += (Join-Path $LocalAppData 'Temp\outbox') }
    foreach ($o in $folders) {
        if (-not (Test-Path -LiteralPath $o -PathType Container)) { continue }
        $n = 0
        foreach ($j in @(Get-ChildItem -LiteralPath $o -Filter '*.json' -File -Force -ErrorAction SilentlyContinue)) {
            try {
                $txt = [IO.File]::ReadAllText($j.FullName, [Text.Encoding]::UTF8)
                $m = [regex]::Match($txt, '"state"\s*:\s*"([a-z]+)"')
                if ($m.Success -and @('waiting', 'back', 'taking', 'taken', 'submitting') -contains $m.Groups[1].Value) { $n++ }
            } catch { }
        }
        if ($n -gt 0) { $res += [pscustomobject]@{ Folder = $o; Count = $n } }
    }
    $res
}

function Show-End {
    Write-Host ''
    Write-Host 'GitHub 에서 CoreDotSetup.exe 를 받아 설치하세요'
    Write-Host "  $DownloadUrl"
}

function Invoke-Main {
    # 관리자가 아니면 관리자 창으로 다시 — 지금 사용자의 자리 · SID 를 넘긴다 (미리 보기 · 시험은 그대로)
    if (-not $WhatIf -and -not $PlanOnly -and -not $NoSystem -and -not (Test-Admin)) {
        if ($Elevated) { Write-Host '관리자 권한을 얻지 못했습니다.' -ForegroundColor Red; return 1 }
        $q = { param($s) '"' + ($s -replace '"', '') + '"' }
        $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (& $q $PSCommandPath), '-Elevated',
               '-LocalAppData', (& $q $LocalAppData), '-UserProfile', (& $q $UserProfile), '-UserSid', (& $q $UserSid),
               '-AppDir', (& $q $AppDir))
        try {
            Write-Host '관리자 창에서 이어서 합니다 — 그 창이 끝날 때까지 기다립니다.'
            $pr = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList ($a -join ' ') -Verb RunAs -Wait -PassThru
            $script:NoPauseHere = $true   # 관리자 창이 이미 엔터를 기다렸다
            $ec = if ($pr) { [int]$pr.ExitCode } else { 1 }
            Write-Host ("관리자 창이 끝났습니다 — {0}" -f $(if ($ec -eq 0) { '잘 됐습니다' } else { "멈췄거나 실패했습니다 (코드 $ec)" }))
            return $ec
        } catch {
            Write-Host '관리자 확인을 받지 못해 멈췄습니다 (아무것도 지우지 않았습니다). 다시 실행해 관리자 확인 창에서 [예] 를 누르세요.' -ForegroundColor Red
            return 1
        }
    }

    $plan = @(Get-Plan)
    $bad = @($plan | Where-Object { @('file', 'dir', 'shortcut', 'menudir') -contains $_.Kind -and (Test-Protected $_.Target $_.Kind) })
    if ($bad.Count -gt 0) { throw ("남겨야 할 자리를 지우려 했습니다 — 멈춥니다: " + (($bad | ForEach-Object { $_.Target }) -join ', ')) }
    $unsent = @(Get-Unsent)
    if ($PlanOnly) {
        $plan
        $unsent | ForEach-Object { New-Step 'unsent' $_.Folder "못 보낸 장 $($_.Count)개" $_.Count }
        return $null
    }

    Write-Host ''
    Write-Host '=== 코어닷 예전 설치 정리 ===' -ForegroundColor Cyan
    Write-Host ''
    Write-Host '남기는 것 (지우지 않음):' -ForegroundColor Green
    $keep = @()
    if ($PrinterLocal) { $keep += $PrinterLocal; $keep += (Join-Path $LocalAppData 'CoreDotKiosk'); $keep += (Join-Path $LocalAppData 'CoreDot') }
    $keep += (Join-Path $CentralDir '데이터'); $keep += (Join-Path $AppDir 'config.json')
    foreach ($f in $KeepFiles) { $keep += (Join-Path $DataDir $f) }
    foreach ($k in $keep) { Write-Host ("  {0}{1}" -f $k, $(if (Test-Path -LiteralPath $k) { '' } else { '  (없음)' })) }
    Write-Host '  프린터 드라이버 전부 · 중앙제어 데이터 폴더 · 코어닷프린트 설정 · 보낼 줄 · 로그'
    Write-Host '  (키오스크 설정 되돌리기 값 kiosk-backup.json 은 관리센터 제거 전에 챙겨 두었다가 제자리에 돌려놓습니다)'
    Write-Host ''
    if ($unsent.Count -gt 0) {
        Write-Host '주의: 코어닷프린트가 아직 중앙에 못 보낸 장이 있습니다' -ForegroundColor Yellow
        foreach ($u in $unsent) { Write-Host ("  {0}  — {1}개" -f $u.Folder, $u.Count) -ForegroundColor Yellow }
        Write-Host '  보낼 줄은 지우지 않으므로 새로 설치한 코어닷프린트가 이어서 보냅니다. 그래도 되도록 지금 코어닷프린트를 켜 두어' -ForegroundColor Yellow
        Write-Host '  다 보낸 뒤 [N] 으로 멈췄다가 다시 실행하세요.' -ForegroundColor Yellow
        Write-Host ''
    }
    if ($plan.Count -eq 0) {
        Write-Host '지울 것이 없습니다 — 이미 정리되어 있습니다.' -ForegroundColor Green
        Show-End
        return 0
    }
    Write-Host ("지울 것 ({0}개):" -f $plan.Count) -ForegroundColor Yellow
    foreach ($s in $plan) {
        $t = if ($s.Kind -eq 'process') { "PID $($s.Target)  $($s.Extra)" } elseif ($s.Kind -eq 'run') { "$($s.Target) = $($s.Extra.Value)" } else { $s.Target }
        Write-Host ("  [{0}] {1}" -f $s.What, $t)
    }
    Write-Host ''

    if ($WhatIf) {
        Write-Host '(-WhatIf: 미리 보기만 — 아무것도 지우거나 끄지 않았습니다)' -ForegroundColor Cyan
        Show-End
        return 0
    }

    $ans = Read-Host '위 항목을 지울까요? [Y/N]'
    if ($ans -notmatch '^\s*[Yy]') { Write-Host '멈췄습니다 — 아무것도 지우지 않았습니다.'; return 1 }

    $fails = New-Object Collections.Generic.List[string]
    function Remove-Retry([string]$p, [switch]$Dir) {
        for ($i = 0; $i -lt 10; $i++) {
            try {
                if (-not (Test-Path -LiteralPath $p)) { return }
                if ($Dir) { Remove-Item -LiteralPath $p -Recurse -Force } else { Remove-Item -LiteralPath $p -Force }
                return
            } catch { Start-Sleep -Milliseconds 700 }
        }
        $fails.Add($p)
    }

    # 1) 관리센터 제거 — kiosk-backup.json 을 먼저 챙기고 (메모리 + 임시 폴더 사본), 제거 뒤 돌려놓는다
    $un = @($plan | Where-Object { $_.Kind -eq 'uninstall' })
    if ($un.Count -gt 0) {
        $saved = @{}
        $copyDir = Join-Path ([IO.Path]::GetTempPath()) ("CoreDot-정리-백업-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
        foreach ($f in $KeepFiles) {
            $p = Join-Path $DataDir $f
            if (Test-Path -LiteralPath $p -PathType Leaf) {
                $saved[$f] = [IO.File]::ReadAllBytes($p)
                New-Item -ItemType Directory -Force $copyDir | Out-Null
                [IO.File]::WriteAllBytes((Join-Path $copyDir $f), $saved[$f])
                Write-Host "  챙겨 둠: $p  (사본 $copyDir)"
            }
        }
        foreach ($p in @($plan | Where-Object { $_.Kind -eq 'process' -and $_.Extra -ieq (Join-Path $ProgramDir 'CoreDotManager.exe') })) {
            try { Stop-Process -Id $p.Target -Force -ErrorAction Stop } catch { }
        }
        Write-Host '  관리센터 제거 창이 뜹니다 — [예] 를 누르세요'
        $code = -1
        try { $pr = Start-Process -FilePath $un[0].Target -ArgumentList '--uninstall' -Wait -PassThru; $code = $pr.ExitCode }
        catch { Write-Host "  관리센터 제거를 실행하지 못했습니다: $($_.Exception.Message)" -ForegroundColor Red }
        # 돌려놓기 (제거가 지웠으면) — 폴더를 새로 만들면 SYSTEM · 관리자만 쓰고 사용자는 읽기만 (관리센터 설치기와 같은 권한)
        $restoreFail = $false
        foreach ($f in $saved.Keys) {
            $p = Join-Path $DataDir $f
            if (Test-Path -LiteralPath $p) { continue }
            try {
                if (-not (Test-Path -LiteralPath $DataDir)) {
                    New-Item -ItemType Directory -Force $DataDir | Out-Null
                    if (-not $NoSystem) {
                        & (Join-Path $env:WINDIR 'System32\icacls.exe') $DataDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /C /Q | Out-Null
                        if ($LASTEXITCODE -ne 0) { throw "권한 설정 실패 (icacls $LASTEXITCODE)" }
                    }
                }
                [IO.File]::WriteAllBytes($p, $saved[$f])
                Write-Host "  돌려놓음: $p"
            } catch {
                $restoreFail = $true
                Write-Host "  돌려놓지 못함: $p — $($_.Exception.Message). 사본: $copyDir" -ForegroundColor Red
            }
        }
        if ($code -ne 0) {
            Write-Host ''
            Write-Host ("관리센터 제거가 취소되었거나 실패했습니다 (코드 {0}) — 다른 것은 지우지 않고 멈춥니다." -f $code) -ForegroundColor Red
            return 1
        }
        if ($restoreFail) { $fails.Add("kiosk-backup.json 돌려놓기 (사본 $copyDir)") }
    }

    # 2) 끄기 (exe 자리가 맞는 것만)
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'process' })) {
        try { Stop-Process -Id $s.Target -Force -ErrorAction Stop; Write-Host "  끔: PID $($s.Target) $($s.Extra)" } catch { }
    }
    Start-Sleep -Seconds 2
    # 3) 작업 (관리센터 제거가 이미 지웠으면 건너뜀)
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'task' })) {
        $tn = Split-Path $s.Target -Leaf
        if (-not (Get-ScheduledTask -TaskPath $s.Extra -TaskName $tn -ErrorAction SilentlyContinue)) { continue }
        try { Unregister-ScheduledTask -TaskPath $s.Extra -TaskName $tn -Confirm:$false -ErrorAction Stop; Write-Host "  작업 지움: $($s.Target)" }
        catch { $fails.Add("작업 $($s.Target): $($_.Exception.Message)") }
    }
    if (-not $NoSystem) {
        try {
            $svc = New-Object -ComObject Schedule.Service; $svc.Connect(); $root = $svc.GetFolder('\')
            foreach ($fn in 'CoreDot', 'CoreDotPrinter') { try { $root.DeleteFolder($fn, 0) } catch { } }
        } catch { }
        # 끈 뒤에 다시 켜진 것이 있으면 한 번 더 (exe 자리가 맞는 것만)
        foreach ($p in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
            if ($p.ExecutablePath -and (($p.ExecutablePath -ieq $PrinterExe) -or ($p.ExecutablePath -ieq (Join-Path $CentralDir 'central.exe')))) {
                try { Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop } catch { }
            }
        }
    }
    # 4) 파일 · 폴더 · 바로 가기
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'file' -or $_.Kind -eq 'shortcut' })) { Remove-Retry $s.Target; if (-not (Test-Path -LiteralPath $s.Target)) { Write-Host "  지움: $($s.Target)" } }
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'dir' })) { Remove-Retry $s.Target -Dir; if (-not (Test-Path -LiteralPath $s.Target)) { Write-Host "  지움: $($s.Target)" } }
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'menudir' })) {
        if ((Test-Path -LiteralPath $s.Target) -and -not (Get-ChildItem -LiteralPath $s.Target -Force -ErrorAction SilentlyContinue)) { Remove-Retry $s.Target -Dir }
    }
    # 5) 자동 실행
    foreach ($s in @($plan | Where-Object { $_.Kind -eq 'run' })) {
        try {
            $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey($s.Extra.Hive, $s.Extra.View)
            $k = $hk.OpenSubKey($s.Extra.Sub, $true)
            if ($k) { $k.DeleteValue($s.Target, $false); $k.Close(); Write-Host "  자동 실행 지움: $($s.Target)" }
            $hk.Close()
        } catch { $fails.Add("자동 실행 $($s.Target): $($_.Exception.Message)") }
    }

    Write-Host ''
    if ($fails.Count -gt 0) {
        Write-Host '다 하지 못했습니다 — 지우지 못한 것 (재부팅 뒤 다시 실행하세요):' -ForegroundColor Red
        foreach ($f in $fails) { Write-Host "  $f" -ForegroundColor Red }
        return 1
    }
    Write-Host '정리했습니다.' -ForegroundColor Green
    Show-End
    return 0
}

$NoPauseHere = $false
$code = 1
try {
    $r = @(Invoke-Main)
    if ($PlanOnly) { $r | Where-Object { $null -ne $_ -and $_ -isnot [int] }; return }
    $code = if ($r.Count -gt 0 -and $r[-1] -is [int]) { $r[-1] } else { 1 }
} catch {
    Write-Host ''
    Write-Host "오류로 멈췄습니다: $($_.Exception.Message)" -ForegroundColor Red
    $code = 1
}
if (-not $NoPause -and -not $NoPauseHere -and -not $PlanOnly) {
    Write-Host ''
    try { [void](Read-Host '엔터를 누르면 닫힙니다') } catch { }
}
exit $code
