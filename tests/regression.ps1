# Regression check: builds everything, round-trips the bundled game path lists through the parsers,
# and runs the MCP end-to-end smoke test. Needs the game install (auto-detected from XIVLauncher/XIVLauncherCN).
# Everything runs by default. -Only runs the named parts, so that they can run side by side after one build (-NoBuild):
# common_vfx common_tmb common_shpk common_uld circle pose solo uv dye sound copy flat update ring template fields edit pack swap local shader testpack model bones mcp
param([string[]]$Only = @(), [switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$parts = 'common_vfx', 'common_tmb', 'common_shpk', 'common_uld', 'circle', 'pose', 'solo', 'uv', 'dye', 'sound', 'copy', 'flat', 'update', 'ring', 'template', 'fields', 'edit', 'files', 'pack', 'swap', 'local', 'shader', 'testpack', 'model', 'bones', 'mcp'
foreach ($name in $Only) { if ($parts -notcontains $name) { throw "no such part: $name" } }
function Test-Part([string]$name) { $Only.Count -eq 0 -or $Only -contains $name }
$root = Split-Path $PSScriptRoot -Parent
if (-not $NoBuild) {
    dotnet build "$root\VfxEditor.Standalone.sln" -p:Platform=x64 -v:q -clp:NoSummary
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}
$bin = "$root\src\VfxEditor.Cli\bin\x64\Debug\net10.0-windows"
$vfx = "$bin\vfx.exe"
# Files the editor is known not to write back the same (saving them is refused); anything else that fails stops the run
$known = 'ui/uld/CardTripleTriad.uld', 'ui/uld/convertimage.uld', 'ui/uld/convertimage_gcarmy_face.uld', 'ui/uld/iconVerminion.uld', 'ui/uld/ratingviewer.uld', 'ui/uld/xbmitemdetail.uld'
foreach ($list in 'common_vfx', 'common_tmb', 'common_shpk', 'common_uld') {
    if (-not (Test-Part $list)) { continue }
    Write-Host "== round-trip $list"
    $out = & $vfx roundtrip --list "$bin\Files\$list"
    $code = $LASTEXITCODE
    $out | Select-Object -Last 6
    if (-not ($out | Select-String '^total: [1-9]')) { throw "roundtrip $list did not finish" }
    $failed = @($out | Where-Object { $_ -match '^(\S+)\s+(\S+/\S+)' -and $Matches[1] -ne 'missing' } | ForEach-Object { ($_ -split '\s+')[1] })
    $new = @($failed | Where-Object { $known -notcontains $_ })
    if ($new.Count -gt 0) { throw "roundtrip ${list}: $($new -join ', ')" }
    if ($code -ne 0 -and $failed.Count -eq 0) { throw "roundtrip $list failed" }
}
if (Test-Part 'circle') {
    Write-Host '== circle movement'
    & $vfx circle-check | Select-Object -Last 2
    if ($LASTEXITCODE -ne 0) { throw 'circle-check failed' }
}
if (Test-Part 'shader') {
    Write-Host '== sample mod with its own shaders'
    $made = Join-Path ([IO.Path]::GetTempPath()) "vfx-shader-$([Guid]::NewGuid().ToString('N')).pmp"
    try {
        $out = & $vfx shader-demo $made --check
        $code = $LASTEXITCODE
        $out | Select-Object -Last 1
        if ($code -ne 0 -or ($out | Select-String '^ERROR')) { throw 'shader-demo failed' }
    }
    finally { if (Test-Path $made) { Remove-Item $made } }
}
if (Test-Part 'testpack') {
    Write-Host '== the mods for testing a release in the game'
    $made = Join-Path ([IO.Path]::GetTempPath()) "vfx-testpack-$([Guid]::NewGuid().ToString('N'))"
    try {
        $out = & $vfx test-pack $made --no-pictures
        $code = $LASTEXITCODE
        $out | Select-String '^ERROR| options, '
        if ($code -ne 0 -or @($out | Select-String ' options, ').Count -ne 2) { throw 'test-pack failed' }
    }
    finally { Remove-Item $made -Recurse -Force -ErrorAction SilentlyContinue }
}
if (Test-Part 'model') {
    Write-Host '== new models from glTF'
    & $vfx model build-check
    if ($LASTEXITCODE -ne 0) { throw 'model build-check failed' }
    # Faces have two tables other models do not (neck, vertices)
    $faces = foreach ($race in '0101', '0201', '0701', '0801', '1301', '1401', '1501', '1801') { foreach ($n in 1..4) { "chara/human/c$race/obj/face/f000$n/model/c${race}f000${n}_fac.mdl" } }
    & $vfx roundtrip $faces | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { throw 'faces are not written back the same' }
}
if (Test-Part 'bones') {
    Write-Host '== extra skeletons (.est)'
    & $vfx extra-bones --check --every 4
    if ($LASTEXITCODE -ne 0) { throw 'extra-bones check failed' }
}
if (Test-Part 'pose') {
    Write-Host '== pose tools and blank files'
    $out = & $vfx pose 'chara/human/c0101/animation/a0001/bt_common/emote/joy.pap' --check
    $out | Select-Object -Last 1
    if ($out | Select-String '^FAIL') { $out | Select-String '^FAIL|^  \.'; throw 'pose tools or blank files failed' }
    if (-not ($out | Select-String '^PASS  BlankFiles')) { throw 'the pose tools check did not finish' }
    Write-Host '== pose written into a .pap'
    foreach ($pap in 'chara/human/c0101/animation/a0001/bt_common/emote/joy.pap', 'chara/human/c0101/animation/a0001/bt_common/resident/idle.pap') {
        & $vfx pose-check $pap | Select-Object -Last 1
        if ($LASTEXITCODE -ne 0) { throw "pose-check $pap failed" }
    }
}
if (Test-Part 'solo') {
    Write-Host '== solo in the preview'
    & $vfx solo-check vfx/action/mgc_stone1/eff/mgc_ston1t0h.avfx | Select-Object -Last 1
    if ($LASTEXITCODE -ne 0) { throw 'solo-check failed' }
}
if (Test-Part 'uv') {
    Write-Host '== random UV scroll in the preview'
    & $vfx uv-check vfx/monster/c0101/eff/c0101_sp220_t0g.avfx vfx/channeling/eff/chn_m0372_supply_r1.avfx vfx/monster/c0901/eff/c0901sp_11c1c.avfx vfx/channeling/eff/chn_miruna1v.avfx vfx/monster/c0801/eff/c0801sp005c0d1.avfx vfx/monster/c0101/eff/c0101sp20t0t.avfx bgcommon/world/common/vfx_for_bg/eff/b1853bal01_o.avfx
    if ($LASTEXITCODE -ne 0) { throw 'uv-check failed' }
}
if (Test-Part 'dye') {
    Write-Host '== dyes in the preview'
    & $vfx dye-check --every 3
    if ($LASTEXITCODE -ne 0) { throw 'dye-check failed' }
}
if (Test-Part 'sound') {
    Write-Host '== replacing and looping recordings'
    & $vfx sound-check
    if ($LASTEXITCODE -ne 0) { throw 'sound-check failed' }
}
if (Test-Part 'copy') {
    Write-Host '== nodes copied into another effect'
    & $vfx copy-check "$bin\Files\common_vfx" --every 9
    if ($LASTEXITCODE -ne 0) { throw 'copy-check failed' }
}
if (Test-Part 'flat') {
    Write-Host '== pages without tabs'
    & $vfx flat-check
    if ($LASTEXITCODE -ne 0) { throw 'flat-check failed' }
}
if (Test-Part 'update') {
    Write-Host '== the updater'
    & $vfx update-check
    if ($LASTEXITCODE -ne 0) { throw 'update-check failed' }
}
if (Test-Part 'ring') {
    Write-Host '== rings and fans'
    & $vfx ring-check
    if ($LASTEXITCODE -ne 0) { throw 'ring-check failed' }
}
if (Test-Part 'template') {
    Write-Host '== effect templates'
    & $vfx template-check
    if ($LASTEXITCODE -ne 0) { throw 'template-check failed' }
}
if (Test-Part 'fields') {
    Write-Host '== particle properties'
    # Four at once, each with every fourth effect of the list
    $slices = 0..3 | ForEach-Object {
        $slice = $_; $list = Join-Path ([IO.Path]::GetTempPath()) "vfx-fields-$PID-$slice.txt"; $n = 0
        Get-Content "$bin\Files\common_vfx" | Where-Object { ($script:n++ % 4) -eq $slice } | Set-Content $list -Encoding ascii
        $run = Start-Process $vfx "fields-check --list `"$list`"" -NoNewWindow -PassThru -RedirectStandardOutput "$list.log"
        $null = $run.Handle # or its exit code is lost
        [pscustomobject]@{ Run = $run; List = $list }
    }
    $slices | ForEach-Object { $_.Run.WaitForExit(); Get-Content "$($_.List).log" -Tail 5; Remove-Item $_.List, "$($_.List).log" }
    if ($slices | Where-Object { $_.Run.ExitCode -ne 0 }) { throw 'fields-check failed' }
}
if (Test-Part 'edit') {
    Write-Host '== making effects by hand'
    & $vfx edit-check "$bin\Files\common_vfx"
    if ($LASTEXITCODE -ne 0) { throw 'edit-check failed' }
}
if (Test-Part 'files') {
    Write-Host '== files that cannot be saved or read'
    & $vfx files-check
    if ($LASTEXITCODE -ne 0) { throw 'files-check failed' }
}
if (Test-Part 'pack') {
    Write-Host '== mod packing'
    & $vfx pack-check
    if ($LASTEXITCODE -ne 0) { throw 'pack-check failed' }
}
if (Test-Part 'swap') {
    Write-Host '== replaced models'
    & $vfx swap-check tables,head,body,ring,weapon,minion,mount,ornament,monster 4 | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { throw 'swap-check failed' }
}
if (Test-Part 'local') {
    Write-Host '== files of one''s own'
    & $vfx local-check body,head,ring,weapon,minion,mount 2 | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { throw 'local-check failed' }
}
if (Test-Part 'mcp') {
    Write-Host '== MCP smoke test'
    dotnet run --project "$root\tests\VfxEditor.McpSmoke" --no-build -- $vfx
    if ($LASTEXITCODE -ne 0) { throw 'MCP smoke test failed' }
}
if ($Only.Count -eq 0) { Write-Host 'REGRESSION PASSED' } else { Write-Host "PASSED: $($Only -join ', ')" }
exit 0 # a known failure leaves its code behind
