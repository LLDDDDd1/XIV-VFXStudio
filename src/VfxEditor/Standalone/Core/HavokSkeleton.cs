using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace VfxEditor.Standalone.Core {
    /// <summary>A bone's local transform: translation, rotation, scale (Havok qsTransform).</summary>
    public struct BoneTransform {
        public Vector3 Translation;
        public Quaternion Rotation;
        public Vector3 Scale;

        public static readonly BoneTransform Identity = new() { Rotation = Quaternion.Identity, Scale = Vector3.One };

        public static BoneTransform Blend( in BoneTransform a, in BoneTransform b, float u ) => new() {
            Translation = Vector3.Lerp( a.Translation, b.Translation, u ),
            Rotation = Quaternion.Slerp( a.Rotation, b.Rotation, u ),
            Scale = Vector3.Lerp( a.Scale, b.Scale, u ),
        };

        /// <summary>What an additive animation turns a pose into: its transform on top, in the parent bone's frame.</summary>
        public static BoneTransform Add( in BoneTransform pose, in BoneTransform change ) => new() {
            Translation = change.Translation + Vector3.Transform( pose.Translation * change.Scale, change.Rotation ),
            Rotation = change.Rotation * pose.Rotation,
            Scale = pose.Scale * change.Scale,
        };

        /// <summary>The change that turns one pose into another.</summary>
        public static BoneTransform Difference( in BoneTransform from, in BoneTransform to ) {
            var rotation = Quaternion.Normalize( to.Rotation * Quaternion.Inverse( from.Rotation ) );
            var scale = to.Scale / from.Scale;
            return new() { Rotation = rotation, Scale = scale, Translation = to.Translation - Vector3.Transform( from.Translation * scale, rotation ) };
        }

        /// <summary>Row-vector matrix (System.Numerics): scale, then rotate, then translate.</summary>
        public readonly Matrix4x4 ToMatrix() =>
            Matrix4x4.CreateScale( Scale ) * Matrix4x4.CreateFromQuaternion( Rotation ) * Matrix4x4.CreateTranslation( Translation );
    }

    /// <summary>
    /// A character skeleton from a .sklb (hkaSkeleton inside a Havok tag file): bone names, parents and the
    /// reference (bind) pose. Model space is the game's: Y up, the character facing +Z, metres.
    /// </summary>
    public sealed class HavokSkeleton {
        public string Source { get; init; } = "";
        public string[] Names { get; init; } = [];
        public int[] Parents { get; init; } = [];
        public BoneTransform[] ReferencePose { get; init; } = [];
        private Dictionary<string, int> index;

        public int Count => Names.Length;
        public int IndexOf( string name ) => ( index ??= Names.Select( ( n, i ) => (n, i) ).GroupBy( x => x.n ).ToDictionary( g => g.Key, g => g.First().i ) ).GetValueOrDefault( name, -1 );

        /// <summary>The Havok payload of an .sklb (header versions 0x3131xxxx, 0x3132xxxx, 0x3133xxxx).</summary>
        public static int PayloadOffset( byte[] data ) {
            if( data.Length < 16 || BitConverter.ToUInt32( data, 0 ) != 0x736B6C62 ) throw new InvalidDataException( "Not an .sklb / 不是骨骼文件" );
            var version = BitConverter.ToUInt32( data, 4 );
            return version switch {
                0x31333030 or 0x31333031 => ( int )BitConverter.ToUInt32( data, 12 ),
                0x31313030 or 0x31313130 or 0x31323030 => BitConverter.ToUInt16( data, 10 ),
                _ => throw new NotSupportedException( $"Unsupported SKLB version {version:x8}" ),
            };
        }

        public static HavokSkeleton FromSklb( byte[] data, string source = "" ) {
            var objects = HavokTagFile.Read( data, PayloadOffset( data ) );
            var containers = objects.Where( o => o.Type == "hkaAnimationContainer" ).ToList();
            if( containers.Count != 1 ) throw new InvalidDataException( "Expected one hkaAnimationContainer" );
            var skeleton = containers[0].List( "skeletons" ).OfType<HavokTagFile.HkObject>().FirstOrDefault( s => s.Type == "hkaSkeleton" )
                ?? throw new InvalidDataException( "No hkaSkeleton" );
            return FromHkaSkeleton( skeleton, source );
        }

        public static HavokSkeleton FromHkaSkeleton( HavokTagFile.HkObject skeleton, string source = "" ) {
            var parents = skeleton.List( "parentIndices" ).Select( Convert.ToInt32 ).ToArray();
            var bones = skeleton.List( "bones" ).Cast<HavokTagFile.HkObject>().Select( b => b.Get<string>( "name" ) ?? "" ).ToArray();
            var poses = skeleton.List( "referencePose" ).Cast<float[]>().ToArray();
            if( parents.Length != bones.Length || poses.Length != bones.Length ) throw new InvalidDataException( "Mismatched skeleton arrays" );
            var pose = new BoneTransform[bones.Length];
            for( var i = 0; i < bones.Length; i++ ) {
                if( parents[i] < -1 || parents[i] >= i || poses[i].Length != 12 ) throw new InvalidDataException( "Invalid skeleton parent / reference transform" );
                var p = poses[i];
                pose[i] = new BoneTransform {
                    Translation = new( p[0], p[1], p[2] ),
                    Rotation = Quaternion.Normalize( new( p[4], p[5], p[6], p[7] ) ),
                    Scale = new( p[8], p[9], p[10] ),
                };
            }
            return new HavokSkeleton { Source = source, Names = bones, Parents = parents, ReferencePose = pose };
        }

        /// <summary>Model-space matrices of a local pose (row-vector convention: local * parentWorld).</summary>
        public Matrix4x4[] WorldMatrices( BoneTransform[] local = null ) {
            local ??= ReferencePose;
            var world = new Matrix4x4[Count];
            for( var i = 0; i < Count; i++ ) {
                var m = ( i < local.Length ? local[i] : ReferencePose[i] ).ToMatrix();
                world[i] = Parents[i] < 0 ? m : m * world[Parents[i]];
            }
            return world;
        }

        /// <summary>
        /// Appends another skeleton's bones (face / hair / equipment partial skeletons): bones already present are
        /// kept; a partial root whose parent is in this skeleton hangs off it by name.
        /// </summary>
        public HavokSkeleton Merge( HavokSkeleton partial ) {
            var names = Names.ToList();
            var parents = Parents.ToList();
            var pose = ReferencePose.ToList();
            var map = new int[partial.Count];
            for( var i = 0; i < partial.Count; i++ ) {
                var existing = names.IndexOf( partial.Names[i] );
                if( existing >= 0 ) { map[i] = existing; continue; }
                map[i] = names.Count;
                names.Add( partial.Names[i] );
                parents.Add( partial.Parents[i] < 0 ? -1 : map[partial.Parents[i]] );
                pose.Add( partial.ReferencePose[i] );
            }
            return new HavokSkeleton { Source = Source + "+" + partial.Source, Names = [.. names], Parents = [.. parents], ReferencePose = [.. pose] };
        }
    }
}
