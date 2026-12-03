# VFX Editor Standalone

FF14 VFX editor that runs without the game. Built on the upstream VFXEditor format code (MIT) with a
standalone host: game files are read straight from the install with Lumina, edits go through the upstream
command system (undo/redo), and an MCP server lets AI clients drive the same editing session.
Overall plan: see the "FF14 独立特效编辑器 总体方案" doc.

## Layout

| Path | What |
| --- | --- |
| `src/VfxEditor/` | Upstream VFXEditor source + `Standalone/` (compat layer, host, headless core). See `Standalone/UPSTREAM.md`. |
| `src/VfxEditor.Automation.Core/` | Upstream AI-edition snapshot/parameter helpers (JSON envelope, bounded inspection). |
| `src/VfxEditor.Cli/` | `vfx.exe`: CLI and MCP server. |
| `src/VfxEditor.App/` | `VfxStudio.exe`: desktop editor (Win32 + D3D11 + Dear ImGui host around the upstream editor windows). |
| `tests/` | `regression.ps1` (round-trip + MCP), `VfxEditor.McpSmoke` (end-to-end MCP test). |

## Build and run

```powershell
dotnet build VfxEditor.Standalone.sln -p:Platform=x64
$vfx = ".\src\VfxEditor.Cli\bin\x64\Debug\net10.0-windows\vfx.exe"
& $vfx doctor
& $vfx info vfx/common/eff/cmc_d0m.avfx
& $vfx inspect bgcommon/hou/common/vfx_hou_out1/eff/o_fire0001_o.avfx Main --depth 1
& $vfx roundtrip --list .\src\VfxEditor.Cli\bin\x64\Debug\net10.0-windows\Files\common_vfx
```

The game install is found from XIVLauncher / XIVLauncherCN settings; override with `--game <dir>` or
`VFXEDITOR_GAME_PATH`. Requires Windows x64 and the .NET 10 SDK.

## Desktop editor

```powershell
.\src\VfxEditor.App\bin\x64\Debug\net10.0-windows\VfxStudio.exe
```

- All upstream editors (AVFX, TMB, SCD, ULD, physics, materials, …) open inside one window; File → Open game file
  (Ctrl+G) searches the bundled path lists, File → Open local file (Ctrl+O) or drag-and-drop opens local files.
- The upstream pickers (game items, actions, emotes, Penumbra, recent) read the game's Excel sheets and icons
  through Lumina.
- Settings, window layout (`imgui.ini`), log (`VfxStudio.log`) and temp files live in `%APPDATA%\VfxEditorStandalone`.
- Self-test: `VfxStudio.exe --open <game path> [--show-source] --capture out.png --frames 200` renders, saves the
  window as PNG and exits.
- "Update"/"spawn" buttons that push into the running game do nothing until the bridge plugin exists.

### Live preview (approximate)

The 实时预览 / Live Preview window plays the AVFX open in the active VFX editor. The runtime
(`src/VfxEditor/Standalone/Preview/`) reads the parsed file every frame, so edits show up immediately.
Left-drag orbits, right/middle-drag pans, the wheel zooms; play/pause/step/restart, speed, loop and a frame slider
(seeking re-simulates deterministically from frame 0).

| Covered | Notes |
| --- | --- |
| Scheduler → timeline → emitter → particle chain | timeline loops, item start/end, emitter life, child emitters (depth 3) |
| Emitters | point, cone and cone cap (forward), sphere, cylinder, model points; items created at birth, on the interval or at the end; inheritance as whole matrices; the effect's revised scale / colour |
| Curves | game curve math (ported from the offline glamour previewer): the arriving key's type picks the interpolation, splines are Hermite with byte-quantised X/Y tangent weights, repeat/add boundaries; random types, axis connect. The editor's curve graph still draws upstream's Bezier approximation |
| Particle motion | travel, air resistance, gravity, velocity rotation, loops, overridden and random lifetimes; "simple animation" bursts (sparks, debris, petals) |
| Colour | RGB × brightness, alpha, scale curves; inherited from the emitter |
| Textures | all four colour layers (TC1-TC4) combined as in the game's apricot pixel shaders: first-layer switches, mul/add/sub/max/min, colour-to-alpha, wrap/clamp/mirror, animated UV sets; an enabled layer without a texture hides the particle |
| Geometry | billboards (Parameter, Powder), planes (Quad, Windmill, Decal) by direction base, rings (Disc, DecalRing), polygons, embedded model meshes (Model, LightModel), strips (Line, Laser, Polyline incl. connect-to-target), ModelSkin/Dissolve as a glow on the caster |
| Binders | caster at the origin facing +Z and a target (default 6 m, adjustable); bind point ids resolved through the race's eid (offset and rotation) on its real skeleton; follow-orientation and the per-race effect scale; Origin / FitGround / DamageCircle / ByName; Point, Linear and Spline travel |
| Blending | the game's blend states for every draw mode, drawn in floating point and tone mapped (the tone curve is ours) |

Not modelled: effectors, distortion and screen-copy layers (such particles are skipped), normal/reflection/palette
textures, lighting, soft particles, polyline trails (PositionHistory), camera binders, timeline clips and triggers.

#### Reference character (角色 Character)

The preview's caster and target are a real character model assembled per equipment slot, like the game does
(`CharacterSetup`, saved to `preview-character.json` next to the config):

