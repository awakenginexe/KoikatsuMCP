# Builds a release ZIP and its SHA-256 file in <repo>\artifacts: the plugin DLL (copy to <game>\BepInEx\plugins\KoikatuMakerMCP\),
# the published MCP server and the user documentation.
# Contains no game assemblies, debug symbols or user data. Needs the game folder only for plugin build references (KOIKATU_DIR).
param([string]$Out = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts'))
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$stage = Join-Path $Out 'stage'
$build = @('-c', 'Release', '-nologo', '-v:q', '-p:ContinuousIntegrationBuild=true', '-p:DebugType=None')
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force "$stage\plugin", "$stage\server" | Out-Null

dotnet build "$repo\src\KoikatuMakerMCP.Plugin" @build; if ($LASTEXITCODE) { throw 'plugin build failed' }
Copy-Item "$repo\src\KoikatuMakerMCP.Plugin\bin\Release\net35\KoikatuMakerMCP.dll" "$stage\plugin"

dotnet publish "$repo\src\KoikatuMakerMCP.Server" @build --artifacts-path (Join-Path $Out 'server-build') -o "$stage\server"; if ($LASTEXITCODE) { throw 'server publish failed' }
Get-ChildItem "$stage\server" -Recurse -Include '*.pdb', '*.xml' | Remove-Item -Force

foreach ($f in 'README.md', 'CHANGELOG.md', 'LICENSE', 'NOTICE.md', '.mcp.json.example') { Copy-Item "$repo\$f" $stage }

$version = ([xml](Get-Content -LiteralPath "$repo\Directory.Build.props" -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$name = "KoikatuMakerMCP-$version.zip"
$zip = Join-Path $Out $name
if (Test-Path $zip) { Remove-Item $zip }
# Write entries with forward slashes in a stable order (Compress-Archive in Windows PowerShell 5.1 writes backslashes).
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    $prefix = (Resolve-Path -LiteralPath $stage).Path.TrimEnd('\') + '\'
    Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        $entry = $_.FullName.Substring($prefix.Length).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $archive.Dispose() }
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n", (New-Object Text.UTF8Encoding($false)))
Write-Host "wrote $zip"
Write-Host "sha256 $hash"
