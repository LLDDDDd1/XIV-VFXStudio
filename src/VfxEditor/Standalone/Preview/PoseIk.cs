using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// IK chains and joint-point IK that stay on:
    /// - 4 built-in two-bone limb chains ("@ik:&lt;endBone&gt;"): Move = target, Size = pole, Turn.X = IK weight.
    /// - Arbitrary multi-bone Joint-Point IK ("@jik:&lt;endBone&gt;"): solved with FABRIK along any parent chain (1..12 bones),
    ///   Move = target, Turn.X = IK weight (0..1), Turn.Y = chain length (default 3), Turn.Z = keepEndRotation (1 = yes).
    /// - Joint Pins ("@pin:&lt;bone&gt;"): pins any intermediate or end joint at Move (model space) with Turn.X = weight,
    ///   acting as fulcrum anchors during FABRIK and holding the joint steady when the body moves.
    /// </summary>
    public static class PoseIk {
        public const string Prefix = "@ik:";
        public const string JointPrefix = "@jik:";
        public const string PinPrefix = "@pin:";

        /// <summary>A limb: the upper bone and the middle one turn; the end keeps facing as it did (a foot stays flat).</summary>
        public sealed record Chain( string Name, string Upper, string Middle, string End, bool Leg );

        public static readonly Chain[] Chains = [
            new( "左手¦Left hand", "j_ude_a_l", "j_ude_b_l", "j_te_l", false ),
            new( "右手¦Right hand", "j_ude_a_r", "j_ude_b_r", "j_te_r", false ),
            new( "左脚¦Left foot", "j_asi_a_l", "j_asi_c_l", "j_asi_d_l", true ),
            new( "右脚¦Right foot", "j_asi_a_r", "j_asi_c_r", "j_asi_d_r", true ),
        ];

        public static bool IsLimbChain( string track ) => track.StartsWith( Prefix, StringComparison.Ordinal );
        public static bool IsJointChain( string track ) => track.StartsWith( JointPrefix, StringComparison.Ordinal );
        public static bool IsPin( string track ) => track.StartsWith( PinPrefix, StringComparison.Ordinal );
        /// <summary>True for any IK or Pin virtual track (excluded from raw bone merge/export).</summary>
        public static bool IsChain( string track ) => IsLimbChain( track ) || IsJointChain( track ) || IsPin( track );

        public static string Track( Chain chain ) => Prefix + chain.End;
        public static string JointTrack( string bone ) => JointPrefix + bone;
        public static string PinTrack( string bone ) => PinPrefix + bone;

        public static string BoneOf( string track ) =>
            IsLimbChain( track ) ? track[Prefix.Length..] :
            IsJointChain( track ) ? track[JointPrefix.Length..] :
            IsPin( track ) ? track[PinPrefix.Length..] : track;

        public static Chain Of( string track ) => Chains.FirstOrDefault( c => Track( c ) == track );

        public static string Label( string track ) {
            if( Of( track ) is { } c ) return $"IK {c.Name.Split( '¦' )[0]}¦IK {c.Name.Split( '¦' )[^1]}";
            if( IsJointChain( track ) ) { var b = BoneOf( track ); return $"关节点IK {b}¦Joint IK {b}"; }
            if( IsPin( track ) ) { var b = BoneOf( track ); return $"钉住 {b}¦Pin {b}"; }
            return track;
        }

        public static IEnumerable<string> Tracks => PoseLayer.Bones.Keys.Where( IsLimbChain );
        public static IEnumerable<string> JointTracks => PoseLayer.Bones.Keys.Where( IsJointChain );
        public static IEnumerable<string> PinTracks => PoseLayer.Bones.Keys.Where( IsPin );

        /// <summary>What a 2-bone limb chain does at a frame: where it reaches, the pole (null: as posed), how much.</summary>
        public static (Vector3? Target, Vector3? Pole, float Weight) At( string track, float frame, Dictionary<string, List<PoseLayer.Key>> layer = null ) {
            layer ??= PoseLayer.Bones;
            if( !layer.TryGetValue( track, out var keys ) ) return (null, null, 0);
            var change = PoseLayer.At( layer, track, frame );
            var target = keys.Any( k => k.Has( PoseLayer.MoveKey ) ) ? change.Move : ( Vector3? )null;
            var pole = keys.Any( k => k.Has( PoseLayer.SizeKey ) ) ? change.Size : ( Vector3? )null;
            var weight = keys.Any( k => k.Has( PoseLayer.TurnKey ) ) ? Math.Clamp( change.Turn.X, 0, 1 ) : 1;
            return (target, pole, weight);
        }

        /// <summary>What a multi-bone Joint-Point IK track does at a frame: target, chain length (1..12), keepEndRotation, weight.</summary>
        public static (Vector3? Target, int Length, bool KeepEnd, float Weight) JointAt( string track, float frame, Dictionary<string, List<PoseLayer.Key>> layer = null ) {
            layer ??= PoseLayer.Bones;
            if( !layer.TryGetValue( track, out var keys ) ) return (null, 3, true, 0);
            var change = PoseLayer.At( layer, track, frame );
            var target = keys.Any( k => k.Has( PoseLayer.MoveKey ) ) ? change.Move : ( Vector3? )null;
            var hasTurn = keys.Any( k => k.Has( PoseLayer.TurnKey ) );
            var weight = hasTurn ? Math.Clamp( change.Turn.X, 0, 1 ) : 1;
            var length = hasTurn && change.Turn.Y >= 1 ? Math.Clamp( ( int )MathF.Round( change.Turn.Y ), 1, 12 ) : 3;
            var keepEnd = !hasTurn || change.Turn.Z >= 0.5f;
            return (target, length, keepEnd, weight);
        }

        /// <summary>What a Joint Pin track does at a frame: pinned world/model position and weight.</summary>
        public static (Vector3? Position, float Weight) PinAt( string track, float frame, Dictionary<string, List<PoseLayer.Key>> layer = null ) {
            layer ??= PoseLayer.Bones;
            if( !layer.TryGetValue( track, out var keys ) ) return (null, 0);
            var change = PoseLayer.At( layer, track, frame );
            var pos = keys.Any( k => k.Has( PoseLayer.MoveKey ) ) ? change.Move : ( Vector3? )null;
            var weight = keys.Any( k => k.Has( PoseLayer.TurnKey ) ) ? Math.Clamp( change.Turn.X, 0, 1 ) : 1;
            return (pos, weight);
        }

        private static Quaternion RotationOf( Matrix4x4 m ) {
            Matrix4x4.Decompose( m, out _, out var r, out _ );
            return Quaternion.Normalize( r );
        }

        /// <summary>The turn taking one direction onto another, the shortest way.</summary>
        public static Quaternion FromTo( Vector3 from, Vector3 to ) {
            from = Vector3.Normalize( from );
            to = Vector3.Normalize( to );
            var dot = Math.Clamp( Vector3.Dot( from, to ), -1f, 1f );
            if( dot > 0.999999f ) return Quaternion.Identity;
            if( dot < -0.999999f ) {
                var axis = Vector3.Cross( from, Vector3.UnitX );
                if( axis.LengthSquared() < 1e-6f ) axis = Vector3.Cross( from, Vector3.UnitY );
                return Quaternion.CreateFromAxisAngle( Vector3.Normalize( axis ), MathF.PI );
            }
            return Quaternion.Normalize( Quaternion.CreateFromAxisAngle( Vector3.Normalize( Vector3.Cross( from, to ) ), MathF.Acos( dot ) ) );
        }

        /// <summary>Where a chain bends towards by itself: the way its middle sticks out, else forward (legs) or back (arms).</summary>
        public static Vector3 NaturalPole( Vector3 upper, Vector3 middle, Vector3 end, bool leg ) {
            var along = end - upper;
            var line = along.LengthSquared() < 1e-8f ? upper : upper + along * ( Vector3.Dot( middle - upper, along ) / along.LengthSquared() );
            var out_ = middle - line;
            var reach = Math.Max( 0.2f, Vector3.Distance( upper, end ) * 0.5f );
            if( out_.LengthSquared() > 1e-6f ) return middle + Vector3.Normalize( out_ ) * reach;
            return middle + ( leg ? Vector3.UnitZ : -Vector3.UnitZ ) * reach;
        }

        /// <summary>Solves all limb IK, joint pins, and arbitrary multi-bone Joint-Point IK tracks of a layer.</summary>
        public static void Solve( BoneTransform[] local, HavokSkeleton skeleton, float frame, Dictionary<string, List<PoseLayer.Key>> layer, float layerWeight = 1 ) {
            // 1. Collect active joint pins (fulcrum anchors)
            var pins = new Dictionary<int, (Vector3 Pos, float Weight)>();
            foreach( var track in layer.Keys.Where( IsPin ).ToList() ) {
                var idx = skeleton.IndexOf( BoneOf( track ) );
                if( idx < 0 || idx >= local.Length ) continue;
                var (pos, weight) = PinAt( track, frame, layer );
                if( pos is { } p && weight * layerWeight > 0 ) pins[idx] = (p, weight * layerWeight);
            }

            // 2. Classic 2-bone limb chains
            foreach( var track in layer.Keys.Where( IsLimbChain ).ToList() ) {
                if( Of( track ) is not { } chain ) continue;
                var (target, pole, weight) = At( track, frame, layer );
                if( target is not { } goal || weight * layerWeight <= 0 ) continue;
                Bend( local, skeleton, chain, goal, pole, weight * layerWeight );
            }

            // 3. Multi-bone Joint-Point IK (FABRIK, respecting pinned joints as anchors)
            foreach( var track in layer.Keys.Where( IsJointChain ).ToList() ) {
                var endIdx = skeleton.IndexOf( BoneOf( track ) );
                if( endIdx < 0 || endIdx >= local.Length ) continue;
                var (target, length, keepEnd, weight) = JointAt( track, frame, layer );
                if( target is not { } goal || weight * layerWeight <= 0 ) continue;
                SolveFabrik( local, skeleton, endIdx, length, goal, keepEnd, weight * layerWeight, pins );
            }

            // 4. Standalone pinned joints (hold a pinned joint steady via short 2-bone FABRIK if not already driven by a JIK end)
            foreach( var (boneIdx, (pos, weight)) in pins ) {
                SolveFabrik( local, skeleton, boneIdx, 2, pos, keepEndRotation: true, weight, pins: null, iterations: 8 );
            }
        }

        /// <summary>
        /// Multi-bone FABRIK (Forward And Backward Reaching Inverse Kinematics) solver for any joint chain.
        /// Preserves exact bone lengths, optionally anchors pinned intermediate joints, and converts solved positions
        /// back to parent-space rotations.
        /// </summary>
        public static void SolveFabrik( BoneTransform[] local, HavokSkeleton skeleton, int endIdx, int chainLength, Vector3 goal, bool keepEndRotation, float weight, Dictionary<int, (Vector3 Pos, float Weight)> pins = null, int iterations = 12 ) {
            if( endIdx < 0 || endIdx >= local.Length || chainLength < 1 || weight <= 0 ) return;

            // Build chain from root -> ... -> endIdx
            var rev = new List<int> { endIdx };
            var cur = endIdx;
            for( var step = 0; step < chainLength; step++ ) {
                var p = skeleton.Parents[cur];
                if( p < 0 ) break;
                rev.Add( p );
                cur = p;
            }
            if( rev.Count < 2 ) return;
            rev.Reverse();
            var chain = rev.ToArray(); // chain[0] = root of IK chain, chain[^1] = end effector
            int n = chain.Length;

            var before = ( BoneTransform[] )local.Clone();
            var world = skeleton.WorldMatrices( local );
            var endRot = RotationOf( world[endIdx] );

            var pts = new Vector3[n];
            for( var i = 0; i < n; i++ ) pts[i] = world[chain[i]].Translation;
            var rootOrigin = pts[0];

            var lens = new float[n - 1];
            float totalLen = 0f;
            for( var i = 0; i < n - 1; i++ ) {
                lens[i] = Vector3.Distance( pts[i], pts[i + 1] );
                totalLen += lens[i];
            }
            if( totalLen < 1e-5f ) return;

            // FABRIK forward & backward passes
            if( Vector3.Distance( rootOrigin, goal ) >= totalLen - 1e-4f ) {
                // Out of reach: stretch smoothly toward goal
                var dir = Vector3.Normalize( goal - rootOrigin );
                pts[0] = rootOrigin;
                for( var i = 0; i < n - 1; i++ ) {
                    pts[i + 1] = pts[i] + dir * lens[i];
                    if( pins != null && i + 1 < n - 1 && pins.TryGetValue( chain[i + 1], out var pin ) ) {
                        pts[i + 1] = Vector3.Lerp( pts[i + 1], pin.Pos, pin.Weight );
                    }
                }
            }
            else {
                for( var it = 0; it < iterations; it++ ) {
                    if( Vector3.Distance( pts[n - 1], goal ) < 1e-4f ) break;
                    // Forward pass: end -> root
                    pts[n - 1] = goal;
                    for( var i = n - 2; i >= 0; i-- ) {
                        var d = pts[i] - pts[i + 1];
                        var len = d.Length();
                        pts[i] = len < 1e-8f ? pts[i + 1] + Vector3.UnitY * lens[i] : pts[i + 1] + d * ( lens[i] / len );
                        if( pins != null && i > 0 && pins.TryGetValue( chain[i], out var pin ) ) {
                            pts[i] = Vector3.Lerp( pts[i], pin.Pos, pin.Weight * 0.75f );
                        }
                    }
                    // Backward pass: root -> end
                    pts[0] = rootOrigin;
                    for( var i = 0; i < n - 1; i++ ) {
                        var d = pts[i + 1] - pts[i];
                        var len = d.Length();
                        pts[i + 1] = len < 1e-8f ? pts[i] - Vector3.UnitY * lens[i] : pts[i] + d * ( lens[i] / len );
                        if( pins != null && i + 1 < n - 1 && pins.TryGetValue( chain[i + 1], out var pin ) ) {
                            pts[i + 1] = Vector3.Lerp( pts[i + 1], pin.Pos, pin.Weight * 0.75f );
                        }
                    }
                }
            }

            // Convert solved joint positions back into bone local rotations (root -> end-1)
            for( var i = 0; i < n - 1; i++ ) {
                world = skeleton.WorldMatrices( local );
                int b = chain[i], next = chain[i + 1];
                var curDir = world[next].Translation - world[b].Translation;
                var wantDir = pts[i + 1] - world[b].Translation;
                if( curDir.LengthSquared() < 1e-10f || wantDir.LengthSquared() < 1e-10f ) continue;
                var parentRot = skeleton.Parents[b] < 0 ? Quaternion.Identity : RotationOf( world[skeleton.Parents[b]] );
                var newWorldRot = Quaternion.Normalize( FromTo( curDir, wantDir ) * RotationOf( world[b] ) );
                local[b].Rotation = Quaternion.Normalize( Quaternion.Inverse( parentRot ) * newWorldRot );
            }

            if( keepEndRotation ) {
                world = skeleton.WorldMatrices( local );
                var parentEnd = skeleton.Parents[endIdx] < 0 ? Quaternion.Identity : RotationOf( world[skeleton.Parents[endIdx]] );
                local[endIdx].Rotation = Quaternion.Normalize( Quaternion.Inverse( parentEnd ) * endRot );
            }

            if( weight < 1f ) {
                for( var i = 0; i < n; i++ ) {
                    int b = chain[i];
                    local[b].Rotation = Quaternion.Normalize( Quaternion.Slerp( before[b].Rotation, local[b].Rotation, weight ) );
                }
            }
        }

        /// <summary>Turns the upper and middle bones so the end reaches the target (as near as the limb allows), bending towards the pole.</summary>
        public static void Bend( BoneTransform[] local, HavokSkeleton skeleton, Chain chain, Vector3 goal, Vector3? pole, float weight ) {
            int a = skeleton.IndexOf( chain.Upper ), b = skeleton.IndexOf( chain.Middle ), c = skeleton.IndexOf( chain.End );
            if( a < 0 || b < 0 || c < 0 || a >= local.Length || b >= local.Length || c >= local.Length ) return;
            var before = ( BoneTransform[] )local.Clone();
            var world = skeleton.WorldMatrices( local );
            Vector3 pa = world[a].Translation, pb = world[b].Translation, pc = world[c].Translation;
            var endTurn = RotationOf( world[c] );
            float upperLength = Vector3.Distance( pa, pb ), lowerLength = Vector3.Distance( pb, pc );
            if( upperLength < 1e-5f || lowerLength < 1e-5f ) return;
            var bendTo = pole ?? NaturalPole( pa, pb, pc, chain.Leg );

            // Where the middle joint goes: in the plane of the shoulder (or hip), the target and the pole
            var toGoal = goal - pa;
            var distance = Math.Clamp( toGoal.Length(), MathF.Abs( upperLength - lowerLength ) + 1e-4f, upperLength + lowerLength - 1e-4f );
            var u = toGoal.LengthSquared() < 1e-10f ? Vector3.Normalize( pc - pa ) : Vector3.Normalize( toGoal );
            var side = bendTo - pa;
            side -= u * Vector3.Dot( side, u );
            if( side.LengthSquared() < 1e-10f ) { side = pb - pa; side -= u * Vector3.Dot( side, u ); }
            if( side.LengthSquared() < 1e-10f ) side = Vector3.Cross( u, Vector3.UnitX );
            side = Vector3.Normalize( side );
            var cos = Math.Clamp( ( upperLength * upperLength + distance * distance - lowerLength * lowerLength ) / ( 2 * upperLength * distance ), -1f, 1f );
            var joint = pa + u * ( upperLength * cos ) + side * ( upperLength * MathF.Sqrt( 1 - cos * cos ) );
            var reach = pa + u * distance;

            // Upper bone: its middle onto the joint
            var parentA = skeleton.Parents[a] < 0 ? Quaternion.Identity : RotationOf( world[skeleton.Parents[a]] );
            var upperTurn = Quaternion.Normalize( FromTo( pb - pa, joint - pa ) * RotationOf( world[a] ) );
            local[a].Rotation = Quaternion.Normalize( Quaternion.Inverse( parentA ) * upperTurn );
            // Middle bone: its end onto the target
            world = skeleton.WorldMatrices( local );
            var parentB = RotationOf( world[skeleton.Parents[b]] );
            pb = world[b].Translation;
            pc = world[c].Translation;
            var middleTurn = Quaternion.Normalize( FromTo( pc - pb, reach - pb ) * RotationOf( world[b] ) );
            local[b].Rotation = Quaternion.Normalize( Quaternion.Inverse( parentB ) * middleTurn );
            // The end faces as it did before (a planted foot stays flat)
            world = skeleton.WorldMatrices( local );
            var parentC = RotationOf( world[skeleton.Parents[c]] );
            local[c].Rotation = Quaternion.Normalize( Quaternion.Inverse( parentC ) * endTurn );

            if( weight < 1 ) foreach( var i in new[] { a, b, c } ) local[i].Rotation = Quaternion.Normalize( Quaternion.Slerp( before[i].Rotation, local[i].Rotation, weight ) );
        }
    }
}
