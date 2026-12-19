# Runs one or more runtime plans (tools/plans/*.json) against the real game in ONE launch.
# Usage (pwsh): pwsh -File tools\rt_run.ps1 -Plans tools\plans\probe.json[,tools\plans\params.json] [-Out artifacts\runtime] [-NoDeploy] [-NoEnter] [-Sex female|male] [-KeepGame]
# -SimulateMissing abmx,ksox,... sets KKMCP_SIMULATE_MISSING for the game (see Core/SimulatedMissing.cs).
# Plan: {"module":...,"steps":[{... "sex":"male"|"female" (optional: step runs only for that -Sex) ...}]}
# Plan: {"module":"x","steps":[{"name":"01_a","cmd":"maker.status","args":{},"timeout":30,"images":false,"expect":"..."}]}
# Writes <Out>\<module>\<name>.txt (+ image folders) and <Out>\summary.md. The game is stopped by PID at the end.
param(
    [Parameter(Mandatory)][string[]]$Plans,
    [string]$Out = 'artifacts\runtime',
    [switch]$NoDeploy,
    [switch]$NoEnter,
    [string]$Sex = 'female',
    [switch]$KeepGame,
    [string]$SimulateMissing = ''
)
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$game = $env:KOIKATU_DIR
if ([string]::IsNullOrWhiteSpace($game) -or -not (Test-Path -LiteralPath "$game\Koikatu.exe" -PathType Leaf)) { throw 'Set KOIKATU_DIR to your Koikatsu installation.' }
$k = Join-Path $root 'src\KoikatuMakerMCP.Cli\bin\Debug\net8.0\kkmcp.exe'
if (Get-Process -Name Koikatu -ErrorAction SilentlyContinue) { throw 'Koikatu is already running; close it first.' }
New-Item -ItemType Directory -Force $Out | Out-Null

# back up the few files the game itself rewrites
$bk = Join-Path $root ('artifacts\backups\rt-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $bk | Out-Null
foreach ($f in 'UserData\custom\customscene.dat', 'UserData\setup.xml') { if (Test-Path "$game\$f") { Copy-Item "$game\$f" (Join-Path $bk ([IO.Path]::GetFileName($f))) } }
if (Test-Path "$game\BepInEx\config") { Copy-Item "$game\BepInEx\config" (Join-Path $bk 'BepInEx_config') -Recurse }

if (-not $NoDeploy) { & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'deploy.ps1') | Out-Host }
dotnet build src\KoikatuMakerMCP.Cli -nologo -v:q 2>&1 | Select-String 'error' | Select-Object -First 3 | Out-Host

$summary = New-Object System.Collections.Generic.List[string]
function Invoke-Step([string]$module, $step) {
    $dir = Join-Path $Out $module
    New-Item -ItemType Directory -Force $dir | Out-Null
    $name = ($step.name -replace '[\\/:*?"<>|]', '_')
    $argsJson = if ($null -ne $step.args) { $step.args | ConvertTo-Json -Compress -Depth 30 } else { '{}' }
    $af = Join-Path $dir "args_$name.json"
    [IO.File]::WriteAllText($af, $argsJson, (New-Object Text.UTF8Encoding($false)))
    $timeout = if ($step.timeout) { [int]$step.timeout } else { 60 }
    $a = @('--game-dir', $game, '--timeout', "$timeout")
    if ($step.images) { $a += @('--save-images', (Join-Path $dir $name)) }
    $a += @('call', $step.cmd, "@$af")
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $res = (& $k @a 2>&1 | ForEach-Object { "$_" } | Out-String)
    $code = $LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $dir "$name.txt"), $res, (New-Object Text.UTF8Encoding($false)))
    $lines = $res -split "`r?`n" | Where-Object { $_ -and -not $_.StartsWith('#') -and $_.Trim().Length -gt 0 }
    $first = ($lines | Select-Object -First 1)
    if ($first -and $first.Length -gt 160) { $first = $first.Substring(0, 160) }
    $status = if ($code -eq 0) { 'ok' } else { 'ERR' }
    $line = '{0,-9} {1,-3} {2,6} ms  {3}  {4}' -f "$module/$name", $status, $sw.ElapsedMilliseconds, $step.cmd, $first
    Write-Host $line
    $summary.Add("- ``$module/$name`` **$status** $($sw.ElapsedMilliseconds) ms - $($step.cmd) - expect: $($step.expect)")
}

Remove-Item -LiteralPath "$game\BepInEx\KoikatuMakerMCP\endpoint.json" -ErrorAction SilentlyContinue
if ($SimulateMissing) { $env:KKMCP_SIMULATE_MISSING = $SimulateMissing }
$proc = Start-Process -FilePath "$game\Koikatu.exe" -WorkingDirectory $game -PassThru
Set-Content -LiteralPath (Join-Path $root 'artifacts\game.pid') -Value $proc.Id
"game started pid $($proc.Id) at $(Get-Date -Format T)"
try {
    $deadline = (Get-Date).AddMinutes(8)
    $ready = $false
    while ((Get-Date) -lt $deadline -and -not $proc.HasExited) {
        Start-Sleep -Seconds 4
        if (-not (Test-Path "$game\BepInEx\KoikatuMakerMCP\endpoint.json")) { continue }
        $r = (& $k --game-dir $game --timeout 10 call maker.status '{}' 2>&1 | ForEach-Object { "$_" } | Out-String)
        if ($r -match '"titleReady":\s*true') { $ready = $true; break }
    }
    if (-not $ready) { throw 'title screen never became ready' }
    "title ready at $(Get-Date -Format T)"
    if (-not $NoEnter) {
        Invoke-Step 'setup' ([pscustomobject]@{ name = '00_enter'; cmd = 'maker.enter'; args = @{ sex = $Sex }; timeout = 300; expect = 'Maker ready' })
    }
    foreach ($pf in $Plans) {
        $plan = Get-Content -LiteralPath $pf -Raw | ConvertFrom-Json -Depth 40
        $summary.Add("`n## $($plan.module)")
        foreach ($s in $plan.steps) { if ($s.sex -and $s.sex -ne $Sex) { continue }; Invoke-Step $plan.module $s }
    }
    Invoke-Step 'setup' ([pscustomobject]@{ name = '99_log'; cmd = 'sys.log'; args = @{ tail = 600 }; timeout = 30; expect = 'log tail' })
}
finally {
    $summary | Set-Content -LiteralPath (Join-Path $Out 'summary.md') -Encoding utf8
    if (-not $KeepGame) {
        $p = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
        if ($p -and $p.Path -like "$game*") { Stop-Process -Id $proc.Id; "stopped game pid $($proc.Id)" }
    }
}
