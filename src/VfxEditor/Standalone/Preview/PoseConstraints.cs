using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Bone constraints, as Blender's: worked out after every layer and IK chain, in list order, each by its weight.
    /// Look at: a bone's axis points at a point or another bone (Damped Track). Follow: a bone, or an IK chain's
    /// target, keeps where and how it was against another bone when made (Child Of), so a hand stays on the hip as
    /// the body turns. Copy turn: only the turn of that.
    /// </summary>
    public static class PoseConstraints {
        public enum Kind { LookAt, Follow, CopyTurn }

        public sealed class Constraint {
            public Kind Kind { get; set; }
            /// <summary>The bone it moves, or an IK chain's track (<see cref="PoseIk.Track"/>) for Follow.</summary>
            public string Bone { get; set; } = "";
            /// <summary>The bone it goes by; empty for a look at a point.</summary>
            public string Target { get; set; } = "";
            /// <summary>Look at: the point, in model space, when there is no target bone.</summary>
            public Vector3 Point { get; set; }
            /// <summary>Look at: the bone's own axis that points (made from the character's front).</summary>
            public Vector3 Axis { get; set; } = Vector3.UnitZ;
            /// <summary>Follow and copy turn: where and how the bone was against the target when made.</summary>
            public Vector3 OffsetMove { get; set; }
            public Quaternion OffsetTurn { get; set; } = Quaternion.Identity;
            public float Weight { get; set; } = 1;
            public bool On { get; set; } = true;

            public Constraint Copy() => ( Constraint )MemberwiseClone();
        }

        public static List<Constraint> List { get; set; } = [];

        public static string Label( Constraint c ) {
            var bone = PoseIk.IsChain( c.Bone ) ? PoseIk.Label( c.Bone ) : c.Bone;
            var target = c.Target.Length == 0 ? "一个点¦a point" : c.Target;
            return c.Kind switch {
                Kind.LookAt => $"{bone} 看向 {target}¦{bone} looks at {target}",
                Kind.Follow => $"{bone} 跟随 {target}¦{bone} follows {target}",
                _ => $"{bone} 复制 {target} 的旋转¦{bone} copies {target}'s turn",
            };
        }

        private static Quaternion Turn( Matrix4x4 m ) {
            Matrix4x4.Decompose( m, out _, out var q, out _ );
            return Quaternion.Normalize( q );
        }

        /// <summary>A look at the bone's front: the character's front (+Z) seen from the bone, toward a point a metre ahead.</summary>
        public static Constraint LookAt( HavokSkeleton skeleton, Matrix4x4[] model, string bone, string target = "" ) {
            var i = skeleton.IndexOf( bone );
            var turn = Turn( model[i] );
            var axis = Vector3.Normalize( Vector3.Transform( Vector3.UnitZ, Quaternion.Inverse( turn ) ) );
            return new Constraint { Kind = Kind.LookAt, Bone = bone, Target = target, Axis = axis, Point = model[i].Translation + new Vector3( 0, 0, 1 ) };
        }

        /// <summary>Follow or copy turn, keeping where the bone (or the chain's end) is now against the target.</summary>
        public static Constraint Hold( HavokSkeleton skeleton, Matrix4x4[] model, string bone, string target, bool turnOnly, float frame ) {
            var t = skeleton.IndexOf( target );
            var targetTurn = Turn( model[t] );
            Vector3 place; Quaternion turn;
            if( PoseIk.Of( bone ) is { } chain ) {
                var end = skeleton.IndexOf( chain.End );
                place = PoseIk.At( bone, frame ).Target ?? model[end].Translation;
                turn = Turn( model[end] );
            }
            else {
                var b = skeleton.IndexOf( bone );
                (place, turn) = (model[b].Translation, Turn( model[b] ));
            }
            var inverse = Quaternion.Inverse( targetTurn );
            return new Constraint {
                Kind = turnOnly ? Kind.CopyTurn : Kind.Follow, Bone = bone, Target = target,
                OffsetMove = Vector3.Transform( place - model[t].Translation, inverse ),
                OffsetTurn = Quaternion.Normalize( inverse * turn ),
            };
        }

        /// <summary>Puts the constraints on a local pose (after the layers).</summary>
        public static void Solve( BoneTransform[] local, HavokSkeleton skeleton, float frame ) {
            foreach( var c in List ) {
                var weight = Math.Clamp( c.Weight, 0, 1 );
                if( !c.On || weight <= 0 ) continue;
                var target = c.Target.Length > 0 ? skeleton.IndexOf( c.Target ) : -1;
                if( c.Target.Length > 0 && ( target < 0 || target >= local.Length ) ) continue;
                var model = skeleton.WorldMatrices( local );

                if( PoseIk.Of( c.Bone ) is { } chain ) {
                    // An IK chain's target goes with the bone
                    if( c.Kind != Kind.Follow || target < 0 ) continue;
                    var goal = model[target].Translation + Vector3.Transform( c.OffsetMove, Turn( model[target] ) );
                    PoseIk.Bend( local, skeleton, chain, goal, PoseLayer.AllBones.Contains( c.Bone ) ? PoseIk.At( c.Bone, frame ).Pole : null, weight );
                    continue;
                }
                var i = skeleton.IndexOf( c.Bone );
                if( i < 0 || i >= local.Length || i == target ) continue;
                var parent = skeleton.Parents[i];
                var parentTurn = parent < 0 ? Quaternion.Identity : Turn( model[parent] );
                var turnNow = Turn( model[i] );
                Quaternion wanted;
                if( c.Kind == Kind.LookAt ) {
                    var goal = target >= 0 ? model[target].Translation : c.Point;
                    var towards = goal - model[i].Translation;
                    if( towards.LengthSquared() < 1e-8f ) continue;
                    var pointing = Vector3.Transform( c.Axis, turnNow );
                    wanted = PoseIk.FromTo( Vector3.Normalize( pointing ), Vector3.Normalize( towards ) ) * turnNow;
                }
                else wanted = Turn( model[target] ) * c.OffsetTurn;
                var localTurn = Quaternion.Normalize( Quaternion.Inverse( parentTurn ) * Quaternion.Normalize( wanted ) );
                local[i].Rotation = Quaternion.Normalize( Quaternion.Slerp( local[i].Rotation, localTurn, weight ) );
                if( c.Kind == Kind.Follow && parent >= 0 ) {
                    var place = model[target].Translation + Vector3.Transform( c.OffsetMove, Turn( model[target] ) );
                    Matrix4x4.Invert( model[parent], out var into );
                    var localPlace = Vector3.Transform( place, into );
                    // The parent's size is in its matrix: back out to the local move
                    local[i].Translation = Vector3.Lerp( local[i].Translation, localPlace, weight );
                }
            }
        }
    }
}
