using SharpGLTF.Memory;
using SharpGLTF.Schema2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;

namespace VfxEditor.Utils.Gltf {
    public static class GltfModel {
        public static void ExportModel( AvfxModel model, string path ) {
            // standalone: written as it is. The mesh builder left out triangles without area and gave the vertices another order
            var vertexes = model.Vertexes.Vertexes;
            var root = SharpGLTF.Schema2.ModelRoot.CreateModel();
            var material = root.CreateMaterial( Standalone.Editor.ModelImport.GameUvMark ).WithDefault();
            var primitive = root.CreateMesh( "mesh" ).CreatePrimitive()
                .WithVertexAccessor( "POSITION", vertexes.ConvertAll( v => new Vector3( v.Position.X, v.Position.Y, v.Position.Z ) ) )
                .WithVertexAccessor( "NORMAL", vertexes.ConvertAll( v => Direction( v.Normal, Vector3.UnitY ) ) )
                .WithVertexAccessor( "TANGENT", vertexes.ConvertAll( v => new Vector4( Direction( v.Tangent, Vector3.UnitX ), 1 ) ) )
                .WithVertexAccessor( "COLOR_0", vertexes.ConvertAll( v => new Vector4( v.Color[0], v.Color[1], v.Color[2], v.Color[3] ) / 255f ) )
                .WithVertexAccessor( "TEXCOORD_0", vertexes.ConvertAll( v => v.Uv1 ) )
                .WithVertexAccessor( "TEXCOORD_1", vertexes.ConvertAll( v => v.Uv2 ) )
                .WithVertexAccessor( "TEXCOORD_2", vertexes.ConvertAll( v => v.Uv3 ) )
                .WithVertexAccessor( "TEXCOORD_3", vertexes.ConvertAll( v => v.Uv4 ) )
                .WithIndicesAccessor( SharpGLTF.Schema2.PrimitiveType.TRIANGLES, [.. model.Indexes.Indexes.SelectMany( t => new[] { t.I1, t.I2, t.I3 } )] )
                .WithMaterial( material );
            root.UseScene( 0 ).CreateNode( "mesh" ).Mesh = primitive.LogicalParent;
            if( path.EndsWith( ".glb", StringComparison.OrdinalIgnoreCase ) ) root.SaveGLB( path );
            else root.SaveGLTF( path );
            Dalamud.Log( $"Saved GLTF to: {path}" );
        }

        private static Vector3 Direction( int[] value, Vector3 none ) {
            var direction = new Vector3( value[0], value[1], value[2] );
            return direction.LengthSquared() > 0 ? Vector3.Normalize( direction ) : none;
        }

        private static AvfxVertex GetAvfxVertex( Vector3 pos, Vector3 normal, Vector4 tangent, Vector4 color, Vector2 uv1, Vector2 uv2, Vector2 uv3, Vector2 uv4 ) {
            var ret = new AvfxVertex();
            color *= 255;
            normal *= 128;
            tangent *= 128;
            ret.Position = new( pos.X, pos.Y, pos.Z, 1 );

            var normalAdjusted = Vector3.Normalize( new Vector3( normal.X, normal.Y, normal.Z ) ) * 127f;
            var tangentAdjusted = Vector3.Normalize( new Vector3( tangent.X, tangent.Y, tangent.Z ) ) * 127f;

            ret.Normal = [( int )normalAdjusted.X, ( int )normalAdjusted.Y, ( int )normalAdjusted.Z, -1];
            ret.Tangent = [( int )tangentAdjusted.X, ( int )tangentAdjusted.Y, ( int )tangentAdjusted.Z, -1];
            ret.Color = [( int )color.X, ( int )color.Y, ( int )color.Z, ( int )color.W];

            ret.Uv1 = uv1;
            ret.Uv2 = uv2;
            ret.Uv3 = uv3;
            ret.Uv4 = uv4;

            return ret;
        }

        private static AvfxVertexNumber GetAvfxNumber( int i ) {
            var ret = new AvfxVertexNumber();
            ret.Order.Value = i;
            return ret;
        }

        private static AvfxEmitVertex GetAvfxEmitVertex( Vector3 pos, Vector3 normal, Vector4 color ) {
            var normalAdjusted = Vector3.Normalize( new Vector3( normal.X, normal.Y, normal.Z ) );
            var ret = new AvfxEmitVertex();
            ret.Position.Value = pos;
            ret.Normal.Value = normalAdjusted;
            ret.Color.Value = color;

            return ret;
        }

