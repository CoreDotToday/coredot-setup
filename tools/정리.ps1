# 정리.ps1 — 예전에 깔린 코어닷프린트 · 중앙제어 · 코어닷 관리센터를 걷어 낸다 (GitHub 에서 새로 설치하기 전에)
#
#   관리자 PowerShell 에서:  powershell -ExecutionPolicy Bypass -File 정리.ps1
#   미리 보기 (아무것도 안 지움):  powershell -ExecutionPolicy Bypass -File 정리.ps1 -WhatIf
#
# 지울 것을 다 보여 준 뒤 [Y/N] 을 한 번 묻는다.
#
# 남기는 것 (건드리지 않음):
#   %LOCALAPPDATA%\CoreDotPrinter  — 설정 · 보낼 줄(outbox) · 날짜별 매수 · 로그 (판 번호 이름의 옛 풀린 폴더만 지움)
#   %LOCALAPPDATA%\CoreDotKiosk
#   C:\CoreDotPrinter\중앙제어\데이터 (그리고 중앙제어 · 중앙데이터 등 모든 데이터 폴더), C:\CoreDotPrinter\config.json
#   프린터 드라이버 전부
# 지우는 것:
#   코어닷프린트 · 중앙(central.exe) 프로그램 끄기 (exe 자리로 찾음)
#   코어닷 관리센터 — 그 프로그램의 제거 (CoreDotManager.exe --uninstall · 제어판에 적힌 UninstallString)
#   작업 스케줄러 \CoreDot\ (· 예전 \CoreDotPrinter\) 의 작업
#   C:\CoreDotPrinter\CoreDotPrinter.exe · .exe.bak · .prev.exe · .exe.download · version.txt
#   C:\CoreDotPrinter\중앙제어\central.exe · central.exe.json (· 예전 자리 C:\CoreDotPrinter\central.exe · central.exe.json)
#   자동 실행 (HKCU — 지금 사용자 · HKLM) 중 CoreDotPrinter.exe 를 가리키는 것
#   바탕 화면 · 시작 메뉴의 코어닷프린터 · 코어닷 관리센터 바로 가기
#   %LOCALAPPDATA%\CoreDotPrinter\<판 번호> 옛 풀린 폴더 (예: 2.10.16.0 — 점이 둘 이상인 숫자 이름만)
#
# -AppDir · -LocalAppData · -ProgramDir · -ShortcutDirs · -NoSystem 은 시험용 (가짜 폴더로 무엇을 고르는지만 본다)
param(
    [switch]$WhatIf,
    [string]$AppDir = 'C:\CoreDotPrinter',
    [string]$LocalAppData = $env:LOCALAPPDATA,
    [string]$ProgramDir = (Join-Path $env:ProgramFiles 'CoreDot'),
    [string[]]$ShortcutDirs = $null,
    [switch]$NoSystem,     # 프로세스 · 관리센터 제거 · 작업 · 레지스트리는 보지 않음 (시험)
    [switch]$PlanOnly      # 계획만 개체로 내보내고 끝 (시험)
)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { }
$OutputEncoding = New-Object Text.UTF8Encoding $false

$DownloadUrl = 'https://github.com/CoreDotToday/coredot-setup/releases/latest/download/CoreDotSetup.exe'
$PrinterExe = Join-Path $AppDir 'CoreDotPrinter.exe'
$CentralDir = Join-Path $AppDir '중앙제어'
$PrinterLocal = if ($LocalAppData) { Join-Path $LocalAppData 'CoreDotPrinter' } else { $null }
$UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\CoreDotManager'
$RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run'

