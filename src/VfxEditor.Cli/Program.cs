using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VfxEditor;
using VfxEditor.Standalone.Core;
using VfxEditor.Utils;

Console.OutputEncoding = Encoding.UTF8;

var argList = args.ToList();
string Option( string name ) {
    var i = argList.IndexOf( name );
    if( i < 0 || i + 1 >= argList.Count ) return null;
    var value = argList[i + 1];
    argList.RemoveRange( i, 2 );
    return value;
}
bool Flag( string name ) => argList.Remove( name );

var gamePath = Option( "--game" ) ?? GameLocator.Find();
var json = Flag( "--json" );
var limit = int.TryParse( Option( "--limit" ), out var l ) ? l : int.MaxValue;
var listFile = Option( "--list" );
var useMod = Option( "--use-mod" );
var depth = int.TryParse( Option( "--depth" ), out var d ) ? d : 2;

if( argList.Count == 0 || argList[0] is "-h" or "--help" or "help" ) {
    Console.WriteLine( """
        vfx - standalone FFXIV VFX editor CLI

          vfx doctor                          show environment (game install, formats)
          vfx exists <game path>              check a game file exists
          vfx extract <game path> <out file>  copy a game file to disk
          vfx info <path>                     parse a local or game file and print a summary
          vfx roundtrip <path>...             parse + write back + byte compare
          vfx roundtrip --list <file> [--limit N]   same, for paths listed in a file
          vfx mcp                             run the MCP server on stdio (for AI clients)

          vfx texture [type] [--set Radius=0.8,…] [--size N --time T --out x.png]   make an effect texture, or list the generators
          vfx skill <action .tmb> [--out x.png --frames 0:0:9 --view caster]   list or render everything a skill plays
          vfx export --out <pmp> --name <name> <game path=file>...   write a mod (--into-mod with --use-mod: copy that mod with files replaced)
          vfx animation <pap> [--clip name] [--out x.glb]   list animations, or take one to Blender
          vfx animation <pap> --from x.glb --out new.pap    and back; .sklb skeletons work the same way
          vfx spec <json> [--out x.pmp|x.avfx] [--render x.png]   build an effect described by Blender
          vfx spec <effect.avfx> --out x.json   take an effect's meshes and their movement to Blender
          vfx project <vfxproj> [--out x.pmp]   show a project, or make a mod from it
          vfx skills <name>                   find skills by name or job
          vfx replace <skill>=<other>[:motion|:effects]... [--out <pmp> --name <name>]   make a skill look like another
          vfx check <path>...                 the checks an export runs
          vfx mod <pmp> [text] [--ext avfx]   list a mod's files by option
          vfx mod <pmp> --check               parse + write back every supported file of a mod
          vfx game status|recent|stop|clear   the running game (needs the VFX Studio plugin)
          vfx game push <game path=local file>... [--play effect|timeline|emote --target X]   show files in the game, then play
          vfx game play effect|timeline|emote <target>   play on your character (.avfx, .tmb/.pap/timeline key, emote name)
          vfx game timelines <text>           find action timeline keys

        options: --game <install dir>  --json  --use-mod <pmp> (its files replace the game's)
        Paths that are not local files are read from the game install (Lumina).
        """ );
    return 0;
}

Plugin.Initialize( new StandaloneOptions {
    RootLocation = AppContext.BaseDirectory,
    ConfigDirectory = Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData ), "VfxEditorStandalone" ),
    GamePath = gamePath,
    Language = GameLocator.GuessLanguage( gamePath ),
    Headless = true,
} );

if( useMod != null ) EffectMod.Use( useMod );

var command = argList[0];
var rest = argList.Skip( 1 ).ToList();