        public static bool ImportEmitterModel( string localPath, out List<AvfxEmitVertex> vertexesOut , out List<AvfxVertexNumber> numbersOut ) {
            numbersOut = [];
            vertexesOut = [];
            var model = SharpGLTF.Schema2.ModelRoot.Load( localPath );
            Dalamud.Log( "Importing GLTF model emitters from: " + localPath );

            var count = 0;

            foreach( var mesh in model.LogicalMeshes ) {
                foreach( var primitive in mesh.Primitives ) {
                    var properties = primitive.VertexAccessors;
                    var hasNormal = properties.ContainsKey( "NORMAL" ); // loose verts don't have normals
                    var hasColor = properties.ContainsKey( "COLOR_0" );
                    var positions = primitive.VertexAccessors["POSITION"].AsVector3Array();
                    var normals = hasNormal ? primitive.VertexAccessors["NORMAL"].AsVector3Array() : new Vector3Array();
                    var colors = hasColor ? primitive.VertexAccessors["COLOR_0"].AsVector4Array() : new Vector4Array();
                    for( var i = 0; i < positions.Count; i++ ) {
                        var normal = hasNormal ? normals[i] : new Vector3( 0, 1, 0 ); // default up
                        var color = hasColor ? colors[i] : new Vector4( 1f, 1f, 1f, 1f ); // default white
                        vertexesOut.Add( GetAvfxEmitVertex( positions[i], normal, color ) );
                        numbersOut.Add( GetAvfxNumber( count + i ) ); // standalone: several meshes do not repeat numbers
                    }

                    count += positions.Count;
                }
            }

            return count > 0;
        }

        public static bool ImportModel( string localPath, out List<AvfxVertex> vertexesOut, out List<AvfxIndex> indexesOut ) {
            vertexesOut = [];
            indexesOut = [];
            var model = SharpGLTF.Schema2.ModelRoot.Load( localPath );
            Dalamud.Log( "Importing GLTF model from: " + localPath );

            var count = 0;

            foreach( var mesh in model.LogicalMeshes ) {
                foreach( var primitive in mesh.Primitives ) {
                    var properties = primitive.VertexAccessors;
                    var hasColor = properties.ContainsKey( "COLOR_0" );

                    var hasUv2 = properties.ContainsKey( "TEXCOORD_1" );
                    var hasUv3 = properties.ContainsKey( "TEXCOORD_2" );
                    var hasUv4 = properties.ContainsKey( "TEXCOORD_3" );

                    Dalamud.Log( $"Color:{hasColor} Uv2:{hasUv2} Uv3:{hasUv3} Uv4:{hasUv4}" );

                    if( !properties.ContainsKey( "TANGENT" ) ) Dalamud.Error( "Tangents are missing" );

                    var positions = primitive.VertexAccessors["POSITION"].AsVector3Array();
                    var normals = primitive.VertexAccessors["NORMAL"].AsVector3Array();
                    var tangents = primitive.VertexAccessors["TANGENT"].AsVector4Array();
                    var colors = hasColor ? primitive.VertexAccessors["COLOR_0"].AsVector4Array() : new Vector4Array();
                    var uv1s = primitive.VertexAccessors["TEXCOORD_0"].AsVector2Array();
                    var uv2s = hasUv2 ? primitive.VertexAccessors["TEXCOORD_1"].AsVector2Array() : new Vector2Array();
                    var uv3s = hasUv3 ? primitive.VertexAccessors["TEXCOORD_2"].AsVector2Array() : new Vector2Array();
                    var uv4s = hasUv4 ? primitive.VertexAccessors["TEXCOORD_3"].AsVector2Array() : new Vector2Array();

                    var triangles = primitive.GetTriangleIndices();

                    for( var i = 0; i < positions.Count; i++ ) {
                        var color = hasColor ? colors[i] : new Vector4( 1f, 1f, 1f, 1f ); // default white
                        var uv2 = hasUv2 ? uv2s[i] : uv1s[i];
                        var uv3 = hasUv3 ? uv3s[i] : uv1s[i];
                        var uv4 = hasUv4 ? uv4s[i] : uv1s[i];

                        vertexesOut.Add( GetAvfxVertex( positions[i], normals[i], tangents[i], color, uv1s[i], uv2, uv3, uv4 ) );
                    }
                    foreach( var (i1, i2, i3) in triangles ) {
                        indexesOut.Add( new AvfxIndex( count + i1, count + i2, count + i3 ) );
                    }

                    count += positions.Count;
                }
            }

            return count > 0;
        }

        /// <summary>standalone: ordinary texture coordinates, counted from the corner, to the game's, counted from the picture's centre.</summary>
        public static void CentreUvs( List<AvfxVertex> vertexes ) {
            var half = new Vector2( 0.5f );
            foreach( var v in vertexes ) (v.Uv1, v.Uv2, v.Uv3, v.Uv4) = (v.Uv1 - half, v.Uv2 - half, v.Uv3 - half, v.Uv4 - half);
        }

        public static int ColorToInt( Vector4 color ) {
            var data = new byte[] { ( byte )color.X, ( byte )color.Y, ( byte )color.Z, ( byte )color.W };
            return BitConverter.ToInt32( data );
        }

        public static Vector4 IntToColor( int color ) {
            var colors = BitConverter.GetBytes( color );
            return new Vector4( colors[0], colors[1], colors[2], colors[3] );
        }
    }
}
