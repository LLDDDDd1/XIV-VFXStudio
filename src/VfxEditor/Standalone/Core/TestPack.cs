using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// What has to be looked at in the game before a release, made in one go: two mods whose options are one test each, the loose files they
    /// were made from, and a page to tick off. Everything is made from the game's own files and from what is drawn here.
    /// </summary>
    public static partial class TestPack {
        public const string First = "实测 第一轮.pmp", Second = "实测 第二轮.pmp", Page = "实测清单.html";
        private const string Sprint = "vfx/common/eff/abi_spnt1c0c.avfx", Fire = "vfx/action/mgc_fire1/eff/mgc_fire1c0t.avfx";

        // What is replaced by what: things shops sell to anyone, each in a place of its own, so that all can be on at once
        private const string Picture = "草布厚袍", Model = "草布宽边帽", Gear = "草布束腰牧衣", GearNow = "陆行鸟套装", Weapon = "风化短剑", WeaponNow = "柯塔纳·天极",
            Mount = "魔导装甲", MountNow = "阿马罗", MinionNow = "贝希摩斯宝宝";
        private static readonly string[] Minions = ["小松鼠", "爆弹仔", "自走人偶001号", "巧儿陆行鸟"];

        // ===== Pictures =====

        private static readonly int[] Shapes = [0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111, 0b101_101_111_001_001, 0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_010_010_010, 0b111_101_111_101_111, 0b111_101_111_001_111];

        private static void Number( byte[] rgba, int width, int left, int top, int dot, int number, uint colour ) {
            foreach( var c in number.ToString() ) {
                for( var y = 0; y < 5 * dot; y++ ) for( var x = 0; x < 3 * dot; x++ )
                    if( ( Shapes[c - '0'] >> ( 14 - y / dot * 3 - x / dot ) & 1 ) != 0 ) Dot( rgba, ( ( top + y ) * width + left + x ) * 4, colour );
                left += 4 * dot;
            }
        }
        private static void Dot( byte[] rgba, int at, uint rgb ) => (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (( byte )( rgb >> 16 ), ( byte )( rgb >> 8 ), ( byte )rgb, 255);

        /// <summary>Numbered squares in four colours: shows at a glance whether a picture is the right way round, whole and in its own colours.</summary>
        public static byte[] Grid( int width, int height ) {
            uint[] colours = [0xC83C32, 0x3CA046, 0x325AC8, 0xE6DCC8];
            var rgba = new byte[width * height * 4];
            int across = width / 8, down = height / 8;
            for( var y = 0; y < height; y++ ) for( var x = 0; x < width; x++ ) {
                var edge = x % across < 3 || y % down < 3;
                Dot( rgba, ( y * width + x ) * 4, edge ? 0x101010 : colours[( y / down % 2 ) * 2 + x / across % 2] );
            }
            for( var n = 0; n < 64; n++ ) Number( rgba, width, n % 8 * across + across / 5, n / 8 * down + down / 5, Math.Max( 1, Math.Min( across, down ) / 9 ), n + 1, 0x101010 );
            return FrameCapture.EncodePng( width, height, rgba );
        }

        private static byte[] Label( int number ) {
            var rgba = new byte[64 * 64 * 4];
            for( var i = 0; i < 64 * 64; i++ ) Dot( rgba, i * 4, 0 );
            var dot = 8;
            Number( rgba, 64, ( 64 - ( number > 9 ? 7 : 3 ) * dot ) / 2, 12, dot, number, 0xFFFFFF );
            return FrameCapture.EncodePng( 64, 64, rgba );
        }

        // ===== The colour chart =====

        /// <summary>The colours measured on 2026-12-19 in the open at night, in that order: what is in the file, brightness apart.</summary>
        public static readonly (Vector3 Colour, float Brightness)[] Colours = [
            .. new[] { 0.02f, 0.05f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f }.Select( v => (new Vector3( v ), 1f) ),
            (new( 0.2f, 0, 0 ), 1), (new( 0.5f, 0, 0 ), 1), (new( 1, 0, 0 ), 1), (new( 0, 0.4f, 0 ), 1), (new( 0, 1, 0 ), 1), (new( 0, 0, 0.4f ), 1), (new( 0, 0, 1 ), 1),
            (new( 1, 0.4f, 0.1f ), 0.5f), (new( 1, 0.4f, 0.1f ), 1), (new( 1, 0.4f, 0.1f ), 2), (new( 1, 0.4f, 0.1f ), 4), (new( 0.2f, 0.5f, 1 ), 1),
        ];

        private static JsonObject Chart( string work ) {
            var quad = Path.Combine( EffectTemplates.Folder, "parts", "quad.glb" );
            var white = Path.Combine( work, "white.png" );
            File.WriteAllBytes( white, FrameCapture.EncodePng( 16, 16, [.. Enumerable.Repeat( ( byte )255, 16 * 16 * 4 )] ) );
            var elements = new JsonArray();
            void Add( string name, string texture, Vector3 colour, float brightness, float size, float x, float y ) => elements.Add( new JsonObject {
                ["name"] = name, ["model"] = quad, ["texture"] = texture, ["start"] = 0, ["end"] = 300, ["blend"] = "Blend", ["priority"] = 5, ["facing"] = "CameraBillboard",
                ["color"] = new JsonArray( colour.X, colour.Y, colour.Z ), ["brightness"] = brightness, ["scale"] = new JsonArray( size, size, size ), ["position"] = new JsonArray( x, y, 0 ),
                ["bind"] = new JsonObject { ["to"] = "caster", ["point"] = "ground", ["follow"] = true },
            } );
            for( var i = 0; i < Colours.Length; i++ ) {
                float x = 0.75f + i % 5 * 0.42f, y = 2.05f - i / 5 * 0.5f;
                var label = Path.Combine( work, $"n{i + 1}.png" );
                File.WriteAllBytes( label, Label( i + 1 ) );
                Add( $"c{i + 1}", white, Colours[i].Colour, Colours[i].Brightness, 0.17f, x, y );
                Add( $"n{i + 1}", label, new( 0.4f ), 1, 0.06f, x, y - 0.24f );
            }
            return ( JsonObject )JsonNode.Parse( new JsonObject { ["format"] = "ffxiv-vfx-spec", ["version"] = 1, ["name"] = "colour-chart", ["replaces"] = Sprint, ["elements"] = elements }.ToJsonString() );
        }

        // ===== A model of one's own =====

        /// <summary>A model made bigger around its middle, so that nobody takes it for the game's.</summary>
        public static byte[] Bigger( byte[] mdl, float by ) {
            var data = ( byte[] )mdl.Clone();
            ushort U16( int at ) => BitConverter.ToUInt16( data, at );
            int I32( int at ) => BitConverter.ToInt32( data, at );
            int declarations = U16( 12 ), at = 68 + declarations * 136;
            at += 8 + I32( at + 4 );
            int header = at, meshes = U16( header + 4 ), eids = U16( header + 24 );
            int lods = header + 56 + eids * 32, table = lods + 180;
            var places = new HashSet<(int At, bool Half)>();
            for( var lod = 0; lod < data[header + 22]; lod++ ) for( int m = U16( lods + lod * 60 ), last = m + U16( lods + lod * 60 + 2 ); m < last && m < meshes; m++ ) {
                var mesh = table + m * 36;
                for( var e = 0; e < 17; e++ ) {
                    var element = 68 + m * 136 + e * 8;
                    if( data[element] == 255 ) break;
                    if( data[element + 3] != 0 ) continue; // not the position
                    if( data[element + 2] is not ( 2 or 3 or 14 ) ) throw new InvalidDataException( $"position type {data[element + 2]}" );
                    var start = I32( 16 + lod * 4 ) + I32( mesh + 20 + data[element] * 4 ) + data[element + 1];
                    for( var v = 0; v < U16( mesh ); v++ ) places.Add( (start + v * data[mesh + 32 + data[element]], data[element + 2] == 14) );
                }
            }
            Vector3 Get( (int At, bool Half) p ) => p.Half ? new( ( float )BitConverter.ToHalf( data, p.At ), ( float )BitConverter.ToHalf( data, p.At + 2 ), ( float )BitConverter.ToHalf( data, p.At + 4 ) )
                : new( BitConverter.ToSingle( data, p.At ), BitConverter.ToSingle( data, p.At + 4 ), BitConverter.ToSingle( data, p.At + 8 ) );
            Vector3 low = new( float.MaxValue ), high = new( float.MinValue );
            foreach( var p in places ) (low, high) = (Vector3.Min( low, Get( p ) ), Vector3.Max( high, Get( p ) ));
            var middle = ( low + high ) / 2;
            foreach( var p in places ) {
                var to = middle + ( Get( p ) - middle ) * by;
                for( var i = 0; i < 3; i++ ) if( p.Half ) BitConverter.TryWriteBytes( data.AsSpan( p.At + i * 2 ), ( Half )to[i] ); else BitConverter.TryWriteBytes( data.AsSpan( p.At + i * 4 ), to[i] );
            }
            // Room for it, or the game stops drawing it at the edge of the screen
            BitConverter.TryWriteBytes( data.AsSpan( header ), BitConverter.ToSingle( data, header ) * by );
            var boxes = 68 + I32( 4 ) + I32( 8 ) - ( 4 + U16( header + 12 ) ) * 32;
            for( var b = 0; b < 2; b++ ) for( var i = 0; i < 3; i++ ) {
                var (from, to) = (boxes + b * 32 + i * 4, boxes + b * 32 + 16 + i * 4);
                BitConverter.TryWriteBytes( data.AsSpan( from ), MathF.Min( BitConverter.ToSingle( data, from ), middle[i] + ( low[i] - middle[i] ) * by ) );
                BitConverter.TryWriteBytes( data.AsSpan( to ), MathF.Max( BitConverter.ToSingle( data, to ), middle[i] + ( high[i] - middle[i] ) * by ) );
            }
            return data;
        }

        // ===== The mods =====

        private static ModPack.Option Test( ModPack.Group group, string name, string about ) {
            var option = ModPack.AddOption( group, name );
            option.Description = about;
            return option;
        }

        private static void Take( ModPack.Option option, ModelSwap.Swap swap, List<string> notes ) {
            foreach( var (path, data) in swap.Files ) ModPack.SetFile( option, path, data );
            foreach( var setting in swap.Settings ) ModPack.Set( option.Settings, setting );
            notes.AddRange( swap.Notes.Select( n => $"note {option.Name}: {n.Split( '¦' )[0]}" ) );
        }

        /// <summary>One's own files for a thing the way the window takes them: matched by name, converted, with the materials they need.</summary>
        private static void TakeLocal( ModPack.Option option, ModelSwap.Thing thing, IEnumerable<string> files, List<string> notes ) {
            foreach( var place in ModelSwap.Match( ModelSwap.Parts( thing ), files ) ) {
                if( place.Part == null ) throw new InvalidDataException( $"{thing.Name}: nowhere to put {Path.GetFileName( place.File )}" );
                ModPack.SetFile( option, place.Part.Path, ModelSwap.Convert( place.Part, place.File ) );
                foreach( var (path, data) in ModelSwap.Along( thing, place.Part, place.File ).Files ) ModPack.SetFile( option, path, data );
            }
            foreach( var setting in GearSettings.For( option.Files.Select( f => f.GamePath ), null, [] ) ) ModPack.Set( option.Settings, setting );
        }

        /// <summary>An effect made from a description, with its textures; whatever the editor held before stays out.</summary>
        private static void TakeEffect( ModPack.Option option, JsonObject spec, string work ) {
            var name = spec["name"]!.ToString();
            var (file, pmp) = (Path.Combine( work, name + ".json" ), Path.Combine( work, name + ".pmp" ));
            File.WriteAllText( file, spec.ToJsonString() );
            var session = new EditorSession();
            Done( session.ImportSpec( file ) );
            Done( session.ExportMod( pmp, new( name ), null, null, false, true, false ) );
            var target = spec["replaces"]!.ToString();
            var folder = $"vfx/custom/{name.Replace( '-', '_' )}/";
            foreach( var made in ModPack.Open( pmp, [] ).Options.SelectMany( o => o.Option.Files ).Where( f => f.GamePath == target || f.GamePath.StartsWith( folder ) ) )
                ModPack.SetFile( option, made.GamePath, ModPack.Read( made.Stored ) );
        }

        private static void Done( System.Text.Json.Nodes.JsonObject reply ) {
            if( reply["ok"]?.GetValue<bool>() != true ) throw new InvalidDataException( reply.ToJsonString() );
        }

        /// <summary>Makes everything in a folder of its own.</summary>
        /// <param name="plugin">The game plugin's package, to go along.</param>
        public static List<string> Write( string folder, string plugin = null ) {
            var notes = new List<string>();
            var loose = Directory.CreateDirectory( Path.Combine( folder, "素材" ) ).FullName;
            var work = Directory.CreateDirectory( Path.Combine( Path.GetTempPath(), $"vfx-test-{Guid.NewGuid():N}" ) ).FullName;
            try {
                WriteFirst( folder, loose, work, notes );
                WriteSecond( folder, loose, work, notes );
            }
            finally { Directory.Delete( work, true ); }
            if( plugin != null ) File.Copy( plugin, Path.Combine( folder, Path.GetFileName( plugin ) ), true );
            return notes;
        }

        private static ModPack New( string name ) => new() { Name = name, Author = "XIV-VFXStudio", Version = "0.4.0", Description = $"发版前的实测用，看完可以整个删掉。每个选项是一项测试，步骤和应该看到的样子见“{Page}”。" };

        private static void WriteFirst( string folder, string loose, string work, List<string> notes ) {
            var pack = New( "实测 第一轮" );
            var local = pack.AddGroup( "本地文件", true );

            var shirt = ModelSwap.Find( "body", Picture );
            var part = ModelSwap.Parts( shirt ).First( p => p.Role == "base" );
            var (width, height, _) = TexImport.Picture( part.Data );
            var png = Path.Combine( loose, Path.GetFileNameWithoutExtension( part.Path ) + ".png" );
            File.WriteAllBytes( png, Grid( width, height ) );
            TakeLocal( Test( local, "PNG 贴图", $"身体装备“{Picture}”布满带编号的彩色方格。" ), shirt, [png], notes );

            var hat = ModelSwap.Find( "head", Model );
            var models = ModelSwap.Parts( hat ).Where( p => p.Role == "model" ).Select( p => {
                var to = Path.Combine( loose, p.Name );
                File.WriteAllBytes( to, Bigger( p.Data, 1.7f ) );
                return to;
            } ).ToList();
            TakeLocal( Test( local, "自己的模型", $"头部装备“{Model}”变大到 1.7 倍。" ), hat, models, notes );

            var swaps = pack.AddGroup( "模型替换", true );
            Take( Test( swaps, "装备", $"身体装备“{Gear}”变成“{GearNow}”。" ), ModelSwap.Prepare( ModelSwap.Find( "body", Gear ), ModelSwap.Find( "body", GearNow ) ), notes );
            Take( Test( swaps, "武器", $"单手剑“{Weapon}”变成“{WeaponNow}”。" ), ModelSwap.Prepare( ModelSwap.Find( "weapon", Weapon ), ModelSwap.Find( "weapon", WeaponNow ) ), notes );
            var pets = Test( swaps, "宠物", $"“{string.Join( "”“", Minions )}”都变成“{MinionNow}”，有哪只就召唤哪只。" );
            foreach( var pet in Minions ) Take( pets, ModelSwap.Prepare( ModelSwap.Find( "minion", pet ), ModelSwap.Find( "minion", MinionNow ) ), notes );

            var halo = ShaderEffect.Build( notes );
            halo.Groups[0].Name = "着色器光环";
            pack.Add( halo );
            var effects = pack.AddGroup( "颜色标尺", true );
            TakeEffect( Test( effects, "冲刺时显示", "用“冲刺”时，角色旁边出现 20 块带编号的颜色，约 10 秒。" ), Chart( work ), work );
            Finish( pack, Path.Combine( folder, First ), notes );
        }

        private static void WriteSecond( string folder, string loose, string work, List<string> notes ) {
            var pack = New( "实测 第二轮" );
            var group = pack.AddGroup( "第二轮", true );
            Take( Test( group, "坐骑", $"坐骑“{Mount}”变成“{MountNow}”。" ), ModelSwap.Prepare( ModelSwap.Find( "mount", Mount ), ModelSwap.Find( "mount", MountNow ) ), notes );
            var spec = EffectTemplates.Make( EffectTemplates.Find( "trail" ), new( Replaces: Fire ) );
            foreach( var e in spec["elements"]!.AsArray().OfType<JsonObject>() ) foreach( var key in new[] { "model", "texture", "mask", "emitFrom" } )
                if( e[key]?.ToString() is { Length: > 0 } relative && File.Exists( Path.Combine( EffectTemplates.Folder, relative ) ) ) e[key] = Path.Combine( EffectTemplates.Folder, relative );
            TakeEffect( Test( group, "飞行拖尾", "咒术师、黑魔法师的“火炎”飞出去时，带着绿色拖尾飞向目标。" ), spec, work );
            TakeCube( Test( group, "新模型方块", $"戴上“{CubeWorn}”，头顶出现一个带编号的彩色方块，跟着头动。" ), loose, work );
            Finish( pack, Path.Combine( folder, Second ), notes );
        }

        private static void Finish( ModPack pack, string output, List<string> notes ) {
            foreach( var found in pack.Check().Concat( pack.CheckFiles().SelectMany( f => f.Found ) ) ) notes.Add( $"{( found.Error || found.Message.Contains( "missing" ) ? "ERROR" : "note" )} {found.Path} {found.Message.Split( '¦' )[0]}" );
            pack.Write( output );
            notes.Add( $"{Path.GetFileName( output )}: {pack.Options.Count() - 1} options, {pack.Options.Sum( o => o.Option.Files.Count )} files, {pack.Options.Sum( o => o.Option.Settings.Count )} settings" );
        }

        // ===== What it should look like =====

        /// <summary>Each test as the preview shows it.</summary>
        public static Dictionary<string, byte[]> Pictures( string folder ) {
            var result = new Dictionary<string, byte[]>();
            var session = new EditorSession();
            var character = CharacterSetup.Current;
            EditorSession.RenderRequest View( string view, float distance, float height ) => new() { View = view, Width = 480, Height = 400, Distance = distance, LookAt = height, ShowGrid = false, TargetDistance = view == "side" ? 6 : 60 };
            var own = new Dictionary<EquipSlot, CharacterSetup.PartSource>( character.Parts );
            foreach( var (at, kind, name) in new[] { (EquipSlot.Body, "body", "草布束腰衣"), (EquipSlot.Legs, "legs", "草布") } ) character.Parts[at] = new() { Path = ModelSwap.ModelsFor( ModelSwap.Find( kind, name ), character.Race )[0] };
            try {
                EffectMod.Use( Path.Combine( folder, First ) );
                void Worn( string id, string kind, string item, EquipSlot slot, string view, float distance, float height, string timeline = "chara/action/emote/joy.tmb", int frame = 0 ) {
                    var thing = ModelSwap.Find( kind, item );
                    var before = new Dictionary<EquipSlot, CharacterSetup.PartSource>( character.Parts );
                    var made = character.ModGear().Where( g => g.Key == slot && g.Value.Contains( thing.Code ) ).Select( g => g.Value ).FirstOrDefault()
                        ?? CharacterSetup.Ancestry( character.Race ).Select( r => EffectMod.Current.Entries.FirstOrDefault( e => e.GamePath.EndsWith( ".mdl" ) && e.GamePath.Contains( $"/{thing.Code}/" ) && ( thing.Type == 'w' || e.GamePath.Contains( r ) ) )?.GamePath ).FirstOrDefault( p => p != null );
                    character.Parts[slot] = made != null ? new() { Kind = "mod", Mod = EffectMod.Current.Source, Path = made } : new() { Path = ModelSwap.ModelsFor( thing, character.Race )[0] };
                    ModelSwap.Show( thing );
                    character.Apply();
                    result[id] = session.RenderSkill( timeline, frame, frame, 1, View( view, distance, height ) ).Png;
                    character.Parts.Clear();
                    foreach( var (at, part) in before ) character.Parts[at] = part;
                }
                Worn( "png", "body", Picture, EquipSlot.Body, "front", 2.2f, 1.2f );
                Worn( "mdl", "head", Model, EquipSlot.Head, "front", 2.2f, 1.4f );
                Worn( "gear", "body", Gear, EquipSlot.Body, "front", 3.2f, 1 );
                Worn( "weapon", "weapon", Weapon, EquipSlot.MainHand, "front", 3.2f, 1 );
                for( var step = 0; step < 3; step++ ) {
                    EffectMod.Choose( "着色器光环", 1ul << step );
                    Worn( $"halo{step + 1}", "neck", "皇帝的新项链", EquipSlot.Neck, "back", 2.8f, 1.2f, frame: 70 );
                }
                character.Apply();
                result["colour"] = session.RenderSkill( "chara/action/ability/no_mot_sprint.tmb", 20, 20, 1, View( "front", 6.4f, 1.2f ) ).Png;
                result["minion"] = Creature( session, "minion", Minions[0], 1.6f, 0.3f );
                EffectMod.Use( Path.Combine( folder, Second ) );
                Worn( "cube", "ears", CubeWorn, EquipSlot.Ears, "front", 2.6f, 1.5f );
                result["mount"] = Creature( session, "mount", Mount, 6, 1.1f );
                result["trail"] = session.RenderSkill( "chara/action/magic/thm_black/fire.tmb", 24, 24, 1, View( "side", 8, 1.2f ) ).Png;
            }
            finally {
                Stage.HideActors = false;
                SceneProps.All.Clear();
                EffectMod.Use( null );
                character.Parts.Clear();
                foreach( var (at, part) in own ) character.Parts[at] = part;
                character.Apply();
            }
            return result;
        }

        private static byte[] Creature( EditorSession session, string kind, string name, float distance, float height ) {
            var thing = ModelSwap.Find( kind, name );
            var files = EffectMod.Current.Entries.Where( e => e.GamePath.Contains( $"/{thing.Code}/" ) ).DistinctBy( e => e.GamePath ).ToList();
            foreach( var file in files ) SkillReplace.Put( file.GamePath, EffectMod.Current.Read( file ) );
            ModelSwap.Show( thing );
            // Standing as it does in the game, with what the mod has for it
            var idle = ModelSwap.IdleOf( thing );
            var pap = CharacterSetup.ReadCharacterFile( idle );
            var clips = new PapClips( pap, idle ).Clips;
            var player = new SkillPlayer( SkillTimeline.OfClip( pap, new[] { "cbnm_id0", "cbbm_id0" }.Select( n => clips.FindIndex( c => c.Name == n ) ).FirstOrDefault( n => n >= 0 ), CharacterSetup.Current.Race, name ), 6 );
            for( var i = 0; i < 12; i++ ) player.Step();
            var actor = player.Scene.Caster;
            SceneProps.All.Add( new() { Name = name, Model = actor.Model, Bones = actor.Model.SkinMatrices( actor.Pose, false ) } );
            Stage.HideActors = true;
            var picture = session.RenderSkill( "chara/action/emote/joy.tmb", 0, 0, 1, new() { View = "front", Yaw = 0.6f, Width = 480, Height = 400, Distance = distance, LookAt = height, ShowGrid = false } ).Png;
            Stage.HideActors = false;
            SceneProps.All.Clear();
            foreach( var file in files ) SkillReplace.Take( file.GamePath );
            return picture;
        }

        // ===== The page =====

        /// <param name="pictures">By the test's name: what the preview shows for it, as a PNG.</param>
        public static void WritePage( string folder, IReadOnlyDictionary<string, byte[]> pictures ) {
            var source = Path.Combine( Plugin.RootLocation, "Files", "testpack" );
            var tests = ( JsonObject )JsonNode.Parse( File.ReadAllText( Path.Combine( source, "tests.json" ) ) )!;
            foreach( var test in tests["rounds"]!.AsArray().SelectMany( r => r!["tests"]!.AsArray() ) )
                if( pictures.TryGetValue( test!["id"]!.ToString(), out var png ) ) test["picture"] = "data:image/png;base64," + Convert.ToBase64String( png );
            var text = tests.ToJsonString( new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping } ).Replace( "</", "<\\/" );
            File.WriteAllText( Path.Combine( folder, Page ), File.ReadAllText( Path.Combine( source, "page.html" ) ).Replace( "/*TESTS*/null", text ), new UTF8Encoding( false ) );
        }
    }
}
