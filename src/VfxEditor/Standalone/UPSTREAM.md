# Upstream VFXEditor code in this project

Everything under `src/VfxEditor/` except `Standalone/` is a copy of upstream
[Dalamud-VFXEditor](https://github.com/0ceal0t/Dalamud-VFXEditor) (MIT, `upstream/VFXEditor-LICENSE.txt`),
taken from the local AI edition 1.9.4.4 (`F:\0codex\ff14 mod\Dalamud-VFXEditor-main`).
The goal is to keep these files mergeable with future upstream releases.

## How the standalone build works

- `Standalone/Compat/` provides the Dalamud API surface upstream uses (ImRaii, Window/WindowSystem,
  FontAwesomeIcon, texture wraps, key enums, style colours) on top of Hexa.NET.ImGui.
  `ImGuiCompat.cs` fills the Dalamud-vs-Hexa ImGui binding gaps with C# 14 extension members.
- `Standalone/Host/` replaces the plugin composition root (`Plugin.cs`, `Plugin.Ui.cs`, `Dalamud.cs`):
  game data comes from Lumina, Penumbra is read from its config/mod folder, and everything that needs the
  running game (spawning, trackers, resource hooks) is an inert stand-in.
- Files excluded from compilation are listed in `VfxEditor.csproj` (resource hooks, trackers, spawn,
  in-game tools tabs, the plugin entry point).

## Line-level patches to upstream files

Each patch is one line, marked with a `standalone:` comment.

| File | Change | Why |
| --- | --- | --- |
| FileBrowser/FileBrowserDialog.Body.cs | `TableGetColumnName` → `TableGetColumnNameS` | Hexa returns `byte*` from the plain variant |
| Formats/AvfxFormat/Nodes/UiNodeGraphView.cs | `unsafe { }` around `drawList.AddText(font, …)` | Hexa overload takes `ImFont*` |
| Formats/AvfxFormat/Views/Sequencer/ImGuiSequencer.cs | same as above | same |
| Formats/TextureFormat/Ui/TextureView.cs | same as above | same |
| Formats/AvfxFormat/Curve/Lines/LineEditorGroup.cs | `partial`, one call to `StandaloneInput()` | box select and keys (`Standalone/Editor/CurveKeys.cs`) |
| Formats/AvfxFormat/Views/Sequencer/ImGuiSequencer.cs | `partial`, four calls | selecting several rows (`Standalone/Editor/TimelineKeys.cs`) |
| Formats/AvfxFormat/Timeline/… (AvfxTimelineItem, UiTimelineItemSequencer) | `Copy`, `CopyCommand` | Shift+D on the timeline |
| Formats/AvfxFormat/Assign/AvfxAssignCommand.cs | uses a texture layer's own node selects | new ones reset its texture later |
| FileManager/FileManager.cs | no shortcuts while a text box is active | keys belong to the text |
| Formats/PapFormat (PapFile, PapAnimation, PapAnimationDropdown) | keeps Havok data in memory; movement, add and delete go to `Standalone/Editor/PapMotionPanel.cs` | upstream edits the game's Havok objects |
| Formats/SklbFormat/SklbFile.cs | writes through `HavokBones.HavokBytes`; no Mappings tab | same |
| Interop/Havok/HavokBones.cs | reads and writes through `Standalone/Core/SkeletonEdit.cs` | same |
| Utils/Gltf/GltfModel.cs | emitter vertices are numbered across meshes | numbers repeated with several meshes |
| Formats/PbdFormat/PbdFile.cs | `unsafe { }` around `SetDragDropPayload(…, null, 0)` | Hexa overload takes `void*` |
| Formats/TmbFormat/TmbFile.cs | same | same |
| Library/LibraryManager.cs | same | same |
| Utils/UiUtils.cs | same | same |
| Ui/Export/PenumbraDialog.cs | `new(…)` → `new System.Numerics.Vector2(…)` | target-typed `new` is ambiguous between Hexa overloads |

## Merging a new upstream release

1. Copy the new upstream `VFXEditor/` over `src/VfxEditor/` (keep `Standalone/`, `VfxEditor.csproj`, `lib/game/`).
2. Re-apply the patches above (search for `standalone:` in the old copy).
3. Build; new Dalamud API uses show up as compile errors and are fixed in `Standalone/Compat`.

### Integer column widths (`TableSetupColumn`)

Hexa generates `TableSetupColumn(label, flags, uint userId)` next to `(label, flags, float initWidth)`.
C# binds an integer literal such as `200` to the `uint` overload, so the column got width 0 (e.g. the
select dialog's item list was invisible). Every 3-argument call with an integer literal now uses a float
literal (`200f`), marked `// standalone: float width, not Hexa userId overload`:
FileBrowserDialog.Body.cs, FileManagerDocumentWindow.cs, LineEditorGroup.cs, PbdFile.cs, ShpkFile.cs,
SelectTab.cs, SelectListTab.cs, CommandTable.cs, ExportDialogCategory.cs, PenumbraImportDialog.cs.

Other float-vs-integer overload pairs in Hexa (found by scanning the binding) were checked against upstream
calls and need no change: `DragInt*` (upstream passes a float speed), `AddCircle`/`AddEllipse`
(integer literal means segments in both bindings), `PlotLines`/`PlotHistogram` (unused).
