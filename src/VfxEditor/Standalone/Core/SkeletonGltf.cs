using SharpGLTF.Schema2;
using SharpGLTF.Scenes;
using SharpGLTF.Transforms;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Utils.Gltf;
using HkObject = VfxEditor.Standalone.Core.HavokTagFile.HkObject;
using HkList = VfxEditor.Standalone.Core.HavokTagFile.HkList;

namespace VfxEditor.Standalone.Core {
    /// <summary>Takes a .sklb skeleton to Blender and back. Existing bones keep their orientation, which animations depend on; only their places change.</summary>
    public static class SkeletonGltf {
        public static void Export( string path, HavokSkeleton skeleton ) {
            var bones = skeleton.Names.Select( n => new NodeBuilder( n ) ).ToArray();
            var armature = new NodeBuilder( "Armature" );
            for( var i = 0; i < bones.Length; i++ ) {
                var pose = skeleton.ReferencePose[i];
                bones[i].SetLocalTransform( new AffineTransform( pose.Scale, pose.Rotation, pose.Translation ), false );
                ( skeleton.Parents[i] < 0 ? armature : bones[skeleton.Parents[i]] ).AddNode( bones[i] );
            }
            var scene = new SceneBuilder();
            scene.AddNode( armature );
            scene.AddSkinnedMesh( GltfSkeleton.GetDummyMesh(), Matrix4x4.Identity, bones );
            if( path.EndsWith( ".glb", StringComparison.OrdinalIgnoreCase ) ) scene.ToGltf2().SaveGLB( path );
            else scene.ToGltf2().SaveGLTF( path );
        }

        public static byte[] Import( string path, byte[] sklb, out List<string> moved, out List<string> added ) {
            var start = HavokSkeleton.PayloadOffset( sklb );
            var havok = HavokTagFile.Open( sklb[start..] );
            var target = havok.All.First( o => o.Type == "hkaSkeleton" );
            var skeleton = HavokSkeleton.FromHkaSkeleton( target );
            var model = ModelRoot.Load( path, new ReadSettings { Validation = SharpGLTF.Validation.ValidationMode.Skip } );
            // Where the file's bones rest: by its skin, or the nodes themselves.
            var rest = new Dictionary<string, (Matrix4x4 World, Node Node)>();
            foreach( var skin in model.LogicalSkins ) for( var j = 0; j < skin.JointsCount; j++ ) {
                var (joint, inverse) = skin.GetJoint( j );
                if( joint.Name != null && Matrix4x4.Invert( inverse, out var world ) ) rest.TryAdd( joint.Name, (world, joint) );
            }
            if( rest.Count == 0 ) throw new ArgumentException( "文件里没有骨架 / no skeleton in the file" );
            if( !skeleton.Names.Any( rest.ContainsKey ) ) throw new ArgumentException( "没有同名骨骼，这不是同一个骨架 / none of the bones match" );

            List<string> names = [.. skeleton.Names];
            List<int> parents = [.. skeleton.Parents];
            List<BoneTransform> pose = [.. skeleton.ReferencePose];
            List<Matrix4x4> worlds = [];
            moved = [];
            added = [];
            var changed = new List<int>();
            var old = skeleton.WorldMatrices();
            for( var i = 0; i < names.Count; i++ ) {
                var parent = parents[i] < 0 ? Matrix4x4.Identity : worlds[parents[i]];
                // A bone stays where the file has it, even when only its parent moved.
                if( rest.TryGetValue( names[i], out var now ) && Vector3.Distance( now.World.Translation, ( pose[i].ToMatrix() * parent ).Translation ) > 0.0001f && Matrix4x4.Invert( parent, out var toParent ) ) {
                    pose[i] = pose[i] with { Translation = Vector3.Transform( now.World.Translation, toParent ) };
                    changed.Add( i );
                    if( Vector3.Distance( now.World.Translation, old[i].Translation ) > 0.0001f ) moved.Add( names[i] );
                }
                worlds.Add( pose[i].ToMatrix() * parent );
            }
            // New bones go last, parents first, so every existing bone keeps its number.
            var fresh = rest.Where( r => !skeleton.Names.Contains( r.Key ) ).ToDictionary();
            while( fresh.Count > 0 ) {
                var ready = fresh.FirstOrDefault( f => f.Value.Node.VisualParent?.Name is { } p && names.Contains( p ) );
                if( ready.Key == null ) throw new ArgumentException( $"新骨骼要挂在已有骨骼下面 / new bones need a parent in the skeleton: {string.Join( ", ", fresh.Keys.Take( 5 ) )}" );
                if( ready.Key.Length > 31 || ready.Key.Any( c => c is < '!' or > '~' ) ) throw new ArgumentException( $"骨骼名只能用英文字符 / bone names are ASCII: {ready.Key}" );
                var parent = names.IndexOf( ready.Value.Node.VisualParent.Name );
                Matrix4x4.Invert( worlds[parent], out var toParent );
                if( !Matrix4x4.Decompose( ready.Value.World * toParent, out var scale, out var rotation, out var translation ) ) throw new ArgumentException( $"{ready.Key}: 变换无效 / invalid transform" );
                names.Add( ready.Key );
                parents.Add( parent );
                pose.Add( new BoneTransform { Translation = translation, Rotation = rotation, Scale = scale } );
                worlds.Add( pose[^1].ToMatrix() * worlds[parent] );
                added.Add( ready.Key );
                fresh.Remove( ready.Key );
            }
            if( changed.Count + added.Count == 0 ) return sklb;

            var poses = target.List( "referencePose" );
            foreach( var i in changed ) {
                var values = ( float[] )( ( float[] )poses[i] ).Clone();
                (values[0], values[1], values[2]) = (pose[i].Translation.X, pose[i].Translation.Y, pose[i].Translation.Z);
                poses[i] = values;
            }
            var bones = target.List( "bones" );
            for( var i = skeleton.Count; i < names.Count; i++ ) {
                var p = pose[i];
                poses.Add( new[] { p.Translation.X, p.Translation.Y, p.Translation.Z, 0, p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W, p.Scale.X, p.Scale.Y, p.Scale.Z, 0 } );
                var bone = ( ( HkObject )bones[0] ).Copy();
                bone.Set( "name", names[i] );
                bones.Add( bone );
            }
            target.Set( "referencePose", poses );
            target.Set( "bones", bones );
            target.Set( "parentIndices", new HkList( parents.Select( p => ( object )( long )p ), ( target["parentIndices"] as HkList )?.Encoding ?? 2 ) );
            return [.. sklb[..start], .. havok.ToBytes()];
        }
    }
}
