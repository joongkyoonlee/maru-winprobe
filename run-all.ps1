<#
  Maru 미확인 4항목 Windows 실측 — 한 번에 실행
  대상: 샌드박스(AppContainer+작업 개체), 데스크톱 조작(입력·창 전환·캡처), node-pty(Node·Electron 45), 384차원 임베딩

  사용(관리자 아님, 일반 PowerShell 창에서):
    Set-ExecutionPolicy -Scope Process Bypass
    .\run-all.ps1                    # 전부
    .\run-all.ps1 -Only sandbox,pty  # 일부만 (sandbox, desktop, pty, embed)
    .\run-all.ps1 -MaruDir "C:\경로\Maru"   # Maru 설치 폴더가 있으면 부품 파일 존재·서명도 기록

  결과: results\<시각>\ 아래 *.json, desktop-capture.png, summary.md
  주의: desktop 시험이 도는 약 15초 동안 마우스·키보드를 만지지 마세요. 시험용 창 2개만 조작합니다.
#>
param(
  [string[]]$Only = @('sandbox', 'desktop', 'pty', 'embed'),
  [string]$MaruDir = '',
  [switch]$Ci
)
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8
$Root = $PSScriptRoot
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$Out = Join-Path $Root "results\$Stamp"
$Build = Join-Path $Root 'build'
New-Item -ItemType Directory -Force -Path $Out, $Build | Out-Null
$Log = @()
function Step($m) { Write-Host "`n=== $m ===" -ForegroundColor Cyan; $script:Log += "## $m" }

# 환경 기록
$os = Get-CimInstance Win32_OperatingSystem
$envInfo = [ordered]@{
  time = (Get-Date).ToString('s'); computer = $env:COMPUTERNAME; os = "$($os.Caption) $($os.Version) build $($os.BuildNumber)"
  arch = $env:PROCESSOR_ARCHITECTURE; ps = $PSVersionTable.PSVersion.ToString()
  elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  node = (& node -v 2>$null); python = (& python --version 2>$null); ci = [bool]$Ci
}
$envInfo | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $Out 'env.json')
$envInfo.GetEnumerator() | ForEach-Object { Write-Host ("{0,-10} {1}" -f $_.Key, $_.Value) }

# C# 컴파일러(.NET Framework 4.x 기본 내장)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

if ($Only -contains 'sandbox') {
  Step '샌드박스 (AppContainer + 작업 개체)'
  & $csc /nologo /platform:anycpu /out:"$Build\SandboxProbe.exe" "$Root\sandbox\SandboxProbe.cs"
  if ($LASTEXITCODE -eq 0) { & "$Build\SandboxProbe.exe" $Out } else { Write-Warning '컴파일 실패'; $Log += '- 컴파일 실패' }
}

if ($Only -contains 'desktop') {
  Step '데스크톱 조작 (입력·창 전환·캡처) — 약 15초간 마우스·키보드를 만지지 마세요'
  & $csc /nologo /platform:anycpu /target:exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:"$Build\DesktopProbe.exe" "$Root\desktop\DesktopProbe.cs"
  if ($LASTEXITCODE -eq 0) { if (-not $Ci) { Start-Sleep 3 }; & "$Build\DesktopProbe.exe" $Out } else { Write-Warning '컴파일 실패' }
}

if ($Only -contains 'pty') {
  Step 'node-pty (Node, Electron 45)'
  if (-not (Get-Command node -ErrorAction SilentlyContinue)) { Write-Warning 'Node.js가 없습니다. https://nodejs.org 에서 24 LTS 설치 후 다시 실행하세요.' }
  else {
    Push-Location "$Root\pty"
    & npm install --no-audit --no-fund 2>&1 | Select-Object -Last 3
    & node pty_probe.js $Out node
    # npm 11(Node 24)은 설치 스크립트를 기본 차단해 electron.exe 내려받기가 생략된다(러너 실측) → 내려받기 스크립트를 직접 실행
    if (Test-Path 'node_modules\electron\install.js') { & node 'node_modules\electron\install.js' }
    # electron.exe는 창 프로그램이라 '| Out-Host'로 묶어야 PowerShell이 끝날 때까지 기다린다(PC 실측)
    $electron = Join-Path "$Root\pty" 'node_modules\electron\dist\electron.exe'
    if (Test-Path $electron) { $env:ELECTRON_RUN_AS_NODE = '1'; & $electron pty_probe.js $Out electron | Out-Host; Remove-Item Env:\ELECTRON_RUN_AS_NODE }
    else { Write-Warning 'electron.exe 내려받기 실패 — Electron 시험 생략' }
    Pop-Location
  }
}

if ($Only -contains 'embed') {
  Step '384차원 임베딩 (bekko-embedding-v1-a8m, ONNX Runtime)'
  $py = (Get-Command python -ErrorAction SilentlyContinue)
  if (-not $py) { Write-Warning 'Python이 없습니다. 3.11 이상 설치 후 다시 실행하세요.' }
  else {
    $venv = Join-Path $Root '.venv'
    if (-not (Test-Path "$venv\Scripts\python.exe")) { & python -m venv $venv }
    & "$venv\Scripts\python.exe" -m pip install -q -r "$Root\embed\requirements.txt"
    & "$venv\Scripts\python.exe" "$Root\embed\embed_probe.py" --out $Out
  }
}

if ($MaruDir) {
  Step "Maru 설치본 부품 확인: $MaruDir"
  $rows = foreach ($n in 'maru-sandbox.exe', 'maru-cu.exe') {
    $f = Get-ChildItem -Path $MaruDir -Recurse -Filter $n -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($f) { $sig = Get-AuthenticodeSignature $f.FullName; [ordered]@{ name = $n; path = $f.FullName; bytes = $f.Length; sha256 = (Get-FileHash $f.FullName).Hash; signature = "$($sig.Status)" } }
    else { [ordered]@{ name = $n; path = $null } }
  }
  $rows | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $Out 'maru-parts.json')
  $rows | ForEach-Object { Write-Host ("{0}: {1}" -f $_.name, ($(if ($_.path) { $_.path } else { '없음' }))) }
}

# 요약
$md = @("# Maru Windows 실측 결과 ($Stamp)", '', "- OS: $($envInfo.os) / 관리자: $($envInfo.elevated) / Node: $($envInfo.node) / $($envInfo.python)", '', '| 프로브 | 항목 | 결과 | 근거 |', '|---|---|---|---|')
$totalFail = 0
Get-ChildItem $Out -Filter '*.json' | Where-Object { $_.Name -notin 'env.json', 'embed-manifest.json', 'maru-parts.json' } | ForEach-Object {
  $j = Get-Content $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
  $totalFail += [int]$j.fail
  foreach ($r in $j.results) { $md += "| $($j.probe) | $($r.id) $($r.name) | $($r.status) | $(($r.detail -replace '\|','/'))|" }
}
$md += ''; $md += "실패 합계: $totalFail"
$md | Set-Content -Encoding UTF8 (Join-Path $Out 'summary.md')
Write-Host "`n결과 폴더: $Out" -ForegroundColor Green
Write-Host "요약: $(Join-Path $Out 'summary.md')  (실패 $totalFail 건)"
exit ([int]($totalFail -gt 0))
