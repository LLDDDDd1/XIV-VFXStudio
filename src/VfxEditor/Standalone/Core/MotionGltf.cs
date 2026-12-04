using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Takes a character animation to Blender and back as glTF. Bones are matched by name, and movement is read relative to the
    /// file's own rest pose, so it does not matter how Blender turned the bones.
    /// </summary>
    public static class MotionGltf {
        /// <summary>Writes a skeleton, the preview character's body when it is of that race, and one animation.</summary>
        public static void Export( string path, string race, PapClips.Clip clip ) {
            var tracks = CharacterSetup.LoadSkeleton( race, vanilla: true );
            var sameRace = CharacterSetup.Current.Race == race && PreviewScene.ActorSkeleton != null && PreviewScene.ActorModel?.Rig.Count > 0;
            var skeleton = tracks;
            var body = sameRace ? PreviewScene.ActorModel : Creature.IsHuman( race ) ? null : Creature.Load( race ).Model;
            if( sameRace ) {
                // The character may wear a modded skeleton; shared bones rest as the game's do, which is what importing compares with.
                var actor = PreviewScene.ActorSkeleton;
                skeleton = new HavokSkeleton { Names = actor.Names, Parents = actor.Parents, ReferencePose = [.. actor.Names.Select( ( n, i ) => tracks.IndexOf( n ) is var t and >= 0 ? tracks.ReferencePose[t] : actor.ReferencePose[i] )] };
            }
            var bones = skeleton.Names.Select( n => new NodeBuilder( n ) ).ToArray();
            var rest = skeleton.WorldMatrices();
            var armature = new NodeBuilder( "Armature" );
            for( var i = 0; i < bones.Length; i++ ) {
                var pose = skeleton.ReferencePose[i];
                bones[i].SetLocalTransform( new AffineTransform( pose.Scale, pose.Rotation, pose.Translation ), false );
                ( skeleton.Parents[i] < 0 ? armature : bones[skeleton.Parents[i]] ).AddNode( bones[i] );
            }
            var animation = clip.Animation;
            var moving = animation.Bones.Where( b => b < tracks.Count ).Select( b => skeleton.IndexOf( tracks.Names[b] ) ).Where( i => i >= 0 ).ToList();
            var frames = ( int )MathF.Round( animation.Duration * 30 ) + 1;
            var last = new Quaternion[bones.Length];
            for( var f = 0; f < frames; f++ ) {
                var local = ( BoneTransform[] )skeleton.ReferencePose.Clone();
                CharacterSetup.ApplyAnimation( local, skeleton, animation, f / 30f, tracks, true );
                foreach( var i in moving ) {
                    if( f > 0 && Quaternion.Dot( last[i], local[i].Rotation ) < 0 ) local[i].Rotation = -local[i].Rotation;
                    last[i] = local[i].Rotation;
                    bones[i].UseTranslation( clip.Name ).WithPoint( f / 30f, local[i].Translation );
                    bones[i].UseRotation( clip.Name ).WithPoint( f / 30f, local[i].Rotation );
                    bones[i].UseScale( clip.Name ).WithPoint( f / 30f, local[i].Scale );
                }
            }

            var scene = new SceneBuilder();
            scene.AddNode( armature );
            scene.AddSkinnedMesh( Body( body, rest ), [.. bones.Select( ( b, i ) => (b, Matrix4x4.Invert( rest[i], out var inverse ) ? inverse : Matrix4x4.Identity) )] );
            var model = scene.ToGltf2();
            Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( path ) )! );
            if( path.EndsWith( ".glb", StringComparison.OrdinalIgnoreCase ) ) model.SaveGLB( path );
            else model.SaveGLTF( path );
        }

        private static MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> Body( CharacterModel body, Matrix4x4[] rest ) {
            var mesh = new MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>( "Body" );
            var primitive = mesh.UsePrimitive( new MaterialBuilder( "Body" ).WithDoubleSide( true ) );
            VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4> Corner( Vector3 position, Vector3 normal, (int, float)[] weights ) => new( new VertexPositionNormal( position, normal ), default, new VertexJoints4( weights ) );
            var matrices = body?.SkinMatrices( rest, weapons: false );
            for( var t = 0; body != null && t + 2 < body.Triangles.Count; t += 3 ) {
                var corners = new VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>[3];
                var hidden = false;
                for( var c = 0; c < 3; c++ ) {
                    var (position, normal) = body.Triangles[t + c];
                    Vector3 p = default, n = default;
                    foreach( var (bone, weight) in body.Skin[t + c] ) {
                        p += Vector3.Transform( position, matrices[bone] ) * weight;
                        n += Vector3.TransformNormal( normal, matrices[bone] ) * weight;
                        hidden |= matrices[bone].M44 == 0;
                    }
                    var weights = body.Skin[t + c].Where( w => body.Rig[w.Bone].Bone >= 0 ).GroupBy( w => body.Rig[w.Bone].Bone ).Select( g => (g.Key, g.Sum( w => w.Weight )) ).OrderByDescending( w => w.Item2 ).Take( 4 ).ToArray();
                    corners[c] = Corner( p, n.LengthSquared() > 0 ? Vector3.Normalize( n ) : Vector3.UnitY, weights.Length == 0 ? [(0, 1f)] : weights );
                }
                if( !hidden ) primitive.AddTriangle( corners[0], corners[1], corners[2] );
            }
            // Blender only makes an armature of bones that something is skinned to.
            if( primitive.Triangles.Count == 0 ) primitive.AddTriangle( Corner( new( 0.001f, 0, 0 ), Vector3.UnitY, [(0, 1f)] ), Corner( new( 0, 0.001f, 0 ), Vector3.UnitY, [(0, 1f)] ), Corner( new( 0, 0, 0.001f ), Vector3.UnitY, [(0, 1f)] ) );
            return mesh;
        }

        /// <summary>Replaces a clip's movement with a glTF file's. Bones the file lacks keep theirs; only bones the clip already animates change.</summary>
        /// <returns>Frames written and the names of animated bones missing from the file.</returns>
        public static (int Frames, List<string> Missing) Import( string path, string name, string race, PapEdit pap, int clip ) {
            var model = ModelRoot.Load( path, new ReadSettings { Validation = SharpGLTF.Validation.ValidationMode.Skip } );
            var animation = string.IsNullOrEmpty( name ) ? model.LogicalAnimations.FirstOrDefault( a => a.Name == pap.Clips[clip].Name ) ?? model.LogicalAnimations.FirstOrDefault()
                : model.LogicalAnimations.FirstOrDefault( a => a.Name == name );
            if( animation == null ) throw new ArgumentException( $"文件里没有动画 {name}，有 / no such animation, there are: {string.Join( ", ", model.LogicalAnimations.Select( a => a.Name ) )}" );
            var old = pap.Animation( clip );

            var skeleton = CharacterSetup.LoadSkeleton( race, vanilla: true );
            var restInverse = new Dictionary<string, Matrix4x4>();
            foreach( var skin in model.LogicalSkins ) for( var j = 0; j < skin.JointsCount; j++ ) {
                var (joint, inverse) = skin.GetJoint( j );
                if( joint.Name != null ) restInverse.TryAdd( joint.Name, inverse );
            }
            var nodes = model.LogicalNodes.Where( n => n.Name != null ).GroupBy( n => n.Name ).ToDictionary( g => g.Key, g => g.First() );
            foreach( var bone in skeleton.Names )
                if( nodes.TryGetValue( bone, out var node ) && !restInverse.ContainsKey( bone ) && Matrix4x4.Invert( node.WorldMatrix, out var inverse ) ) restInverse[bone] = inverse;
            var missing = old.Bones.Where( b => b < skeleton.Count && !nodes.ContainsKey( skeleton.Names[b] ) ).Select( b => skeleton.Names[b] ).ToList();
            if( missing.Count == old.Bones.Length ) throw new ArgumentException( "文件里没有同名骨骼 / none of the skeleton's bones are in the file" );

            var rest = skeleton.WorldMatrices();
            var count = Math.Max( 2, ( int )MathF.Round( animation.Duration * 30 ) + 1 );
            var frames = new BoneTransform[count][];
            for( var f = 0; f < count; f++ ) {
                var time = Math.Min( f / 30f, animation.Duration );
                var worlds = new Dictionary<Node, Matrix4x4>();
                Matrix4x4 World( Node node ) {
                    if( node == null ) return Matrix4x4.Identity;
                    if( !worlds.TryGetValue( node, out var world ) ) worlds[node] = world = node.GetLocalTransform( animation, time ).Matrix * World( node.VisualParent );
                    return world;
                }
                var before = old.Sample( f / 30f );
                var local = ( BoneTransform[] )skeleton.ReferencePose.Clone();
                for( var t = 0; t < before.Length; t++ ) if( old.Bones[t] is var b && b < local.Length ) local[b] = old.Additive ? BoneTransform.Add( local[b], before[t] ) : before[t];
                var pose = new Matrix4x4[skeleton.Count];
                for( var i = 0; i < pose.Length; i++ ) {
                    var parent = skeleton.Parents[i] < 0 ? Matrix4x4.Identity : pose[skeleton.Parents[i]];
                    if( nodes.TryGetValue( skeleton.Names[i], out var node ) && restInverse.TryGetValue( skeleton.Names[i], out var inverse ) ) {
                        pose[i] = rest[i] * inverse * World( node );
                        if( Matrix4x4.Invert( parent, out var toParent ) && Matrix4x4.Decompose( pose[i] * toParent, out var scale, out var rotation, out var translation ) )
                            local[i] = new BoneTransform { Translation = translation, Rotation = rotation, Scale = scale };
                    }
                    else pose[i] = local[i].ToMatrix() * parent;
                }
                frames[f] = [.. old.Bones.Select( ( b, t ) => b >= local.Length ? before[t] : old.Additive ? BoneTransform.Difference( skeleton.ReferencePose[b], local[b] ) : local[b] )];
            }
            pap.SetAnimation( clip, frames );
            return (count, missing);
        }
    }
}
