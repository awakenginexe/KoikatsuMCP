# Build the plugin and copy it to <GameDir>\BepInEx\plugins\KoikatuMakerMCP\ (our own folder only).
# Refuses to run while the game is running (the DLL would be locked / half-loaded).
# Backs up the game's small config folders once per call into <repo>\artifacts\backups (git-ignored).
param(
    [string]$GameDir = $env:KOIKATU_DIR,
    [string]$Configuration = 'Release',
    [switch]$NoBuild,
    [switch]$SkipBackup
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

if (Get-Process -Name 'Koikatu', 'CharaStudio', 'KoikatuVR' -ErrorAction SilentlyContinue) {
    throw 'The game is running. Close it first (do not kill it blindly: it may hold unsaved work).'
}
if ([string]::IsNullOrWhiteSpace($GameDir)) { throw 'Set KOIKATU_DIR or pass -GameDir.' }
if (-not (Test-Path -LiteralPath "$GameDir\Koikatu.exe" -PathType Leaf)) { throw "Koikatu.exe not found in $GameDir" }

if (-not $NoBuild) {
    dotnet build "$repo\src\KoikatuMakerMCP.Plugin" -c $Configuration "-p:KoikatuDir=$GameDir" -nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw 'plugin build failed' }
}

if (-not $SkipBackup) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $dest = "$repo\artifacts\backups\$stamp"
    New-Item -ItemType Directory -Force $dest | Out-Null
    foreach ($rel in 'BepInEx\config', 'UserData\config', 'UserData\setup.xml') {
        $src = Join-Path $GameDir $rel
        if (Test-Path $src) { Copy-Item $src (Join-Path $dest (Split-Path $rel -Leaf)) -Recurse -Force }
    }
    Write-Host "config backup -> $dest"
}

$dll = "$repo\src\KoikatuMakerMCP.Plugin\bin\$Configuration\net35\KoikatuMakerMCP.dll"
$target = "$GameDir\BepInEx\plugins\KoikatuMakerMCP"
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item $dll $target -Force
Write-Host "deployed $dll -> $target"
