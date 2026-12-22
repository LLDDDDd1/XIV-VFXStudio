using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Formats.MdlFormat.Element;
using VfxEditor.Formats.MdlFormat.Lod;
using VfxEditor.Formats.MdlFormat.Mesh;
using VfxEditor.Formats.MdlFormat.Mesh.Base;
using VfxEditor.Formats.MdlFormat.Vertex;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Turns a game/mod .mdl (parsed by upstream's MdlFile) into a preview mesh: LOD 0 triangles in the model's own
    /// space (metres, Y up, facing +Z, character origin at 0) and the model's bind points (EIDs).
    /// Upstream keeps these internals private for its editor, so they are read by reflection.
    /// </summary>
    public static class MdlGeometry {
        private static readonly FieldInfo MeshesField = typeof( MdlLod ).GetField( "Meshes", BindingFlags.Instance | BindingFlags.NonPublic );
        private static readonly FieldInfo IndexDataField = typeof( MdlMeshDrawable ).GetField( "RawIndexData", BindingFlags.Instance | BindingFlags.NonPublic );
        private static readonly FieldInfo EidTranslation = typeof( MdlEid ).GetField( "Translation", BindingFlags.Instance | BindingFlags.NonPublic );
        private static readonly FieldInfo EidRotation = typeof( MdlEid ).GetField( "Rotation", BindingFlags.Instance | BindingFlags.NonPublic );

        public static CharacterModel FromBytes( byte[] data, string source, Func<IEnumerable<string>, bool> shows = null ) {
            using var ms = new MemoryStream( data );
            using var reader = new BinaryReader( ms );
            var file = new MdlFile( reader, false );
            try {
                return FromFile( file, source, shows );
            }
            finally {
                file.Dispose();
            }
        }

        /// <param name="shows">Whether a submesh with these attributes is drawn; all are without it.</param>
        public static CharacterModel FromFile( MdlFile file, string source, Func<IEnumerable<string>, bool> shows = null ) {
            var triangles = new List<(Vector3, Vector3)>();
            var uvs = new List<Vector2>();
            var parts = new List<(int, int, string, string)>();
            var skin = new List<(int Bone, float Weight)[]>();
            var skinBones = new List<string>();
            var shaderParts = new Dictionary<int, ShaderPart>();
            var lod = file.UsedLods.FirstOrDefault() ?? file.AllLods.FirstOrDefault();
            if( lod != null && MeshesField?.GetValue( lod ) is List<MdlMesh> meshes ) {
                foreach( var mesh in meshes ) {
                    if( mesh.GetIndexCount() < 3 || IndexDataField?.GetValue( mesh ) is not byte[] rawIndex ) continue;
                    try {
                        var start = triangles.Count;
                        var material = typeof( MdlMesh ).GetField( "Material", BindingFlags.Instance | BindingFlags.NonPublic )?.GetValue( mesh ) is Parsing.ParsedString name ? name.Value : null;
                        var texture = MdlMaterials.Texture( material, source );
                        var own = PartPaint.Read( texture ).Kind == "shader" ? new ShaderPart() : null;
                        AddMesh( file, mesh, shows == null ? rawIndex : Shown( mesh, rawIndex, shows ), triangles, skin, skinBones, uvs, own );
                        if( triangles.Count > start ) parts.Add( (start, triangles.Count - start, texture, material) );
                        if( own?.Vertices.Count > 0 ) shaderParts[start] = own;
                    }
                    catch( Exception e ) {
                        Dalamud.Error( e, $"Could not read a mesh of {source}" );
                    }
                }
            }

            var model = CharacterModel.FromTriangles( source, triangles, $"mdl, {triangles.Count / 3} triangles, {file.Eids.Count} bind points" );
            model.Skin.AddRange( skin );
            model.SkinBones.AddRange( skinBones );
            if( uvs.Count == triangles.Count ) model.Uvs.AddRange( uvs );
            model.Parts.AddRange( parts );
            foreach( var (start, own) in shaderParts ) model.ShaderParts[start] = own;
            foreach( var eid in file.Eids ) {
                var t = ( EidTranslation?.GetValue( eid ) as Parsing.ParsedFloat3 )?.Value ?? Vector3.Zero;
                var r = ( EidRotation?.GetValue( eid ) as Parsing.ParsedFloat3 )?.Value ?? Vector3.Zero;
                model.Eids[eid.ElementId.Value] = (eid.ParentBone.Value, t, r);
            }
            return model;
        }

        // The indices without those of the submeshes that are not shown
        private static byte[] Shown( MdlMesh mesh, byte[] rawIndex, Func<IEnumerable<string>, bool> shows ) {
            var pieces = Field<List<MdlSubMesh>>( mesh, "Submeshes" );
            if( pieces.All( p => shows( p.Attributes.Select( a => a.Value ) ) ) ) return rawIndex;
            var kept = new List<byte>();
            foreach( var piece in pieces.Where( p => shows( p.Attributes.Select( a => a.Value ) ) ) ) {
                var from = ( int )piece.IndexBufferOffset - ( int )mesh.IndexBufferOffset;
                if( from >= 0 && from < rawIndex.Length ) kept.AddRange( rawIndex.AsSpan( from, Math.Min( ( int )piece.GetIndexCount() * 2, rawIndex.Length - from ) ) );
            }
            return [.. kept];
        }

        private static T Field<T>( MdlMesh mesh, string name ) =>
            ( T )typeof( MdlMesh ).GetField( name, BindingFlags.Instance | BindingFlags.NonPublic )!.GetValue( mesh );

        /// <summary>Decodes a mesh's positions, normals and bone weights (4 or 8 per vertex) into triangle corners.</summary>
        private static void AddMesh( MdlFile file, MdlMesh mesh, byte[] rawIndex, List<(Vector3, Vector3)> triangles, List<(int, float)[]> skin, List<string> skinBones, List<Vector2> uvs, ShaderPart own = null ) {
            int vertexCount = Field<ushort>( mesh, "VertexCount" );
            var streams = Field<List<byte[]>>( mesh, "RawVertexData" );
            var strides = Field<byte[]>( mesh, "Strides" );
            var table = Field<Parsing.ParsedInt>( mesh, "BoneTableIndex" ).Value;
            var bones = table >= 0 && table < file.BoneTables.Tables.Count ? file.BoneTables.Tables[table].Bones.Select( b => b.Value ).ToList() : [];
            // Indices into the model-wide bone list.
            var palette = bones.Select( name => {
                var i = skinBones.IndexOf( name );
                if( i < 0 ) { i = skinBones.Count; skinBones.Add( name ); }
                return i;
            } ).ToArray();

            if( own != null ) own.Bones = palette;
            var positions = new Vector3[vertexCount];
            var colours = own == null ? null : Enumerable.Repeat( Vector4.One, vertexCount ).ToArray();
            var coords4 = own == null ? null : new Vector4[vertexCount];
            var normals = new Vector3[vertexCount];
            var coords = new Vector2[vertexCount];
            var weights = new byte[vertexCount][];
            var joints = new byte[vertexCount][];
            foreach( var element in mesh.Format.Elements.TakeWhile( e => e.Stream != 255 ) ) {
                if( element.NoData || element.UsageIndex != 0 || element.Stream >= streams.Count ) continue;
                if( element.Usage is not (VertexUsage.Position or VertexUsage.Normal or VertexUsage.BlendWeights or VertexUsage.BlendIndices or VertexUsage.UV) && ( own == null || element.Usage != VertexUsage.Color ) ) continue;
                using var reader = new BinaryReader( new MemoryStream( streams[element.Stream] ) );
                // Type 17 is an eight-byte blend field (eight influences), otherwise four.
                var influences = element.Type == VertexType.UShort4 ? 8 : 4;
                for( var i = 0; i < vertexCount; i++ ) {
                    reader.BaseStream.Position = i * strides[element.Stream] + element.Offset;
                    switch( element.Usage ) {
                        case VertexUsage.Position: positions[i] = Xyz( element.Read( reader ) ); break;
                        case VertexUsage.Normal: normals[i] = Xyz( element.Read( reader ) ); break;
                        case VertexUsage.UV: { var uv = element.Read( reader ); coords[i] = new( uv.X, uv.Y ); if( own != null ) coords4[i] = uv; break; }
                        case VertexUsage.Color: colours[i] = element.Read( reader ); break;
                        case VertexUsage.BlendWeights: weights[i] = reader.ReadBytes( influences ); break;
                        default: joints[i] = reader.ReadBytes( influences ); break;
                    }
                }
            }
            var vertexSkin = new (int, float)[vertexCount][];
            for( var i = 0; i < vertexCount; i++ ) {
                var list = new List<(int, float)>();
                for( var k = 0; weights[i] != null && joints[i] != null && k < Math.Min( weights[i].Length, joints[i].Length ); k++ ) {
                    if( weights[i][k] > 0 && joints[i][k] < palette.Length ) list.Add( (palette[joints[i][k]], weights[i][k] / 255f) );
                }
                vertexSkin[i] = [.. list];
            }

            var count = Math.Min( ( int )mesh.GetIndexCount(), rawIndex.Length / 2 ) / 3 * 3;
            for( var i = 0; i < count; i += 3 ) {
                int A( int k ) => BitConverter.ToUInt16( rawIndex, ( i + k ) * 2 );
                if( A( 0 ) >= vertexCount || A( 1 ) >= vertexCount || A( 2 ) >= vertexCount ) continue;
                var faceNormal = Vector3.Cross( positions[A( 1 )] - positions[A( 0 )], positions[A( 2 )] - positions[A( 0 )] );
                faceNormal = faceNormal.LengthSquared() > 1e-12f ? Vector3.Normalize( faceNormal ) : Vector3.UnitY;
                for( var k = 0; k < 3; k++ ) {
                    var n = normals[A( k )];
                    triangles.Add( (positions[A( k )], n.LengthSquared() > 1e-6f ? Vector3.Normalize( n ) : faceNormal) );
                    skin.Add( vertexSkin[A( k )] );
                    uvs.Add( coords[A( k )] );
                    if( own == null ) continue;
                    var c = Vector4.Clamp( colours[A( k )], Vector4.Zero, Vector4.One ) * 255;
                    own.Vertices.Add( new() {
                        Position = positions[A( k )], Normal = new( n, 0 ), Uv = coords4[A( k )], Binormal = 0xFF8080FF,
                        Weights = ShaderPart.Pack( weights[A( k )] ), Bones = ShaderPart.Pack( joints[A( k )] ),
                        Colour = ( uint )c.X | ( uint )c.Y << 8 | ( uint )c.Z << 16 | ( uint )c.W << 24,
                    } );
                }
            }
        }

        private static Vector3 Xyz( Vector4 v ) => new( v.X, v.Y, v.Z );
    }
}