- **Appearance preset**: a game-saved `FFXIV_CHARA_NN.dat` (212 bytes, checksum-verified, read-only) gives race,
  face, hair and tail / Viera ears for every slot nothing else fills. Presets are found under the install's
  `My Games/FINAL FANTASY XIV - A Realm Reborn` (CN client) and `Documents/My Games/...`, plus recently picked
  files; any `.dat` can be picked with File…. The default is the bundled `Files/DefaultCharacter.dat`
  (Hyur Midlander ♂, face 5, hair 1). Races without their own bare body borrow their parent's, reshaped by
  the game's racial deformer (human.pbd).
- **Skeleton and pose**: the race's real skeleton (.sklb, with face / hair / gear partials) in the first frame of its
  idle animation; meshes follow their bone weights.
- **Base mods**: mods underneath everything, such as custom skeletons (IVCS) and body replacements; their skeletons,
  models and deformer stand in for the game's. Bones the skeleton lacks follow the bone they share most weight with.
- **Mods**: a Penumbra `.pmp` or unpacked mod folder places each model it replaces into its slot (body, head,
  hands, legs, feet, accessories, weapons, tail); slots can also take a single `.mdl`, FBX or glTF file.
- **Effect slot**: equipment and weapon effects bind to the chosen slot model's own bind points (mdl EIDs).

MCP: `vfx_character_presets`, `vfx_character` (preset / race / mod / parts / attach slot).
CLI: `vfx character --list-presets`, `vfx character --preset default|<FFXIV_CHARA_NN.dat>`,
`vfx character --mod <mod.pmp> --attach Body`, `vfx character --part Hair=<path>`; `--no-preset`, `--no-base`.
Also `--base-mod <pmp>` / `--no-base-mods`, `--idle-pose` / `--bind-pose`, `--bind` (bind point positions and axes).

Effects and skill timelines both run at 30 frames per second. Assumptions to verify against the game, adjustable in the
preview's 校准 / Calibrate popup: strip width units (0.25 m), DecalRing radius (0.5 × scale), plane size (1 × scale).

### Whole skills

技能 / Skill… in the preview (or 播放技能 next to a mod's option) plays an action timeline, `chara/action/….tmb`: the
character performs the skill's animations, from the weapon's battle stance and back, while every effect on the timeline and
on the animations' own timelines starts at its moment. Effects open in the editor are used live. The
caster holds the weapon the skill belongs to (a starter item of that kind, or the one chosen in the Character panel), hung and
posed by the game's own tables; effects bound to the weapon follow it. Sounds, camera moves,
summoned weapons, invisibility and facial animation are not played. CLI: `vfx skill <tmb>` lists it, `--out sheet.png
--frames 0:0:9` renders it. MCP: `vfx_skill`, `vfx_render_skill`.

### Effect mods

File > 打开特效模组 Open effect mod (or drop a `.pmp` on the window) lists a Penumbra mod's files by option; clicking one
opens it. While a mod is open its files stand in for the game's, so custom textures show in editors and previews. The mod
itself is never written to. CLI: `vfx mod <pmp> [text] [--ext avfx]`, `vfx mod <pmp> --check`, and `--use-mod <pmp>` with any
command. MCP: `vfx_mod`.

## AI (MCP)

`vfx mcp` runs an MCP server on stdio. Example client config: `mcp-config.example.json`.
Tools: `vfx_status`, `vfx_find_paths`, `vfx_exists`, `vfx_open`, `vfx_documents`, `vfx_close`,
`vfx_inspect`, `vfx_parameter`, `vfx_set`, `vfx_undo`, `vfx_redo`, `vfx_save`, `vfx_logs`,
`vfx_render_frame`, `vfx_render_sequence`, `vfx_character_presets`, `vfx_character`, `vfx_mod`, `vfx_skill`,
`vfx_render_skill`.

The two render tools run the live-preview runtime offscreen in the MCP process (its own D3D11 device, textures
included) and return a PNG plus particle counts, so a client can edit, look, and adjust:
`vfx_render_frame` renders one frame (camera presets side / front / back / top / caster / target, or explicit
yaw / pitch / distance); `vfx_render_sequence` renders up to 16 evenly spaced frames into one contact sheet.
CLI equivalent: `vfx render <avfx> --frame 120 --out frame.png` or `--sheet 0:120:8`.
Edits stay in memory until `vfx_save`, which re-parses the output before writing and never overwrites
without `overwrite=true`. Game files are never modified.

## Status (phase 0)

Round-trip against the CN client 2026.11.03 (parse, write back, byte compare):

| Format | Result |
| --- | --- |
| `.avfx` | 4484 / 4484 byte-identical (bundled path list) |
| `.tmb` | 2582 / 2582 byte-identical |
| `.shpk` | 50 / 50 byte-identical |
| `.uld` | 1160 identical, 5 mismatches, 1 parse exception, 16 paths not in this client |
| `.phyb` `.eid` `.mtrl` `.mdl` `.scd` | samples byte-identical |
| `.skp` `.pbd` | upstream verifies with ignored ranges (verified / partial) |
| `.atch` | upstream marks verification unsupported |
| `.kdb` | sample flagged by upstream's connection check |
| `.pap` `.sklb` | not yet: upstream uses the game's Havok runtime; needs the standalone Havok layer |

Not done yet: the remaining particle types and binders in the preview, structural edits through MCP (add/remove nodes, curve keys),
VFX spec JSON + Blender pipeline, Havok, bridge plugin, mod export from the CLI.
