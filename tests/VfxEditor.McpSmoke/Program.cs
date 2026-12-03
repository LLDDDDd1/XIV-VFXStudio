// End-to-end check of `vfx mcp`: drives the real server over stdio with the official MCP client,
// against a real game file, and asserts each step. Usage: VfxEditor.McpSmoke <path to vfx.exe>
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

var exe = args.Length > 0 ? args[0] : throw new ArgumentException( "pass the path to vfx.exe" );
const string GamePath = "bgcommon/hou/common/vfx_hou_out1/eff/o_fire0001_o.avfx";
const string Param = "Main.ClipBoxSizeX.Value";
var output = Path.Combine( Path.GetTempPath(), "vfx-mcp-smoke", "o_fire0001_o.avfx" );
if( File.Exists( output ) ) File.Delete( output );

var failures = 0;
void Check( bool condition, string what ) {
    Console.WriteLine( $"{( condition ? "PASS" : "FAIL" )}  {what}" );
    if( !condition ) failures++;
}

await using var client = await McpClient.CreateAsync( new StdioClientTransport( new StdioClientTransportOptions {
    Name = "vfx", Command = exe, Arguments = ["mcp"],
} ) );

async Task<JsonNode> Call( string tool, Dictionary<string, object?> arguments ) {
    var result = await client.CallToolAsync( tool, arguments );
    var text = result.Content.OfType<TextContentBlock>().First().Text;
    return JsonNode.Parse( text )!;
}

var tools = await client.ListToolsAsync();
Check( tools.Count >= 13, $"tools/list returned {tools.Count} tools: {string.Join( ", ", tools.Select( t => t.Name ) )}" );

var status = await Call( "vfx_status", [] );
Check( status["ok"]!.GetValue<bool>() && status["data"]!["gamePath"] != null, $"vfx_status sees the game install ({status["data"]?["gameVersion"]})" );

var found = await Call( "vfx_find_paths", new() { ["query"] = "o_fire", ["extension"] = "avfx", ["limit"] = 5 } );
Check( found["data"]!["paths"]!.AsArray().Count > 0, $"vfx_find_paths found {found["data"]!["paths"]!.AsArray().Count} paths" );

var opened = await Call( "vfx_open", new() { ["path"] = GamePath } );
var id = opened["data"]?["id"]?.GetValue<string>();
Check( id != null && opened["data"]!["verified"]!.GetValue<string>() == "VERIFIED", $"vfx_open {GamePath} -> {id}, verified={opened["data"]?["verified"]}" );

var inspect = await Call( "vfx_inspect", new() { ["documentId"] = id, ["path"] = "Main", ["depth"] = 1 } );
Check( inspect["data"]?["snapshot"]?["$type"]?.GetValue<string>() == "AvfxMain", "vfx_inspect Main returns the AVFX root" );

var before = await Call( "vfx_parameter", new() { ["documentId"] = id, ["path"] = Param } );
var oldValue = before["data"]!["value"]!.GetValue<double>();
Check( before["ok"]!.GetValue<bool>(), $"vfx_parameter {Param} = {oldValue} ({before["data"]!["type"]})" );

var set = await Call( "vfx_set", new() { ["documentId"] = id, ["path"] = Param, ["value"] = 12.5, ["expected"] = oldValue } );
Check( set["ok"]!.GetValue<bool>() && set["data"]!["changed"]!.GetValue<bool>(), "vfx_set changed the value" );

var stale = await Call( "vfx_set", new() { ["documentId"] = id, ["path"] = Param, ["value"] = 1.0, ["expected"] = oldValue } );
Check( stale["ok"]!.GetValue<bool>() == false, $"vfx_set with a stale expected value is refused ({stale["error"]?["code"]})" );

var after = await Call( "vfx_parameter", new() { ["documentId"] = id, ["path"] = Param } );
Check( after["data"]!["value"]!.GetValue<double>() == 12.5, "value reads back as 12.5" );

await Call( "vfx_undo", new() { ["documentId"] = id } );
var undone = await Call( "vfx_parameter", new() { ["documentId"] = id, ["path"] = Param } );
Check( undone["data"]!["value"]!.GetValue<double>() == oldValue, $"vfx_undo restores {oldValue}" );

await Call( "vfx_redo", new() { ["documentId"] = id } );
var redone = await Call( "vfx_parameter", new() { ["documentId"] = id, ["path"] = Param } );
Check( redone["data"]!["value"]!.GetValue<double>() == 12.5, "vfx_redo re-applies 12.5" );

var saved = await Call( "vfx_save", new() { ["documentId"] = id, ["outputPath"] = output } );
Check( saved["ok"]!.GetValue<bool>() && File.Exists( output ) && saved["data"]!["identicalToSource"]!.GetValue<bool>() == false,
    $"vfx_save wrote {saved["data"]?["bytes"]} bytes, readBack={saved["data"]?["readBack"]}" );

