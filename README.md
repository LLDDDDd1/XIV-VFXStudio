# FFXIV VFX Studio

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
| `src/VfxEditor.App/` | `FFXIV-VFX-Studio.exe`: desktop editor (Win32 + D3D11 + Dear ImGui host around the upstream editor windows). |
| `blender/` | Blender add-on and the effect description format. |
| `bridge/` | Dalamud plugin that shows edits in the running game. |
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
.\src\VfxEditor.App\bin\x64\Debug\net10.0-windows\FFXIV-VFX-Studio.exe
```

- All upstream editors (AVFX, TMB, SCD, ULD, physics, materials, …) open inside one window; File → Open game file
  (Ctrl+G) searches the bundled path lists, File → Open local file (Ctrl+O) or drag-and-drop opens local files.
- The upstream pickers (game items, actions, emotes, Penumbra, recent) read the game's Excel sheets and icons
  through Lumina.
- Settings, window layout (`imgui.ini`), log (`FFXIV-VFX-Studio.log`) and temp files live in `%APPDATA%\VfxEditorStandalone`.
- Self-test: `FFXIV-VFX-Studio.exe --open <game path> [--show-source] --capture out.png --frames 200` renders, saves the
  window as PNG and exits.
- "Update"/"spawn" buttons that push into the running game do nothing; use 推送到游戏 in the export window with the bridge plugin.
- All `.pap` and `.sklb` editing works without the game: embedded timelines, adding and removing animations, moving and adding bones.

### Two interfaces

The docked interface is the default: outliner left, preview in the middle, node graph and timeline below, settings and curves right. What is selected shows in the editor on the
right. `经典界面 / Classic interface` at the right end of the menu bar switches to the classic one (floating windows, Chinese and English together) and back.
The outliner is a tree of what uses what; drag selected nodes onto another to give them a new parent (Ctrl keeps the old one). The timeline and curve panels carry the
preview's controls and its playhead: drag the ruler to scrub, `[` and `]` trim to the playhead, K keys there. A right click in the node graph
adds, connects and cuts. Pickers and the material library are windows of their own with a place on the task bar (界面 → 弹出窗口用独立窗口 turns that off).
Every window can be dragged by its title or tab into the main window and out again, or placed by a right click on it; the layout is remembered. A fault in one window is shown there and does not end the program.
Switching takes effect at once and keeps open files, unsaved edits and undo. The choice is remembered, and each interface has its own layout.

`界面 View` picks the language of each interface (中文, English or both) and resets the docked layout. Hold F4 to see the original English names.
`--modern` and `--classic` pick an interface at start. Settings are in `interface.json` in the config directory.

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

| Distortion, soft particles, screen copies (heat haze), normal, reflection and palette textures | the formulas of the game's own apricot shaders |
| Events on timelines | triggers, fades, letting loops go, ending the effect; 触发 in the preview pulls a trigger (0 is how the game stops a lasting effect) |
| Effectors | point and directional lights on the characters; camera shake and radial blur (approximate, 显示 Show… turns them off) |
| Sound | emitter sounds and a skill's sound events, from the open mod or the game (声音 Sound turns them off) |

Not modelled: reflections of the screen, other blurs and camera binders. Textures come from the game install: of the 18206 that 7525 effects use, 18193 load (9 cube maps
and 4 files the game does not have are left).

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
posed by the game's own tables; effects bound to the weapon follow it. Facial expressions and
weapons that appear only for the skill are played; camera moves, invisibility and the held weapon's own movement are not. CLI: `vfx skill <tmb>` lists it, `--out sheet.png
--frames 0:0:9` renders it. MCP: `vfx_skill`, `vfx_render_skill`.

### Effect mods

File > 打开特效模组 Open effect mod (or drop a `.pmp` on the window) lists a Penumbra mod's files by option; clicking one
opens it. While a mod is open its files stand in for the game's, so custom textures show in editors and previews. The mod
itself is never written to. CLI: `vfx mod <pmp> [text] [--ext avfx]`, `vfx mod <pmp> --check`, and `--use-mod <pmp>` with any
command. MCP: `vfx_mod`.

### Replacing a skill

编辑器 Editors > 技能替换 Replace skill makes one skill look like another: its animation, its effects and sounds, or both. The
preview plays the result at once and an export includes it. Effects live on a skill's timeline and its animation in a `.pap` per
race, so they can be exchanged separately. Spells play shared animations and have no file of their own: they can only take
effects, or another spell's animation. Cast bars' own effects stay as they are. A project file keeps replacements.
CLI: `vfx skills`, `vfx replace`. MCP: `vfx_find_skills`, `vfx_replace_skill`.

### Animations, skeletons, Blender

Opening a `.pap` shows its animations with the timeline embedded in each: edit that, add a copy of an animation with +, play it (预览
Preview), or take the movement to Blender as glTF and back, additive animations included. Monsters, demihumans and weapons work too. Opening a `.sklb` shows its bones as a tree and in
3D to move, rename, add and delete. 编辑器 Editors > 角色动作 Animations replaces a game animation for every race at once.

Effects can be made in Blender with the add-on in `blender/`, starting from nothing or from a game effect taken apart (see its README). CLI: `vfx animation`, `vfx spec`. MCP: `vfx_animations`,
`vfx_export_animation`, `vfx_import_animation`, `vfx_export_skeleton`, `vfx_import_skeleton`, `vfx_export_spec`, `vfx_import_spec`.

### Showing edits in the game

`bridge/VfxStudio` is the game side: a Dalamud plugin called **VFX Studio** (`/vfxstudio` opens its window).
它把编辑器改过的文件作为 Penumbra 临时模组放进游戏，并在你的角色身上播放：正在预览的技能（.tmb，连同它的特效和声音）、动作编辑器里的动作（.pap）、
或者特效本身（在脚下生成，跟着角色走）。只调用游戏自己的函数，不挂钩子。
It shows the editor's changed files as a temporary Penumbra mod and plays them on your character: the skill in the preview (its .tmb, with its
effects and sounds), the animation in the animation editor (.pap), or the effect itself at your feet. It calls the game's functions and hooks nothing.

- 编辑器预览工具栏：**发送到游戏**（推送并播放）、**实时同步**（每次改动停手 0.6 秒后自动推送并重播）、**停止**。
  Preview toolbar: **发送到游戏** Send to game (push and play), **实时同步** Live (each change goes over 0.6 s later and plays again), **停止** Stop.
- 游戏里 `/vfxstudio`：最近发来的文件、正在播放什么、出了什么错，以及“再播放一次 / 停止 / 撤回改动”按钮。
- CLI: `vfx game status|recent|stop|clear`, `vfx game play effect|timeline|emote <target>`, `vfx game push <game path=file>… [--play kind --target X]`,
  `vfx game timelines <text>`. MCP: `vfx_push_to_game` (with `playKind`/`playTarget`), `vfx_play_in_game`, `vfx_stop_in_game`, `vfx_game_status`,
  `vfx_find_timeline`, `vfx_game_files`.
- 安装 / Install: ready-made packages in `dist/` (see `dist/README.md`), or `dotnet build bridge/VfxStudio -c Release`, then in the game `/xlsettings` > Experimental > Dev Plugin Locations: add
  `bridge\VfxStudio\bin\Release\VfxStudio.dll`, and enable VFX Studio in `/xlplugins`. Needs Penumbra.
- The communication is tested against a stand-in for the game (`tests/VfxEditor.McpSmoke`); the plugin itself has not run in the game yet.

### Node graph, outliner and shortcuts

File > 新建特效 New effect starts an empty one. The node graph (Tab in the preview) shows an effect as connected nodes: pull links from the
dots, Shift+A adds nodes, Ctrl+right-drag cuts, and the selected node's settings are beside it. The outliner (N) lists every node to select
many and recolour, resize, speed up, delay, hide, copy or delete them together. In the preview, click or B selects and G / R / S move, rotate
and scale, as in Blender. Curve keys and timeline rows can be box- or multi-selected too. F1 lists all keys. MCP: `vfx_batch`.

### Curves and automatic movement

- The curve editor draws the line the game follows. Selected keys have Bezier handles; the buttons above the graph smooth, ease, flip and loop.
- `圆周运动 Circle` (there and in the outliner) writes the keys for going round: plane, radius, speed, centre, swings, helixes. Several nodes can be spread over the circle.
  `波形 Wave` writes sine, cosine, tangent, triangle, square, saw and random curves. AI clients have `vfx_batch` `circle`.
- Frame, X, Y, Z and Enter add keys on all axes; `I` adds them at the mouse. Ctrl+C / V / X work on keys and on timeline entries.
- Wheel zooms, Ctrl+wheel only time, Shift+wheel only values.

### Lights

`编辑器 → 灯光 Lights` shows a model (.mdl from disk or the game, FBX, glTF) where the effect plays and places point lights at its bones and bind points, or where it
is clicked. A timeline starts the lights directly and each holds its own position, as in the game's scenery effects, so no emitter carries them. Lights can also follow the
nearest bind point of the character. They show as little suns in the preview and move with G, S, Shift+D and X like everything else. Bones without a skeleton are estimated
from the mesh (marked ~).

### Example: `examples/starfall`

A limit break made from a description: `make.py` writes its textures, meshes and `starfall.json` / `starfall_hit.json`, and `vfx spec starfall.json starfall_hit.json --out x.pmp` packs both
into a mod that replaces the bard's Sagittarius Arrow. Open the descriptions with File → Open effect description to edit and preview it.

### How many particles

An emitter stops with its row in the timeline, or before that when its life is over; the timeline darkens the rest of the row. In a row without an end it goes on
whatever its life says. No more children than its child limit
(子对象上限, `ClCn`) are there at once: the preview keeps to it, says when one is reached, and raises it with a click. −1 is no limit. The preview itself stops at 20000.

### Selecting in the preview

A click picks the particle that shows there, not its centre; clicking again takes the next one underneath. A right click (preview, outliner, node graph) lists
everything under the mouse and selects by type, blending, texture or what emits what. A right drag still pans.

### Material library

编辑器 → 素材库 makes 68 kinds of effect textures (flares, fire, smoke, lightning, magic circles, noise) and puts them on the selected particles; they are
exported with the effect. `vfx texture` and the MCP tool `vfx_make_texture` do the same. The generators are those of
[EffectTextureMaker](https://mebiusbox.github.io/contents/EffectTextureMaker/) (pixy.js, MIT), translated to HLSL by `tools/texture-maker`. About 40 of its shader
files name Shadertoy entries as their source; check those before selling the program itself. Textures made with the tool are CC0.

### Physics

Opening a `.phyb` shows it at work: the character wears the hair or gear it belongs to and moves, with chains and collision shapes drawn over it. Right click a
bone to make a chain or a collision shape that fits the body, drag shapes to move and resize them, drag a chain to pull at it, and set its feel with the sliders
on the left (`PhybEdit.cs`, `PhysicsView.cs`). M mirrors, X deletes. How it works: a chain is a row of bones plus a nameless tip; each point falls, is slowed
by damping and drawn back to the animation, must stay in its cone, and is pushed out of the shapes its flags name. Those may come from another file: the
game's hair uses the shoulders of the body's. Corrections also move the bone above, matched to measurements in the game.

Skill playback sways hair and clothes by the skeleton's `.phyb` files (approximate, `PhysicsSway.cs`); 摇摆 Physics turns it off and the
wind slider blows from the front. Open the character's `.phyb` in its editor and changes show while the skill plays.

### Exporting a mod

File > 导出模组 Export mod (Ctrl+E) lists every edited file and replaced texture with the game path it replaces, and writes a
Penumbra `.pmp`: a new mod, or a copy of the open mod with those files replaced and its options kept. Custom files the
export needs from the open mod (textures, models, sounds, a skill's animations) are taken along. Each file is checked first:
it must read back, its references must exist, and settings known to crash the game stop the export. The open mod and
the game are never written to. 分组/选项 (`颜色/蓝色`) makes a file a choice in Penumbra; options that replace the same path exclude each other.
In a copy of the open mod, the groups it already has can be extended (write `group / option` when names have slashes). CLI: `vfx export`, `vfx check`. MCP: `vfx_export_mod`.

The editor remembers what the replaced game files looked like. When a game update has changed one, it says at the next start which exported
mods to make again. MCP: `vfx_outdated_mods`.

### Projects

Ctrl+S saves everything being worked on as a `.vfxproj`: open documents with their unsaved edits, node graph layouts, skill replacements,
imported animations and textures, the open mod and the view. The editor also keeps a copy by itself every minute something changed (the last 8,
File > 自动保存的副本) and offers the latest after a crash. Opening a project never changes game files or the files it came from.

A `.vfxproj` is a zip: `project.json` (`"format": "ffxiv-vfx-project"`, `"version": 1`) and the files it names under `files/`.
CLI: `vfx project <file> [--out x.pmp]`. MCP: `vfx_save_project`, `vfx_open_project`.

## AI (MCP)

`vfx mcp` runs an MCP server on stdio. Example client config: `mcp-config.example.json`. While the desktop editor is open the AI works on the
same documents, so its edits show there at once and can be undone with Ctrl+Z; `--headless` gives it a session of its own.
Tools: `vfx_status`, `vfx_find_paths`, `vfx_exists`, `vfx_open`, `vfx_documents`, `vfx_close`,
`vfx_inspect`, `vfx_parameter`, `vfx_set`, `vfx_undo`, `vfx_redo`, `vfx_save`, `vfx_logs`,
`vfx_render_frame`, `vfx_render_sequence`, `vfx_character_presets`, `vfx_character`, `vfx_mod`, `vfx_skill`,
`vfx_render_skill`, `vfx_find_skills`, `vfx_replace_skill`, `vfx_export_mod`.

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
| `.pap` | 3223 / 3223 byte-identical (one race's action and emote files) |
| `.sklb` | 463 / 464 byte-identical (player skeletons; one has an unknown version and is refused) |

Structural edits through MCP: `vfx_add_node`, `vfx_remove_node`, `vfx_add_item`, `vfx_remove_item`, `vfx_assign`, `vfx_curve`.

Exported mods, written animations and skeletons, and the bridge plugin have not been tried in the game yet.
