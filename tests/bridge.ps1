# The link between the editor and Blender, both ways, for an effect, an animation, a skeleton and a model.
# powershell -File tests/bridge.ps1 [-Blender F:\path\blender.exe]   (needs the game files, like regression.ps1)
# -Only effect,model runs just those, so that two can run side by side
param( [string]$Blender = "blender", [string[]]$Only = @() )
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$exe = Join-Path $root "src/VfxEditor.App/bin/x64/Debug/net10.0-windows/XIV-VFXStudio.exe"
$work = Join-Path ([IO.Path]::GetTempPath()) "vfx-bridge-test-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
$env:FFXIV_VFX_BRIDGE = Join-Path $work "link"   # not the real link folder: a running editor or Blender is left alone
$cases = @(
    @{ Name = "effect";    Open = "vfx/action/mgc_stone1/eff/mgc_ston1t0h.avfx";                   Expect = "已从 Blender 更新：" },
    @{ Name = "animation"; Open = "chara/human/c0101/animation/a0001/bt_common/emote/clap.pap";     Expect = "已从 Blender 更新动作" },
    @{ Name = "skeleton";  Open = "chara/human/c0101/skeleton/base/b0001/skl_c0101b0001.sklb";     Expect = "已从 Blender 更新骨骼：移动 1 根，新增 1 根" },
    @{ Name = "model";     Open = "chara/equipment/e0469/model/c0101e0469_top.mdl";                Expect = "已从 Blender 更新模型：移动了 879 个顶点" }
)
$Only = @( $Only | ForEach-Object { $_ -split "," } | Where-Object { $_ } )
foreach( $name in $Only ) { if( $cases.Name -notcontains $name ) { throw "no such case: $name" } }
if( $Only.Count -gt 0 ) { $cases = @( $cases | Where-Object { $Only -contains $_.Name } ) }
$failed = 0
foreach( $case in $cases ) {
    $config = Join-Path $work "config-$($case.Name)"
    New-Item -ItemType Directory -Force $config | Out-Null
    Remove-Item -Recurse -Force $env:FFXIV_VFX_BRIDGE -ErrorAction SilentlyContinue
    $log = Join-Path $work "$($case.Name).log"
    $side = Start-Process $Blender -ArgumentList @( "-b", "--factory-startup", "-P", "`"$root/blender/test_bridge.py`"", "--", "`"$root/blender`"", "`"$log`"", "90" ) -PassThru -WindowStyle Hidden
    for( $i = 0; $i -lt 60 -and -not ( Test-Path "$env:FFXIV_VFX_BRIDGE/blender.json" ); $i++ ) { Start-Sleep -Milliseconds 500 }
    & $exe --config $config --open $case.Open --capture (Join-Path $work "$($case.Name).png") --frames 2400 --input "200 key Ctrl+B" | Out-Null
    $side.WaitForExit()
    $notes = Get-Content (Join-Path $config "XIV-VFXStudio.log") -Encoding UTF8 | Where-Object { $_ -match "\[notice\]" }
    if( $notes -match [regex]::Escape( $case.Expect ) ) { Write-Host "ok   $($case.Name)" }
    else { $failed++; Write-Host "FAIL $($case.Name)"; $notes | Write-Host; if( Test-Path $log ) { Get-Content $log -Encoding UTF8 | Write-Host } }
}
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
if( $failed ) { Write-Host "$failed FAILED"; exit 1 } else { Write-Host "BRIDGE PASSED" }