switch( command ) {
    case "mcp": {
        // When the desktop editor is running, the client works on what is open there.
        if( !Flag( "--headless" ) ) {
            using var editor = new System.IO.Pipes.NamedPipeClientStream( ".", "ffxiv-vfx-editor", System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly );
            try { editor.Connect( 300 ); }
            catch( Exception e ) when( e is TimeoutException or IOException ) { }
            if( editor.IsConnected ) {
                using Stream input = Console.OpenStandardInput(), output = Console.OpenStandardOutput();
                await Task.WhenAny( input.CopyToAsync( editor ), editor.CopyToAsync( output ) );
                return 0;
            }
        }
        // stdout carries the MCP protocol; diagnostics go to stderr.
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole( o => o.LogToStandardErrorThreshold = LogLevel.Trace );
        builder.Logging.SetMinimumLevel( LogLevel.Warning );
        builder.Services.AddSingleton<EditorSession>();
        builder.Services
            .AddMcpServer( o => o.ServerInfo = new() { Name = "vfx-editor-standalone", Version = "0.1.0" } )
            .WithStdioServerTransport()
            .WithTools<VfxEditor.Cli.McpTools>();
        await builder.Build().RunAsync();
        return 0;
    }
    case "doctor": {
        var info = new JsonObject {
            ["gamePath"] = gamePath,
            ["gameVersion"] = gamePath == null ? null : GameLocator.GameVersion( gamePath ),
            ["language"] = GameLocator.GuessLanguage( gamePath ).ToString(),
            ["gameDataLoaded"] = VfxEditor.Dalamud.DataManager != null,
            ["formats"] = new JsonArray( FormatRegistry.Formats.Select( x => (JsonNode)x.Extension ).ToArray() ),
            ["pendingFormats"] = new JsonArray( FormatRegistry.PendingHavokFormats.Select( x => (JsonNode)x ).ToArray() ),
            ["penumbraModDirectory"] = Plugin.PenumbraIpc.GetModDirectory(),
        };
        Console.WriteLine( info.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return 0;
    }
    case "sim": {
        // vfx sim <avfx> [--frames N]: runs the preview runtime headless and prints counts over time.
        var data = FormatRegistry.ReadBytes( rest[0], out _ );
        var file = ( VfxEditor.AvfxFormat.AvfxFile )FormatRegistry.Parse( data, rest[0], verify: false );
        var runtime = new VfxEditor.Standalone.Preview.AvfxRuntime( file );
        var frames = limit == int.MaxValue ? 180 : limit;
        var main = file.Main;
        Console.WriteLine( "binders: " + string.Join( ", ", main.Binders.Select( b => b.GetData()?.GetType().Name.Replace( "AvfxBinderData", "" ) ?? "?" ) ) );
        Console.WriteLine( $"schedulers={main.Schedulers.Count} timelines={main.Timelines.Count} emitters={main.Emitters.Count} particles={main.Particles.Count} textures={main.Textures.Count}" );
        for( var i = 0; i < main.Particles.Count; i++ ) {
            var node = main.Particles[i];
            Console.WriteLine( $"  particle {i}: {VfxEditor.Standalone.Preview.AvfxRuntime.KindOf( node )} mode={node.DrawModeType.Value} scale={VfxEditor.Standalone.Preview.CurveEval.Eval3( node.Scale, 0, System.Numerics.Vector3.One, default, new Random() ):F2} rot={VfxEditor.Standalone.Preview.CurveEval.Eval3( node.Rotation, 0, System.Numerics.Vector3.Zero, default, new Random() ):F2} base={node.RotationDirectionBaseType.Value}" );
        }
        for( var f = 0; f < frames; f++ ) {
            runtime.Step();
            if( f % 15 == 0 || f == frames - 1 ) {
                var sample = runtime.Particles.FirstOrDefault();
                Console.WriteLine( $"frame {f,4}: emitters={runtime.Emitters.Count,4} particles={runtime.Particles.Count,5} emitterPos=[{string.Join( " ", runtime.Emitters.Where( e => e.Binder != null ).Take( 3 ).Select( e => e.Position.ToString( "F1" ) ) )}]" +
                    ( sample == null ? "" : $"  first: pos={sample.Position:F2} size={sample.Size:F2} color={sample.Color:F2} mode={sample.Mode}" ) );
            }
        }
        foreach( var node in main.Particles ) {
            if( node.GetData() is VfxEditor.AvfxFormat.AvfxParticleDataPolyline pl ) {
                string Keys( VFXEditor.Formats.AvfxFormat.Curve.AvfxCurveData c ) => c.IsAssigned() ? string.Join( " ", c.Keys.Select( k => $"{k.Time.Value}:{k.Data.Value.Z:F2}" ) ) : "-";
                Console.WriteLine( $"  polyline raw: W[{Keys( pl.Width )}] WB[{Keys( pl.WidthBegin )}] WC[{Keys( pl.WidthCenter )}] WE[{Keys( pl.WidthEnd )}] L[{Keys( pl.Length )}] create={pl.CreateLineType.Value} points={pl.PointCount.Value}" );
            }
        }
        foreach( var g in runtime.Particles.GroupBy( p => p.Node ) ) {
            var p = g.First();
            string On( bool assigned, bool? enabled, string name ) => assigned && enabled != false ? name + " " : "";
            var n = p.Node;
            Console.WriteLine( $"  #{main.Particles.IndexOf( n )} x{g.Count()} {p.Kind} {p.Mode} maps: {On( n.TC1.IsAssigned(), n.TC1.Enabled.Value, "TC1" )}{On( n.TC2.IsAssigned(), n.TC2.Enabled.Value, "TC2" )}{On( n.TC3.IsAssigned(), n.TC3.Enabled.Value, "TC3" )}{On( n.TC4.IsAssigned(), n.TC4.Enabled.Value, "TC4" )}{On( n.TN.IsAssigned(), n.TN.Enabled.Value, "TN" )}{On( n.TD.IsAssigned(), n.TD.Enabled.Value, "TD" )}{On( n.TP.IsAssigned(), n.TP.Enabled.Value, "TP" )}{On( n.TR.IsAssigned(), n.TR.Enabled.Value, "TR" )} color={p.Color:F2} scale={p.Scale3:F1} layers={string.Join( " | ", p.Layers.Where( l => l.On ).Select( l => $"{( l.Texture < 0 || l.Texture >= main.Textures.Count ? l.ScreenCopy ? "screen" : "none" : Path.GetFileName( main.Textures[l.Texture].Path.Value.TrimEnd( (char)0 ) ) )} {l.Color}/{l.Alpha}{( l.ColorToAlpha ? " c2a" : "" )}" ) )}" );
            Console.WriteLine( $"  node {main.Particles.IndexOf( g.Key )} x{g.Count()}: {p.Kind} base={p.Base} mode={p.Mode} color={p.Color:F2} scale={p.Scale3:F2} pos={p.Position:F2} len={p.Length:F2} w={p.WidthBegin:F2}/{p.WidthCenter:F2}/{p.WidthEnd:F2} connect={p.ConnectTo:F2}" );
        }
        if( runtime.Warning != null ) Console.WriteLine( "warning: " + runtime.Warning );
        return 0;
    }
    case "eid": {
        // vfx eid <path>: bind point id -> bone and offset
        var data = FormatRegistry.ReadBytes( rest[0], out _ );
        var eid = ( VfxEditor.EidFormat.EidFile )FormatRegistry.Parse( data, rest[0], verify: false );
        foreach( var bp in eid.BindPoints.OfType<VfxEditor.EidFormat.EidBindPointNew>().OrderBy( x => x.Id.Value ) )
            Console.WriteLine( $"{bp.Id.Value,4} {bp.Name.Value,-16} offset={bp.Position.Value:F3} rot={bp.Rotation.Value:F2}" );
        return 0;
    }
    case "skeleton": {
        // vfx skeleton <sklb path> [bone filter]: bones with parent and model-space position
        var data = FormatRegistry.ReadBytes( rest[0], out _ );
        var skeleton = HavokSkeleton.FromSklb( data, rest[0] );
        var world = skeleton.WorldMatrices();
        Console.WriteLine( $"{rest[0]}: {skeleton.Count} bones" );
        for( var i = 0; i < skeleton.Count; i++ ) {
            if( rest.Count > 1 && !skeleton.Names[i].Contains( rest[1] ) ) continue;
            var parent = skeleton.Parents[i] < 0 ? "-" : skeleton.Names[skeleton.Parents[i]];
            Console.WriteLine( $"{i,4} {skeleton.Names[i],-24} parent={parent,-20} pos={world[i].Translation:F3}" );
        }
        return 0;
    }
    case "tex": {
        // vfx tex <path> [--out x.png]: texture header and a channel summary of the decoded RGBA
        var tex = File.Exists( rest[0] ) ? VfxEditor.Formats.TextureFormat.TextureDataFile.LoadFromLocal( rest[0] ) : VfxEditor.Dalamud.DataManager.GetFile<VfxEditor.Formats.TextureFormat.TextureDataFile>( rest[0] );
        var px = tex.ImageData;
        long r = 0, g = 0, b = 0, a = 0;
        for( var i = 0; i < px.Length; i += 4 ) { r += px[i]; g += px[i + 1]; b += px[i + 2]; a += px[i + 3]; }
        var n = Math.Max( 1, px.Length / 4 );
        Console.WriteLine( $"{rest[0]}: {tex.Header.Format} {tex.Header.Width}x{tex.Header.Height} mean RGBA = {r / n} {g / n} {b / n} {a / n}" );
        if( Option( "--out" ) is { } png ) File.WriteAllBytes( png, VfxEditor.Standalone.Preview.FrameCapture.EncodePng( tex.Header.Width, tex.Header.Height, px ) );
        return 0;
    }
    case "texture": {
        // vfx texture <type> [--size N] [--time T] [--set name=value,...] [--out x.png]; without a type: lists them, or makes every one into the folder --out
        var session = new EditorSession();
        string? target = Option( "--out" ), settings = Option( "--set" );
        var moment = float.TryParse( Option( "--time" ), out var at ) ? at : 1.4f;
        var pixels = int.TryParse( Option( "--size" ), out var side ) ? side : 256;
        var opaque = Flag( "--opaque" );
        var type = argList.Count > 1 ? argList[1] : null;
        if( type == null && target == null ) {
            foreach( var g in VfxEditor.Standalone.Preview.TextureMaker.All ) Console.WriteLine( $"{g.Id,-16} {g.Zh}" );
            return 0;
        }
        VfxEditor.Standalone.Preview.TextureRecipe Recipe( string id, int size ) => new() {
            Type = id, Size = size, Time = moment, Alpha = !opaque,
            Values = ( settings ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ).Select( s => s.Split( '=' ) ).ToDictionary( s => s[0], s => float.Parse( s[1], System.Globalization.CultureInfo.InvariantCulture ) ),
        };
        if( type == null ) {
            Directory.CreateDirectory( target! );
            foreach( var g in VfxEditor.Standalone.Preview.TextureMaker.All ) session.MakeTexture( Recipe( g.Id, 128 ), Path.Combine( target!, g.Id + ".png" ), "", [] );
            return 0;
        }
        Console.WriteLine( session.MakeTexture( Recipe( type, pixels ), target ?? type + ".png", "", [] ).Info.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return 0;
    }
    case "render": {
        // vfx render <avfx> --out x.png [--frame N] [--view side] [--width W --height H] [--distance M] [--yaw R] [--sheet start:end:count]
        var outPath = Option( "--out" ) ?? "render.png";
        var frameArg = int.TryParse( Option( "--frame" ), out var fa ) ? fa : 30;
        var view = Option( "--view" ) ?? "side";
        var sheet = Option( "--sheet" );
        var session = new EditorSession();
        var opened = session.Open( argList[1] );
        if( opened["ok"]?.GetValue<bool>() != true ) { Console.WriteLine( opened.ToJsonString() ); return 2; }
        var id = opened["data"]!["id"]!.GetValue<string>();
        EditorSession.RenderResult result;
        if( sheet != null ) {
            var parts = sheet.Split( ':' ).Select( int.Parse ).ToArray();
            result = session.RenderSequence( id, parts[0], parts[1], parts[2], 320, 240, new EditorSession.RenderRequest { View = view } );
        }
        else {
            result = session.RenderFrame( id, new EditorSession.RenderRequest {
                Frame = frameArg, View = view,
                Width = int.TryParse( Option( "--width" ), out var w ) ? w : 640, Height = int.TryParse( Option( "--height" ), out var h ) ? h : 480,
                Distance = float.TryParse( Option( "--distance" ), out var dist ) ? dist : null, Yaw = float.TryParse( Option( "--yaw" ), out var yaw ) ? yaw : null,
            } );
        }
        File.WriteAllBytes( outPath, result.Png );
        Console.WriteLine( result.Info.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        Console.WriteLine( $"wrote {outPath} ({result.Png.Length} bytes)" );
        return 0;
    }
    case "model" when rest.Count >= 3 && rest[0] == "export": {
        // vfx model export <mdl path or game path> <out.glb>: the model for Blender, each vertex numbered
        var data = FormatRegistry.ReadBytes( rest[1], out _ );
        var modelGamePath = SkillReplace.GamePathOf( rest[1] ) ?? rest[1];
        var (meshes, skinned) = ModelGltf.Export( data, modelGamePath, rest[2] );
        Console.WriteLine( $"wrote {rest[2]}: {meshes} meshes{( skinned ? ", skinned to the race's skeleton" : "" )}" );
        return 0;
    }
    case "model" when rest.Count >= 4 && rest[0] == "import": {
        // vfx model import <mdl path or game path> <in.glb> <out.mdl>: the file's vertex places, normals and UVs written back
        var data = FormatRegistry.ReadBytes( rest[1], out _ );
        var result = ModelGltf.Import( rest[2], data );
        Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( rest[3] ) )! );
        File.WriteAllBytes( rest[3], result.Data );
        Console.WriteLine( $"wrote {rest[3]}: {result.Moved} vertices moved in {result.Meshes} meshes; {result.Ignored} vertices not from the model left out" + ( result.Skipped.Count > 0 ? $"; not written: {string.Join( ", ", result.Skipped )}" : "" ) );
        return 0;
    }
    case "model": {
        // vfx model <fbx|glb|gltf>: what the preview would use from a character model
        var model = VfxEditor.Standalone.Preview.CharacterModel.Load( argList[1], Flag( "--flip" ) );
        Console.WriteLine( $"{argList[1]}: height {model.Height:F2} m; {model.Notes}" );
        foreach( var name in new[] { "n_root", "j_kosi", "j_sebo_c", "j_kao", "j_te_r", "j_te_l", "j_asi_d_r", "n_buki_r" } )
            Console.WriteLine( $"  {name,-10} {( model.BonePositions.TryGetValue( name, out var p ) ? p.ToString( "F3" ) : "-" )}" );
        return 0;
    }
    case "character": {
        // vfx character [--preset FFXIV_CHARA_NN.dat | --no-preset] [--race c0101] [--mod x.pmp] [--no-base] [--part slot=path] [--attach slot] [--clear] [--list-mod x.pmp] [--list-presets]
        if( Flag( "--list-presets" ) ) {
            foreach( var file in VfxEditor.Standalone.Preview.CharacterSetup.Current.PresetChoices() ) {
                var mark = file == VfxEditor.Standalone.Preview.CharacterSetup.Current.Preset ? "* " : "  ";
                try { Console.WriteLine( $"{mark}{file}\n    {CharaDat.Read( VfxEditor.Standalone.Preview.CharacterSetup.ResolvePreset( file ) ).Describe()}" ); }
                catch( Exception e ) { Console.WriteLine( $"{file}\n    ({e.Message})" ); }
            }
            return 0;
        }
        var listMod = Option( "--list-mod" );
        if( listMod != null ) {
            using var mod = ModPackage.Open( listMod );
            Console.WriteLine( $"{mod.Name}: {mod.Entries.Count} replaced files" );
            foreach( var (entry, slot, modelRace) in VfxEditor.Standalone.Preview.CharacterSetup.ModModels( mod ) )
                Console.WriteLine( $"  {slot,-10} {modelRace ?? "-",-6} {entry.GamePath}  <- {entry.FilePath} [{entry.Option}]" );
            return 0;
        }
        var setup = Flag( "--clear" )
            ? new VfxEditor.Standalone.Preview.CharacterSetup { BaseMods = VfxEditor.Standalone.Preview.CharacterSetup.Current.BaseMods, RecentPresets = VfxEditor.Standalone.Preview.CharacterSetup.Current.RecentPresets } : VfxEditor.Standalone.Preview.CharacterSetup.Current;
        if( Flag( "--no-preset" ) ) setup.Preset = "";
        if( Flag( "--bind-pose" ) ) setup.StandingPose = false;
        if( Flag( "--idle-pose" ) ) setup.StandingPose = true;
        var presetPath = Option( "--preset" );
        if( presetPath != null ) Console.WriteLine( "preset: " + setup.UsePreset( presetPath ).Describe() );
        var race = Option( "--race" );
        if( race != null ) setup.Race = race;
        if( Flag( "--no-base" ) ) setup.BaseBody = false;
        if( Flag( "--base" ) ) setup.BaseBody = true;
        if( Flag( "--no-base-mods" ) ) setup.BaseMods.Clear();
        string baseMod;
        while( ( baseMod = Option( "--base-mod" ) ) != null ) if( !setup.BaseMods.Contains( baseMod ) ) setup.BaseMods.Add( baseMod );
        var modPath = Option( "--mod" );
        if( modPath != null ) Console.WriteLine( $"mod: {setup.ApplyMod( modPath )} models placed" );
        string part;
        while( ( part = Option( "--part" ) ) != null ) {
            var (slotName, path) = (part[..part.IndexOf( '=' )], part[( part.IndexOf( '=' ) + 1 )..]);
            var slot = Enum.Parse<VfxEditor.Standalone.Preview.EquipSlot>( slotName, true );
            setup.Parts[slot] = new VfxEditor.Standalone.Preview.CharacterSetup.PartSource { Kind = File.Exists( path ) ? "file" : "game", Path = path };
        }
        var attach = Option( "--attach" );
        if( attach != null ) setup.AttachSlot = attach == "none" ? null : Enum.Parse<VfxEditor.Standalone.Preview.EquipSlot>( attach, true );
        VfxEditor.Standalone.Preview.CharacterSetup.Set( setup );
        Console.WriteLine( $"race {setup.Race}, base body {setup.BaseBody}, attach {setup.AttachSlot?.ToString() ?? "-"}, preset {( string.IsNullOrEmpty( setup.Preset ) ? "-" : setup.Preset )}" );
        var listMaterials = Flag( "--materials" );
        foreach( var (slot, model) in VfxEditor.Standalone.Preview.CharacterSetup.LoadedParts.OrderBy( x => x.Key ) ) {
            Console.WriteLine( $"  {slot,-10} {model.TriangleCount,7} tris  {model.Eids.Count} eids  {model.Parts.Count} parts {model.Uvs.Count}/{model.Triangles.Count} uv  {model.SourcePath}" );
            if( listMaterials ) foreach( var mesh in model.Parts ) Console.WriteLine( $"      {mesh.Material} -> {mesh.Texture ?? "(none)"}" );
        }
        var merged = VfxEditor.Standalone.Preview.PreviewScene.ActorModel;
        Console.WriteLine( merged == null ? "no character (stick figure)" : $"character: {merged.TriangleCount} triangles, height {merged.Height:F2} m, {merged.Parts.Count} materials, {merged.Uvs.Count}/{merged.Triangles.Count} uv" );
        if( VfxEditor.Standalone.Preview.CharacterSetup.LastError != null ) Console.WriteLine( "errors: " + VfxEditor.Standalone.Preview.CharacterSetup.LastError );
        var skel = VfxEditor.Standalone.Preview.CharacterSetup.Skeleton;
        Console.WriteLine( skel == null ? "skeleton: built-in bone table" : $"skeleton: {skel.Source} ({skel.Count} bones)" );
        if( skel != null ) foreach( var (slot, model) in VfxEditor.Standalone.Preview.CharacterSetup.LoadedParts ) {
            var missing = model.SkinBones.Where( b => skel.IndexOf( b ) < 0 ).ToList();
            if( missing.Count > 0 ) Console.WriteLine( $"  {slot} bones not in the skeleton: {string.Join( ", ", missing.Select( b => {
                var i = VfxEditor.Standalone.Preview.CharacterSetup.StandIn( model, model.SkinBones.IndexOf( b ) );
                return $"{b} -> {( i < 0 ? "?" : skel.Names[i] )}";
            } ) )}" );
        }
        if( Flag( "--bind" ) ) {
            var scene = new VfxEditor.Standalone.Preview.PreviewScene();
            foreach( var (id, bp) in scene.Caster.BindPoints.OrderBy( x => x.Key ) )
                Console.WriteLine( $"  bind {id,4} {bp.Bone,-22} -> {scene.Caster.LocalBindPoint( id ):F3}  up {System.Numerics.Vector3.TransformNormal( System.Numerics.Vector3.UnitY, scene.Caster.BindMatrix( id ) ):F2}  forward {System.Numerics.Vector3.TransformNormal( System.Numerics.Vector3.UnitZ, scene.Caster.BindMatrix( id ) ):F2}" );
        }
        return 0;
    }
    case "bench-items": {
        // Times the same Item sheet walk the editor's "Game Items" picker does.
        var sw = Stopwatch.StartNew();
        var sheet = VfxEditor.Dalamud.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        int rows = 0, equip = 0;
        foreach( var row in sheet ) {
            rows++;
            if( row.EquipSlotCategory.ValueNullable?.Body == 1 ) equip++;
        }
        Console.WriteLine( $"Item rows={rows} body={equip} in {sw.ElapsedMilliseconds} ms; first name: {sheet.GetRow( 1 ).Name}" );
        return 0;
    }
    case "exists": {
        var exists = VfxEditor.Dalamud.GameFileExists( rest[0] );
        Console.WriteLine( exists ? "yes" : "no" );
        return exists ? 0 : 1;
    }
    case "extract": {
        var data = FormatRegistry.ReadBytes( rest[0], out _ );
        Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( rest[1] ) )! );
        File.WriteAllBytes( rest[1], data );
        Console.WriteLine( $"wrote {data.Length} bytes to {rest[1]}" );
        return 0;
    }
    case "info": {
        var data = FormatRegistry.ReadBytes( rest[0], out var origin );
        var file = FormatRegistry.Parse( data, rest[0], verify: true );
        Console.WriteLine( $"{rest[0]} ({origin}, {data.Length} bytes): {file.GetType().Name}, verify={file.Verified}" );
        return file.Verified == VerifiedStatus.VERIFIED ? 0 : 2;
    }
    case "inspect": {
        // vfx inspect <file> [field.path] [--depth N]
        var session = new EditorSession();
        var opened = session.Open( rest[0] );
        if( opened["ok"]?.GetValue<bool>() != true ) { Console.WriteLine( opened.ToJsonString() ); return 2; }
        var id = opened["data"]!["id"]!.GetValue<string>();
        var result = session.Inspect( id, rest.Count > 1 ? rest[1] : "", depth, 30 );
        Console.WriteLine( result["data"]?["snapshot"]?.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) ?? result.ToJsonString() );
        return 0;
    }
    case "library": {
        // vfx library [--root dir] [list | install <pmp>]: Penumbra's mods; --root uses another folder (for trying things)
        if( Option( "--root" ) is { } root ) PenumbraLibrary.Override = Path.GetFullPath( root );
        if( Option( "--backups" ) is { } backups ) ModFolder.BackupRoot = Path.GetFullPath( backups );
        if( argList.Count > 2 && argList[1] == "mod" ) {
            // vfx library mod <folder> [show | write <group/option or default> gamepath=file… [--multi] | remove <option> <gamepath> | check | clean | backups | restore <n>]
            var folder = Path.GetFullPath( argList[2] );
            var verb = argList.Count > 3 ? argList[3] : "show";
            var words2 = argList.Skip( 4 ).ToList();
            ModFolder.Option Pick( ModFolder.Layout l, string label ) => l.Options.FirstOrDefault( o => label == "default" ? o.IsDefault : $"{o.Group}/{o.Name}" == label ) ?? throw new ArgumentException( $"no option {label}" );
            switch( verb ) {
                case "show": {
                    var layout = ModFolder.Read( folder );
                    Console.WriteLine( $"{layout.Name}: {layout.Options.Count} options, {layout.Entries.Count} files, {layout.Unused.Count} unused, {layout.Missing.Count} missing" );
                    foreach( var option in layout.Options ) {
                        Console.WriteLine( $"  [{option.Type}] {( option.IsDefault ? "default" : $"{option.Group}/{option.Name}" )}" );
                        foreach( var e in layout.In( option ) ) Console.WriteLine( $"      {e.GamePath} -> {e.Relative}" );
                    }
                    foreach( var u in layout.Unused ) Console.WriteLine( $"  unused {u}" );
                    break;
                }
                case "write": {
                    var target = words2[0];
                    var multi = words2.Remove( "--multi" );
                    var files = words2.Skip( 1 ).Select( pair => pair.Split( '=', 2 ) is [var g, var l] ? (g, File.ReadAllBytes( l )) : throw new ArgumentException( pair ) ).ToList();
                    var (group, name) = target == "default" ? ("", "") : (target[..target.IndexOf( '/' )], target[( target.IndexOf( '/' ) + 1 )..]);
                    Console.WriteLine( $"backup {ModFolder.Write( folder, group, name, files, multi ? "Multi" : "Single" )}" );
                    break;
                }
                case "remove": {
                    var layout = ModFolder.Read( folder );
                    var option = Pick( layout, words2[0] );
                    var entry = layout.In( option ).First( e => e.GamePath == words2[1] );
                    Console.WriteLine( $"backup {ModFolder.Remove( folder, entry )}" );
                    break;
                }
                case "check":
                    foreach( var issue in ModFolder.Check( ModFolder.Read( folder ) ) ) Console.WriteLine( $"{( issue.Error ? "ERROR" : "warn " )} {issue.Path}: {issue.Message}" );
                    break;
                case "clean":
                    Console.WriteLine( $"cleaned {ModFolder.CleanUp( folder )}" );
                    break;
                case "backups": {
                    var i = 0;
                    foreach( var b in ModFolder.Backups( folder ) ) Console.WriteLine( $"  {i++}: {b.Time:HH:mm:ss.fff} {b.Reason} ({b.Files} files)" );
                    break;
                }
                case "restore":
                    ModFolder.Restore( ModFolder.Backups( folder )[int.Parse( words2[0] )] );
                    Console.WriteLine( "restored" );
                    break;
            }
            return 0;
        }
        if( argList.Count > 2 && argList[1] == "install" ) {
            var folder = PenumbraLibrary.Install( argList[2] );
            Console.WriteLine( $"installed into {folder}" );
            Console.WriteLine( PenumbraLibrary.TellPenumbra( folder ) ? "Penumbra loaded it" : "Penumbra not told (not running, HTTP API off, or --root)" );
        }
        foreach( var mod in PenumbraLibrary.List() ) Console.WriteLine( $"{mod.Name}  |  {mod.Sort}  |  {mod.Folder}" );
        return 0;
    }
    case "solo-check": {
        // vfx solo-check <avfx>: plays the effect, then plays it again with each particle soloed in turn, checking that only
        // that particle is made (and that it is still made, when it was before)
        var data = FormatRegistry.ReadBytes( rest[0], out _ );
        var file = ( VfxEditor.AvfxFormat.AvfxFile )FormatRegistry.Parse( data, rest[0], verify: false );
        HashSet<VfxEditor.AvfxFormat.AvfxNode> Made() {
            var runtime = new VfxEditor.Standalone.Preview.AvfxRuntime( file );
            var made = new HashSet<VfxEditor.AvfxFormat.AvfxNode>();
            for( var f = 0; f < 120; f++ ) { runtime.Step(); foreach( var p in runtime.Particles ) made.Add( p.Node ); }
            return made;
        }
        VfxEditor.Standalone.Preview.AvfxRuntime.SetSolo( file, [] );
        var all = Made();
        var failed = 0;
        foreach( var particle in file.Main.Particles ) {
            VfxEditor.Standalone.Preview.AvfxRuntime.SetSolo( file, [particle] );
            var made = Made();
            var ok = made.All( n => n == particle ) && made.Contains( particle ) == all.Contains( particle );
            if( !ok ) failed++;
            Console.WriteLine( $"{( ok ? "ok  " : "FAIL" )} solo particle {file.Main.Particles.IndexOf( particle )}: made {string.Join( ", ", made.Select( n => file.Main.Particles.IndexOf( ( VfxEditor.AvfxFormat.AvfxParticle )n ) ) )} (without solo: {string.Join( ", ", all.Select( n => file.Main.Particles.IndexOf( ( VfxEditor.AvfxFormat.AvfxParticle )n ) ) )})" );
        }
        VfxEditor.Standalone.Preview.AvfxRuntime.SetSolo( file, [] );
        return failed == 0 ? 0 : 1;
    }
    case "circle-check": {
        // vfx circle-check: makes "circle" movements on a position curve and plays them back as the game reads curves,
        // checking the distance from the centre and how far round it gets each second
        var worst = 0f;
        foreach( var plane in Enum.GetValues<OrbitPlane>() ) foreach( var (radius, speed) in new[] { (1f, 180f), (2.5f, -90f), (0.5f, 720f), (1f, 37f) } ) {
            var position = new VFXEditor.Formats.AvfxFormat.Curve.AvfxCurve3Axis( "Position", "Pos" );
            position.SetAssigned( true );
            var orbit = new Orbit { Plane = plane, Radius = radius, Speed = speed, Centre = Vector3.Zero };
            CurveShapes.Apply( orbit, position.X, position.Y, position.Z, position.AxisConnectType );
            var (a, b) = plane switch { OrbitPlane.XY => (0, 1), OrbitPlane.XZ => (0, 2), _ => (1, 2) };
            float off = 0, turnOff = 0;
            for( var t = 0f; t <= 300; t += 0.5f ) {
                var at = VfxEditor.Standalone.Preview.CurveEval.Eval3( position, t, Vector3.Zero, Vector3.Zero, new Random( 1 ) );
                off = Math.Max( off, MathF.Abs( new Vector2( at[a], at[b] ).Length() - radius ) / radius );
                var angle = MathF.Atan2( at[b], at[a] ) * 180 / MathF.PI;
                var meant = ( orbit.Start + speed * t / 30 ) % 360;
                var miss = MathF.Abs( ( ( angle - meant ) % 360 + 540 ) % 360 - 180 );
                turnOff = Math.Max( turnOff, miss );
            }
            Console.WriteLine( $"{plane} radius {radius} speed {speed}°/s: radius off by {off:P1} at most, angle off by {turnOff:0.0}° at most ({position.X.Keys.Count} keys)" );
            worst = Math.Max( worst, off );
        }
        return worst < 0.03f ? 0 : 2;
    }
    case "pose-check": {
        // vfx pose-check <pap> [--clip name] [--race c0101] [--bone j_kubi]: bends a bone the way the pose window does, writes the
        // .pap, reads it back and compares every frame with what was meant
        var papPath = argList[1];
        var race = Option( "--race" ) ?? "c0101";
        var bone = Option( "--bone" ) ?? "j_kubi";
        var pap = new PapEdit( FormatRegistry.ReadBytes( papPath, out _ ), papPath );
        var clip = Option( "--clip" ) is { } named ? pap.IndexOf( named ) : 0;
        var skeleton = VfxEditor.Standalone.Preview.CharacterSetup.LoadSkeleton( race, vanilla: true );
        var before = pap.Animation( clip );
        VfxEditor.Standalone.Preview.PoseLayer.Clear();
        VfxEditor.Standalone.Preview.PoseLayer.Set( bone, 0, new Vector3( 0, 0, 30 ), Vector3.Zero, false );
        var (written, skipped) = VfxEditor.Standalone.Preview.PoseLayer.Bake( pap, clip, race );
        var after = new PapEdit( pap.ToBytes(), papPath ).Animation( clip );
        var at = skeleton.IndexOf( bone );
        var track = Array.IndexOf( after.Bones, at );
        float worstTurned = 0, worstOther = 0;
        var turn = VfxEditor.Standalone.Preview.PoseLayer.Rotation( new Vector3( 0, 0, 30 ) );
        for( var f = 0; f < written; f++ ) {
            var (old, now) = (before.Sample( f / 30f ), after.Sample( f / 30f ));
            for( var t = 0; t < now.Length; t++ ) {
                var meant = old[t].Rotation;
                if( t == track ) {
                    // Additive clips keep the difference from the standing pose
                    var reference = skeleton.ReferencePose[at];
                    var local = before.Additive ? BoneTransform.Add( reference, old[t] ) : old[t];
                    local.Rotation = Quaternion.Normalize( turn * local.Rotation );
                    meant = ( before.Additive ? BoneTransform.Difference( reference, local ) : local ).Rotation;
                }
                var off = 2 * MathF.Acos( Math.Clamp( MathF.Abs( Quaternion.Dot( Quaternion.Normalize( meant ), Quaternion.Normalize( now[t].Rotation ) ) ), 0, 1 ) ) * 180 / MathF.PI;
                if( t == track ) worstTurned = Math.Max( worstTurned, off ); else worstOther = Math.Max( worstOther, off );
            }
        }
        Console.WriteLine( $"{papPath} clip {pap.Clips[clip].Name}: {written} frames, additive={before.Additive}, {bone} track {track}, skipped [{string.Join( ",", skipped )}]" );
        Console.WriteLine( $"  posed bone off by at most {worstTurned:0.00}°, other bones changed by at most {worstOther:0.00}°" );
        return worstTurned < 1 && worstOther < 1 ? 0 : 2;
    }
    case "animation": {
        // vfx animation <pap> [--clip name] [--out x.glb]   |   vfx animation <pap> --from x.glb [--clip name] --out new.pap
        var (clipName, motionOut, motionFrom, motionOver) = (Option( "--clip" ) ?? "", Option( "--out" ), Option( "--from" ), Flag( "--overwrite" ));
        var motions = new EditorSession();
        var motionPath = argList[1];
        var motionResult = motionPath.EndsWith( ".sklb" ) ? motionFrom != null ? motions.ImportSkeleton( motionPath, motionFrom, motionOut ?? "", motionOver ) : motions.ExportSkeleton( motionPath, motionOut ?? throw new ArgumentException( "--out" ), motionOver )
            : motionFrom != null ? motions.ImportAnimation( motionPath, clipName, motionFrom, "", motionOut ?? "", true, motionOver )
            : motionOut != null ? motions.ExportAnimation( motionPath, clipName, motionOut, motionOver ) : motions.Animations( motionPath );
        Console.WriteLine( motionResult.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return motionResult["ok"]!.GetValue<bool>() ? 0 : 2;
    }
    case "layers": {
        // vfx layers <pap> --clip name [--bone j_x] [--amp 1.5 | --turn x,y,z] [--range a-b] [--fade n] [--rest] --out new.pap
        var layerPap = new PapEdit( FormatRegistry.ReadBytes( argList[1], out _ ), argList[1] );
        var layerClip = layerPap.IndexOf( Option( "--clip" ) ?? layerPap.Clips[0].Name );
        var layerRange = ( Option( "--range" ) ?? "0--1" ).Split( '-', 2 );
        var layer = new MotionLayers.Layer {
            Bone = Option( "--bone" ) ?? "", Start = int.Parse( layerRange[0] ), End = int.Parse( layerRange[1] ), Fade = int.Parse( Option( "--fade" ) ?? "5" ), FromAverage = !Flag( "--rest" ),
        };
        if( Option( "--turn" ) is { } turn ) {
            var t = turn.Split( ',' ).Select( x => float.Parse( x, System.Globalization.CultureInfo.InvariantCulture ) ).ToArray();
            (layer.Kind, layer.Turn) = (MotionLayers.Kind.Offset, new System.Numerics.Vector3( t[0], t[1], t[2] ));
        }
        else (layer.Kind, layer.Amount) = (MotionLayers.Kind.Amplitude, float.Parse( Option( "--amp" ) ?? "1.5", System.Globalization.CultureInfo.InvariantCulture ));
        var layerRace = layerPap.Code;
        // How far the bone swings: the largest angle between two of its frames, before and after
        float Swing( PapEdit pap ) {
            var animation = pap.Animation( layerClip );
            var skeleton = VfxEditor.Standalone.Preview.CharacterSetup.LoadSkeleton( layerRace, vanilla: true );
            var track = Array.IndexOf( animation.Bones, skeleton.IndexOf( layer.Bone.Length > 0 ? layer.Bone : "j_kosi" ) );
            if( track < 0 ) return float.NaN;
            var frames = Enumerable.Range( 0, ( int )( animation.Duration * 30 ) + 1 ).Select( f => animation.Sample( f / 30f )[track].Rotation ).ToList();
            return frames.SelectMany( a => frames.Select( b => 2 * MathF.Acos( Math.Min( 1, MathF.Abs( System.Numerics.Quaternion.Dot( a, b ) ) ) ) ) ).Max() * 180 / MathF.PI;
        }
        var swingBefore = Swing( layerPap );
        var (layerFrames, layerSkipped) = MotionLayers.Apply( layerPap, layerClip, layerRace, [layer] );
        var layerOut = Option( "--out" ) ?? throw new ArgumentException( "--out" );
        File.WriteAllBytes( layerOut, layerPap.ToBytes() );
        var reread = new PapEdit( File.ReadAllBytes( layerOut ), layerOut );
        Console.WriteLine( $"{layer.Kind} on {( layer.Bone.Length > 0 ? layer.Bone : "every bone" )}: {layerFrames} frames written to {layerOut}; swing {swingBefore:F1}° -> {Swing( reread ):F1}°" + ( layerSkipped.Count > 0 ? $"; no track for {string.Join( ", ", layerSkipped )}" : "" ) );
        return 0;
    }
    case "spec": {
        // vfx spec <x.json> … [--out x.pmp|x.avfx] [--render x.png]: builds an effect from a description
        var (specOut, specRender, specOver) = (Option( "--out" ), Option( "--render" ), Flag( "--overwrite" ));
        var building = new EditorSession();
        if( argList[1].EndsWith( ".avfx" ) ) {
            // vfx spec <effect.avfx> --out x.json [--frames N]: takes an effect apart for Blender
            var apart = building.ExportSpec( argList[1], specOut ?? throw new ArgumentException( "--out x.json" ), int.TryParse( Option( "--frames" ), out var span ) ? span : 300, specOver );
            Console.WriteLine( apart.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
            return apart["ok"]!.GetValue<bool>() ? 0 : 2;
        }
        // Several descriptions go into one mod.
        JsonObject built = null;
        foreach( var each in rest.Where( a => a.EndsWith( ".json" ) ) ) if( ( built = building.ImportSpec( each ) )["ok"]!.GetValue<bool>() != true ) break;
        if( built == null ) throw new ArgumentException( "vfx spec x.json" );
        Console.WriteLine( built.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        if( !built["ok"]!.GetValue<bool>() ) return 2;
        var builtId = built["data"]!["document"]!["id"]!.GetValue<string>();
        if( specRender != null ) File.WriteAllBytes( specRender, building.RenderSequence( builtId, 0, 60, 9, 320, 240, new EditorSession.RenderRequest() ).Png );
        if( specOut == null ) return 0;
        var delivered = specOut.EndsWith( ".avfx" ) ? building.Save( builtId, specOut, specOver )
            : building.ExportMod( specOut, new ModExport.Info( Path.GetFileNameWithoutExtension( specOut ) ), null, null, false, specOver, false );
        Console.WriteLine( delivered.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return delivered["ok"]!.GetValue<bool>() ? 0 : 2;
    }
    case "project": {
        // vfx project <x.vfxproj> [--out x.pmp]: what is in a project, or a mod made from it
        var (projectOut, projectOver) = (Option( "--out" ), Flag( "--overwrite" ));
        var projectText = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var projects = new EditorSession();
        var loaded = projects.OpenProject( argList[1] );
        Console.WriteLine( loaded.ToJsonString( projectText ) );
        if( !loaded["ok"]!.GetValue<bool>() ) return 2;
        if( projectOut == null ) return 0;
        var made = projects.ExportMod( projectOut, new ModExport.Info( Path.GetFileNameWithoutExtension( projectOut ) ), null, null, false, projectOver, false );
        Console.WriteLine( made.ToJsonString( projectText ) );
        return made["ok"]!.GetValue<bool>() ? 0 : 2;
    }
    case "skills": {
        // vfx skills <name or job>
        foreach( var s in SkillCatalog.Search( string.Join( ' ', rest ) ).Take( limit == int.MaxValue ? 60 : limit ) ) Console.WriteLine( $"{s.Id,6} {s.Name}  {s.Job}{( s.Pvp ? " PvP" : "" )}  {s.Timeline}  hit {s.Hit ?? "-"}" );
        return 0;
    }
    case "replace": {
        // vfx replace <target=source[:motion|effects]>… [--out x.pmp --name N] [--render x.png]
        var (replaceOut, replaceName, renderTo, replaceOver, replaceInto) = (Option( "--out" ), Option( "--name" ) ?? "", Option( "--render" ), Flag( "--overwrite" ), Flag( "--into-mod" ));
        var replaceJson = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var replacing = new EditorSession();
        JsonObject outcome = null!;
        foreach( var pair in argList.Skip( 1 ) ) {
            var sides = pair.Split( '=', 2 );
            var part = new[] { "motion", "effects", "all" }.FirstOrDefault( p => pair.EndsWith( ":" + p ) );
            outcome = replacing.ReplaceSkill( sides[0], part == null ? sides.ElementAtOrDefault( 1 ) : sides[1][..^( part.Length + 1 )], part ?? "all", false );
            if( outcome["ok"]!.GetValue<bool>() ) continue;
            Console.WriteLine( outcome.ToJsonString( replaceJson ) );
            return 2;
        }
        Console.WriteLine( outcome?.ToJsonString( replaceJson ) );
        if( renderTo != null ) {
            var shot = replacing.RenderSkill( SkillReplace.Changes[0].Target.Timeline, 0, 0, 9, new EditorSession.RenderRequest { Width = 320, Height = 240, View = "caster" } );
            File.WriteAllBytes( renderTo, shot.Png );
        }
        if( replaceOut == null ) return 0;
        var packed = replacing.ExportMod( replaceOut, new ModExport.Info( replaceName ), null, null, replaceInto, replaceOver, false );
        Console.WriteLine( packed.ToJsonString( replaceJson ) );
        return packed["ok"]!.GetValue<bool>() ? 0 : 2;
    }
    case "game": {
        // vfx game status | recent | character | stop | clear | timelines <text> | play <kind> <target> | push <game path=file>… [--play kind --target X]
        var (playKind, playTarget) = (Option( "--play" ), Option( "--target" ));
        var words = argList.Skip( 1 ).ToList();
        JsonObject reply;
        try {
            reply = words.FirstOrDefault() switch {
                "status" => GameBridge.Status(),
                "recent" => GameBridge.Send( new JsonObject { ["command"] = "recent" } ),
                "character" => GameBridge.Character(),
                "stop" => GameBridge.Stop(),
                "clear" => GameBridge.Send( new JsonObject { ["command"] = "clear" } ),
                "timelines" when words.Count > 1 => GameBridge.Timelines( string.Join( " ", words.Skip( 1 ) ) ),
                "play" when words.Count > 2 => GameBridge.Play( words[1], string.Join( " ", words.Skip( 2 ) ) ),
                "push" when words.Count > 1 => GameBridge.Push( words.Skip( 1 ).Select( pair => pair.Split( '=', 2 ) is [var game, var local] && File.Exists( local )
                    ? new ModExport.Item( game.Trim().Replace( '\\', '/' ).ToLowerInvariant(), File.ReadAllBytes( local ) )
                    : throw new ArgumentException( $"expected <game path>=<local file>: {pair}" ) ).ToList(), playKind == null ? null : GameBridge.PlayRequest( playKind, playTarget ?? "" ) ),
                _ => throw new ArgumentException( "vfx game status | recent | character | stop | clear | timelines <text> | play <effect|timeline|emote> <target> | push <game path=file>…" ),
            };
        }
        catch( Exception e ) when( e is ArgumentException or IOException or InvalidOperationException ) {
            reply = new JsonObject { ["ok"] = false, ["error"] = e.Message };
        }
        Console.WriteLine( reply.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return reply["ok"]?.GetValue<bool>() == true ? 0 : 2;
    }
    case "export": {
        // vfx export --out x.pmp --name N [--author A] [--into-mod] [--overwrite] [--check] <game path=local file>…
        var (exportTo, modInfo) = (Option( "--out" ) ?? "", new ModExport.Info( Option( "--name" ) ?? "", Option( "--author" ) ?? "", Option( "--version" ) ?? "" ));
        var (intoMod, replace, onlyCheck) = (Flag( "--into-mod" ), Flag( "--overwrite" ), Flag( "--check" ));
        var exported = new EditorSession().ExportMod( exportTo, modInfo, null, argList.Skip( 1 ).ToArray(), intoMod, replace, onlyCheck );
        Console.WriteLine( exported.ToJsonString( new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ) );
        return exported["ok"]!.GetValue<bool>() ? 0 : 2;
    }
    case "survey": {
        // vfx survey --list <game paths> --out survey.json: what the game's own effects hold, block by block
        var survey = new AvfxSurvey();
        var outPath = Option( "--out" ) ?? "avfx_survey.json";
        var listed = File.ReadAllLines( listFile! ).Select( x => x.Trim() ).Where( x => x.EndsWith( ".avfx" ) ).Take( limit ).ToList();
        var done = 0;
        foreach( var path in listed ) {
            try { survey.Add( FormatRegistry.ReadBytes( path, out _ ) ); }
            catch( Exception e ) { Console.Error.WriteLine( $"{path}: {e.Message}" ); }
            if( ++done % 500 == 0 ) Console.Error.WriteLine( $"{done}/{listed.Count}" );
        }
        survey.Save( outPath );
        Console.WriteLine( $"{survey.Files} effects, {survey.Places.Count} places -> {outPath}" );
        return 0;
    }
    case "compare": {
        // vfx compare <survey.json> <effect>...: what in these effects the game's own never have
        var survey = rest[0] == "game" ? AvfxSurvey.WaitForGame()! : AvfxSurvey.Load( rest[0] );
        var total = 0;
        foreach( var path in rest.Skip( 1 ) ) {
            var findings = survey.Compare( FormatRegistry.ReadBytes( path, out _ ) );
            Console.WriteLine( $"== {path}: {findings.Count}" );
            foreach( var f in findings.OrderBy( f => f.Place ) ) Console.WriteLine( $"  {f.Place}: {f.Message}" );
            total += findings.Count;
        }
        return total == 0 ? 0 : 2;
    }
    case "check": {
        // vfx check <path>… | --list <file>: the checks an export runs
        var paths = listFile != null ? File.ReadAllLines( listFile ).Select( x => x.Trim() ).Where( x => x.Length > 0 && !x.StartsWith( '#' ) ) : rest;
        int files = 0, errors = 0, warnings = 0;
        AvfxSurvey.WaitForGame(); // the comparison with the game's own effects
        foreach( var path in paths.Take( limit ) ) {
            byte[] data;
            try { data = FormatRegistry.ReadBytes( path, out _ ); }
            catch( FileNotFoundException ) { continue; }
            files++;
            foreach( var issue in ModChecks.Check( path, data, p => EffectMod.Resolve( p ) != null || VfxEditor.Dalamud.GameFileExists( p ) ) ) {
                if( issue.Error ) errors++; else warnings++;
                if( issue.Error || !Flag( "--errors" ) ) Console.WriteLine( $"{( issue.Error ? "ERROR" : "warn " )} {issue.Path}: {issue.Message}" );
            }
        }
        Console.WriteLine( $"{files} files, {errors} errors, {warnings} warnings" );
        return errors == 0 ? 0 : 2;
    }
    case "skill": {
        // vfx skill <chara/action/….tmb>: everything the skill plays, on one timeline; --out x.png renders it ([--frames start:end:count])
        if( Option( "--out" ) is { } skillOut ) {
            var range = ( Option( "--frames" ) ?? "0:0:9" ).Split( ':' ).Select( int.Parse ).ToArray();
            var shot = new EditorSession().RenderSkill( rest[0], range[0], range[1], range[2], new EditorSession.RenderRequest {
                View = Option( "--view" ) ?? "side", Width = int.TryParse( Option( "--width" ), out var sw ) ? sw : 480, Height = int.TryParse( Option( "--height" ), out var sh ) ? sh : 360,
                Distance = float.TryParse( Option( "--distance" ), out var sd ) ? sd : null, Yaw = float.TryParse( Option( "--yaw" ), out var sy ) ? sy : null,
            } );
            File.WriteAllBytes( skillOut, shot.Png );
            Console.WriteLine( $"wrote {skillOut}; notes: {shot.Info["notes"]!.ToJsonString( new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping } )}" );
            return 0;
        }
        var skill = VfxEditor.Standalone.Preview.SkillTimeline.Load( rest[0], VfxEditor.Standalone.Preview.CharacterSetup.Current.Race );
        Console.WriteLine( $"{skill.Source}: {skill.Length} frames ({skill.Length / 30:F2} s)" );
        foreach( var m in skill.Motions ) Console.WriteLine( $"  {m.Start,5:F0} animation {m.Clip.Name} {m.Length:F0} frames, from {m.From:F0} at {m.Speed:F2}x  ({m.Clip.Animation.Duration:F2} s, {m.Clip.Animation.Bones.Length} bones, own race {m.OwnRace})" );
        foreach( var e in skill.Effects.OrderBy( e => e.Start ) ) Console.WriteLine( $"  {e.Start,5:F0} effect {e.Path}  [{e.From} actor {e.Actor}] on {e.Origin}/{e.Goal} {e.Part} {e.BindPoint} x{e.Length} scale {e.Scale:F2} rot {e.Rotation:F2} pos {e.Position:F2} color {e.Color:F1}" );
        foreach( var n in skill.Notes.Distinct() ) Console.WriteLine( "  ! " + n );
        return 0;
    }
    case "mod": {
        EffectMod.Use( rest[0] );
        var ext = Option( "--ext" );
        if( !Flag( "--check" ) ) {
            rest = argList.Skip( 1 ).ToList();
            foreach( var group in EffectMod.Files( ext, rest.ElementAtOrDefault( 1 ) ).GroupBy( e => e.Option ) ) {
                Console.WriteLine( $"{( group.First().Default ? "*" : " " )} {group.Key}" );
                foreach( var e in group ) Console.WriteLine( $"      {e.GamePath}" );
            }
            return 0;
        }
        var counts = new SortedDictionary<string, int>();
        foreach( var e in EffectMod.Files( ext ) ) {
            var extension = Path.GetExtension( e.GamePath ).TrimStart( '.' );
            string status, detail = "";
            if( FormatRegistry.Get( e.GamePath ) == null ) status = "not supported";
            else try {
                var data = File.ReadAllBytes( EffectMod.Extract( e ) );
                var file = FormatRegistry.Parse( data, e.GamePath, verify: true );
                var output = file.ToBytes();
                status = output.AsSpan().SequenceEqual( data ) ? "identical" : file.Verified == VerifiedStatus.VERIFIED ? "verified" : "DIFFERENT";
                if( status == "DIFFERENT" ) detail = $"in={data.Length} out={output.Length}";
                file.Dispose();
            }
            catch( Exception x ) { status = "EXCEPTION"; detail = x.GetType().Name + ": " + x.Message.Split( '\n' )[0]; }
            counts[$"{extension,-5} {status}"] = counts.GetValueOrDefault( $"{extension,-5} {status}" ) + 1;
            if( status is "DIFFERENT" or "EXCEPTION" ) Console.WriteLine( $"{status} {e.GamePath} [{e.Option}] {detail}" );
        }
        foreach( var (key, n) in counts ) Console.WriteLine( $"{key}: {n}" );
        return 0;
    }
    case "roundtrip": {
        var paths = listFile != null
            ? File.ReadAllLines( listFile ).Select( x => x.Trim() ).Where( x => x.Length > 0 && !x.StartsWith( '#' ) )
            : rest;
        var results = new List<(string Path, string Status, string Detail, long Ms)>();
        foreach( var path in paths.Take( limit ) ) {
            var sw = Stopwatch.StartNew();
            try {
                var data = FormatRegistry.ReadBytes( path, out _ );
                var file = FormatRegistry.Parse( data, path, verify: true );
                var output = file.ToBytes();
                var identical = output.AsSpan().SequenceEqual( data );
                var status = identical ? "identical" : file.Verified == VerifiedStatus.VERIFIED ? "verified" : file.Verified.ToString().ToLowerInvariant();
                results.Add( (path, status, identical ? "" : $"in={data.Length} out={output.Length}", sw.ElapsedMilliseconds) );
                file.Dispose();
            }
            catch( FileNotFoundException ) { results.Add( (path, "missing", "", sw.ElapsedMilliseconds) ); }
            catch( Exception e ) { results.Add( (path, "exception", e.GetType().Name + ": " + e.Message.Split( '\n' )[0], sw.ElapsedMilliseconds) ); }
        }

        if( json ) {
            Console.WriteLine( new JsonArray( results.Select( r => (JsonNode)new JsonObject { ["path"] = r.Path, ["status"] = r.Status, ["detail"] = r.Detail, ["ms"] = r.Ms } ).ToArray() ).ToJsonString() );
        }
        else {
            foreach( var r in results.Where( r => r.Status is not ("identical" or "verified") ) ) Console.WriteLine( $"{r.Status,-10} {r.Path} {r.Detail}" );
            Console.WriteLine( "---" );
            foreach( var g in results.GroupBy( r => r.Status ).OrderByDescending( g => g.Count() ) ) Console.WriteLine( $"{g.Key}: {g.Count()}" );
            Console.WriteLine( $"total: {results.Count}, {results.Sum( r => r.Ms )} ms" );
        }
        return results.All( r => r.Status is "identical" or "verified" or "missing" ) ? 0 : 2;
    }
    default:
        Console.Error.WriteLine( $"unknown command: {command} (try vfx --help)" );
        return 1;
}
