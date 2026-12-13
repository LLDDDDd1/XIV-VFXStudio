using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// IK chains that stay on (Maya's and Blender's IK rigs): an arm or leg whose end reaches for a target, the bend
    /// facing a pole, blended with the pose as it was (FK) by a weight. Each chain lives in <see cref="PoseLayer"/> as a
    /// track named "@ik:" and its end bone, so it keys, undoes, saves and shows on the timeline like a bone:
    /// Move is the target, Size the pole (none keyed: the bend stays as the pose has it), Turn.X the IK weight (none
    /// keyed: 1). All are in the character's model space.
    /// </summary>
    public static class PoseIk {
        public const string Prefix = "@ik:";

        /// <summary>A limb: the upper bone and the middle one turn; the end keeps facing as it did (a foot stays flat).</summary>
        public sealed record Chain( string Name, string Upper, string Middle, string End, bool Leg );

        public static readonly Chain[] Chains = [
            new( "左手¦Left hand", "j_ude_a_l", "j_ude_b_l", "j_te_l", false ),
            new( "右手¦Right hand", "j_ude_a_r", "j_ude_b_r", "j_te_r", false ),
            new( "左脚¦Left foot", "j_asi_a_l", "j_asi_c_l", "j_asi_d_l", true ),
            new( "右脚¦Right foot", "j_asi_a_r", "j_asi_c_r", "j_asi_d_r", true ),
        ];

        public static bool IsChain( string track ) => track.StartsWith( Prefix, StringComparison.Ordinal );
        public static string Track( Chain chain ) => Prefix + chain.End;
        public static Chain Of( string track ) => Chains.FirstOrDefault( c => Track( c ) == track );
        public static string Label( string track ) => Of( track ) is { } c ? $"IK {c.Name.Split( '¦' )[0]}¦IK {c.Name.Split( '¦' )[^1]}" : track;

        public static IEnumerable<string> Tracks => PoseLayer.Bones.Keys.Where( IsChain );

        /// <summary>What a chain does at a frame: where it reaches, the pole (null: as posed), how much.</summary>
        public static (Vector3? Target, Vector3? Pole, float Weight) At( string track, float frame, Dictionary<string, List<PoseLayer.Key>> layer = null ) {
            layer ??= PoseLayer.Bones;
            if( !layer.TryGetValue( track, out var keys ) ) return (null, null, 0);
            var change = PoseLayer.At( layer, track, frame );
            var target = keys.Any( k => k.Has( PoseLayer.MoveKey ) ) ? change.Move : ( Vector3? )null;
            var pole = keys.Any( k => k.Has( PoseLayer.SizeKey ) ) ? change.Size : ( Vector3? )null;
            var weight = keys.Any( k => k.Has( PoseLayer.TurnKey ) ) ? Math.Clamp( change.Turn.X, 0, 1 ) : 1;
            return (target, pole, weight);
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

        /// <summary>Bends every chain with a target on a local pose (after the bones' own changes).</summary>
        /// <summary>Bends every chain of a layer that has a target (after the layer's bones), by the layer's weight too.</summary>
        public static void Solve( BoneTransform[] local, HavokSkeleton skeleton, float frame, Dictionary<string, List<PoseLayer.Key>> layer, float layerWeight = 1 ) {
            foreach( var track in layer.Keys.Where( IsChain ).ToList() ) {
                if( Of( track ) is not { } chain ) continue;
                var (target, pole, weight) = At( track, frame, layer );
                if( target is not { } goal || weight * layerWeight <= 0 ) continue;
                Bend( local, skeleton, chain, goal, pole, weight * layerWeight );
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
