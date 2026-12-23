using SharpGLTF.Schema2;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>The smallest new model: a cube over the head, held by the head's bone alone, that goes through a glTF file and <see cref="ModelBuild"/>.</summary>
    public static partial class TestPack {
        private const string CubeWorn = "皇帝的新耳环", CubeRace = "c0101", CubeHome = "chara/accessory/a0053", CubeMaterial = "/mt_c0101a0053_ear_xvc.mtrl";
        private const float CubeHalf = 0.12f, CubeUp = 0.48f;

        /// <summary>1 in front, 2 at the back, 3 and 4 on the character's left and right, 5 on top, 6 below: each square of the picture on one side, upright.</summary>
        private static readonly (Vector3 Out, Vector3 Up, uint Colour)[] Sides = [
            (Vector3.UnitZ, Vector3.UnitY, 0xC83C32), (-Vector3.UnitZ, Vector3.UnitY, 0x325AC8), (Vector3.UnitX, Vector3.UnitY, 0x3CA046),
            (-Vector3.UnitX, Vector3.UnitY, 0xE0A030), (Vector3.UnitY, -Vector3.UnitZ, 0xE6DCC8), (-Vector3.UnitY, Vector3.UnitZ, 0x9050B0),
        ];

        private static byte[] CubePicture() {
            const int side = 128;
            var rgba = new byte[side * 4 * side * 2 * 4];
            for( var y = 0; y < side * 2; y++ ) for( var x = 0; x < side * 4; x++ ) {
                var n = y / side * 4 + x / side;
                var edge = x % side is < 6 or >= side - 6 || y % side is < 6 or >= side - 6;
                Dot( rgba, ( y * side * 4 + x ) * 4, edge || n > 5 ? 0x101010 : Sides[n].Colour );
            }
            for( var n = 0; n < 6; n++ ) Number( rgba, side * 4, n % 4 * side + 40, n / 4 * side + 24, 16, n + 1, 0x101010 );
            return FrameCapture.EncodePng( side * 4, side * 2, rgba );
        }

        /// <summary>The cube as Blender would hand it over: the race's skeleton and a mesh skinned to it.</summary>
        private static void WriteCube( string path ) {
            var skeleton = CharacterSetup.LoadSkeleton( CubeRace, vanilla: true );
            var model = ModelRoot.CreateModel();
            var scene = model.UseScene( 0 );
            var joints = ModelGltf.Rig( scene, skeleton );
            var head = skeleton.IndexOf( "j_kao" );
            var middle = joints[head].WorldMatrix.Translation + new Vector3( 0, CubeUp, 0 );
            List<Vector3> positions = [], normals = [];
            List<Vector2> uvs = [];
            List<int> indices = [];
            for( var n = 0; n < Sides.Length; n++ ) {
                var (away, up, _) = Sides[n];
                var right = Vector3.Cross( up, away );
                var first = positions.Count;
                foreach( var (x, y) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) } ) {
                    positions.Add( middle + ( away + right * x + up * y ) * CubeHalf );
                    normals.Add( away );
                    uvs.Add( new( ( n % 4 + ( x + 1 ) / 2f ) / 4, ( n / 4 + ( 1 - y ) / 2f ) / 2 ) );
                }
                indices.AddRange( new[] { 0, 1, 2, 0, 2, 3 }.Select( i => first + i ) );
            }
            var primitive = model.CreateMesh( "cube" ).CreatePrimitive().WithVertexAccessor( "POSITION", positions ).WithVertexAccessor( "NORMAL", normals ).WithVertexAccessor( "TEXCOORD_0", uvs )
                .WithIndicesAccessor( PrimitiveType.TRIANGLES, indices ).WithMaterial( model.CreateMaterial( CubeMaterial ).WithDefault() );
            ModelGltf.Hold( model, primitive, [.. positions.Select( _ => new Vector4( head, 0, 0, 0 ) )], [.. positions.Select( _ => Vector4.UnitX )] );
            scene.CreateNode( "cube" ).WithSkinnedMesh( primitive.LogicalParent, Matrix4x4.Identity, joints );
            model.SaveGLB( path );
        }

        private static string CubeFile( string name ) => $"{CubeHome}/texture/xvc_cube_{name}.tex";

        /// <summary>A hat's material with the cube's own pictures, and every row of its colour table white, so that the picture's colours are what shows.</summary>
        private static byte[] CubeLook( byte[] old ) {
            int table = BitConverter.ToUInt16( old, 6 ), strings = BitConverter.ToUInt16( old, 8 ), shader = BitConverter.ToUInt16( old, 10 ), entries = old[12] + old[13] + old[14], extra = old[15];
            var from = 16 + entries * 4;
            string At( int offset ) => Encoding.UTF8.GetString( old, from + offset, Array.IndexOf( old, ( byte )0, from + offset ) - from - offset );
            var text = new MemoryStream();
            ushort Text( string s ) { var at = ( ushort )text.Length; text.Write( Encoding.UTF8.GetBytes( s + "\0" ) ); return at; }
            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            w.Write( old, 0, 16 );
            for( var i = 0; i < entries; i++ ) {
                var name = At( BitConverter.ToUInt16( old, 16 + i * 4 ) );
                var own = i >= old[12] ? null : Path.GetFileNameWithoutExtension( name ).Split( '_' )[^1] switch { "d" => CubeFile( "d" ), "n" => CubeFile( "n" ), "s" => CubeFile( "s" ), "id" => "chara/common/texture/id_16.tex", _ => throw new InvalidDataException( name ) };
                w.Write( Text( own ?? name ) );
                w.Write( own != null ? ( ushort )0 : BitConverter.ToUInt16( old, 18 + i * 4 ) );
            }
            var package = Text( At( shader ) );
            while( text.Length % 4 != 0 ) text.WriteByte( 0 );
            w.Write( text.ToArray() );
            var colours = ( int )stream.Position + extra;
            w.Write( old, from + strings, old.Length - from - strings );
            stream.Position = 4;
            w.Write( ( ushort )stream.Length );
            stream.Position = 8;
            w.Write( ( ushort )text.Length ); w.Write( package );
            if( table < 2048 ) throw new InvalidDataException( "no colour table" );
            for( var row = 0; row < 32; row++ ) foreach( var (at, value) in new[] { (0, 1f), (1, 1f), (2, 1f), (8, 0f), (9, 0f), (10, 0f) } ) { // its colour, its glow
                stream.Position = colours + row * 64 + at * 2;
                w.Write( ( Half )value );
            }
            return stream.ToArray();
        }

        private static void TakeCube( ModPack.Option option, string loose, string work ) {
            var glb = Path.Combine( loose, "方块.glb" );
            WriteCube( glb );
            ModPack.SetFile( option, $"{CubeHome}/model/{CubeRace}a0053_ear.mdl", ModelBuild.Write( ModelBuild.Read( glb ) ) );
            var hat = ModelSwap.Parts( ModelSwap.Find( "head", Model ) );
            var pictures = new Dictionary<string, byte[]> { ["d"] = CubePicture(), ["n"] = Plain( 0x8080FF ), ["s"] = Plain( 0x404040 ) };
            foreach( var (name, role) in new[] { ("d", "base"), ("n", "normal"), ("s", "specular") } ) {
                var png = Path.Combine( work, $"cube_{name}.png" );
                File.WriteAllBytes( png, pictures[name] );
                ModPack.SetFile( option, CubeFile( name ), TexImport.Convert( png, CubeFile( name ), hat.First( p => p.Role == role ).Data ) );
            }
            ModPack.SetFile( option, $"{CubeHome}/material/v0001{CubeMaterial}", CubeLook( hat.First( p => p.Role == "material" ).Data ) );
        }

        private static byte[] Plain( uint colour ) {
            var rgba = new byte[32 * 32 * 4];
            for( var i = 0; i < 32 * 32; i++ ) Dot( rgba, i * 4, colour );
            return FrameCapture.EncodePng( 32, 32, rgba );
        }
    }
}
