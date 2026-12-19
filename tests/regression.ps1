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
Write-Host '== circle movement'
& $vfx circle-check | Select-Object -Last 2
if ($LASTEXITCODE -ne 0) { throw 'circle-check failed' }
Write-Host '== pose written into a .pap'
foreach ($pap in 'chara/human/c0101/animation/a0001/bt_common/emote/joy.pap', 'chara/human/c0101/animation/a0001/bt_common/resident/idle.pap') {
    & $vfx pose-check $pap | Select-Object -Last 1
    if ($LASTEXITCODE -ne 0) { throw "pose-check $pap failed" }
}
Write-Host '== solo in the preview'
& $vfx solo-check vfx/action/mgc_stone1/eff/mgc_ston1t0h.avfx | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { throw 'solo-check failed' }
Write-Host '== rings and fans'
& $vfx ring-check
if ($LASTEXITCODE -ne 0) { throw 'ring-check failed' }
Write-Host '== effect templates'
& $vfx template-check
if ($LASTEXITCODE -ne 0) { throw 'template-check failed' }
Write-Host '== MCP smoke test'
dotnet run --project "$root\tests\VfxEditor.McpSmoke" --no-build -- $vfx
