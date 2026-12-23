using System;
using System.Collections.Generic;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Evaluates AVFX curves the way the game does (ported from the offline glamour previewer's effect_curve.py,
    /// which follows the client's code): keys are (frame, tangent X, tangent Y, value) with Spline / Linear / Step.
    /// Reads the live parsed objects, so edits in the UI show up on the next frame.
    /// </summary>
    public static class CurveEval {
        public static bool Has( AvfxCurveData curve ) => curve != null && curve.IsAssigned() && curve.Keys.Count > 0;

        /// <summary>Value of a scalar curve at frame t; fallback when the curve is not assigned.</summary>
        public static float Eval( AvfxCurveData curve, float t, float fallback ) {
            if( !Has( curve ) ) return fallback;
            var keys = curve.Keys;
            if( keys.Count == 1 ) return keys[0].Data.Value.Z;
            var pre = curve.PreBehavior.IsAssigned() ? curve.PreBehavior.Value : CurveBehavior.Const;
            var post = curve.PostBehavior.IsAssigned() ? curve.PostBehavior.Value : CurveBehavior.Const;

            // Boundaries: hold, repeat, or repeat adding the start-to-end change per cycle (Add). The game truncates
            // the distance past the boundary to whole frames before dividing by the period.
            float first = keys[0].Time.Value, last = keys[^1].Time.Value;
            float? offset = null;
            var before = false;
            if( t < first || t > last ) {
                before = t < first;
                var mode = before ? pre : post;
                if( mode is not (CurveBehavior.Repeat or CurveBehavior.Add) || last <= first ) return keys[before ? 0 : ^1].Data.Value.Z;
                var span = last - first;
                var distance = before ? first - t : t - last;
                var turns = ( int )MathF.Truncate( distance ) / ( int )span + 1;
                t = before ? t + turns * span : t - turns * span;
                if( mode == CurveBehavior.Add ) offset = ( keys[^1].Data.Value.Z - keys[0].Data.Value.Z ) * turns;
            }
            // The segment is the last key strictly before ceil(t), so an exact key time evaluates its arriving segment.
            var ceil = MathF.Ceiling( t );
            var index = 0;
            while( index + 1 < keys.Count && keys[index + 1].Time.Value < ceil ) index++;
            index = Math.Min( index, keys.Count - 2 );
            var result = Segment( keys, index, t );
            return offset == null ? result : before ? result - offset.Value : result + offset.Value;
        }

        // Tangent weights are stored as floats but used as trunc(value * 15) in a signed byte, divided by 15.
        private static float Weight( float value ) {
            var scaled = value * 15f;
            var packed = float.IsFinite( scaled ) && scaled >= int.MinValue && scaled < 2147483648f ? ( int )MathF.Truncate( scaled ) : 0;
            return ( sbyte )( byte )( packed & 0xff ) / 15f;
        }

        /// <summary>
        /// One scalar segment, as the game evaluates it (reference: the offline glamour previewer's reviewed
        /// effect_curve.py): the ARRIVING key's type picks the interpolation; splines are cubic Hermite with
        /// tangents from the keys' X / Y weights, scaled across the neighbouring keys.
        /// </summary>
        private static float Segment( List<AvfxCurveKey> keys, int index, float t ) {
            var a = keys[index];
            var b = keys[index + 1];
            float ax = a.Time.Value, bx = b.Time.Value;
            float av = a.Data.Value.Z, bv = b.Data.Value.Z;
            var span = bx - ax;
            if( span <= 0 ) return bv;
            var u = ( t - ax ) / span;
            switch( b.Type.Value ) {
                case KeyType.Step: return t >= bx ? bv : av;
                case KeyType.Linear: return u * ( bv - av ) + av;
            }
            var delta = bv - av;
            var end = Weight( b.Data.Value.Y ) * delta;
            if( index + 2 < keys.Count ) {
                var c = keys[index + 2];
                end = ( end + Weight( b.Data.Value.X ) * ( c.Data.Value.Z - bv ) ) * ( span / ( c.Time.Value - ax ) );
            }
            var start = delta * Weight( a.Data.Value.X );
            if( index > 0 ) {
                var p = keys[index - 1];
                start = ( Weight( a.Data.Value.Y ) * ( av - p.Data.Value.Z ) + start ) * ( span / ( bx - p.Time.Value ) );
            }
            float u2 = u * u, u3 = u2 * u;
            float h00 = 2 * u3 - 3 * u2 + 1, h01 = 3 * u2 - 2 * u3, h10 = u3 - 2 * u2 + u, h11 = u3 - u2;
            return h00 * av + h01 * bv + h10 * start + h11 * end;
        }

        /// <summary>RGB colour curve (linear between keys).</summary>
        public static Vector3 EvalColor( AvfxCurveData curve, float t, Vector3 fallback ) {
            if( !Has( curve ) ) return fallback;
            var keys = curve.Keys;
            if( keys.Count == 1 ) return keys[0].Data.Value;
            // RGB: boundary handlers apply at equality too; Add behaves as Repeat (no cumulative offset).
            float first = keys[0].Time.Value, last = keys[^1].Time.Value;
            if( t <= first || t >= last ) {
                var before = t <= first;
                var mode = before
                    ? ( curve.PreBehavior.IsAssigned() ? curve.PreBehavior.Value : CurveBehavior.Const )
                    : ( curve.PostBehavior.IsAssigned() ? curve.PostBehavior.Value : CurveBehavior.Const );
                if( mode is not (CurveBehavior.Repeat or CurveBehavior.Add) || last <= first ) return keys[before ? 0 : ^1].Data.Value;
                var period = last - first;
                var turns = ( int )MathF.Truncate( before ? first - t : t - last ) / ( int )period + 1;
                t = before ? t + turns * period : t - turns * period;
            }
            for( var i = 0; i + 1 < keys.Count; i++ ) {
                var a = keys[i];
                var b = keys[i + 1];
                if( t < a.Time.Value || t > b.Time.Value ) continue;
                if( b.Type.Value == KeyType.Step ) return t >= b.Time.Value ? b.Data.Value : a.Data.Value;
                var span = b.Time.Value - a.Time.Value;
                return span <= 0 ? b.Data.Value : Vector3.Lerp( a.Data.Value, b.Data.Value, ( t - a.Time.Value ) / span );
            }
            return keys[^1].Data.Value;
        }

        /// <summary>Random contribution: unit is a per-spawn random in [-1, 1] ("First" types) or a per-frame one ("Always").</summary>
        public static float Random( AvfxCurveData randomCurve, float t, float firstUnit, Random rng ) {
            if( !Has( randomCurve ) ) return 0;
            return Spread( randomCurve, t, Always( randomCurve ) ? ( float )( rng.NextDouble() * 2 - 1 ) : firstUnit );
        }

        /// <summary>Whether a random curve draws anew every frame, not once when the particle appears.</summary>
        public static bool Always( AvfxCurveData randomCurve ) => randomCurve.Random.IsAssigned() && randomCurve.Random.Value >= RandomType.AlwaysPlusMinus;

        private static float Spread( AvfxCurveData randomCurve, float t, float unit ) {
            var amount = Eval( randomCurve, t, 0 );
            return ( randomCurve.Random.IsAssigned() ? randomCurve.Random.Value : RandomType.FirstPlusMinus ) switch {
                RandomType.FirstPlus or RandomType.AlwaysPlus => MathF.Abs( unit ) * amount,
                RandomType.FirstMinus or RandomType.AlwaysMinus => -MathF.Abs( unit ) * amount,
                _ => unit * amount,
            };
        }

        public static float EvalWithRandom( AvfxCurveData value, AvfxCurveData random, float t, float fallback, float unit, Random rng ) =>
            Eval( value, t, fallback ) + Random( random, t, unit, rng );

        /// <summary>3-axis curve with its random curves and axis connection (e.g. X_YZ copies X into Y and Z).</summary>
        public static Vector3 Eval3( AvfxCurve3Axis curve, float t, Vector3 fallback, Vector3 units, Random rng ) {
            if( curve == null || !curve.IsAssigned() ) return fallback;
            var v = new Vector3( Eval( curve.X, t, fallback.X ), Eval( curve.Y, t, fallback.Y ), Eval( curve.Z, t, fallback.Z ) );
            v = Connect( v, curve.AxisConnectType.IsAssigned() ? curve.AxisConnectType.Value : AxisConnect3.None );
            var r = new Vector3( Random( curve.RX, t, units.X, rng ), Random( curve.RY, t, units.Y, rng ), Random( curve.RZ, t, units.Z, rng ) );
            r = Connect( r, curve.AxisConnectRandomType.IsAssigned() ? curve.AxisConnectRandomType.Value : AxisConnect3.None );
            return v + r;
        }

        public static Vector2 Eval2( AvfxCurve2Axis curve, float t, Vector2 fallback ) {
            if( curve == null || !curve.IsAssigned() ) return fallback;
            var v = new Vector2( Eval( curve.X, t, fallback.X ), Eval( curve.Y, t, fallback.Y ) );
            return Connect( v, curve.AxisConnectType );
        }

        private static Vector2 Connect( Vector2 v, AvfxEnum<AxisConnect2> connect ) => ( connect.IsAssigned() ? connect.Value : AxisConnect2.None ) switch {
            AxisConnect2.X_Y => new( v.X, v.X ),
            AxisConnect2.Y_X => new( v.Y, v.Y ),
            _ => v,
        };

        /// <summary>
        /// A 2-axis curve's random part. Drawn from the seed instead of a running generator, so that everything that reads the curve for
        /// the same particle (several texture layers can share a UV set) gets the same.
        /// </summary>
        public static Vector2 Random2( AvfxCurve2Axis curve, float t, int seed, int which ) {
            if( curve == null || !curve.IsAssigned() || !Has( curve.RX ) && !Has( curve.RY ) ) return Vector2.Zero;
            float One( AvfxCurveData random, int axis ) => Has( random ) ? Spread( random, t, Unit( seed, axis, Always( random ) ? 1 + ( int )t : 0 ) ) : 0;
            return Connect( new Vector2( One( curve.RX, which * 2 ), One( curve.RY, which * 2 + 1 ) ), curve.AxisConnectRandomType );
        }

        // Evenly spread in [-1, 1] (the end of MurmurHash3)
        private static float Unit( int seed, int axis, int frame ) {
            unchecked {
                var h = ( uint )seed * 0x9E3779B1 + ( uint )axis * 0x85EBCA77 + ( uint )frame * 0xC2B2AE3D;
                h = ( h ^ h >> 16 ) * 0x85EBCA6B;
                h = ( h ^ h >> 13 ) * 0xC2B2AE35;
                return ( h ^ h >> 16 ) / ( float )uint.MaxValue * 2 - 1;
            }
        }

        private static Vector3 Connect( Vector3 v, AxisConnect3 connect ) => connect switch {
            AxisConnect3.X_YZ => new( v.X, v.X, v.X ),
            AxisConnect3.X_Y => new( v.X, v.X, v.Z ),
            AxisConnect3.X_Z => new( v.X, v.Y, v.X ),
            AxisConnect3.Y_XZ => new( v.Y, v.Y, v.Y ),
            AxisConnect3.Y_X => new( v.Y, v.Y, v.Z ),
            AxisConnect3.Y_Z => new( v.X, v.Y, v.Y ),
            AxisConnect3.Z_XY => new( v.Z, v.Z, v.Z ),
            AxisConnect3.Z_X => new( v.Z, v.Y, v.Z ),
            AxisConnect3.Z_Y => new( v.X, v.Z, v.Z ),
            _ => v,
        };
    }
}
