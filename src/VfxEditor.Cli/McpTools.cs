using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Cli;

/// <summary>
/// MCP tools for the standalone editor. Every tool returns the editor's {ok, data | error} JSON envelope.
/// Edits go through the upstream command system, so undo/redo cover AI and human edits alike.
/// Nothing touches the game: game files are read from the install, and writes only happen in vfx_save.
/// </summary>
[McpServerToolType]
public sealed class McpTools( EditorSession session ) {
    private static string Out( JsonObject result ) => result.ToJsonString( new JsonSerializerOptions {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    } );

    // ----- environment and resources -----

    [McpServerTool( Name = "vfx_status", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Editor environment: game install, version, supported formats, open documents / 读取环境：游戏目录、版本、支持格式、已打开文档" )]
    public string Status() => Out( session.Status() );

    [McpServerTool( Name = "vfx_find_paths", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Search known game file paths by space-separated substrings and/or extension, e.g. query='mon_sp fire' extension='avfx' / 按关键字和扩展名搜索已知游戏路径" )]
    public string FindPaths(
        [Description( "Space-separated substrings, all must match / 空格分隔的关键字，需全部匹配" )] string query = "",
        [Description( "Extension filter without dot, e.g. avfx, tmb, pap / 扩展名过滤" )] string extension = "",
        [Description( "Max results 1..500 / 最多结果数" )] int limit = 50 ) => Out( session.FindPaths( query, extension, limit ) );

    [McpServerTool( Name = "vfx_exists", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Check whether a path exists locally or in the game data / 检查路径是否存在于本地或游戏数据" )]
    public string Exists( [Description( "Game path or local file path" )] string path ) => Out( session.Exists( path ) );

    // ----- documents -----

    [McpServerTool( Name = "vfx_open", Destructive = false, OpenWorld = false )]
    [Description( "Open a game path (read from the install) or a local file; returns a documentId and its load-time round-trip status / 打开游戏路径或本地文件，返回文档 ID 与读写校验状态" )]
    public string Open( [Description( "e.g. vfx/common/eff/cmc_d0m.avfx or D:\\mods\\x.avfx" )] string path ) => Out( session.Open( path ) );

    [McpServerTool( Name = "vfx_documents", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "List open documents with their undo/redo and unsaved state / 列出已打开文档" )]
    public string Documents() => Out( session.List() );

    [McpServerTool( Name = "vfx_close", Destructive = false, OpenWorld = false )]
    [Description( "Close a document and discard unsaved edits / 关闭文档并丢弃未保存修改" )]
    public string Close( string documentId ) => Out( session.Close( documentId ) );

    [McpServerTool( Name = "vfx_inspect", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Read the parsed object tree with bounded depth. path example: Main.Emitters[0] or Main.Particles[2].Life. Use the field names you see to go deeper / 有界读取解析后的对象树，可通过 path 逐层深入" )]
    public string Inspect(
        string documentId,
        [Description( "Dotted field path; empty = whole file" )] string path = "",
        [Description( "Depth 1..10" )] int depth = 4,
        [Description( "Max items per list 1..500" )] int items = 50 ) => Out( session.Inspect( documentId, path, depth, items ) );

    [McpServerTool( Name = "vfx_parameter", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Describe one writable parameter: type, current value, assigned flag, enum names. Path must end in .Value / 读取可写参数的类型、当前值和枚举名" )]
    public string Parameter( string documentId, [Description( "e.g. Main.Particles[0].Life.Value" )] string path ) => Out( session.Parameter( documentId, path ) );

    [McpServerTool( Name = "vfx_set", Destructive = false, OpenWorld = false )]
    [Description( "Set one parameter in memory as a single undo step (does not write to disk). Enums use names, vectors use arrays. Pass expected to refuse if the value changed since you read it / 修改一个参数（一次撤销记录，不写盘）" )]
    public string Set(
        string documentId,
        [Description( "Parameter path ending in .Value" )] string path,
        [Description( "New value: number, bool, string, enum name, or [x,y(,z,w)]" )] JsonElement value,
        [Description( "Optional: the value you last read; the edit is refused if it no longer matches" )] JsonElement? expected = null ) {
        var arguments = new JsonObject { ["path"] = path, ["value"] = JsonNode.Parse( value.GetRawText() ) };
        if( expected.HasValue && expected.Value.ValueKind != JsonValueKind.Undefined ) arguments["expected"] = JsonNode.Parse( expected.Value.GetRawText() );
        return Out( session.Set( documentId, arguments ) );
    }

    [McpServerTool( Name = "vfx_undo", Destructive = false, OpenWorld = false )]
    [Description( "Undo the last edit in a document / 撤销" )]
    public string Undo( string documentId ) => Out( session.Undo( documentId ) );

    [McpServerTool( Name = "vfx_redo", Destructive = false, OpenWorld = false )]
    [Description( "Redo the next edit in a document / 重做" )]
    public string Redo( string documentId ) => Out( session.Redo( documentId ) );

    [McpServerTool( Name = "vfx_save", Destructive = true, OpenWorld = false )]
    [Description( "Write the document to a local file. The output is parsed again first and nothing is written if it does not read back. Never touches game files; refuses to overwrite unless overwrite=true / 写入本地文件，写入前回读校验" )]
    public string Save( string documentId, [Description( "Local output file path" )] string outputPath, bool overwrite = false ) =>
        Out( session.Save( documentId, outputPath, overwrite ) );

    [McpServerTool( Name = "vfx_logs", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Read editor diagnostics after a sequence number / 增量读取诊断日志" )]
    public string Logs( long since = 0, int limit = 100 ) => Out( session.Logs( since, limit ) );

    // ----- preview -----

    private static CallToolResult Image( Func<EditorSession.RenderResult> render ) {
        try {
            var result = render();
            return new CallToolResult {
                Content = [
                    new TextContentBlock { Text = Out( VfxEditor.Automation.Wire.Success( result.Info ) ) },
                    ImageContentBlock.FromBytes( result.Png, "image/png" ),
                ],
            };
        }
        catch( Exception e ) when( e is ArgumentException or NotSupportedException or FileNotFoundException ) {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = Out( VfxEditor.Automation.Wire.Error( "invalid_argument", e.Message ) ) }] };
        }
    }

    [McpServerTool( Name = "vfx_skill", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "What a whole skill plays: its animations and every effect with its start frame (30 per second). The path is an action timeline, chara/action/….tmb / 列出一个技能的动作和全部特效" )]
    public string Skill( string path ) => Out( session.Skill( path ) );

    [McpServerTool( Name = "vfx_render_skill", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Render a whole skill, animation and all its effects on the preview character, as a contact sheet (count 1 = one frame) / 渲染整段技能：角色动作加全部特效" )]
    public CallToolResult RenderSkill(
        [Description( "chara/action/….tmb" )] string path,
        int start = 0,
        [Description( "Last frame; 0 = the skill's end" )] int end = 0,
        [Description( "Number of frames 1..16" )] int count = 9,
        int cellWidth = 480, int cellHeight = 360,
        [Description( "Camera preset: side, front, back, top, caster, target" )] string view = "side",
        float? distance = null, float targetDistance = 6 ) =>
        Image( () => session.RenderSkill( path, start, end, count, new EditorSession.RenderRequest { Width = cellWidth, Height = cellHeight, View = view, Distance = distance, TargetDistance = targetDistance } ) );

    [McpServerTool( Name = "vfx_mod", Destructive = false, Idempotent = true, OpenWorld = false )]
    [Description( "Open a Penumbra mod to work on: its files then stand in for the game's in vfx_open and renders (textures included). Lists the files; call without a path to list the open mod again, 'none' to close / 打开特效模组，其文件优先于游戏原版" )]
    public string Mod(
        [Description( "Mod .pmp or folder, or 'none'" )] string? path = null,
        [Description( "Extension filter, e.g. avfx" )] string? extension = "avfx",
        [Description( "Words that must appear in the path or option name" )] string? query = null ) => Out( session.Mod( path, extension, query ) );

    [McpServerTool( Name = "vfx_character_presets", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "List the appearance presets (FFXIV_CHARA_NN.dat) the preview character can use: the bundled default, recent picks and the install's saved presets / 列出可用的外观预设" )]
    public string CharacterPresets() => Out( session.CharacterPresets() );

    [McpServerTool( Name = "vfx_character", Destructive = false, Idempotent = true, OpenWorld = false )]
    [Description( "Configure the preview's reference character (used by the desktop preview and vfx_render_*); every argument is optional, call with none to read the current state / 设置预览参考角色：外观预设、种族、模组装备、槽位、装备特效绑定槽；不传参数则返回当前状态" )]
    public string Character(
        [Description( "Preset .dat path, 'default' for the bundled one, or 'none' / 外观预设路径，default 为内置默认" )] string? preset = null,
        [Description( "Race code like c0101 (a preset sets it already) / 种族代码" )] string? race = null,
        [Description( "Penumbra .pmp or mod folder: its models go into their slots / Penumbra 模组" )] string? mod = null,
        [Description( "Slot equipment effects bind to (Head, Body, MainHand, ...), or 'none' / 装备特效绑定槽" )] string? attachSlot = null,
        [Description( "slot=path entries (game path or local .mdl/.fbx/.glb); slot= clears it / 槽位=路径" )] string[]? parts = null,
        [Description( "Remove every mod/file part first / 先清空槽位" )] bool clearSlots = false,
        [Description( "Fill empty slots with the bare body / 空槽位使用基础身体" )] bool? baseBody = null,
        [Description( "Mods underneath everything, replacing the list: custom skeletons (IVCS), body replacements; [] for none / 基础模组（骨架、身体）" )] string[]? baseMods = null ) =>
        Out( session.Character( preset, race, mod, attachSlot, parts, clearSlots, baseBody, baseMods ) );

    [McpServerTool( Name = "vfx_render_frame", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Render one frame of an open .avfx in the approximate preview (caster at origin facing +Z, target ahead) and return a PNG plus particle counts. Use after vfx_set to see the effect of an edit / 离屏渲染一帧预览，返回 PNG 和粒子统计；改完参数后用它查看效果" )]
    public CallToolResult RenderFrame(
        string documentId,
        [Description( "AVFX frame (30 per second) / 帧号" )] int frame = 30,
        [Description( "Camera preset: side, front, back, top, caster, target / 镜头预设" )] string view = "side",
        [Description( "64..1920" )] int width = 640,
        [Description( "64..1080" )] int height = 480,
        [Description( "Optional camera yaw (radians) overriding the preset" )] float? yaw = null,
        [Description( "Optional camera pitch (radians)" )] float? pitch = null,
        [Description( "Optional camera distance (metres)" )] float? distance = null,
        [Description( "Distance from caster to target in metres / 目标距离" )] float targetDistance = 6,
        bool showGrid = true,
        [Description( "Draw the caster/target reference figures / 显示参考角色" )] bool showActors = true ) =>
        Image( () => session.RenderFrame( documentId, new EditorSession.RenderRequest {
            Frame = frame, View = view, Width = width, Height = height, Yaw = yaw, Pitch = pitch, Distance = distance,
            TargetDistance = targetDistance, ShowGrid = showGrid, ShowActors = showActors,
        } ) );

    [McpServerTool( Name = "vfx_render_sequence", ReadOnly = true, Idempotent = true, OpenWorld = false )]
    [Description( "Render several evenly spaced frames of an open .avfx into one contact sheet (row-major) to see the effect over time in a single image, plus per-frame counts / 把多个时间点渲染成一张联系表，一次看到整个特效随时间的变化" )]
    public CallToolResult RenderSequence(
        string documentId,
        [Description( "First frame" )] int start = 0,
        [Description( "Last frame" )] int end = 120,
        [Description( "Number of frames 1..16" )] int count = 8,
        [Description( "Cell width 64..640" )] int cellWidth = 320,
        [Description( "Cell height 64..480" )] int cellHeight = 240,
        [Description( "Camera preset: side, front, back, top, caster, target" )] string view = "side",
        float targetDistance = 6,
        bool showGrid = true,
        bool showActors = true ) =>
        Image( () => session.RenderSequence( documentId, start, end, count, cellWidth, cellHeight, new EditorSession.RenderRequest {
            View = view, TargetDistance = targetDistance, ShowGrid = showGrid, ShowActors = showActors,
        } ) );
}
