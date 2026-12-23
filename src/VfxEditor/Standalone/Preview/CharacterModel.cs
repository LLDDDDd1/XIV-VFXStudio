using Assimp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NMatrix = System.Numerics.Matrix4x4;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// A character model used as the preview's reference actor: an exported FFXIV character or a rigged mod model
    /// (FBX, glTF/GLB, OBJ, … via Assimp). Provides bone transforms by name (j_kao, n_root, …) and the mesh in its
    /// default pose, converted to the preview's frame: metres, Y up, facing +Z, feet at y = 0.
    /// </summary>
    public sealed class CharacterModel {
        public string SourcePath { get; private init; }
        public readonly Dictionary<string, NVector3> BonePositions = new( StringComparer.OrdinalIgnoreCase );
        public readonly Dictionary<string, NQuaternion> BoneRotations = new( StringComparer.OrdinalIgnoreCase );
        /// <summary>Triangle list (3 entries per triangle): position and normal in actor space.</summary>
        public readonly List<(NVector3 Position, NVector3 Normal)> Triangles = [];
        /// <summary>Texture coordinates per triangle corner, when the model has them.</summary>
        public readonly List<System.Numerics.Vector2> Uvs = [];
        /// <summary>Runs of triangle corners drawn with one material: its colour texture (a game path), or none.</summary>
        public readonly List<(int Start, int Count, string Texture, string Material)> Parts = [];
        /// <summary>For a model on its own: which piece of it each part (by its start) is.</summary>
        public readonly Dictionary<int, MeshView.Id> Pieces = [];
        /// <summary>The parts (by their start) that are drawn by a shader of their own.</summary>
        public readonly Dictionary<int, ShaderPart> ShaderParts = [];
        /// <summary>Bone weights per triangle corner (indices into SkinBones); empty for unrigged models.</summary>
        public readonly List<(int Bone, float Weight)[]> Skin = [];
        public readonly List<string> SkinBones = [];
        /// <summary>For an assembled character, what each Skin index means: a fixed transform into a skeleton bone's space, and that bone (-1 = none).</summary>
        public readonly List<(NMatrix ToBone, int Bone)> Rig = [];

        /// <summary>Matrices that move the mesh into a pose (model-space bone matrices), one per Rig entry.</summary>
        public NMatrix[] SkinMatrices( NMatrix[] pose, bool weapons = true ) {
            var result = new NMatrix[Rig.Count];
            for( var i = 0; i < result.Length; i++ ) result[i] = Rig[i].Bone >= 0 && pose != null ? Rig[i].ToBone * pose[Rig[i].Bone] : Rig[i].ToBone;
            if( !weapons ) for( var i = FirstWeapon; i < result.Length; i++ ) result[i] = new NMatrix(); // collapsed out of sight
            return result;
        }
        private int FirstWeapon = int.MaxValue;

        /// <summary>Joins a character's parts into one mesh that can be posed as a whole.</summary>
        public static CharacterModel Assemble( List<(CharacterModel Part, (NMatrix ToBone, int Bone)[] Rig)> parts, NMatrix[] pose, CharacterModel[] weapons ) {
            var result = new CharacterModel { SourcePath = string.Join( ";", parts.Select( p => p.Part.SourcePath ) ), Notes = $"{parts.Count} parts" };
            foreach( var (part, rig) in parts.OrderBy( p => weapons.Contains( p.Part ) ) ) {
                if( weapons.Contains( part ) ) result.FirstWeapon = Math.Min( result.FirstWeapon, result.Rig.Count );
                var start = result.Rig.Count;
                result.Rig.AddRange( rig );
                var first = result.Triangles.Count;
                result.Triangles.AddRange( part.Triangles );
                // Each part's materials and texture coordinates come along; a part without them is drawn plain
                if( part.Uvs.Count == part.Triangles.Count ) result.Uvs.AddRange( part.Uvs );
                else result.Uvs.AddRange( Enumerable.Repeat( System.Numerics.Vector2.Zero, part.Triangles.Count ) );
                if( part.Parts.Count > 0 ) foreach( var (from, count, texture, material) in part.Parts ) result.Parts.Add( (first + from, count, texture, material) );
                else result.Parts.Add( (first, part.Triangles.Count, null, null) );
                foreach( var (from, own) in part.ShaderParts ) result.ShaderParts[first + from] = own.In( start, rig.Length == 1 );
                var rigid = new[] { (start, 1f) };
                for( var i = 0; i < part.Triangles.Count; i++ )
                    result.Skin.Add( rig.Length == 1 || i >= part.Skin.Count || part.Skin[i].Length == 0 ? rigid : start == 0 ? part.Skin[i] : [.. part.Skin[i].Select( w => (w.Bone + start, w.Weight) )] );
                foreach( var (name, p) in part.BonePositions ) result.BonePositions.TryAdd( name, p );
                foreach( var (name, r) in part.BoneRotations ) result.BoneRotations.TryAdd( name, r );
                foreach( var (id, eid) in part.Eids ) result.Eids.TryAdd( id, eid );
            }
            // Height in this pose, by each corner's strongest bone.
            var matrices = result.SkinMatrices( pose );
            for( var i = 0; i < result.Triangles.Count; i++ )
                if( result.Skin[i][0].Bone < result.FirstWeapon ) result.Height = MathF.Max( result.Height, NVector3.Transform( result.Triangles[i].Position, matrices[result.Skin[i].MaxBy( w => w.Weight ).Bone] ).Y );
            return result;
        }
        public float Height { get; private set; }
        public string Notes { get; private set; } = "";

        public int TriangleCount => Triangles.Count / 3;

        /// <summary>Bind points carried by the model itself (mdl EIDs, mostly weapons): id -> parent bone + transform.</summary>
        public readonly Dictionary<uint, (string Bone, NVector3 Translation, NVector3 Rotation)> Eids = [];

        public static CharacterModel FromTriangles( string source, IEnumerable<(NVector3, NVector3)> triangles, string notes ) {
            var model = new CharacterModel { SourcePath = source, Notes = notes };
            model.Triangles.AddRange( triangles );
            if( model.Triangles.Count > 0 ) model.Height = model.Triangles.Max( t => t.Position.Y ) - MathF.Min( 0, model.Triangles.Min( t => t.Position.Y ) );
            return model;
        }

        public static CharacterModel Load( string path, bool flipFacing = false ) {
            if( !File.Exists( path ) ) throw new FileNotFoundException( "Model file not found / 找不到模型文件", path );
            using var context = new AssimpContext();
            // Import from memory: Assimp's file API cannot open paths with non-ASCII characters.
            using var stream = new MemoryStream( File.ReadAllBytes( path ) );
            var scene = context.ImportFileFromStream( stream, PostProcessSteps.Triangulate | PostProcessSteps.GenerateSmoothNormals | PostProcessSteps.JoinIdenticalVertices, Path.GetExtension( path ).TrimStart( '.' ) );
            if( scene == null || !scene.HasMeshes && scene.RootNode == null ) throw new InvalidDataException( "Model has no content / 模型没有内容" );

            var model = new CharacterModel { SourcePath = path };
            var nodeWorld = new Dictionary<Node, NMatrix>();
            Walk( scene.RootNode, NMatrix.Identity, nodeWorld );

            // Raw geometry and bones in file space.
            var rawTris = new List<(NVector3, NVector3)>();
            foreach( var (node, world) in nodeWorld ) {
                foreach( var meshIndex in node.MeshIndices ) {
                    var mesh = scene.Meshes[meshIndex];
                    if( mesh.PrimitiveType != PrimitiveType.Triangle && !mesh.HasFaces ) continue;
                    var normalMatrix = world with { M41 = 0, M42 = 0, M43 = 0 };
                    foreach( var face in mesh.Faces ) {
                        if( face.IndexCount != 3 ) continue;
                        foreach( var i in face.Indices ) {
                            var v = mesh.Vertices[i];
                            var n = mesh.HasNormals ? mesh.Normals[i] : new Vector3D( 0, 1, 0 );
                            rawTris.Add( (NVector3.Transform( new NVector3( v.X, v.Y, v.Z ), world ),
                                NVector3.Normalize( NVector3.TransformNormal( new NVector3( n.X, n.Y, n.Z ), normalMatrix ) )) );
                        }
                    }
                }
            }
            var rawBones = nodeWorld.Where( x => !string.IsNullOrEmpty( x.Key.Name ) )
                .GroupBy( x => x.Key.Name ).ToDictionary( g => g.Key, g => g.First().Value );

            // Orientation: FFXIV skeletons are Y up; some exports are Z up. Decide from the head bone, else the mesh extent.
            var zUp = false;
            if( rawBones.TryGetValue( "j_kao", out var head ) && rawBones.TryGetValue( "n_root", out var root ) ) {
                var d = head.Translation - root.Translation;
                zUp = MathF.Abs( d.Z ) > MathF.Abs( d.Y ) * 1.5f;
            }
            else if( rawTris.Count > 0 ) {
                var min = rawTris.Aggregate( new NVector3( float.MaxValue ), ( a, t ) => NVector3.Min( a, t.Item1 ) );
                var max = rawTris.Aggregate( new NVector3( float.MinValue ), ( a, t ) => NVector3.Max( a, t.Item1 ) );
                var size = max - min;
                zUp = size.Z > size.Y * 1.5f;
            }
            var orient = zUp ? NMatrix.CreateRotationX( -MathF.PI / 2 ) : NMatrix.Identity;
            if( flipFacing ) orient *= NMatrix.CreateRotationY( MathF.PI );

            // Units: an adult FFXIV character is ~1-3 m; centimetre exports come in at ~100-300.
            var bounds = rawTris.Count > 0 ? rawTris.Select( t => NVector3.Transform( t.Item1, orient ) ).ToList() : rawBones.Values.Select( m => NVector3.Transform( m.Translation, orient ) ).ToList();
            var minY = bounds.Count > 0 ? bounds.Min( p => p.Y ) : 0;
            var maxY = bounds.Count > 0 ? bounds.Max( p => p.Y ) : 1;
            var height = maxY - minY;
            // Character parts (face, hair, gear) are each a piece of one body, so size them by the skeleton when it
            // has a root and a head; otherwise by the mesh.
            var span = height;
            if( rawBones.TryGetValue( "j_kao", out var headBone ) && rawBones.TryGetValue( "n_root", out var rootBone ) )
                span = NVector3.Transform( headBone.Translation, orient ).Y - NVector3.Transform( rootBone.Translation, orient ).Y;
            var scale = span > 20 ? 0.01f : 1f;
            // Place n_root (the character origin) at the actor origin; without one, stand the mesh on the ground.
            var origin = rawBones.TryGetValue( "n_root", out var rootNode ) ? NVector3.Transform( rootNode.Translation, orient ) : new NVector3( 0, minY, 0 );
            var transform = orient * NMatrix.CreateTranslation( -origin ) * NMatrix.CreateScale( scale );
            var rotationOnly = orient;

            foreach( var (p, n) in rawTris ) model.Triangles.Add( (NVector3.Transform( p, transform ), NVector3.Normalize( NVector3.TransformNormal( n, rotationOnly ) )) );
            foreach( var (name, world) in rawBones ) {
                var m = world * transform;
                model.BonePositions[name] = m.Translation;
                NMatrix.Decompose( world * rotationOnly, out _, out var rotation, out _ );
                model.BoneRotations[name] = rotation;
            }
            model.Height = height * scale;
            model.Notes = $"{( zUp ? "Z-up converted" : "Y-up" )}, {( scale != 1 ? "centimetres" : "metres" )}, {model.TriangleCount} triangles, {model.BonePositions.Count( b => b.Key.StartsWith( "j_" ) || b.Key.StartsWith( "n_" ) )} FFXIV bones";
            return model;
        }

        /// <summary>Loads several parts of one character (body, face, hair, gear) and merges them: meshes are combined, the
        /// first part that has a bone provides it.</summary>
        public static CharacterModel LoadParts( IEnumerable<string> paths, bool flipFacing = false ) =>
            Merge( paths.Where( p => !string.IsNullOrWhiteSpace( p ) ).Select( p => Load( p, flipFacing ) ).ToList() );

        public static CharacterModel Merge( List<CharacterModel> parts ) {
            if( parts.Count == 0 ) return null;
            if( parts.Count == 1 ) return parts[0];
            var merged = new CharacterModel { SourcePath = string.Join( ";", parts.Select( p => p.SourcePath ) ) };
            foreach( var part in parts ) {
                merged.Triangles.AddRange( part.Triangles );
                foreach( var (name, p) in part.BonePositions ) merged.BonePositions.TryAdd( name, p );
                foreach( var (name, r) in part.BoneRotations ) merged.BoneRotations.TryAdd( name, r );
                foreach( var (id, eid) in part.Eids ) merged.Eids.TryAdd( id, eid );
            }
            merged.Height = parts.Max( p => p.Height );
            merged.Notes = $"{parts.Count} parts, {merged.TriangleCount} triangles, {merged.BonePositions.Count( b => b.Key.StartsWith( "j_" ) || b.Key.StartsWith( "n_" ) )} FFXIV bones";
            return merged;
        }

        private static void Walk( Node node, NMatrix parent, Dictionary<Node, NMatrix> result ) {
            var t = node.Transform; // Assimp: row-major storage, column-vector convention
            var local = new NMatrix( t.A1, t.B1, t.C1, t.D1, t.A2, t.B2, t.C2, t.D2, t.A3, t.B3, t.C3, t.D3, t.A4, t.B4, t.C4, t.D4 );
            var world = local * parent;
            result[node] = world;
            foreach( var child in node.Children ) Walk( child, world, result );
        }
    }
}