function Full([string]$p) { [IO.Path]::GetFullPath($p).TrimEnd('\') }
function Under([string]$p, [string]$dir) {
    if (-not $p -or -not $dir) { return $false }
    $a = Full $p; $b = Full $dir
    $a.Equals($b, [StringComparison]::OrdinalIgnoreCase) -or $a.StartsWith($b + '\', [StringComparison]::OrdinalIgnoreCase)
}

# 절대 지우지 않을 자리 — 계획을 만든 뒤 한 번 더 걸러 낸다 (실수로 고른 것이 있으면 멈춤)
function Test-Protected([string]$p, [string]$kind) {
    $f = Full $p
    if ($PrinterLocal) {
        if (Under $f $PrinterLocal) {
            # LOCALAPPDATA\CoreDotPrinter 안에서는 바로 아래 판 번호 이름의 폴더만
            $rel = $f.Substring((Full $PrinterLocal).Length).TrimStart('\')
            if ($kind -ne 'dir' -or $rel -notmatch '^\d+(\.\d+){2,3}$') { return $true }
        }
    }
    if ($LocalAppData -and (Under $f (Join-Path $LocalAppData 'CoreDotKiosk'))) { return $true }
    if ($kind -eq 'dir' -and (Under $AppDir $f)) { return $true }   # C:\CoreDotPrinter 자체나 그 위
    $name = [IO.Path]::GetFileName($f)
    if ($name -ieq 'config.json') { return $true }
    foreach ($d in '데이터', '중앙데이터', 'outbox', 'logs', 'daycounts') {
        if ($f -match ('(^|\\)' + [regex]::Escape($d) + '(\\|$)')) { return $true }
    }
    if ($f -match '\\System32\\|\\DriverStore\\|\\spool\\') { return $true }
    return $false
}

function New-Step($kind, $target, $what, $extra) {
    [pscustomobject]@{ Kind = $kind; Target = $target; What = $what; Extra = $extra }
}

function Get-Plan {
    $plan = New-Object Collections.Generic.List[object]

    # 1) 파일 (있는 것만)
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

    # 2) LOCALAPPDATA\CoreDotPrinter\<판 번호> — 옛 풀린 폴더
    if ($PrinterLocal -and (Test-Path -LiteralPath $PrinterLocal)) {
        Get-ChildItem -LiteralPath $PrinterLocal -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^\d+(\.\d+){2,3}$' -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
            ForEach-Object { $plan.Add((New-Step 'dir' $_.FullName '옛 풀린 폴더 지우기' $null)) }
    }

    # 3) 바로 가기
    $dirs = if ($null -ne $ShortcutDirs) { @($ShortcutDirs | ForEach-Object { $_ -split ';' } | Where-Object { $_ }) } else { $null }   # -File 로 부르면 ; 로 이어 줌
    if ($null -eq $dirs) {
        $dirs = @()
        foreach ($sf in 'CommonDesktopDirectory', 'DesktopDirectory', 'CommonPrograms', 'Programs') {
            $d = [Environment]::GetFolderPath($sf)
            if ($d) { $dirs += $d; $dirs += (Join-Path $d '코어닷'); $dirs += (Join-Path $d '코어닷프린터') }
        }
    }
    $shell = $null
    try { $shell = New-Object -ComObject WScript.Shell } catch { }
    foreach ($d in $dirs) {
        if (-not (Test-Path -LiteralPath $d -PathType Container)) { continue }
        foreach ($l in @(Get-ChildItem -LiteralPath $d -Filter '*.lnk' -File -Force -ErrorAction SilentlyContinue)) {
            $byName = $l.BaseName -like '코어닷프린터*' -or $l.BaseName -like '코어닷프린트*' -or $l.BaseName -like '코어닷 관리센터*'
            $target = $null
            if ($shell) { try { $target = $shell.CreateShortcut($l.FullName).TargetPath } catch { } }
            $byTarget = $target -and ((Under $target $PrinterExe) -or (Under $target (Join-Path $ProgramDir 'CoreDotManager.exe')) -or (Under $target (Join-Path $CentralDir 'central.exe')))
            if ($byName -or $byTarget) { $plan.Add((New-Step 'shortcut' $l.FullName '바로 가기 지우기' $target)) }
        }
    }
    foreach ($d in $dirs) {
        $leaf = Split-Path $d -Leaf
        if (($leaf -eq '코어닷' -or $leaf -eq '코어닷프린터') -and (Test-Path -LiteralPath $d -PathType Container)) {
            $plan.Add((New-Step 'menudir' $d '빈 시작 메뉴 폴더 지우기 (비었을 때만)' $null))
        }
    }

    if ($NoSystem) { return $plan }

    # 4) 돌고 있는 프로그램 (exe 자리로) — 지울 파일 · 폴더 안의 exe, 관리센터
    $kill = @($PrinterExe, (Join-Path $AppDir 'CoreDotPrinter.prev.exe'), (Join-Path $CentralDir 'central.exe'), (Join-Path $AppDir 'central.exe'), (Join-Path $ProgramDir 'CoreDotManager.exe'))
    $verDirs = @($plan | Where-Object { $_.Kind -eq 'dir' } | ForEach-Object { $_.Target })
    $procs = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)
    $hit = @{}
    foreach ($p in $procs) {
        if (-not $p.ExecutablePath) { continue }
        $m = $false
        foreach ($k in $kill) { if ($p.ExecutablePath -ieq $k) { $m = $true } }
        foreach ($vd in $verDirs) { if (Under $p.ExecutablePath $vd) { $m = $true } }
        if ($m) { $hit[[int]$p.ProcessId] = $p }
    }
    # 그 아래에서 띄운 것 (central.exe 안쪽 서버 · Redis 등)
    $added = $true
    while ($added) {
        $added = $false
        foreach ($p in $procs) {
            if (-not $hit.ContainsKey([int]$p.ProcessId) -and $hit.ContainsKey([int]$p.ParentProcessId) -and $p.ProcessId -ne $PID) {
                $hit[[int]$p.ProcessId] = $p; $added = $true
            }
        }
    }
    foreach ($p in $hit.Values) { $plan.Insert(0, (New-Step 'process' ([int]$p.ProcessId) "프로그램 끄기: $($p.Name)" $p.ExecutablePath)) }

    # 5) 관리센터 제거
    $un = $null
    try {
        $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
        $k = $hk.OpenSubKey($UninstallKey)
        if ($k) { $un = [string]$k.GetValue('UninstallString'); $k.Close() }
        $hk.Close()
    } catch { }
    $mgr = Join-Path $ProgramDir 'CoreDotManager.exe'
    $unExe = $null
    if ($un -and $un -match '^\s*"([^"]+)"') { $unExe = $Matches[1] }
    elseif ($un) { $unExe = ($un -split '\s+--')[0].Trim() }
    if (-not ($unExe -and (Test-Path -LiteralPath $unExe)) -and (Test-Path -LiteralPath $mgr)) { $unExe = $mgr }
    if ($unExe -and (Test-Path -LiteralPath $unExe)) {
        $plan.Add((New-Step 'uninstall' $unExe '코어닷 관리센터 제거 (제거 창에서 [예])' $un))
    }

    # 6) 작업 스케줄러
    foreach ($tp in '\CoreDot\', '\CoreDotPrinter\') {
        foreach ($t in @(Get-ScheduledTask -TaskPath $tp -ErrorAction SilentlyContinue)) {
            $plan.Add((New-Step 'task' ($t.TaskPath + $t.TaskName) '예약 작업 지우기' $t.TaskPath))
        }
    }

    # 7) 자동 실행 (Run) 중 CoreDotPrinter.exe 를 가리키는 것 — HKCU(지금 사용자) · HKLM(64 · 32비트)
    foreach ($hive in 'CurrentUser', 'LocalMachine') {
        foreach ($view in 'Registry64', 'Registry32') {
            if ($hive -eq 'CurrentUser' -and $view -eq 'Registry32') { continue }
            try {
                $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, $view)
                $k = $hk.OpenSubKey($RunKey)
                if ($k) {
                    foreach ($n in $k.GetValueNames()) {
                        $v = [string]$k.GetValue($n)
                        if ($v -match 'CoreDotPrinter\.exe') {
                            $plan.Add((New-Step 'run' $n "자동 실행 지우기 ($hive $view)" ([pscustomobject]@{ Hive = $hive; View = $view; Value = $v })))
                        }
                    }
                    $k.Close()
                }
                $hk.Close()
            } catch { }
        }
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
    if (-not $NoSystem -and $env:TEMP) { $folders += (Join-Path $env:TEMP 'outbox') }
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

$plan = @(Get-Plan)
$bad = @($plan | Where-Object { @('file', 'dir', 'shortcut', 'menudir') -contains $_.Kind -and (Test-Protected $_.Target $_.Kind) })
if ($bad.Count -gt 0) { throw ("남겨야 할 자리를 지우려 했습니다 — 멈춥니다: " + (($bad | ForEach-Object { $_.Target }) -join ', ')) }
$unsent = @(Get-Unsent)
if ($PlanOnly) { $plan; $unsent | ForEach-Object { New-Step 'unsent' $_.Folder "못 보낸 장 $($_.Count)개" $_.Count }; return }

Write-Host ''
Write-Host '=== 코어닷 예전 설치 정리 ===' -ForegroundColor Cyan
Write-Host ''
Write-Host '남기는 것 (지우지 않음):' -ForegroundColor Green
foreach ($k in @($PrinterLocal, (Join-Path $LocalAppData 'CoreDotKiosk'), (Join-Path $CentralDir '데이터'), (Join-Path $AppDir 'config.json'))) {
    if ($k) { Write-Host ("  {0}{1}" -f $k, $(if (Test-Path -LiteralPath $k) { '' } else { '  (없음)' })) }
}
Write-Host '  프린터 드라이버 전부 · 중앙제어 데이터 폴더 · 코어닷프린트 설정 · 보낼 줄 · 로그'
Write-Host ''
if ($unsent.Count -gt 0) {
    Write-Host '주의: 코어닷프린트가 아직 중앙에 못 보낸 장이 있습니다' -ForegroundColor Yellow
    foreach ($u in $unsent) { Write-Host ("  {0}  — {1}개" -f $u.Folder, $u.Count) -ForegroundColor Yellow }
    Write-Host '  보낼 줄은 지우지 않으므로 새로 설치한 코어닷프린트가 이어서 보냅니다. 그래도 되도록 지금 코어닷프린트를 켜 두어' -ForegroundColor Yellow
    Write-Host '  다 보낸 뒤 [N] 으로 멈췄다가 다시 실행하세요.' -ForegroundColor Yellow
    Write-Host ''
}
if ($plan.Count -eq 0) {
    Write-Host '지울 것이 없습니다.' -ForegroundColor Green
} else {
    Write-Host ("지울 것 ({0}개):" -f $plan.Count) -ForegroundColor Yellow
    foreach ($s in $plan) {
        $t = if ($s.Kind -eq 'process') { "PID $($s.Target)  $($s.Extra)" } elseif ($s.Kind -eq 'run') { "$($s.Target) = $($s.Extra.Value)" } else { $s.Target }
        Write-Host ("  [{0}] {1}" -f $s.What, $t)
    }
}
Write-Host ''

if ($WhatIf) {
    Write-Host '(-WhatIf: 미리 보기만 — 아무것도 지우거나 끄지 않았습니다)' -ForegroundColor Cyan
    Write-Host ''
    Write-Host 'GitHub 에서 CoreDotSetup.exe 를 받아 설치하세요'
    Write-Host "  $DownloadUrl"
    return
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin -and -not $NoSystem) {
    Write-Host '관리자 권한이 필요합니다 — PowerShell 을 [관리자로 실행] 한 뒤 다시 실행하세요.' -ForegroundColor Red
    exit 1
}
if ($plan.Count -gt 0) {
    $ans = Read-Host '위 항목을 지울까요? [Y/N]'
    if ($ans -notmatch '^\s*[Yy]') { Write-Host '멈췄습니다 — 아무것도 지우지 않았습니다.'; exit 1 }
}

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

# 1) 끄기
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'process' })) {
    try { Stop-Process -Id $s.Target -Force -ErrorAction Stop; Write-Host "  끔: PID $($s.Target) $($s.Extra)" } catch { }
}
Start-Sleep -Seconds 2
# 2) 관리센터 제거 — 그 프로그램이 묻는 창에서 [예]
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'uninstall' })) {
    Write-Host '  관리센터 제거 창이 뜹니다 — [예] 를 누르세요'
    try { Start-Process -FilePath $s.Target -ArgumentList '--uninstall' -Wait } catch { $fails.Add("관리센터 제거: $($_.Exception.Message)") }
}
# 3) 작업 (관리센터 제거가 이미 지웠으면 건너뜀)
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'task' })) {
    $tn = Split-Path $s.Target -Leaf
    try { Unregister-ScheduledTask -TaskPath $s.Extra -TaskName $tn -Confirm:$false -ErrorAction Stop; Write-Host "  작업 지움: $($s.Target)" } catch { }
}
try {
    $svc = New-Object -ComObject Schedule.Service; $svc.Connect(); $root = $svc.GetFolder('\')
    foreach ($fn in 'CoreDot', 'CoreDotPrinter') { try { $root.DeleteFolder($fn, 0) } catch { } }
} catch { }
# 4) 파일 · 폴더 (끈 뒤에 다시 켜진 것이 있으면 한 번 더 끔)
foreach ($p in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
    if ($p.ExecutablePath -and (($p.ExecutablePath -ieq $PrinterExe) -or ($p.ExecutablePath -ieq (Join-Path $CentralDir 'central.exe')))) {
        try { Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop } catch { }
    }
}
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'file' -or $_.Kind -eq 'shortcut' })) { Remove-Retry $s.Target; if (-not (Test-Path -LiteralPath $s.Target)) { Write-Host "  지움: $($s.Target)" } }
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'dir' })) { Remove-Retry $s.Target -Dir; if (-not (Test-Path -LiteralPath $s.Target)) { Write-Host "  지움: $($s.Target)" } }
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'menudir' })) {
    if ((Test-Path -LiteralPath $s.Target) -and -not (Get-ChildItem -LiteralPath $s.Target -Force -ErrorAction SilentlyContinue)) { Remove-Retry $s.Target -Dir }
}
# 5) 자동 실행
foreach ($s in @($plan | Where-Object { $_.Kind -eq 'run' })) {
    try {
        $hk = [Microsoft.Win32.RegistryKey]::OpenBaseKey($s.Extra.Hive, $s.Extra.View)
        $k = $hk.OpenSubKey($RunKey, $true)
        if ($k) { $k.DeleteValue($s.Target, $false); $k.Close(); Write-Host "  자동 실행 지움: $($s.Target) ($($s.Extra.Hive))" }
        $hk.Close()
    } catch { $fails.Add("자동 실행 $($s.Target): $($_.Exception.Message)") }
}

Write-Host ''
if ($fails.Count -gt 0) {
    Write-Host '지우지 못한 것 (재부팅 뒤 다시 실행하세요):' -ForegroundColor Red
    foreach ($f in $fails) { Write-Host "  $f" -ForegroundColor Red }
} else {
    Write-Host '정리했습니다.' -ForegroundColor Green
}
Write-Host ''
Write-Host 'GitHub 에서 CoreDotSetup.exe 를 받아 설치하세요'
Write-Host "  $DownloadUrl"
