# tools 공용 — catalog.json 읽기 · 쓰기 (사람이 읽기 좋게 2칸 들여쓰기)
$Repo = 'CoreDotToday/coredot-setup'
$Root = Split-Path $PSScriptRoot -Parent
$CatalogPath = Join-Path $Root 'catalog.json'

# gh 가 PATH 에 없으면 (설치만 하고 새 창을 안 연 경우 등) 기본 설치 자리를 쓴다
if (-not (Get-Command gh -CommandType Application -ErrorAction SilentlyContinue)) {
    $ghExe = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe'
    if (Test-Path $ghExe) { Set-Alias gh $ghExe -Scope Script }
}
# gh 가 내는 한글(릴리스 본문 등)을 깨지지 않게 읽는다 (PowerShell 5.1 기본은 OEM 코드 페이지)
# (gh 에 넘기는 한글은 늘 --notes-file 로 — 표준 출력으로 한글을 오가지 않게)
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false } catch { }
$OutputEncoding = New-Object Text.UTF8Encoding $false

function Read-Catalog {
    [IO.File]::ReadAllText($CatalogPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
}

function Format-Json([string]$json) {
    $sb = New-Object Text.StringBuilder
    $indent = 0; $inStr = $false; $esc = $false
    $chars = $json.ToCharArray()
    for ($i = 0; $i -lt $chars.Length; $i++) {
        $c = $chars[$i]
        if ($inStr) {
            [void]$sb.Append($c)
            if ($esc) { $esc = $false } elseif ($c -eq [char]'\') { $esc = $true } elseif ($c -eq [char]'"') { $inStr = $false }
            continue
        }
        if ($c -eq [char]'"') { $inStr = $true; [void]$sb.Append($c) }
        elseif ($c -eq [char]'{' -or $c -eq [char]'[') {
            $next = if ($i + 1 -lt $chars.Length) { $chars[$i + 1] } else { [char]' ' }
            if (($c -eq [char]'{' -and $next -eq [char]'}') -or ($c -eq [char]'[' -and $next -eq [char]']')) { [void]$sb.Append($c).Append($next); $i++; continue }
            $indent++; [void]$sb.Append($c).Append("`n").Append('  ' * $indent)
        }
        elseif ($c -eq [char]'}' -or $c -eq [char]']') { $indent--; [void]$sb.Append("`n").Append('  ' * $indent).Append($c) }
        elseif ($c -eq [char]',') { [void]$sb.Append($c).Append("`n").Append('  ' * $indent) }
        elseif ($c -eq [char]':') { [void]$sb.Append(': ') }
        elseif (-not [char]::IsWhiteSpace($c)) { [void]$sb.Append($c) }
    }
    $sb.ToString() + "`n"
}

function Save-Catalog($cat) {
    $json = $cat | ConvertTo-Json -Depth 20 -Compress
    # PowerShell 5.1 이 ' < > & 를 \u 로 바꾼다 — 읽기 좋게 되돌림 (JSON 으로는 같은 값)
    $json = $json -replace '\\u0027', "'" -replace '\\u003c', '<' -replace '\\u003e', '>' -replace '\\u0026', '&'
    [IO.File]::WriteAllText($CatalogPath, (Format-Json $json), (New-Object Text.UTF8Encoding $false))
    Write-Host "catalog.json 저장"
}

function Get-Sha256($path) { (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() }

# gh 가 stderr 에 쓰는 안내('release not found' 등)를 PowerShell 5.1 이 오류로 바꿔 멈추지 않게 — 종료 코드만 본다
function Test-Gh {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & gh @args 2>&1 | Out-Null; return ($LASTEXITCODE -eq 0) }
    finally { $ErrorActionPreference = $old }
}

function Test-Release($tag) { Test-Gh release view $tag -R $Repo }

function Ensure-Release($tag, $title, $notes, [switch]$NotLatest) {
    if (Test-Release $tag) { return }
    $a = @('release', 'create', $tag, '-R', $Repo, '--title', $title, '--notes', $notes)
    if ($NotLatest) { $a += '--latest=false' }
    & gh @a
    if ($LASTEXITCODE -ne 0) { throw "릴리스 $tag 를 만들지 못했습니다" }
}

# gh 를 부른다 — 실패(종료 코드 ≠ 0)면 gh 가 한 말과 함께 멈춘다. stderr 안내가 PowerShell 5.1 에서 오류로 바뀌어 엉뚱하게 멈추지 않게
function Invoke-Gh {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & gh @args 2>&1
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $old }
    $text = (@($out) | ForEach-Object { "$_" }) -join "`n"
    if ($code -ne 0) { throw "gh $($args[0]) $($args[1]) 실패 (코드 $code): $text" }
    $text
}

# gh ... --json 을 읽는다 — 빈 답 · 깨진 JSON 이면 몇 번 다시 (GitHub 가 잠깐 빈 답을 줄 때가 있다)
function Get-GhJson {
    $last = $null
    for ($i = 0; $i -lt 4; $i++) {
        try {
            $old = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try { $out = & gh @args 2>$null; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $old }
            $text = (@($out) | ForEach-Object { "$_" }) -join "`n"
            if ($code -eq 0 -and $text.Trim()) { return ($text | ConvertFrom-Json) }
            $last = "코드 $code, 답 $($text.Length)자"
        } catch { $last = $_.Exception.Message }
        Start-Sleep -Seconds 3
    }
    throw "gh $($args -join ' ') 를 읽지 못했습니다 ($last)"
}

# 릴리스 본문 (한글 그대로 — 위의 UTF-8 설정이 있어야 깨지지 않는다)
function Get-ReleaseBody($tag) { (Get-GhJson release view $tag -R $Repo --json body).body }

# 릴리스 파일들 {이름 → digest('sha256:…')}
function Get-AssetDigests($tag) {
    $d = @{}
    foreach ($a in @((Get-GhJson release view $tag -R $Repo --json assets).assets)) { $d[$a.name] = "$($a.digest)" }
    $d
}

# 빌드한 소스 — git 짧은 커밋 (커밋 안 한 고침이 있으면 '+고침'). 못 읽으면 '?'
function Get-SourceRev {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $rev = (& git -C $Root rev-parse --short HEAD 2>$null) -join ''
        if ($LASTEXITCODE -ne 0 -or -not $rev) { return '?' }
        $dirty = (& git -C $Root status --porcelain --untracked-files=no 2>$null) -join ''
        if ($dirty) { $rev += '+고침' }
        return $rev
    }
    finally { $ErrorActionPreference = $old }
}

function Get-AssetNames($tag) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $names = gh release view $tag -R $Repo --json assets -q '.assets[].name' 2>$null
        if ($LASTEXITCODE -ne 0) { return @() }
        return @($names)
    }
    finally { $ErrorActionPreference = $old }
}
