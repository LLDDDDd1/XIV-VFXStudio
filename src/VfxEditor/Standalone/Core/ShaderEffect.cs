using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using VfxEditor.Formats.ShpkFormat;
using VfxEditor.Standalone.Preview;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// A sample mod whose effect is a shader of its own instead of an .avfx: a burning ring behind the back, worn as the invisible
    /// "Emperor's New" necklace. It has its own shader package (the game's files stay as they are), one square, one noise texture, and a
    /// clock: an animation turning the bone n_throw once while it plays, which the shader reads. Three options, from the simplest up, show
    /// how far it works in the game.
    /// </summary>
    public static class ShaderEffect {
        private const string Item = "chara/accessory/a0053";
        private const string ItemMaterial = Item + "/material/v0001/mt_c0101a0053_nek_a.mtrl";
        public const string MaterialPath = Item + "/material/v0001/mt_c0101a0053_nek_xvs.mtrl";
        public const string TexturePath = Item + "/texture/xvs_halo_n.tex";
        public const string Package = "xvshalo.shpk";
        public const string PackagePath = "shader/sm5/shpk/" + Package;
        private const string GamePackage = "shader/sm5/shpk/character.shpk";
        public const string Emote = "bt_common/emote/joy.pap";
        private static readonly string[] Bones = ["j_sebo_b", "n_root", "n_throw"];
        private static readonly string[] Races = [.. Enumerable.Range( 1, 18 ).Select( r => $"c{r:00}01" )];

        private const float Middle = 1.32f, Behind = -0.30f, Half = 0.62f;

        // ===== The parts =====

        private static byte[] Game( string path ) => Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path ).Data : throw new FileNotFoundException( path );

        private static byte[] Compile( string file, string entry, string profile, int step ) {
            var path = Path.Combine( Plugin.RootLocation, "Files", "shaderfx", file );
            using var code = ShaderBytecode.Compile( File.ReadAllText( path ), entry, profile, ShaderFlags.OptimizationLevel3, EffectFlags.None, [new ShaderMacro( "STEP", step )], null, file );
            if( code.Bytecode == null ) throw new InvalidDataException( $"{file}: {code.Message}" );
            return code.Bytecode.Data;
        }

        /// <summary>The shader package of a step: 0 one colour, 1 the ring by the game's time, 2 the ring filled by the clock bone.</summary>
        public static byte[] ShaderPackage( int step ) {
            var shpk = new ShpkFile( new BinaryReader( new MemoryStream( Game( GamePackage ) ) ), false );
            shpk.DrawWith( Compile( "halo_ps.hlsl", "PS", "ps_5_0", step ), Compile( "halo_ps.hlsl", "Nothing", "ps_5_0", step ), step == 2 ? Compile( "clock_vs.hlsl", "VS", "vs_5_0", step ) : null );
            return shpk.ToBytes();
        }

        /// <summary>The item's own material with our shader package and texture: seen from both sides, blended.</summary>
        public static byte[] Material() {
            var old = Game( ItemMaterial );
            int tables = BitConverter.ToUInt16( old, 6 ), strings = BitConverter.ToUInt16( old, 8 ), entries = old[12] + old[13] + old[14], extra = old[15];
            var after = 16 + entries * 4 + strings; // the extra bytes, then the colour table
            var text = new MemoryStream();
            ushort Text( string s ) { var at = ( ushort )text.Length; text.Write( Encoding.UTF8.GetBytes( s + "\0" ) ); return at; }
            ushort picture = Text( TexturePath ), index = Text( "chara/common/texture/id_16.tex" ), uv = Text( "map1" ), colours = Text( "colorSet1" ), package = Text( Package );
            while( text.Length % 4 != 0 ) text.WriteByte( 0 );
            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            w.Write( 0x01030000u );
            w.Write( ( ushort )0 ); // size, below
            w.Write( ( ushort )tables ); w.Write( ( ushort )text.Length ); w.Write( package );
            w.Write( ( byte )2 ); w.Write( ( byte )1 ); w.Write( ( byte )1 ); w.Write( ( byte )extra );
            foreach( var at in new[] { picture, index, uv, colours } ) { w.Write( at ); w.Write( ( ushort )0 ); }
            w.Write( text.ToArray() );
            w.Write( old, after, extra + tables );
            // Keys at the package's defaults, the alpha threshold, two samplers
            var keys = new (uint, uint)[] { (0xB616DC5A, 0x5CC605B5), (0x40D1481E, 0x337C6BC4), (0xD2777173, 0x4242B842), (0xF52CCF05, 0xDFE74BAC) };
            w.Write( ( ushort )4 ); w.Write( ( ushort )keys.Length ); w.Write( ( ushort )1 ); w.Write( ( ushort )2 );
            w.Write( 0x1Cu ); // both sides, blended
            foreach( var (key, value) in keys ) { w.Write( key ); w.Write( value ); }
            w.Write( 0x29AC0223u ); w.Write( ( ushort )0 ); w.Write( ( ushort )4 );
            w.Write( 0x0C5EC1F1u ); w.Write( 0x000F8015u ); w.Write( 0u ); // g_SamplerNormal: the noise
            w.Write( 0x565F8FD8u ); w.Write( 0x000F8355u ); w.Write( 1u ); // g_SamplerIndex
            w.Write( 0f );
            stream.Position = 4;
            w.Write( ( ushort )stream.Length );
            return stream.ToArray();
        }

        /// <summary>Two kinds of noise that repeat without a seam: red wide, green fine. With all its smaller sizes.</summary>
        public static byte[] Texture( int size = 512 ) {
            var levels = new List<byte[]>();
            var pixels = new byte[size * size * 4];
            for( var y = 0; y < size; y++ ) for( var x = 0; x < size; x++ ) {
                float u = ( float )x / size, v = ( float )y / size;
                var at = ( y * size + x ) * 4;
                pixels[at + 2] = Byte( Noise( u, v, 4, 4, 1 ) );
                pixels[at + 1] = Byte( Noise( u, v, 8, 5, 7 ) );
                pixels[at] = 255;
                pixels[at + 3] = 255;
            }
            for( var s = size; ; s /= 2 ) {
                levels.Add( pixels );
                if( s == 1 ) break;
                var half = new byte[s / 2 * ( s / 2 ) * 4];
                for( var y = 0; y < s / 2; y++ ) for( var x = 0; x < s / 2; x++ ) for( var c = 0; c < 4; c++ )
                    half[( y * ( s / 2 ) + x ) * 4 + c] = ( byte )( ( pixels[( 2 * y * s + 2 * x ) * 4 + c] + pixels[( 2 * y * s + 2 * x + 1 ) * 4 + c] + pixels[( ( 2 * y + 1 ) * s + 2 * x ) * 4 + c] + pixels[( ( 2 * y + 1 ) * s + 2 * x + 1 ) * 4 + c] + 2 ) / 4 );
                pixels = half;
            }
            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            w.Write( 0x00800000u ); w.Write( 0x1450u ); // a 2D texture, B8G8R8A8
            w.Write( ( ushort )size ); w.Write( ( ushort )size ); w.Write( ( ushort )1 ); w.Write( ( byte )levels.Count ); w.Write( ( byte )1 );
            w.Write( 0u ); w.Write( 1u ); w.Write( 2u );
            var offset = 80;
            for( var i = 0; i < 13; i++ ) { w.Write( i < levels.Count ? offset : 0 ); if( i < levels.Count ) offset += levels[i].Length; }
            foreach( var level in levels ) w.Write( level );
            return stream.ToArray();
            static byte Byte( float v ) => ( byte )Math.Clamp( MathF.Round( v * 255 ), 0, 255 );
        }

        private static float Noise( float u, float v, int cells, int octaves, int seed ) {
            float sum = 0, weight = 0.5f, total = 0;
            for( var o = 0; o < octaves; o++, cells *= 2, weight *= 0.55f ) {
                float x = u * cells, y = v * cells;
                int ix = ( int )x, iy = ( int )y;
                float fx = x - ix, fy = y - iy;
                fx = fx * fx * ( 3 - 2 * fx ); fy = fy * fy * ( 3 - 2 * fy );
                float At( int a, int b ) {
                    var h = ( uint )( ( a % cells ) * 374761393 + ( b % cells ) * 668265263 + ( seed + o ) * 1274126177 );
                    h = ( h ^ ( h >> 13 ) ) * 1103515245;
                    return ( ( h ^ ( h >> 16 ) ) & 0xFFFF ) / 65535f;
                }
                sum += weight * float.Lerp( float.Lerp( At( ix, iy ), At( ix + 1, iy ), fx ), float.Lerp( At( ix, iy + 1 ), At( ix + 1, iy + 1 ), fx ), fy );
                total += weight;
            }
            return Math.Clamp( ( sum / total - 0.25f ) * 2, 0, 1 );
        }

        private static readonly (Vector3 At, Vector2 Uv)[] Corners = [
            (new( -Half, Middle + Half, Behind ), new( 1, 0 )), (new( Half, Middle + Half, Behind ), new( 0, 0 )), // the right way round from behind
            (new( Half, Middle - Half, Behind ), new( 0, 1 )), (new( -Half, Middle - Half, Behind ), new( 1, 1 )),
        ];
        private static readonly ushort[] Indices = [0, 1, 2, 0, 2, 3];
        private const int Stride0 = 20, Stride1 = 24;

        private static (byte[] First, byte[] Second) Vertices() {
            using var a = new MemoryStream(); using var b = new MemoryStream();
            using var first = new BinaryWriter( a ); using var second = new BinaryWriter( b );
            foreach( var (at, uv) in Corners ) {
                first.Write( at.X ); first.Write( at.Y ); first.Write( at.Z );
                first.Write( 0x000000FFu ); // all on the first bone
                first.Write( 0u );
                foreach( var v in new[] { 0f, 0f, -1f, 0f } ) second.Write( ( System.Half )v );
                second.Write( 0xFF8080FFu ); // binormal
                second.Write( 0xFFFFFFFFu ); // colour
                foreach( var v in new[] { uv.X, uv.Y, uv.X, uv.Y } ) second.Write( ( System.Half )v );
            }
            return (a.ToArray(), b.ToArray());
        }

        /// <summary>One square behind the back in the game's model format, on the spine, listing the clock's bones as well.</summary>
        public static byte[] Model() {
            var (first, second) = Vertices();
            var text = new MemoryStream();
            uint Text( string s ) { var at = ( uint )text.Length; text.Write( Encoding.UTF8.GetBytes( s + "\0" ) ); return at; }
            var bones = Bones.Select( Text ).ToArray();
            var material = Text( "/" + Path.GetFileName( MaterialPath ) );
            while( text.Length % 4 != 0 ) text.WriteByte( 0 );

            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            void Shorts( params int[] of ) { foreach( var v in of ) w.Write( ( ushort )v ); }
            w.Write( new byte[68] ); // the file header, below
            foreach( var (part, offset, type, usage) in new[] { (0, 0, 2, 0), (0, 12, 5, 1), (0, 16, 5, 2), (1, 0, 14, 3), (1, 8, 8, 6), (1, 12, 8, 7), (1, 16, 14, 4) } ) w.Write( [( byte )part, ( byte )offset, ( byte )type, ( byte )usage, 0, 0, 0, 0] );
            for( var i = 7; i < 17; i++ ) w.Write( [255, 0, 0, 0, 0, 0, 0, 0] );
            var stack = ( int )stream.Length - 68;
            Shorts( bones.Length + 1, 0 );
            w.Write( ( uint )text.Length );
            w.Write( text.ToArray() );

            w.Write( 2.2f ); // how far from the feet anything reaches
            Shorts( 1, 0, 1, 1, bones.Length, 1, 0, 0, 0 ); // meshes, attributes, submeshes, materials, bones, bone tables, shapes
            w.Write( ( byte )1 ); w.Write( ( byte )4 );
            Shorts( 0 ); w.Write( ( byte )0 ); w.Write( ( byte )0 );
            w.Write( 0f ); w.Write( 0f );
            Shorts( 0, 0 ); w.Write( 0u );
            Shorts( 4, 0, 0 ); // the bone tables' length, rounded up to pairs
            w.Write( new byte[6] );
            var lod = stream.Position;
            w.Write( new byte[180] ); // below
            Shorts( 4, 0 ); w.Write( ( uint )Indices.Length ); Shorts( 0, 0, 1, 0 );
            w.Write( 0u ); w.Write( 0u ); w.Write( ( uint )first.Length ); w.Write( 0u );
            w.Write( [( byte )Stride0, ( byte )Stride1, 0, 2] );
            w.Write( 0u ); w.Write( ( uint )Indices.Length ); w.Write( 0u ); Shorts( 0, bones.Length );
            w.Write( material );
            foreach( var bone in bones ) w.Write( bone );
            Shorts( 1, bones.Length, 0, 1, 2, 0 ); // one table: where it starts, how many, the bones
            w.Write( 8u ); Shorts( 0, 1, 2, 0 ); // the submesh's bones
            var pad = ( int )( 15 - stream.Position % 16 );
            w.Write( ( byte )pad ); w.Write( new byte[pad] );
            void Box( Vector3 low, Vector3 high ) { foreach( var v in new[] { low, high } ) { w.Write( v.X ); w.Write( v.Y ); w.Write( v.Z ); w.Write( 1f ); } }
            Vector3 low = new( -Half, Middle - Half, Behind - 0.02f ), high = new( Half, Middle + Half, Behind + 0.02f );
            Box( Vector3.Min( low, Vector3.Zero ), Vector3.Max( high, Vector3.Zero ) );
            Box( low, high );
            w.Write( new byte[64] );
            foreach( var _ in bones ) Box( new( -Half ), new( Half ) );

            var end = ( uint )stream.Position;
            w.Write( first ); w.Write( second );
            while( stream.Position % 16 != 0 ) w.Write( ( byte )0 );
            var indexAt = ( uint )stream.Position;
            foreach( var i in Indices ) w.Write( i );
            while( stream.Position % 16 != 0 ) w.Write( ( byte )0 );
            uint total = ( uint )stream.Position, vertexSize = indexAt - end, indexSize = total - indexAt;

            stream.Position = lod;
            Shorts( 0, 1 ); w.Write( 0f ); w.Write( 100f ); Shorts( 1, 0, 1, 0, 0, 0, 1, 0 );
            w.Write( 0u ); w.Write( indexAt ); w.Write( 0u ); w.Write( 0u ); w.Write( vertexSize ); w.Write( indexSize ); w.Write( end ); w.Write( indexAt );
            stream.Position = 0;
            w.Write( 0x01000006u ); w.Write( ( uint )stack ); w.Write( ( uint )( end - 68 - stack ) ); Shorts( 1, 1 );
            foreach( var v in new[] { end, 0u, 0u, indexAt, 0u, 0u, vertexSize, 0u, 0u, indexSize, 0u, 0u } ) w.Write( v );
            w.Write( [1, 0, 0, 0] );
            return stream.ToArray();
        }

        /// <summary>An emote with the clock in it: n_throw turns once around the upright axis from its first frame to its last.</summary>
        public static byte[] Clock( string race, string path, out string note ) {
            var pap = new PapEdit( Game( path ), path );
            var skeleton = CharacterSetup.LoadSkeleton( race, vanilla: true );
            var at = skeleton.IndexOf( Bones[2] );
            if( at < 0 ) throw new InvalidDataException( $"{race}: no {Bones[2]}" );
            var old = pap.Animation( 0 );
            if( !old.Bones.Contains( at ) ) {
                pap.Skeleton = skeleton;
                pap.AddTracks( 0, [at], [old.Additive ? BoneTransform.Identity : skeleton.ReferencePose[at]] );
                old = pap.Animation( 0 );
            }
            var track = Array.IndexOf( old.Bones, at );
            var parent = Quaternion.Identity;
            for( var b = skeleton.Parents[at]; b >= 0; b = skeleton.Parents[b] ) parent = skeleton.ReferencePose[b].Rotation * parent;
            var count = Math.Max( 2, ( int )MathF.Round( old.Duration * 30 ) + 1 );
            var frames = Enumerable.Range( 0, count ).Select( f => old.Sample( f / 30f ) ).ToArray();
            for( var f = 0; f < count; f++ ) {
                var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitY, MathF.Tau * 0.95f * f / ( count - 1 ) );
                var pose = skeleton.ReferencePose[at];
                pose.Rotation = Quaternion.Normalize( Quaternion.Inverse( parent ) * turn * parent * pose.Rotation );
                frames[f][track] = old.Additive ? BoneTransform.Difference( skeleton.ReferencePose[at], pose ) : pose;
            }
            pap.SetAnimation( 0, frames );
            note = $"{race}: {pap.Clips[0].Name}, {count} frames, {Bones[2]} under {( skeleton.Parents[at] < 0 ? "-" : skeleton.Names[skeleton.Parents[at]] )}";
            return pap.ToBytes();
        }

        // ===== The mod =====

        public static List<string> Write( string output ) {
            var notes = new List<string>();
            var pack = Build( notes );
            notes.AddRange( pack.Check().Select( p => $"{( p.Error ? "ERROR" : "note" )} {p.Path} {PackPlain( p.Message )}" ) );
            foreach( var (_, found) in pack.CheckFiles() ) notes.AddRange( found.Select( p => $"{( p.Error ? "ERROR" : "note" )} {p.Path} {PackPlain( p.Message )}" ) );
            pack.Write( output );
            return notes;
            static string PackPlain( string text ) => text.Split( '¦' )[0];
        }

        /// <summary>The mod, not written yet.</summary>
        public static ModPack Build( List<string> notes ) {
            var pack = new ModPack {
                Name = "着色器特效示例：背后光环", Author = "XIV-VFXStudio", Version = "0.1.0",
                Description = "不用 .avfx，全靠自定义着色器画出来的光环。佩戴“皇帝的新项链”（可用 Glamourer）后出现在背后。\n三个步骤从易到难，换步骤后请重绘角色。\n步骤 3 的光环随 /joy 动作从空到满。",
            };
            ModPack.SetFile( pack.Always, MaterialPath, Material() );
            ModPack.SetFile( pack.Always, TexturePath, Texture() );
            var model = Model();
            foreach( var race in Races ) if( race == "c0101" || Dalamud.GameFileExists( $"{Item}/model/{race}a0053_nek.mdl" ) ) { ModPack.SetFile( pack.Always, $"{Item}/model/{race}a0053_nek.mdl", model ); notes.Add( $"model {race}" ); }
            var group = pack.AddGroup( "步骤", false );
            foreach( var (step, name, about) in new[] {
                (0, "1 纯色方块", "背后出现一块半透明蓝色方块，说明着色器能用。"),
                (1, "2 流动光环", "火焰光环一直在动，用的是游戏时间。"),
                (2, "3 骨骼时钟", "平时光环很暗；做 /joy 时从正上方开始按顺时针亮起，动作结束时亮满。"),
            } ) {
                var option = ModPack.AddOption( group, name );
                option.Description = about;
                ModPack.SetFile( option, PackagePath, ShaderPackage( step ) );
                if( step != 2 ) continue;
                foreach( var race in Races ) {
                    var path = $"chara/human/{race}/animation/a0001/{Emote}";
                    if( !Dalamud.GameFileExists( path ) ) continue;
                    ModPack.SetFile( option, path, Clock( race, path, out var note ) );
                    notes.Add( note );
                }
            }
            return pack;
        }

        // ===== Trying it without the game =====

        /// <summary>
        /// Draws the square with the very programs a package holds, the way the game would call them: the vertex data of the model, bones,
        /// camera and time. The clock is how far through the animation it is. Gives R G B A, over black.
        /// </summary>
        public static byte[] Try( byte[] package, float time, float clock, int size ) {
            var device = Plugin.DirectXManager?.Device ?? throw new NotSupportedException( "No D3D11 device" );
            var ctx = device.ImmediateContext;
            var (vertex, pixel) = new ShpkFile( new BinaryReader( new MemoryStream( package ) ), false ).Drawn();
            using var vs = new VertexShader( device, vertex.Program );
            using var ps = new PixelShader( device, pixel.Program );
            using var layout = new InputLayout( device, vertex.Program, [
                new( "POSITION", 0, Format.R32G32B32_Float, 0, 0 ), new( "BLENDWEIGHT", 0, Format.R8G8B8A8_UInt, 12, 0 ), new( "BLENDINDICES", 0, Format.R8G8B8A8_UInt, 16, 0 ),
                new( "NORMAL", 0, Format.R16G16B16A16_Float, 0, 1 ), new( "BINORMAL", 0, Format.R8G8B8A8_UNorm, 8, 1 ), new( "COLOR", 0, Format.R8G8B8A8_UNorm, 12, 1 ), new( "TEXCOORD", 0, Format.R16G16B16A16_Float, 16, 1 ),
            ] );
            var (first, second) = Vertices();
            using var stream0 = Buffer.Create( device, BindFlags.VertexBuffer, first );
            using var stream1 = Buffer.Create( device, BindFlags.VertexBuffer, second );
            using var indices = Buffer.Create( device, BindFlags.IndexBuffer, Indices );
            // Joints as the game keeps them: the images of the three axes, then the place. The whole character turned, to see that the clock does not mind
            var joints = new List<float>();
            var standing = Matrix4x4.CreateRotationY( 0.3f );
            foreach( var m in new[] { standing, standing, Matrix4x4.CreateRotationY( MathF.Tau * 0.95f * clock ) * standing } ) joints.AddRange( [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43] );
            using var jointBuffer = Buffer.Create( device, joints.ToArray(), new BufferDescription( joints.Count * 4, ResourceUsage.Default, BindFlags.ShaderResource, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 48 ) );
            using var jointView = new ShaderResourceView( device, jointBuffer );
            var cameraValues = new float[59 * 4];
            var eye = Matrix4x4.CreateLookAt( new( 0, Middle, -2 ), new( 0, Middle, 0 ), Vector3.UnitY ) * Matrix4x4.CreatePerspectiveFieldOfView( 0.8f, 1, 0.1f, 50 );
            for( var r = 0; r < 4; r++ ) for( var c = 0; c < 4; c++ ) cameraValues[( 22 + r ) * 4 + c] = eye[c, r];
            using var camera = Buffer.Create( device, BindFlags.ConstantBuffer, cameraValues );
            using var common = Buffer.Create( device, BindFlags.ConstantBuffer, [time, .. new float[19]] );
            using var ones = Buffer.Create( device, BindFlags.ConstantBuffer, Enumerable.Repeat( 1f, 1024 ).ToArray() );
            var texture = SkillReplace.Store( TexturePath, Texture() );
            var (width, height, rgba) = TexImport.Picture( File.ReadAllBytes( texture ) );
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc( rgba, System.Runtime.InteropServices.GCHandleType.Pinned );
            using var picture = new Texture2D( device, new() { Width = width, Height = height, ArraySize = 1, MipLevels = 1, Format = Format.R8G8B8A8_UNorm, SampleDescription = new( 1, 0 ), BindFlags = BindFlags.ShaderResource }, new SharpDX.DataRectangle( pinned.AddrOfPinnedObject(), width * 4 ) );
            pinned.Free();
            using var pictureView = new ShaderResourceView( device, picture );
            using var wrap = new SamplerState( device, new() { Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Wrap, AddressV = TextureAddressMode.Wrap, AddressW = TextureAddressMode.Wrap, MaximumLod = float.MaxValue } );
            var plain = new Texture2DDescription { Width = size, Height = size, ArraySize = 1, MipLevels = 1, Format = Format.R32G32B32A32_Float, SampleDescription = new( 1, 0 ), BindFlags = BindFlags.RenderTarget };
            using var target = new Texture2D( device, plain );
            using var view = new RenderTargetView( device, target );
            using var both = new RasterizerState( device, new() { CullMode = CullMode.None, FillMode = FillMode.Solid, IsDepthClipEnabled = true } );
            return Draw();

            byte[] Draw() {
                ctx.ClearState();
                ctx.OutputMerger.SetRenderTargets( view );
                ctx.ClearRenderTargetView( view, new SharpDX.Mathematics.Interop.RawColor4( 0, 0, 0, 0 ) );
                ctx.Rasterizer.SetViewport( 0, 0, size, size );
                ctx.Rasterizer.State = both;
                ctx.InputAssembler.InputLayout = layout;
                ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
                ctx.InputAssembler.SetVertexBuffers( 0, new VertexBufferBinding( stream0, Stride0, 0 ), new VertexBufferBinding( stream1, Stride1, 0 ) );
                ctx.InputAssembler.SetIndexBuffer( indices, Format.R16_UInt, 0 );
                ctx.VertexShader.Set( vs );
                ctx.PixelShader.Set( ps );
                // Everything goes where the package says, not where we know it to be
                foreach( var (stage, bindings) in new (CommonShaderStage, IEnumerable<string>)[] { (ctx.VertexShader, vertex.Bindings), (ctx.PixelShader, pixel.Bindings) } ) foreach( var binding in bindings ) {
                    var (kind, slot, name) = (binding[0], int.Parse( binding[1..binding.IndexOf( '=' )] ), binding[( binding.IndexOf( '=' ) + 1 )..]);
                    if( kind == 'C' ) stage.SetConstantBuffer( slot, name switch { "g_CameraParameter" => camera, "g_PbrParameterCommon" => common, _ => ones } );
                    else if( kind == 'S' ) stage.SetSampler( slot, wrap );
                    else stage.SetShaderResource( slot, name switch { "g_JointMatrixArray" => jointView, "g_SamplerNormal" => pictureView, _ => null } );
                }
                ctx.DrawIndexed( Indices.Length, 0, 0 );
                using var copy = new Texture2D( device, new() { Width = size, Height = size, ArraySize = 1, MipLevels = 1, Format = Format.R32G32B32A32_Float, SampleDescription = new( 1, 0 ), Usage = ResourceUsage.Staging, CpuAccessFlags = CpuAccessFlags.Read } );
                ctx.CopyResource( target, copy );
                var box = ctx.MapSubresource( copy, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None );
                var result = new byte[size * size * 4];
                var row = new float[size * 4];
                for( var y = 0; y < size; y++ ) {
                    System.Runtime.InteropServices.Marshal.Copy( box.DataPointer + y * box.RowPitch, row, 0, row.Length );
                    for( var x = 0; x < row.Length; x++ ) result[y * row.Length + x] = ( byte )( Math.Clamp( x % 4 == 3 ? row[x] : MathF.Sqrt( Math.Max( 0, row[x] ) ), 0, 1 ) * 255 );
                }
                ctx.UnmapSubresource( copy, 0 );
                ctx.ClearState();
                return result;
            }
        }
    }
}
