using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using VfxEditor.AvfxFormat;
using VFXEditor.Formats.AvfxFormat.Curve;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Working together with SlotFX, which plays effects while a piece of gear is worn. Its published project format (a ZIP with
    /// effect.json, a model and effects) is read and written here; its Studio makes the .pmp from it. Finished .pmp files are
    /// recognised by their documented paths and carried along unchanged: what is inside them is SlotFX's own.
    /// </summary>
    public static class SlotFx {
        public const int MostLayers = 12, MostBytes = 24 << 20;
        public const string Page = "https://github.com/ErgouHan2012/SlotFX";
        private const string TextureRoot = "vfx/texture/slotfx/";

        public static bool Is( string path ) => path?.Contains( "slotfx", StringComparison.OrdinalIgnoreCase ) == true;
        public static bool In( ModPack pack ) => pack.Options.Any( o => In( o.Option ) ) || pack.Groups.Any( g => g.Kept != null && ModPack.PathsOf( g ).Any( Is ) );
        public static bool In( ModPack.Option option ) => option.Files.Any( f => Is( f.GamePath ) );

        // ===== Where it can be worn =====

        /// <summary>Slots by the number they have in a finished mod.</summary>
        public static readonly (string Id, string Name)[] Slots = [
            ("head", "头部¦Head"), ("body", "身体¦Body"), ("hands", "手部¦Hands"), ("legs", "腿部¦Legs"), ("feet", "脚部¦Feet"), ("ears", "耳饰¦Earrings"), ("neck", "项链¦Necklace"), ("wrists", "手镯¦Bracelets"),
            ("rightRing", "右戒¦Right ring"), ("leftRing", "左戒¦Left ring"), ("mainHand", "主手¦Main hand"), ("offHand", "副手¦Off hand"), ("standing", "站姿¦Idle pose"), ("facewear", "面部配饰¦Facewear"),
        ];
        public static string SlotName( string id ) => Gui.T( Slots.FirstOrDefault( s => s.Id == id ).Name ?? id );

        private static readonly Regex Entry = new( @"^vfx/common/eff/slotfx3s(\d\d)m(\d{4})(?:b(\d{4}))?\.avfx$" );

        /// <summary>What a finished mod's entry is for: "Right ring 53".</summary>
        public static string Trigger( string path ) => Entry.Match( path ) is { Success: true } m
            ? $"{( int.Parse( m.Groups[1].Value ) is var slot && slot < Slots.Length ? Gui.T( Slots[slot].Name ) : $"#{slot}" )} {int.Parse( m.Groups[2].Value )}{( m.Groups[3].Success ? $"/{int.Parse( m.Groups[3].Value )}" : "" )}" : null;

        public sealed record Gear( uint Id, string Name, string Slot, int Model, int Body, int Variant );
        private static List<Gear> Items;

        /// <summary>The game's gear with a name, for each slot it goes in.</summary>
        public static List<Gear> AllGear() {
            if( Items != null ) return Items;
            List<Gear> found = [];
            foreach( var item in Dalamud.DataManager?.GetExcelSheet<Lumina.Excel.Sheets.Item>() ?? Enumerable.Empty<Lumina.Excel.Sheets.Item>() ) {
                if( item.EquipSlotCategory.ValueNullable is not { } at || item.ModelMain == 0 ) continue;
                var name = item.Name.ToString();
                if( name.Length == 0 ) continue;
                void Add( string slot, ulong model, bool weapon ) => found.Add( new( item.RowId, name, slot, ( int )( model & 0xFFFF ), weapon ? ( int )( model >> 16 & 0xFFFF ) : 0, ( int )( weapon ? model >> 32 & 0xFF : model >> 16 & 0xFF ) ) );
                if( at.MainHand == 1 ) { Add( "mainHand", item.ModelMain, true ); if( item.ModelSub != 0 ) Add( "offHand", item.ModelSub, true ); }
                else if( at.OffHand == 1 ) Add( "offHand", item.ModelMain, true );
                foreach( var (on, slot) in new[] { (at.Head, "head"), (at.Body, "body"), (at.Gloves, "hands"), (at.Legs, "legs"), (at.Feet, "feet"), (at.Ears, "ears"), (at.Neck, "neck"), (at.Wrists, "wrists"), (at.FingerR, "rightRing"), (at.FingerL, "leftRing") } ) if( on == 1 ) Add( slot, item.ModelMain, false );
            }
            return Items = found;
        }

        // ===== A project =====

        public sealed class Layer {
            public string Name = "", File = "", Target = "n_root", Follow = "actor";
            public int Start, Repeat;
            public bool Restart = true;
            /// <summary>Kept from a converted mod: tied to the model's own bind point.</summary>
            public int? Attachment;
            public bool FromGame => File.StartsWith( "game:" );
            public Layer Clone() => ( Layer )MemberwiseClone();
        }

        public sealed class Project {
            public string Id = "my.effect", Name = "", Version = "1.0.0", Slot = "rightRing", Glb = "", Animation = "";
            public int Model, Body, Fps = 30, LoopFrames = 360;
            public int? Variant;
            public List<Layer> Layers = [];
            /// <summary>Texture paths in the effects, and the project's file for each.</summary>
            public Dictionary<string, string> Textures = [];
            public Dictionary<string, byte[]> Files = [];
            /// <summary>What this does not edit: placement, phase, the old sync signal.</summary>
            public JObject Rest = [];

            public bool Weapon => Slot is "mainHand" or "offHand";
            public bool Empty => Layers.Count == 0 && Glb.Length == 0;
            /// <summary>Contents of files never change in place, so a copy of the lists is a step to go back to.</summary>
            public Project Clone() {
                var copy = ( Project )MemberwiseClone();
                (copy.Layers, copy.Textures, copy.Files, copy.Rest) = ([.. Layers.Select( l => l.Clone() )], new( Textures ), new( Files ), ( JObject )Rest.DeepClone());
                return copy;
            }
            public byte[] DataOf( Layer layer ) => layer.FromGame ? Dalamud.DataManager?.GetFile( layer.File[5..] )?.Data : Files.GetValueOrDefault( layer.File );

            public void Trigger( string slot, int model, int body, int? variant ) {
                if( (Slot, Model) != (slot, model) ) Rest.Remove( "mareSignal" ); // it belongs to the gear it was made for
                (Slot, Model, Body, Variant) = (slot, model, slot is "mainHand" or "offHand" ? body : 0, variant);
            }

            /// <summary>Adds an effect as a layer; its own textures come along under the paths SlotFX asks for.</summary>
            public Layer Add( string name, byte[] data, Func<string, byte[]> find ) {
                name = Path.GetFileNameWithoutExtension( name ).Replace( "##", "_" );
                var layer = new Layer { Name = ModPack.Free( name.Length > 40 ? name[..40] : name, Layers.Select( l => l.Name ) ) };
                Put( layer, data, find );
                Layers.Add( layer );
                return layer;
            }

            /// <summary>Gives a layer another effect.</summary>
            public void Put( Layer layer, byte[] data, Func<string, byte[]> find ) {
                var file = Parse( data );
                try {
                    var missing = new List<string>();
                    foreach( var texture in file.Main.Textures ) {
                        var path = ModPack.Game( texture.PathTrimmed );
                        if( path.Length == 0 || Textures.ContainsKey( path ) && Files.ContainsKey( Textures[path] ) ) continue;
                        if( ( find( path ) ?? ( Accepted( path ) || !Dalamud.GameFileExists( path ) ? null : Dalamud.DataManager.GetFile( path )?.Data ) ) is { } own ) { // one of the game's outside vfx/ comes along as its own
                            var name = $"xvs_{Convert.ToHexString( SHA256.HashData( own ) )[..20].ToLowerInvariant()}.atex";
                            Files[$"textures/{name}"] = own;
                            Textures[TextureRoot + name] = $"textures/{name}";
                            texture.Path.Value = TextureRoot + name + ( texture.Path.Value.EndsWith( '\0' ) ? "\0" : "" );
                        }
                        else if( !Dalamud.GameFileExists( path ) ) missing.Add( path );
                    }
                    if( missing.Count > 0 ) throw new ArgumentException( Gui.T( $"找不到它用的贴图：{string.Join( "、", missing )}。先在软件里打开带贴图的模组，或改用游戏里的贴图¦Its textures are not to be found: {string.Join( ", ", missing )}. Open the mod they are in first, or use the game's" ) );
                    data = file.ToBytes();
                }
                finally { file.Dispose(); }
                // Another layer may use the same file: this one gets its own
                var slug = new string( [.. layer.Name.Select( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' ? char.ToLowerInvariant( c ) : '_' )] ).Trim( '_' );
                for( var n = 1; ; n++ ) {
                    var place = $"vfx/{( slug.Length == 0 ? "layer" : slug )}{( n == 1 ? "" : $"_{n}" )}.avfx";
                    if( Files.ContainsKey( place ) && ( place != layer.File || Layers.Any( l => l != layer && l.File == place ) ) ) continue;
                    layer.File = place;
                    break;
                }
                Files[layer.File] = data;
            }

            private static bool Accepted( string path ) => Regex.IsMatch( path, @"^vfx/[a-z0-9_./-]+\.atex$" );

            private IEnumerable<string> Used() {
                var paths = Layers.Where( l => !l.FromGame && Files.ContainsKey( l.File ) ).SelectMany( l => Look( Files[l.File] ).Textures ).ToHashSet();
                return Layers.Where( l => !l.FromGame ).Select( l => l.File ).Concat( Textures.Where( t => paths.Contains( t.Key ) ).Select( t => t.Value ) ).Append( Glb ).Where( f => f.Length > 0 ).Distinct();
            }

            public JObject ToJson() {
                var json = new JObject { ["schemaVersion"] = 1, ["id"] = Id, ["name"] = Name.Trim(), ["version"] = Version, ["equipment"] = new JObject { ["slot"] = Slot, ["model"] = Model } };
                if( Weapon ) json["equipment"]["body"] = Body;
                if( Variant is { } variant ) json["equipment"]["variant"] = variant;
                json["anchor"] = "n_root";
                if( Glb.Length > 0 ) json["model"] = Glb;
                if( Animation.Length > 0 ) json["animation"] = Animation;
                (json["fps"], json["loopFrames"]) = (Fps, LoopFrames);
                foreach( var rest in Rest.Properties() ) json[rest.Name] ??= rest.Value.DeepClone();
                json["layers"] = new JArray( Layers.Select( l => {
                    var layer = new JObject { ["name"] = l.Name.Trim(), ["file"] = l.File, ["follow"] = l.Follow, ["target"] = l.Target, ["startFrame"] = l.Start, ["repeatFrames"] = l.Repeat };
                    if( l.Attachment is { } id ) layer["attachmentId"] = id;
                    if( !l.Restart ) layer["restartOnEnd"] = false;
                    return layer;
                } ) );
                var files = Used().ToHashSet();
                if( Textures.Where( t => files.Contains( t.Value ) ).ToList() is { Count: > 0 } own ) json["textures"] = new JObject( own.Select( t => new JProperty( t.Key, t.Value ) ) );
                return json;
            }

            /// <summary>Writes the ZIP SlotFX's Studio and editor open.</summary>
            public void Write( string output ) {
                var temp = $"{output}.{Guid.NewGuid():N}.tmp";
                Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( output ) )! );
                try {
                    using( var zip = ZipFile.Open( temp, ZipArchiveMode.Create ) ) {
                        void Put( string name, byte[] data ) {
                            using var stream = zip.CreateEntry( $"Works/{( Id.Length == 0 ? "draft" : Id )}/{name}", CompressionLevel.Optimal ).Open();
                            stream.Write( data );
                        }
                        Put( "effect.json", new UTF8Encoding( false ).GetBytes( ToJson().ToString( Formatting.Indented ) ) );
                        foreach( var file in Used().Where( Files.ContainsKey ) ) Put( file, Files[file] );
                    }
                    File.Move( temp, output, true );
                }
                finally { File.Delete( temp ); }
            }

            public List<ModPack.Problem> Check() {
                var found = new List<ModPack.Problem>();
                void Bad( string text, Layer layer = null ) => found.Add( new( true, layer?.Name ?? "", Gui.T( text ) ) );
                void Note( string text, Layer layer = null ) => found.Add( new( false, layer?.Name ?? "", Gui.T( text ) ) );
                static bool Named( string name, int most ) => name.Trim().Length > 0 && name.Trim().Length <= most && !name.Contains( "##" ) && !name.Any( char.IsControl );
                if( !Named( Name, 64 ) ) Bad( "填作品名（最多 64 个字）¦Give it a name (at most 64 characters)" );
                if( !Regex.IsMatch( Id, "^[a-z][a-z0-9_.-]{0,38}[a-z0-9_-]$" ) || Regex.IsMatch( Id, @"^(con|aux|prn|nul|lpt\d|com\d)(\.|$)" ) ) Bad( "标识要 2–40 个字符，小写英文字母开头，只用小写字母、数字、点、横线和下划线¦The identifier takes 2 to 40 characters: a small letter first, then small letters, digits, dots, dashes and underscores" );
                if( !Regex.IsMatch( Version, @"^\d+\.\d+(\.\d+){0,2}$" ) ) Bad( "版本号要写成 1.0 或 1.0.0¦The version looks like 1.0 or 1.0.0" );
                if( Model is < 1 or > 9999 ) Bad( "选一件触发装备¦Choose the gear that starts it" );
                if( Weapon && Body is < 1 or > 9999 && Weapon ) Bad( "主手和副手还要填部件号¦Main and off hand also need the body number" );
                if( Variant is < 0 or > 255 ) Bad( "变体是 0–255¦The variant is 0 to 255" );
                if( Fps is < 1 or > 120 ) Bad( "帧率是 1–120¦The frame rate is 1 to 120" );
                if( LoopFrames is < 1 or > 432000 ) Bad( "循环帧数是 1–432000¦The loop is 1 to 432000 frames" );
                if( Empty ) Bad( "至少加一层光效或一个模型¦Add an effect or a model" );
                if( Layers.Count > MostLayers ) Bad( $"最多 {MostLayers} 层，现在有 {Layers.Count} 层¦At most {MostLayers} layers; there are {Layers.Count}" );
                foreach( var twice in Layers.GroupBy( l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase ).Where( g => g.Count() > 1 ) ) Bad( $"有 {twice.Count()} 层都叫“{twice.Key}”¦{twice.Count()} layers are called \"{twice.Key}\"", twice.Last() );
                var glb = Glb.Length > 0 && Files.TryGetValue( Glb, out var model ) ? ReadGlb( model ) : null;
                if( Glb.Length > 0 && glb == null ) Bad( "模型不是能读的 GLB¦The model is not a GLB that can be read" );
                if( glb != null && Files[Glb].Length > 96 << 20 ) Bad( "GLB 最大 96 MiB¦A GLB is at most 96 MiB" );
                if( glb != null && glb.Animations.Find( a => a.Name == Animation ) is { Seconds: > 0 } clip && Math.Floor( clip.Seconds * Fps ) > LoopFrames ) Bad( $"循环要盖住整段动画，至少 {Math.Ceiling( clip.Seconds * Fps - 1e-3 )} 帧¦The loop has to cover the whole animation: at least {Math.Ceiling( clip.Seconds * Fps - 1e-3 )} frames" );
                foreach( var layer in Layers ) {
                    if( !Named( layer.Name, 48 ) ) Bad( "这一层要有名字（最多 48 个字）¦The layer needs a name (at most 48 characters)", layer );
                    if( layer.Target.StartsWith( "model/" ) ) {
                        if( glb?.Nodes.Contains( layer.Target[6..] ) != true ) Bad( $"模型里没有唯一的挂点 {layer.Target[6..]}¦The model has no single node {layer.Target[6..]}", layer );
                        if( layer.Start < 0 ) Bad( "跟着模型的层不能早于第 0 帧开始¦A layer on the model cannot start before frame 0", layer );
                    }
                    if( layer.Start is < -1200 or > 431999 ) Bad( "开始帧超出范围¦The start is out of range", layer );
                    if( layer.Repeat > 0 && layer.Repeat < Fps / 2 ) Note( "重复间隔太短，SlotFX 至少要约半秒¦Repeats too often; SlotFX needs about half a second", layer );
                    if( DataOf( layer ) is not { } data ) { Bad( "找不到这一层的特效文件¦The layer's effect is not there", layer ); continue; }
                    if( data.Length > MostBytes ) Bad( "单个特效最大 24 MiB¦An effect is at most 24 MiB", layer );
                    var look = Look( data );
                    foreach( var path in look.Textures ) {
                        if( !Accepted( path ) ) Bad( $"SlotFX 不接受这个贴图路径：{path}¦SlotFX does not take this texture path: {path}", layer );
                        else if( path.StartsWith( TextureRoot ) ? !Textures.TryGetValue( path, out var own ) || !Files.ContainsKey( own ) : !Dalamud.GameFileExists( path ) ) Bad( $"缺少贴图 {path}¦The texture {path} is missing", layer );
                    }
                    foreach( var (many, most, what) in new[] { (look.Emitters, 31, "发射器¦emitters"), (look.Particles, 127, "粒子¦particles"), (look.Items, 36, "单个发射器的粒子子项¦particles of one emitter"), (look.Keys, 118, "单条曲线的关键帧¦keys of one curve") } )
                        if( many > most ) Bad( $"{Gui.T( what )} {many}，SlotFX 最多 {most}¦{Gui.T( what )}: {many}; SlotFX takes {most}", layer );
                    foreach( var sound in look.Sounds ) Note( $"声音 {sound} 不会随工程带走¦The sound {sound} does not go along", layer );
                    foreach( var issue in look.Issues ) (issue.Error ? ( Action<string, Layer> )Bad : Note)( issue.Message.Replace( "¦", " " ), layer );
                }
                return found;
            }
        }

        private static int MostKeys( AvfxBase part ) => EffectBatch.Children( part ).Select( MostKeys ).Append( part is AvfxCurveData curve ? curve.Keys.Count : 0 ).Max();

        private static AvfxFile Parse( byte[] data ) => FormatRegistry.Parse( data, "vfx/effect.avfx", verify: false ) as AvfxFile ?? throw new ArgumentException( Gui.T( "只能加入 .avfx 特效¦Only .avfx effects can be added" ) );

        /// <summary>What there is to say about an effect; looked at once for the same bytes.</summary>
        public sealed record Facts( List<string> Textures, List<string> Sounds, int Emitters, int Particles, int Items, int Keys, List<ModChecks.Issue> Issues );
        private static readonly ConditionalWeakTable<byte[], Facts> Known = [];
        public static Facts Look( byte[] data ) => Known.GetValue( data, d => {
            AvfxFile file;
            try { file = Parse( d ); }
            catch( Exception e ) { return new( [], [], 0, 0, 0, 0, [new( true, "", e.Message )] ); }
            var references = ModChecks.References( file ).Distinct().ToLookup( p => p.EndsWith( ".scd" ) );
            var keys = file.Main.Particles.Cast<AvfxNode>().Concat( file.Main.Emitters ).Select( MostKeys ).DefaultIfEmpty( 0 ).Max();
            var facts = new Facts( [.. references[false]], [.. references[true]], file.Main.Emitters.Count, file.Main.Particles.Count, file.Main.Emitters.Select( e => e.Particles.Count ).DefaultIfEmpty( 0 ).Max(), keys, ModChecks.Check( "vfx/effect.avfx", d, _ => true ) );
            file.Dispose();
            return facts;
        } );

        /// <summary>Opens a project ZIP, or an effect.json with its files beside it.</summary>
        public static Project Open( string path ) {
            Dictionary<string, byte[]> files = [];
            if( path.EndsWith( ".json", StringComparison.OrdinalIgnoreCase ) ) {
                var root = Path.GetDirectoryName( Path.GetFullPath( path ) )!;
                files["effect.json"] = File.ReadAllBytes( path );
                foreach( var file in Directory.EnumerateFiles( root, "*", SearchOption.AllDirectories ).Where( f => Path.GetExtension( f ).ToLowerInvariant() is ".glb" or ".avfx" or ".atex" ).Take( 512 ) ) files[ModPack.Clean( Path.GetRelativePath( root, file ) )] = File.ReadAllBytes( file );
            }
            else {
                using var zip = ZipFile.OpenRead( path );
                var all = zip.Entries.Where( e => !e.FullName.EndsWith( '/' ) ).ToList();
                if( all.Any( e => e.FullName == "stand.json" ) ) throw new ArgumentException( Gui.T( "这是站姿工程，请在 SlotFX 的工具里改¦This is an idle pose project; edit it with SlotFX's own tools" ) );
                var list = all.FirstOrDefault( e => Path.GetFileName( e.FullName ) == "effect.json" ) ?? throw new InvalidDataException( Gui.T( "这不是 SlotFX 工程：里面没有 effect.json¦Not a SlotFX project: no effect.json in it" ) );
                var root = list.FullName[..^"effect.json".Length];
                foreach( var entry in all.Where( e => e.FullName.StartsWith( root ) ) ) {
                    using var stream = entry.Open();
                    using var data = new MemoryStream();
                    stream.CopyTo( data );
                    files[entry.FullName[root.Length..]] = data.ToArray();
                }
            }
            var json = JObject.Parse( Encoding.UTF8.GetString( files["effect.json"] ).TrimStart( '\uFEFF' ) );
            files.Remove( "effect.json" );
            string Text( JToken t, string key, string otherwise = "" ) => t?[key]?.Type is null or JTokenType.Null ? otherwise : t[key].ToString();
            int Number( JToken t, string key, int otherwise ) => t?[key]?.Type is JTokenType.Integer or JTokenType.Float ? ( int )t[key] : otherwise;
            if( Number( json, "schemaVersion", 0 ) != 1 ) throw new InvalidDataException( Gui.T( "不认识这个版本的 SlotFX 工程¦This version of SlotFX project is not known" ) );
            var gear = json["equipment"];
            if( Text( gear, "slot" ) == "standing" || json["stand"] != null ) throw new ArgumentException( Gui.T( "这是站姿工程，请在 SlotFX 的工具里改¦This is an idle pose project; edit it with SlotFX's own tools" ) );
            var project = new Project {
                Id = Text( json, "id" ), Name = Text( json, "name" ), Version = Text( json, "version" ), Slot = Text( gear, "slot", "rightRing" ), Model = Number( gear, "model", 0 ), Body = Number( gear, "body", 0 ), Variant = gear?["variant"]?.Type == JTokenType.Integer ? ( int )gear["variant"] : null,
                Glb = Text( json, "model" ), Animation = Text( json, "animation" ), Fps = Number( json, "fps", 30 ), LoopFrames = Number( json, "loopFrames", 360 ), Files = files,
                Textures = ( json["textures"] as JObject ?? [] ).Properties().ToDictionary( p => p.Name, p => p.Value.ToString() ), Rest = ( JObject )json.DeepClone(),
                Layers = [.. ( json["layers"] as JArray ?? [] ).Select( l => new Layer { Name = Text( l, "name" ), File = Text( l, "file" ), Target = Text( l, "target", "n_root" ), Follow = Text( l, "follow", "actor" ), Start = Number( l, "startFrame", 0 ), Repeat = Number( l, "repeatFrames", 0 ), Restart = ( bool? )l["restartOnEnd"] ?? true, Attachment = l["attachmentId"]?.Type == JTokenType.Integer ? ( int )l["attachmentId"] : null } )],
            };
            foreach( var key in new[] { "schemaVersion", "id", "name", "version", "equipment", "anchor", "model", "animation", "fps", "loopFrames", "layers", "textures" } ) project.Rest.Remove( key );
            return project;
        }

        // ===== Models =====

        /// <summary>What a layer can be tied to, and what a model plays.</summary>
        public sealed record Glb( List<string> Nodes, List<(string Name, double Seconds)> Animations );
        private static readonly ConditionalWeakTable<byte[], Glb> Models = [];

        public static Glb ReadGlb( byte[] data ) {
            if( data == null ) return null;
            if( Models.TryGetValue( data, out var known ) ) return known;
            try {
                if( data.Length < 20 || BitConverter.ToUInt32( data, 0 ) != 0x46546C67 || BitConverter.ToUInt32( data, 16 ) != 0x4E4F534A ) return null;
                var json = JObject.Parse( Encoding.UTF8.GetString( data, 20, BitConverter.ToInt32( data, 12 ) ) );
                var accessors = json["accessors"] as JArray ?? [];
                var glb = new Glb( [.. ( json["nodes"] as JArray ?? [] ).Select( n => n["name"]?.ToString() ?? "" ).Where( n => n.Length > 0 ).GroupBy( n => n ).Where( g => g.Count() == 1 ).Select( g => g.Key )],
                    [.. ( json["animations"] as JArray ?? [] ).Select( ( a, i ) => (a["name"]?.ToString() ?? $"#{i}", ( a["samplers"] as JArray ?? [] ).Select( s => ( double? )accessors[( int )s["input"]]["max"]?[0] ?? 0 ).DefaultIfEmpty( 0 ).Max()) )] );
                Models.AddOrUpdate( data, glb );
                return glb;
            }
            catch( Exception e ) when( e is JsonException or ArgumentException or InvalidCastException or NullReferenceException ) { return null; }
        }
    }
}