var reopened = await Call( "vfx_open", new() { ["path"] = output } );
var id2 = reopened["data"]?["id"]?.GetValue<string>();
var persisted = await Call( "vfx_parameter", new() { ["documentId"] = id2, ["path"] = Param } );
Check( persisted["data"]?["value"]?.GetValue<double>() == 12.5, "the saved file opens again with the edited value" );

var refused = await Call( "vfx_save", new() { ["documentId"] = id, ["outputPath"] = output } );
Check( refused["ok"]!.GetValue<bool>() == false, "vfx_save refuses to overwrite without overwrite=true" );

// ----- offscreen preview -----
const string Tether = "vfx/channeling/eff/chn_alpha0h.avfx";
var tether = await Call( "vfx_open", new() { ["path"] = Tether } );
var tid = tether["data"]!["id"]!.GetValue<string>();

async Task<(JsonNode Info, byte[] Png)> Render( string tool, Dictionary<string, object?> arguments ) {
    var result = await client.CallToolAsync( tool, arguments );
    var info = JsonNode.Parse( result.Content.OfType<TextContentBlock>().First().Text )!;
    var image = result.Content.OfType<ImageContentBlock>().FirstOrDefault();
    return (info, image?.DecodedData.ToArray() ?? []);
}

static bool IsPng( byte[] b ) => b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G';

var frame = await Render( "vfx_render_frame", new() { ["documentId"] = tid, ["frame"] = 120, ["width"] = 320, ["height"] = 240 } );
Check( IsPng( frame.Png ) && frame.Info["data"]?["drawn"]?.GetValue<int>() > 0,
    $"vfx_render_frame returns a PNG ({frame.Png.Length} bytes) with {frame.Info["data"]?["drawn"]} particles drawn" );

var noActors = await Render( "vfx_render_frame", new() { ["documentId"] = tid, ["frame"] = 120, ["width"] = 320, ["height"] = 240, ["showActors"] = false, ["showGrid"] = false } );
Check( IsPng( noActors.Png ) && !noActors.Png.AsSpan().SequenceEqual( frame.Png ), "render options change the image (grid/actors off)" );

var sheet = await Render( "vfx_render_sequence", new() { ["documentId"] = tid, ["start"] = 0, ["end"] = 120, ["count"] = 6, ["cellWidth"] = 160, ["cellHeight"] = 120 } );
Check( IsPng( sheet.Png ) && sheet.Info["data"]?["frames"]?.AsArray().Count == 6, $"vfx_render_sequence returns a contact sheet ({sheet.Info["data"]?["layout"]})" );

// The AI loop: edit a parameter, render again, see a different image.
var beforeEdit = await Render( "vfx_render_frame", new() { ["documentId"] = tid, ["frame"] = 120, ["width"] = 320, ["height"] = 240 } );
var edit = await Call( "vfx_set", new() { ["documentId"] = tid, ["path"] = "Main.Particles[0].DrawModeType.Value", ["value"] = "Subtract" } );
var afterEdit = await Render( "vfx_render_frame", new() { ["documentId"] = tid, ["frame"] = 120, ["width"] = 320, ["height"] = 240 } );
Check( edit["ok"]!.GetValue<bool>() && !afterEdit.Png.AsSpan().SequenceEqual( beforeEdit.Png ), "editing a parameter (draw mode -> Subtract) changes the rendered frame" );
await Call( "vfx_undo", new() { ["documentId"] = tid } );
var undoneRender = await Render( "vfx_render_frame", new() { ["documentId"] = tid, ["frame"] = 120, ["width"] = 320, ["height"] = 240 } );
Check( undoneRender.Png.AsSpan().SequenceEqual( beforeEdit.Png ), "undo restores the original rendered frame exactly" );

// Reference character: list presets, switch, switch back (restores the user's setting).
var presets = await Call( "vfx_character_presets", new() );
Check( presets["ok"]!.GetValue<bool>() && presets["data"]!["presets"]!.AsArray().Count > 0, $"vfx_character_presets lists {presets["data"]?["presets"]?.AsArray().Count} presets" );
var character = await Call( "vfx_character", new() );
var originalPreset = character["data"]?["preset"]?.GetValue<string>() ?? "";
var noPreset = await Call( "vfx_character", new() { ["preset"] = "none" } );
var withDefault = await Call( "vfx_character", new() { ["preset"] = "default" } );
Check( noPreset["ok"]!.GetValue<bool>() && withDefault["data"]?["presetDescription"] != null && withDefault["data"]!["triangles"]!.GetValue<int>() > 0,
    $"vfx_character switches presets ({withDefault["data"]?["presetDescription"]})" );
await Call( "vfx_character", new() { ["preset"] = originalPreset == "" ? "none" : originalPreset } );

var bad = await client.CallToolAsync( "vfx_render_frame", new Dictionary<string, object?> { ["documentId"] = tid, ["width"] = 10 } );
Check( bad.IsError == true, "invalid render size is reported as a tool error" );

Console.WriteLine( failures == 0 ? "ALL PASSED" : $"{failures} FAILED" );
return failures == 0 ? 0 : 1;
