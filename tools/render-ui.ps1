# 관리센터 창을 그림으로 그려 본다 (빌드 점검 — 창을 띄우지 않고, 설치 · 확인 같은 일도 하지 않는다).
#   powershell -ExecutionPolicy Bypass -File tools\render-ui.ps1             # 100%
#   powershell -ExecutionPolicy Bypass -File tools\render-ui.ps1 -Scale 3    # 300% 흉내 (4K 키오스크)
#   -Scale 1.4 는 이 PC 화면이 1024 너비면 창 너비가 세로 4K 300%(720) 와 같아진다
# -Scale 3 은 글꼴과 UI.K 를 3배로 바꿔 그린다 — 체크 상자 그림만은 실제 300% 크기가 아니다. 화면 너비는 이 PC 그대로라
# 좁은 화면(세로로 세운 4K)처럼 줄어든 배치가 같이 보인다.
# 결과: dist\ui\<창>-<배율>x.png 와 report-<배율>x.txt — 글이 칸보다 높거나 넓어 잘리는 곳, 창 밖으로 나간 것.
param(
    [double]$Scale = 1,
    [string]$Exe = (Join-Path $PSScriptRoot '..\dist\CoreDotSetup.exe'),
    [string]$Out = (Join-Path $PSScriptRoot '..\dist\ui')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
$any = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
function T($name) { $asm.GetType($name, $true) }

$ui = T 'CoreDot.UI'
[Runtime.CompilerServices.RuntimeHelpers]::RunClassConstructor($ui.TypeHandle)
if ($Scale -ne 1) {
    $ui.GetField('K', $any).SetValue($null, [single]$Scale)
    foreach ($n in 'Base', 'Bold', 'Title', 'Small') {
        $f = $ui.GetField($n, $any)
        $old = $f.GetValue($null)
        $f.SetValue($null, (New-Object Drawing.Font($old.FontFamily, [single]($old.SizeInPoints * $Scale), $old.Style)))
    }
}
$work = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$report = New-Object Collections.Generic.List[string]
$report.Add(("배율 {0}x · 화면 작업 영역 {1}x{2} · UI.K {3}" -f $Scale, $work.Width, $work.Height, $ui.GetField('K', $any).GetValue($null)))

# 창을 보이지 않은 채 손잡이만 만든다 (Show 하면 OnShown 에서 설치 · 확인을 시작하는 창이 있다)
$create = [Windows.Forms.Control].GetMethod('CreateControl', $any, $null, [type[]]@([bool]), $null)

function Check($c, $where) {
    foreach ($k in $c.Controls) {
        $name = "$where/$($k.GetType().Name)'$($k.Text)'"
        if ($k.Right -gt $c.ClientSize.Width + 1 -and -not ($c -is [Windows.Forms.ScrollableControl] -and $c.AutoScroll)) {
            $report.Add("  창 밖으로 나감: $name (오른쪽 $($k.Right) > $($c.ClientSize.Width))")
        }
        if (($k -is [Windows.Forms.Label] -or $k -is [Windows.Forms.CheckBox] -or $k -is [Windows.Forms.Button]) -and $k.Text) {
            $flags = [Windows.Forms.TextFormatFlags]'SingleLine'
            $need = [Windows.Forms.TextRenderer]::MeasureText($k.Text, $k.Font, (New-Object Drawing.Size([int]::MaxValue, [int]::MaxValue)), $flags)
            $box = if ($k -is [Windows.Forms.CheckBox]) { [int]($k.Font.Height * 1.2) + 4 } else { 0 }   # 체크 상자 그림 자리
            if ($k.Height -lt $k.Font.Height) { $report.Add("  글자 높이 잘림: $name (칸 $($k.Height) < 글자 $($k.Font.Height))") }
            $wrapped = ($k -is [Windows.Forms.Label]) -and $k.AutoSize
            if (-not $wrapped -and $k.Width -lt $need.Width + $box) {
                $how = if ($k.PSObject.Properties['AutoEllipsis'] -and $k.AutoEllipsis) { '… 로 줄임' } else { '잘림' }
                $report.Add("  너비 모자람($how): $name (칸 $($k.Width) < 글 $($need.Width + $box))")
            }
        }
        Check $k $where
    }
}

function Shot($form, $name) {
    $create.Invoke($form, @($true)) | Out-Null
    $form.PerformLayout()
    $report.Add(("[{0}] 창 {1}x{2}{3}" -f $name, $form.Width, $form.Height,
        $(if ($form.Width -gt $work.Width) { ' — 화면보다 넓음' } else { '' })))
    Check $form $name
    $bmp = New-Object Drawing.Bitmap($form.Width, $form.Height)
    $form.DrawToBitmap($bmp, (New-Object Drawing.Rectangle(0, 0, $form.Width, $form.Height)))
    $bmp.Save((Join-Path $Out ("{0}-{1}x.png" -f $name, $Scale)), [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $form.Dispose()
}

# 빈 목록을 그냥 돌려주면 PowerShell 이 풀어서 $null 이 된다 — 쉼표로 감싼다
function NewList($type) { , [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($type)) }
function Add($list, $item) { $list.GetType().GetMethod('Add').Invoke($list, @($item)) | Out-Null }
function Make($type, $fields) {
    $o = [Activator]::CreateInstance($type)
    foreach ($k in $fields.Keys) { $type.GetField($k).SetValue($o, $fields[$k]) }
    $o
}

# ---- 설치 창 (처음 깔 때)
$stepT = T 'CoreDot.SetupStep'
$steps = NewList $stepT
foreach ($s in @(@('코어닷 관리센터', $false), @('Epson L8050', $true), @('Epson L18050', $true), @('Epson CW-C6540A', $true),
                 @('Evolis 카드 프린터 (Premium Suite 2)', $true), @('IDP SMART-32', $true), @('.NET 9 데스크톱 런타임', $true),
                 @('IDP SMART Utility', $true), @('Logi Tune', $true), @('코어닷프린터', $true), @('자동 확인 등록', $false))) {
    Add $steps (Make $stepT @{ Title = $s[0]; Optional = $s[1] })
}
$form = [Activator]::CreateInstance((T 'CoreDot.SetupForm'), @(, $steps))
$states = (T 'CoreDot.SetupForm').GetField('states', $any).GetValue($form)
$states[1].Text = '✔ 설치됨 3.80.05.00'; $states[3].Text = '… 드라이버 설치 중'; $states[4].Text = '✘ 설치 실패 (코드 1603)'
Shot $form 'setup'

# ---- 진행 창 · 알림 창
$pendT = T 'CoreDot.Catalog+Pending'
$jobs = NewList $pendT
Add $jobs (Make $pendT @{ Id = 'coredotprinter'; Title = '코어닷프린터'; From = '2.10.15'; To = '2.10.16' })
Add $jobs (Make $pendT @{ Id = 'epson-cw-c6540a'; Title = 'Epson CW-C6540A'; From = $null; To = '1.10.00.00' })
Add $jobs (Make $pendT @{ Id = 'manager'; Title = '코어닷 관리센터'; From = '1.0.6'; To = '1.0.7' })
Shot ([Activator]::CreateInstance((T 'CoreDot.ProgressForm'), @($jobs, $null, $null))) 'progress'
Shot ([Activator]::CreateInstance((T 'CoreDot.PopupForm'), @(, $jobs))) 'popup'

# ---- 관리센터 창 — 줄은 Reload(인터넷) 대신 AddRow 로 직접
$hubT = T 'CoreDot.HubForm'
$hub = [Activator]::CreateInstance($hubT)
$create.Invoke($hub, @($true)) | Out-Null
$hub.PerformLayout()
$addRow = $hubT.GetMethod('AddRow', $any)
$btn = $ui.GetMethod('Btn'); $mode = $ui.GetMethod('ModeBox')
# PowerShell 이 감싼 값(PSObject)은 Invoke 에 못 넘긴다 — 목록 · 줄 높이는 형을 밝혀 넘긴다
function Row([int]$y, [string]$name, [string]$sub, [string]$status, [Drawing.Color]$col, [string[]]$texts, [bool]$withMode) {
    $l = [Collections.Generic.List[Windows.Forms.Control]]::new()   # New-Object 는 PSObject 로 감싼다
    if ($withMode) { $l.Add([Windows.Forms.Control]$mode.Invoke($null, @('auto', $null))) }
    foreach ($t in $texts) { $l.Add([Windows.Forms.Control]$btn.Invoke($null, @($t, $null))) }
    $args2 = New-Object object[] 6
    $args2[0] = $y; $args2[1] = $name; $args2[2] = $sub; $args2[3] = $status; $args2[4] = $col; $args2[5] = $l.psobject.BaseObject
    [int]$addRow.Invoke($hub, $args2)
}
$y = 0
$y = Row $y '코어닷프린터' '2.10.16' '최신 · 실행 중' ([Drawing.Color]::Green) @('열기', '다시 받기') $true
$y = Row $y 'Epson CW-C6540A' '드라이버 1.10.00.00' '프린터 1대 연결됨' ([Drawing.Color]::Green) @('인쇄 설정', '다시 설치') $true
$y = Row $y 'IDP SMART-32' '드라이버 2.26.10.20' '프린터 2대 중 1대 연결됨' ([Drawing.Color]::DarkOrange) @('프린터 2대', '프린터 도구', '헤드 청소', '다시 설치') $true
$y = Row $y 'Logi Tune' '—  (최신 3.15.96.0)' '설치 안 됨' ([Drawing.Color]::Firebrick) @('설치') $false
$hubT.GetField('info', $any).GetValue($hub).Text = '3개 항목을 설치하거나 업데이트할 수 있습니다  ·  15:30 확인'
Shot $hub 'hub'

$file = Join-Path $Out ("report-{0}x.txt" -f $Scale)
[IO.File]::WriteAllLines($file, $report, (New-Object Text.UTF8Encoding $true))
$report | ForEach-Object { Write-Host $_ }
