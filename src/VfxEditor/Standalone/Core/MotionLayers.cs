using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Changes laid over an animation and baked into it, each over a span of frames that fades in and out:
    /// an offset (a bone turned and moved a little more), or an amplitude (a bone, and those under it, moving more or
    /// less than the animation has them, measured from the rest pose or from the animation's average pose).
    /// </summary>
    public static class MotionLayers {
        public enum Kind { Offset, Amplitude }

        public sealed class Layer {
            public Kind Kind;
            public bool On = true;
            /// <summary>The bone; for an amplitude, empty means every bone.</summary>
            public string Bone = "";
            /// <summary>An amplitude also changes the bones under it.</summary>
            public bool Children = true;
            /// <summary>Frames (30 a second) the layer covers; End below 0 is the last frame.</summary>
            public int Start, End = -1;
            /// <summary>Frames it takes to fade in at the start and out at the end.</summary>
            public int Fade = 5;
            public Vector3 Turn, Move;
            /// <summary>1 leaves the movement as it is, 2 doubles it, 0 holds the reference pose.</summary>
            public float Amount = 1.5f;
            /// <summary>An amplitude is measured from the animation's average pose, otherwise from the rest pose.</summary>
            public bool FromAverage = true;

            public Layer Copy() => ( Layer )MemberwiseClone();
        }

        /// <summary>How much a layer counts at a frame: 0 outside its span, easing up to 1 inside.</summary>
        public static float Weight( Layer layer, float frame, int last ) {
            var end = layer.End < 0 ? last : Math.Min( layer.End, last );
            if( frame < layer.Start || frame > end ) return 0;
            if( layer.Fade <= 0 ) return 1;
            // No fade in from the first frame, nor out at the last
            var fadeIn = layer.Start <= 0 ? 1 : ( frame - layer.Start ) / layer.Fade;
            var fadeOut = layer.End < 0 || layer.End >= last ? 1 : ( end - frame ) / layer.Fade;
            var t = Math.Clamp( Math.Min( fadeIn, fadeOut ), 0, 1 );
            return t * t * ( 3 - 2 * t );
        }

        /// <summary>Bakes the layers into a clip of a .pap. Only bones the clip already moves can change.</summary>
        /// <returns>Frames written, and the bones named by layers that the clip has no track for.</returns>
        public static (int Frames, List<string> Skipped) Apply( PapEdit pap, int clip, string race, IReadOnlyList<Layer> layers ) {
            layers = [.. layers.Where( l => l.On )];
            if( layers.Count == 0 ) throw new InvalidOperationException( "没有开启的编辑层 / no layer is on" );
            var old = pap.Animation( clip );
            var skeleton = CharacterSetup.LoadSkeleton( race, vanilla: true );
            var tracked = old.Bones.Where( b => b < skeleton.Count ).ToHashSet();
            var skipped = layers.Where( l => l.Bone.Length > 0 && ( skeleton.IndexOf( l.Bone ) is var i && ( i < 0 || l.Kind == Kind.Offset && !tracked.Contains( i ) ) ) ).Select( l => l.Bone ).Distinct().ToList();
            var count = Math.Max( 2, ( int )MathF.Round( old.Duration * 30 ) + 1 );

            // The poses as they are, in each bone's parent space
            var poses = new BoneTransform[count][];
            for( var f = 0; f < count; f++ ) {
                var before = old.Sample( f / 30f );
                var local = ( BoneTransform[] )skeleton.ReferencePose.Clone();
                for( var t = 0; t < before.Length; t++ ) if( old.Bones[t] is var b && b < local.Length ) local[b] = old.Additive ? BoneTransform.Add( local[b], before[t] ) : before[t];
                poses[f] = local;
            }

            // Which bones each amplitude changes, and what it measures from
            var sets = layers.Select( l => l.Kind != Kind.Amplitude ? null : Under( skeleton, l.Bone, l.Children ).Where( tracked.Contains ).ToHashSet() ).ToList();
            BoneTransform[] average = null;
            if( layers.Any( l => l.Kind == Kind.Amplitude && l.FromAverage ) ) average = Average( poses, skeleton.Count );

            for( var f = 0; f < count; f++ ) {
                var local = poses[f];
                for( var n = 0; n < layers.Count; n++ ) {
                    var layer = layers[n];
                    var w = Weight( layer, f, count - 1 );
                    if( w <= 0 ) continue;
                    if( layer.Kind == Kind.Offset ) {
                        var i = skeleton.IndexOf( layer.Bone );
                        if( i < 0 || !tracked.Contains( i ) ) continue;
                        local[i].Rotation = Quaternion.Normalize( PoseLayer.Rotation( layer.Turn * w ) * local[i].Rotation );
                        local[i].Translation += layer.Move * w;
                    }
                    else {
                        var k = 1 + ( layer.Amount - 1 ) * w;
                        foreach( var i in sets[n] ) {
                            var from = layer.FromAverage ? average[i] : skeleton.ReferencePose[i];
                            local[i].Rotation = Quaternion.Normalize( Power( local[i].Rotation * Quaternion.Conjugate( from.Rotation ), k ) * from.Rotation );
                            local[i].Translation = from.Translation + ( local[i].Translation - from.Translation ) * k;
                        }
                    }
                }
            }
            var frames = poses.Select( ( local, f ) => old.Bones.Select( ( b, t ) => b >= local.Length ? old.Sample( f / 30f )[t]
                : old.Additive ? BoneTransform.Difference( skeleton.ReferencePose[b], local[b] ) : local[b] ).ToArray() ).ToArray();
            pap.SetAnimation( clip, frames );
            return (count, skipped);
        }

        /// <summary>A bone and, if asked, every bone under it; every bone for no name.</summary>
        private static IEnumerable<int> Under( HavokSkeleton skeleton, string bone, bool children ) {
            if( bone.Length == 0 ) return Enumerable.Range( 0, skeleton.Count );
            var top = skeleton.IndexOf( bone );
            if( top < 0 ) return [];
            if( !children ) return [top];
            return Enumerable.Range( 0, skeleton.Count ).Where( i => {
                for( var p = i; p >= 0; p = skeleton.Parents[p] ) if( p == top ) return true;
                return false;
            } );
        }

        private static BoneTransform[] Average( BoneTransform[][] poses, int bones ) {
            var result = new BoneTransform[bones];
            for( var b = 0; b < bones; b++ ) {
                var first = poses[0][b].Rotation;
                Vector4 sum = default;
                Vector3 move = default, scale = default;
                foreach( var pose in poses ) {
                    var q = pose[b].Rotation;
                    if( Quaternion.Dot( q, first ) < 0 ) q = -q;
                    sum += new Vector4( q.X, q.Y, q.Z, q.W );
                    move += pose[b].Translation;
                    scale += pose[b].Scale;
                }
                var mean = Vector4.Normalize( sum );
                result[b] = new BoneTransform { Rotation = new Quaternion( mean.X, mean.Y, mean.Z, mean.W ), Translation = move / poses.Length, Scale = scale / poses.Length };
            }
            return result;
        }

        /// <summary>A turn made k times as large, about the same axis.</summary>
        private static Quaternion Power( Quaternion q, float k ) {
            if( q.W < 0 ) q = -q;
            var angle = 2 * MathF.Acos( Math.Clamp( q.W, -1, 1 ) );
            var s = MathF.Sqrt( Math.Max( 0, 1 - q.W * q.W ) );
            if( s < 1e-6f ) return Quaternion.Identity;
            var axis = new Vector3( q.X, q.Y, q.Z ) / s;
            return Quaternion.CreateFromAxisAngle( axis, angle * k );
        }
    }
}
