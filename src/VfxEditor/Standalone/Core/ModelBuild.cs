using SharpGLTF.Schema2;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Makes a new .mdl from a glTF file: its own vertices, bone weights and materials, not those of a model it came from (that is
    /// <see cref="ModelGltf"/>). The layout is the one most of the game's gear has for its nearest meshes. Not done: shape keys,
    /// attributes and simpler versions for far away.
    /// </summary>
    public static class ModelBuild {
        /// <summary>What the format, or the game, allows.</summary>
        public const int MostVertices = 65535, MostBones = 64, MostMaterials = 4;
        private const int Stride0 = 20, Stride1 = 24;

        /// <summary>One mesh in the model's own space (metres, Y up, facing +Z), with one material.</summary>
        public sealed class Mesh {
            public string Name = "", Material = "";
            public Vector3[] Positions, Normals;
            public Vector2[] Uvs;
            /// <summary>For each vertex its bones, at most four, adding up to one.</summary>
            public (string Bone, float Weight)[][] Weights;
            public int[] Indices;
            /// <summary>From the model's space to each bone's own.</summary>
            public Dictionary<string, Matrix4x4> ToBone = [];
        }

        // ===== From glTF =====

        /// <param name="material">The material for everything, as the game writes it ("/mt_….mtrl"); null for the names in the file.</param>
        public static List<Mesh> Read( string path, string material = null ) {
            var gltf = ModelRoot.Load( path, new ReadSettings { Validation = SharpGLTF.Validation.ValidationMode.Skip } );
            var meshes = new List<Mesh>();
            foreach( var node in gltf.LogicalNodes.Where( n => n.Mesh != null ) ) foreach( var primitive in node.Mesh.Primitives ) {
                var name = node.Name is { Length: > 0 } called ? called : $"#{node.LogicalIndex}";
                if( primitive.DrawPrimitiveType != PrimitiveType.TRIANGLES ) throw new ArgumentException( $"{name}：不是三角面¦{name}: not made of triangles" );
                if( node.Skin == null || primitive.GetVertexAccessor( "JOINTS_0" ) is not { } joints0 || primitive.GetVertexAccessor( "WEIGHTS_0" ) is not { } weights0 )
                    throw new ArgumentException( $"{name}：没有骨骼权重，请先绑到游戏骨架上¦{name}: no bone weights; bind it to the game's skeleton first" );
                var positions = primitive.GetVertexAccessor( "POSITION" ).AsVector3Array();
                var uvs = primitive.GetVertexAccessor( "TEXCOORD_0" )?.AsVector2Array() ?? throw new ArgumentException( $"{name}：没有 UV¦{name}: no texture coordinates" );
                var normals = primitive.GetVertexAccessor( "NORMAL" )?.AsVector3Array() ?? throw new ArgumentException( $"{name}：没有法线，导出 glTF 时要勾选“法线”¦{name}: no normals; tick Normals when exporting the glTF" );
                var sets = new List<(IList<Vector4> Joints, IList<Vector4> Weights)> { (joints0.AsVector4Array(), weights0.AsVector4Array()) };
                if( primitive.GetVertexAccessor( "JOINTS_1" ) is { } joints1 && primitive.GetVertexAccessor( "WEIGHTS_1" ) is { } weights1 ) sets.Add( (joints1.AsVector4Array(), weights1.AsVector4Array()) );
                // Where each bone takes a vertex as the file stands
                var bones = Enumerable.Range( 0, node.Skin.JointsCount ).Select( i => node.Skin.GetJoint( i ) ).Select( j => (j.Joint.Name, Matrix: j.InverseBindMatrix * j.Joint.WorldMatrix) ).ToArray();
                var mesh = new Mesh {
                    Name = name, Material = material ?? primitive.Material?.Name ?? "", Uvs = [.. uvs], Positions = new Vector3[positions.Count], Normals = new Vector3[positions.Count],
                    Weights = new (string, float)[positions.Count][], Indices = [.. primitive.GetTriangleIndices().SelectMany( t => new[] { t.A, t.B, t.C } )],
                };
                for( var i = 0; i < bones.Length; i++ ) if( Matrix4x4.Invert( node.Skin.GetJoint( i ).Joint.WorldMatrix, out var inverse ) ) mesh.ToBone[bones[i].Name] = inverse;
                for( var v = 0; v < positions.Count; v++ ) {
                    var held = sets.SelectMany( s => Enumerable.Range( 0, 4 ).Select( k => (Bone: ( int )s.Joints[v][k], Weight: s.Weights[v][k]) ) ).Where( x => x.Weight > 0 )
                        .GroupBy( x => x.Bone ).Select( g => (Bone: g.Key, Weight: g.Sum( x => x.Weight )) ).OrderByDescending( x => x.Weight ).Take( 4 ).ToList();
                    var sum = held.Sum( x => x.Weight );
                    if( sum <= 0 ) throw new ArgumentException( $"{name}：有顶点没有分配给任何骨骼¦{name}: a vertex belongs to no bone" );
                    foreach( var (bone, weight) in held ) {
                        mesh.Positions[v] += Vector3.Transform( positions[v], bones[bone].Matrix ) * ( weight / sum );
                        mesh.Normals[v] += Vector3.TransformNormal( normals[v], bones[bone].Matrix ) * ( weight / sum );
                    }
                    mesh.Normals[v] = mesh.Normals[v].LengthSquared() > 1e-12f ? Vector3.Normalize( mesh.Normals[v] ) : Vector3.UnitY;
                    mesh.Weights[v] = [.. held.Select( x => (bones[x.Bone].Name, x.Weight / sum) )];
                }
                meshes.Add( mesh );
            }
            return meshes.Count > 0 ? meshes : throw new ArgumentException( "文件里没有模型¦There is no model in the file" );
        }

        // ===== Check =====

        /// <summary>A game model to glTF and built anew: every vertex must come back as it was. Returns what did not, empty when all did.</summary>
        public static string Check( byte[] mdl, string gamePath, string glb ) {
            ModelGltf.Export( mdl, gamePath, glb );
            var wanted = Read( glb );
            var bones = ModelGltf.UsedBones( mdl );
            if( !bones.SetEquals( wanted.SelectMany( m => m.Weights ).SelectMany( w => w ).Select( w => w.Bone ) ) ) return "held by other bones than in the game";
            var built = Write( wanted );
            using( var reader = new BinaryReader( new MemoryStream( built ) ) ) {
                var file = new Formats.MdlFormat.MdlFile( reader, true );
                file.Dispose();
                if( file.Verified != Utils.VerifiedStatus.VERIFIED ) return $"the .mdl reads back as {file.Verified}";
            }
            ModelGltf.Export( built, gamePath, glb );
            var got = Read( glb );
            if( got.Count != wanted.Count ) return $"{got.Count} meshes, not {wanted.Count}";
            foreach( var (a, b) in wanted.Zip( got ) ) {
                if( a.Material != b.Material ) return $"{a.Name}: material {b.Material}";
                if( !a.Indices.SequenceEqual( b.Indices ) ) return $"{a.Name}: other triangles";
                if( a.Positions.Length != b.Positions.Length ) return $"{a.Name}: {b.Positions.Length} vertices, not {a.Positions.Length}";
                for( var v = 0; v < a.Positions.Length; v++ ) {
                    if( Vector3.Distance( a.Positions[v], b.Positions[v] ) > 1e-4f ) return $"{a.Name}: vertex {v} moved";
                    if( Vector3.Distance( a.Normals[v], b.Normals[v] ) > 5e-3f ) return $"{a.Name}: vertex {v} faces elsewhere";
                    if( Vector2.Distance( a.Uvs[v], b.Uvs[v] ) > 5e-3f ) return $"{a.Name}: vertex {v} has other texture coordinates";
                    foreach( var bone in a.Weights[v].Concat( b.Weights[v] ).Select( w => w.Bone ).Distinct() )
                        if( MathF.Abs( a.Weights[v].Where( w => w.Bone == bone ).Sum( w => w.Weight ) - b.Weights[v].Where( w => w.Bone == bone ).Sum( w => w.Weight ) ) > 0.02f ) return $"{a.Name}: vertex {v} is held differently by {bone}";
                }
            }
            return "";
        }

        // ===== To .mdl =====

        private static void Check( List<Mesh> meshes ) {
            foreach( var m in meshes ) {
                if( m.Positions.Length > MostVertices ) throw new ArgumentException( $"{m.Name}：{m.Positions.Length} 个顶点，最多 {MostVertices} 个，请拆成几个网格¦{m.Name}: {m.Positions.Length} vertices, at most {MostVertices}; split it" );
                var bones = m.Weights.SelectMany( w => w ).Select( w => w.Bone ).Distinct().Count();
                if( bones > MostBones ) throw new ArgumentException( $"{m.Name}：用到 {bones} 根骨骼，最多 {MostBones} 根，请拆成几个网格¦{m.Name}: {bones} bones, at most {MostBones}; split it" );
                if( !m.Material.EndsWith( ".mtrl", StringComparison.OrdinalIgnoreCase ) )
                    throw new ArgumentException( $"{m.Name}：材质名“{m.Material}”不是 .mtrl 文件名¦{m.Name}: the material's name \"{m.Material}\" is not that of a .mtrl file" );
            }
            var materials = meshes.Select( m => m.Material ).Distinct().Count();
            if( materials > MostMaterials ) throw new ArgumentException( $"用到 {materials} 个材质，最多 {MostMaterials} 个¦{materials} materials, at most {MostMaterials}" );
        }

        public static byte[] Write( List<Mesh> meshes ) {
            Check( meshes );
            var bones = meshes.SelectMany( m => m.Weights ).SelectMany( w => w ).Select( w => w.Bone ).Distinct().ToList();
            var materials = meshes.Select( m => m.Material ).Distinct().ToList();
            var tables = meshes.Select( m => m.Weights.SelectMany( w => w ).Select( w => w.Bone ).Distinct().ToList() ).ToList();

            var text = new MemoryStream();
            uint Text( string s ) { var at = ( uint )text.Length; text.Write( Encoding.UTF8.GetBytes( s + "\0" ) ); return at; }
            var boneAt = bones.Select( Text ).ToArray();
            var materialAt = materials.Select( Text ).ToArray();
            while( text.Length % 4 != 0 ) text.WriteByte( 0 );

            // The vertices of all meshes one after another, then the indices of all, each mesh's made up to 16 bytes
            var vertices = new MemoryStream();
            var indices = new MemoryStream();
            var starts = new List<(uint First, uint Second, uint Index)>();
            for( var i = 0; i < meshes.Count; i++ ) {
                var (first, second) = Vertices( meshes[i], tables[i] );
                var at = ( uint )vertices.Length;
                vertices.Write( first ); vertices.Write( second );
                starts.Add( (at, at + ( uint )first.Length, ( uint )indices.Length / 2) );
                foreach( var index in meshes[i].Indices ) indices.Write( BitConverter.GetBytes( ( ushort )index ) );
                while( indices.Length % 16 != 0 ) indices.WriteByte( 0 );
            }

            using var stream = new MemoryStream();
            using var w = new BinaryWriter( stream );
            void Shorts( params int[] of ) { foreach( var v in of ) w.Write( ( ushort )v ); }
            w.Write( new byte[68] ); // the file header, below
            foreach( var _ in meshes ) {
                // Stream, offset, type, usage: position, weights and bones; normal, binormal, colour and two sets of texture coordinates
                foreach( var (part, offset, type, usage) in new[] { (0, 0, 2, 0), (0, 12, 5, 1), (0, 16, 5, 2), (1, 0, 14, 3), (1, 8, 8, 6), (1, 12, 8, 7), (1, 16, 14, 4) } ) w.Write( [( byte )part, ( byte )offset, ( byte )type, ( byte )usage, 0, 0, 0, 0] );
                for( var i = 7; i < 17; i++ ) w.Write( [255, 0, 0, 0, 0, 0, 0, 0] );
            }
            var stack = ( int )stream.Length - 68;
            Shorts( bones.Count + materials.Count, 0 );
            w.Write( ( uint )text.Length );
            w.Write( text.ToArray() );

            var all = meshes.SelectMany( m => m.Positions ).ToList();
            w.Write( all.Max( p => p.Length() ) );
            Shorts( meshes.Count, 0, meshes.Count, materials.Count, bones.Count, tables.Count, 0, 0, 0 ); // meshes, attributes, submeshes, materials, bones, bone tables, shapes
            w.Write( ( byte )1 ); w.Write( ( byte )4 );
            Shorts( 0 ); w.Write( ( byte )0 ); w.Write( ( byte )0 );
            w.Write( 0f ); w.Write( 0f );
            Shorts( 0, 0 ); w.Write( 0u );
            Shorts( tables.Sum( t => t.Count + t.Count % 2 ), 0, 0 );
            w.Write( new byte[6] );
            var lod = stream.Position;
            w.Write( new byte[180] ); // below
            var submeshBones = 0;
            for( var i = 0; i < meshes.Count; i++ ) {
                Shorts( meshes[i].Positions.Length, 0 ); w.Write( ( uint )meshes[i].Indices.Length );
                Shorts( materials.IndexOf( meshes[i].Material ), i, 1, i ); // material, first submesh, submeshes, bone table
                w.Write( starts[i].Index ); w.Write( starts[i].First ); w.Write( starts[i].Second ); w.Write( 0u );
                w.Write( [Stride0, Stride1, 0, 2] );
            }
            for( var i = 0; i < meshes.Count; i++ ) {
                w.Write( starts[i].Index ); w.Write( ( uint )meshes[i].Indices.Length ); w.Write( 0u ); Shorts( submeshBones, tables[i].Count );
                submeshBones += tables[i].Count;
            }
            foreach( var at in materialAt ) w.Write( at );
            foreach( var at in boneAt ) w.Write( at );
            for( int i = 0, at = tables.Count; i < tables.Count; at += ( tables[i].Count + 1 ) / 2, i++ ) Shorts( at - i, tables[i].Count ); // counted from here, in fours
            foreach( var table in tables ) { Shorts( [.. table.Select( b => bones.IndexOf( b ) )] ); if( table.Count % 2 == 1 ) Shorts( 0 ); }
            w.Write( ( uint )( submeshBones + submeshBones % 2 ) * 2 ); // the submeshes' bones
            foreach( var table in tables ) Shorts( [.. table.Select( b => bones.IndexOf( b ) )] );
            if( submeshBones % 2 == 1 ) Shorts( 0 );
            var pad = ( int )( 15 - stream.Position % 16 );
            w.Write( ( byte )pad ); w.Write( new byte[pad] );
            void Box( IEnumerable<Vector3> of ) {
                var (low, high) = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ));
                foreach( var p in of ) (low, high) = (Vector3.Min( low, p ), Vector3.Max( high, p ));
                foreach( var v in new[] { low, high } ) { w.Write( v.X ); w.Write( v.Y ); w.Write( v.Z ); w.Write( 1f ); }
            }
            Box( all.Append( Vector3.Zero ) );
            Box( all );
            w.Write( new byte[64] ); // water and fog
            foreach( var bone in bones ) // what each holds, as the bone sees it
                Box( meshes.SelectMany( m => m.Positions.Where( ( _, v ) => m.Weights[v].Any( x => x.Bone == bone ) ).Select( p => Vector3.Transform( p, m.ToBone.GetValueOrDefault( bone, Matrix4x4.Identity ) ) ) ) );

            var vertexAt = ( uint )stream.Position;
            w.Write( vertices.ToArray() );
            var indexAt = ( uint )stream.Position;
            w.Write( indices.ToArray() );
            uint total = ( uint )stream.Position, vertexSize = indexAt - vertexAt, indexSize = total - indexAt;

            stream.Position = lod;
            Shorts( 0, meshes.Count ); w.Write( 0f ); w.Write( 100f ); Shorts( meshes.Count, 0, meshes.Count, 0, 0, 0, meshes.Count, 0 );
            w.Write( 0u ); w.Write( indexAt ); w.Write( 0u ); w.Write( 0u ); w.Write( vertexSize ); w.Write( indexSize ); w.Write( vertexAt ); w.Write( indexAt );
            stream.Position = 0;
            w.Write( 0x01000006u ); w.Write( ( uint )stack ); w.Write( ( uint )( vertexAt - 68 - stack ) ); Shorts( meshes.Count, materials.Count );
            foreach( var v in new[] { vertexAt, 0u, 0u, indexAt, 0u, 0u, vertexSize, 0u, 0u, indexSize, 0u, 0u } ) w.Write( v );
            w.Write( [1, 0, 0, 0] );
            return stream.ToArray();
        }

        private static (byte[] First, byte[] Second) Vertices( Mesh m, List<string> table ) {
            using var a = new MemoryStream(); using var b = new MemoryStream();
            using var first = new BinaryWriter( a ); using var second = new BinaryWriter( b );
            var binormals = Binormals( m );
            for( var v = 0; v < m.Positions.Length; v++ ) {
                var p = m.Positions[v];
                first.Write( p.X ); first.Write( p.Y ); first.Write( p.Z );
                // Bytes that add up to 255: what rounding leaves over goes to the strongest
                var weights = new byte[4]; var joints = new byte[4];
                for( var k = 0; k < m.Weights[v].Length; k++ ) (weights[k], joints[k]) = (( byte )MathF.Floor( m.Weights[v][k].Weight * 255 ), ( byte )table.IndexOf( m.Weights[v][k].Bone ));
                weights[0] += ( byte )( 255 - weights.Sum( x => x ) );
                first.Write( weights ); first.Write( joints );
                foreach( var n in new[] { m.Normals[v].X, m.Normals[v].Y, m.Normals[v].Z, 0 } ) second.Write( ( Half )n );
                second.Write( binormals[v] );
                second.Write( 0xFFFFFFFFu ); // colour
                foreach( var uv in new[] { m.Uvs[v].X, m.Uvs[v].Y, -1, 2 } ) second.Write( ( Half )uv ); // the second set places the company crest: outside the picture, none
            }
            return (a.ToArray(), b.ToArray());
        }

        /// <summary>
        /// Which way the picture's up goes along the surface, 0..255 for -1..1; the last byte 0 where the picture is the right way round
        /// and 255 where it is mirrored. Measured from the game's own gear.
        /// </summary>
        private static byte[][] Binormals( Mesh m ) {
            var along = new Vector3[m.Positions.Length]; var down = new Vector3[m.Positions.Length];
            for( var i = 0; i + 2 < m.Indices.Length; i += 3 ) {
                int a = m.Indices[i], b = m.Indices[i + 1], c = m.Indices[i + 2];
                Vector3 e1 = m.Positions[b] - m.Positions[a], e2 = m.Positions[c] - m.Positions[a];
                Vector2 u1 = m.Uvs[b] - m.Uvs[a], u2 = m.Uvs[c] - m.Uvs[a];
                var area = u1.X * u2.Y - u2.X * u1.Y;
                if( MathF.Abs( area ) < 1e-12f ) continue;
                Vector3 u = ( e1 * u2.Y - e2 * u1.Y ) / area, v = ( e2 * u1.X - e1 * u2.X ) / area;
                if( u.LengthSquared() < 1e-16f || v.LengthSquared() < 1e-16f ) continue;
                foreach( var at in new[] { a, b, c } ) { along[at] += Vector3.Normalize( u ); down[at] += Vector3.Normalize( v ); }
            }
            return [.. m.Normals.Select( ( n, i ) => {
                var up = -( down[i] - n * Vector3.Dot( n, down[i] ) );
                if( up.LengthSquared() < 1e-8f ) up = Vector3.Cross( n, MathF.Abs( n.Y ) < 0.9f ? Vector3.UnitY : Vector3.UnitX );
                up = Vector3.Normalize( up );
                byte Of( float x ) => ( byte )Math.Clamp( MathF.Round( ( x * 0.5f + 0.5f ) * 255 ), 0, 255 );
                return new[] { Of( up.X ), Of( up.Y ), Of( up.Z ), Vector3.Dot( Vector3.Cross( n, along[i] ), down[i] ) > 0 ? ( byte )0 : ( byte )255 };
            } )];
        }
    }
}
