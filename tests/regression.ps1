# Regression check: builds everything, round-trips the bundled game path lists through the parsers,
# and runs the MCP end-to-end smoke test. Needs the game install (auto-detected from XIVLauncher/XIVLauncherCN).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
dotnet build "$root\VfxEditor.Standalone.sln" -p:Platform=x64 -v:q -clp:NoSummary
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
$bin = "$root\src\VfxEditor.Cli\bin\x64\Debug\net10.0-windows"
$vfx = "$bin\vfx.exe"
foreach ($list in 'common_vfx', 'common_tmb', 'common_shpk', 'common_uld') {
    Write-Host "== round-trip $list"
    & $vfx roundtrip --list "$bin\Files\$list" | Select-Object -Last 6
}
Write-Host '== MCP smoke test'
dotnet run --project "$root\tests\VfxEditor.McpSmoke" --no-build -- $vfx
