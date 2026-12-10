using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;
using VfxEditor.Standalone.Preview;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    public enum OrbitPlane { XY, XZ, YZ }
    public enum OrbitKind { Around, Swing, Once }
    public enum Wave { Sine, Cosine, Tangent, Triangle, Square, Saw, Random }

    /// <summary>Movement along a circle.</summary>
    public sealed class Orbit {
        public OrbitPlane Plane = OrbitPlane.XZ;
        public OrbitKind Kind;
        public float Radius = 1;
        /// <summary>Degrees a second; negative goes the other way.</summary>
        public float Speed = 180;
        public float Start;
        /// <summary>Degrees covered by a swing or a single movement.</summary>
        public float Sweep = 90;
        /// <summary>Metres gained along the third axis every turn.</summary>
        public float Rise;
        /// <summary>Null: around where it is now.</summary>
        public Vector3? Centre;

        /// <summary>Keys sit on whole frames: how many frames the repeating part has, and how often it goes round in them.</summary>
        public (int Frames, int Turns) Loop() {
            var one = Math.Clamp( ( Kind == OrbitKind.Around ? 360 : Kind == OrbitKind.Swing ? 2 * MathF.Abs( Sweep ) : MathF.Abs( Sweep ) ) / MathF.Max( 0.01f, MathF.Abs( Speed ) ) * SkillTimeline.FramesPerSecond, 2, 30000 );
            if( Kind != OrbitKind.Around ) return (( int )MathF.Round( one ), 1);
            var turns = Enumerable.Range( 1, 8 ).Where( n => one * n <= 30000 ).MinBy( n => MathF.Round( MathF.Abs( one * n - MathF.Round( one * n ) ) / n, 2 ) );
            return (( int )MathF.Round( one * turns ), turns);
        }
    }

    /// <summary>Writes whole movements as keys, and turns slopes into the weights the format stores.</summary>
    public static class CurveShapes {
        private readonly record struct Point( float Time, float Value, float Slope, KeyType Type = KeyType.Spline );

        // ===== Slopes =====

        // The game stores no handles: each key weighs the change before it (Y) and after it (X), in fifteenths.
        private static float Reach( IReadOnlyList<AvfxCurveKey> keys, int i ) => keys[Math.Min( i + 1, keys.Count - 1 )].Time.Value - keys[Math.Max( i - 1, 0 )].Time.Value;
        private static float Change( IReadOnlyList<AvfxCurveKey> keys, int i ) => i <= 0 || i >= keys.Count ? 0 : keys[i].Data.Value.Z - keys[i - 1].Data.Value.Z;

        /// <summary>How steep the curve is at a key, per frame.</summary>
        public static float Slope( IReadOnlyList<AvfxCurveKey> keys, int i ) =>
            Reach( keys, i ) is > 0 and var reach ? ( keys[i].Data.Value.Y * Change( keys, i ) + keys[i].Data.Value.X * Change( keys, i + 1 ) ) / reach : 0;

        /// <summary>A key's data with the weights that come closest to a slope.</summary>
        public static Vector3 WithSlope( IReadOnlyList<AvfxCurveKey> keys, int i, float slope ) {
            float before = Change( keys, i ), after = Change( keys, i + 1 ), wanted = slope * Reach( keys, i ), size = MathF.Max( MathF.Abs( before ), MathF.Abs( after ) );
            if( size < 1e-9f ) return keys[i].Data.Value with { X = 1, Y = 1 };
            var best = (Cost: float.MaxValue, X: 0, Y: 0);
            void Try( int x, int y ) {
                (x, y) = (Math.Clamp( x, -120, 120 ), Math.Clamp( y, -120, 120 ));
                var cost = MathF.Abs( ( y * before + x * after ) / 15 - wanted ) / size + ( ( x - 15f ) * ( x - 15f ) + ( y - 15f ) * ( y - 15f ) ) * 2e-7f;
                if( cost < best.Cost ) best = (cost, x, y);
            }
            for( var n = -120; n <= 120; n++ ) {
                if( MathF.Abs( before ) == size ) Try( n, Nearest( ( wanted * 15 - n * after ) / before ) );
                else Try( Nearest( ( wanted * 15 - n * before ) / after ), n );
            }
            return keys[i].Data.Value with { X = Stored( best.X ), Y = Stored( best.Y ) };
        }

        private static int Nearest( float value ) => ( int )Math.Clamp( MathF.Round( value ), -120, 120 );
        private static float Stored( int fifteenths ) => ( fifteenths + Math.Sign( fifteenths ) * 0.01f ) / 15; // read back truncated

        private static List<AvfxCurveKey> Keys( AvfxCurveData curve, IEnumerable<Point> points ) {
            var all = points.GroupBy( p => ( int )MathF.Round( p.Time ) ).Select( g => g.Last() ).ToList();
            var keys = all.Select( p => new AvfxCurveKey( curve, p.Type, ( int )MathF.Round( p.Time ), 1, 1, p.Value ) ).ToList();
            for( var i = 0; i < keys.Count; i++ ) keys[i].Data.Value = WithSlope( keys, i, all[i].Slope );
            return keys;
        }

        private static void Write( List<ICommand> done, AvfxCurveData curve, IEnumerable<Point> points, CurveBehavior after ) {
            if( !curve.IsAssigned() ) done.Add( new AvfxAssignCommand( curve, true, recurse: true ) );
            done.Add( new ListSetCommand<AvfxCurveKey>( curve.Keys, Keys( curve, points ), curve.Cleanup ) );
            foreach( var (behaviour, next) in new[] { (curve.PreBehavior, CurveBehavior.Const), (curve.PostBehavior, after) } ) {
                if( !behaviour.IsAssigned() ) done.Add( new AvfxAssignCommand( behaviour, true ) );
                done.Add( new ParsedSimpleCommand<CurveBehavior>( behaviour.Parsed, next ) );
            }
        }

        // ===== Circles =====

        /// <summary>Where a curve stays around: the middle of what it does now.</summary>
        public static float Middle( AvfxCurveData curve ) => !CurveEval.Has( curve ) ? 0 : curve.PostBehavior.Value == CurveBehavior.Add ? curve.Keys[0].Data.Value.Z
            : ( curve.Keys.Min( k => k.Data.Value.Z ) + curve.Keys.Max( k => k.Data.Value.Z ) ) / 2;

        /// <summary>Replaces three axes with a movement along a circle. Returns what was done, for undo.</summary>
        public static List<ICommand> Apply( Orbit orbit, AvfxCurveData x, AvfxCurveData y, AvfxCurveData z, AvfxEnum<AxisConnect3> connect ) {
            AvfxCurveData[] axes = [x, y, z];
            var centre = orbit.Centre ?? new Vector3( Middle( x ), Middle( y ), Middle( z ) );
            var (a, b) = orbit.Plane switch { OrbitPlane.XY => (0, 1), OrbitPlane.XZ => (0, 2), _ => (1, 2) };
            var c = 3 - a - b;
            var (frames, turns) = orbit.Loop();
            const float rad = MathF.PI / 180;
            float way = orbit.Speed < 0 ? -1 : 1, start = orbit.Start * rad, sweep = MathF.Abs( orbit.Sweep ) * rad * way;

            // Angle and how fast it changes, at a frame.
            (float, float) Angle( float t ) => orbit.Kind switch {
                OrbitKind.Around => (start + way * turns * MathF.Tau * t / frames, way * turns * MathF.Tau / frames),
                OrbitKind.Swing => (start + sweep * ( 1 - MathF.Cos( MathF.Tau * t / frames ) ) / 2, sweep * MathF.PI / frames * MathF.Sin( MathF.Tau * t / frames )),
                _ => (start + sweep * t / frames, sweep / frames),
            };
            var count = Math.Clamp( orbit.Kind switch { OrbitKind.Around => turns * 8, OrbitKind.Swing => ( int )MathF.Ceiling( MathF.Abs( sweep ) / rad / 30 ) * 2 + 8, _ => ( int )MathF.Ceiling( MathF.Abs( sweep ) / rad / 45 ) + 1 }, 2, frames );
            var times = Enumerable.Range( 0, count + 1 ).Select( i => MathF.Round( i * frames / ( float )count ) ).ToList();
            List<Point> first = [], second = [];
            foreach( var t in times ) {
                var (angle, rate) = Angle( t );
                first.Add( new( t, centre[a] + orbit.Radius * MathF.Cos( angle ), -orbit.Radius * MathF.Sin( angle ) * rate ) );
                second.Add( new( t, centre[b] + orbit.Radius * MathF.Sin( angle ), orbit.Radius * MathF.Cos( angle ) * rate ) );
            }
            var done = new List<ICommand>();
            if( connect != null && connect.IsAssigned() && connect.Value != AxisConnect3.None ) done.Add( new ParsedSimpleCommand<AxisConnect3>( connect.Parsed, AxisConnect3.None ) );
            var after = orbit.Kind == OrbitKind.Once ? CurveBehavior.Const : CurveBehavior.Repeat;
            Write( done, axes[a], first, after );
            Write( done, axes[b], second, after );
            if( orbit.Rise != 0 && orbit.Kind != OrbitKind.Swing ) {
                var rise = orbit.Rise * ( orbit.Kind == OrbitKind.Around ? turns : MathF.Abs( orbit.Sweep ) / 360 );
                Write( done, axes[c], [new( 0, centre[c], 0, KeyType.Linear ), new( frames, centre[c] + rise, 0, KeyType.Linear )], orbit.Kind == OrbitKind.Around ? CurveBehavior.Add : CurveBehavior.Const );
            }
            else Write( done, axes[c], [new( 0, centre[c], 0, KeyType.Linear )], CurveBehavior.Const );
            return done;
        }

        // ===== Waves =====

        /// <param name="height">How far it goes either way from the middle.</param>
        /// <param name="phase">Degrees.</param>
        /// <param name="limit">Where a tangent is cut off.</param>
        public static List<ICommand> Apply( Wave wave, AvfxCurveData curve, float middle, float height, int frames, float phase, float limit ) {
            frames = Math.Clamp( frames, 2, 30000 );
            // Angles are kept in radians and entered in degrees.
            if( curve.Type == CurveType.Angle ) (middle, height, limit) = (middle * MathF.PI / 180, height * MathF.PI / 180, limit * MathF.PI / 180);
            var points = new List<Point>();
            void Sample( int count, Func<float, (float Value, float Slope)> at ) {
                count = Math.Min( count, frames );
                for( var i = 0; i <= count; i++ ) {
                    var t = MathF.Round( i * frames / ( float )count );
                    var (value, slope) = at( t / frames );
                    points.Add( new( t, middle + value, slope / frames ) );
                }
            }
            void Corners( KeyType type, params (float At, float Value)[] corners ) => points.AddRange( corners.Select( k => new Point( k.At * frames, middle + k.Value * height, 0, type ) ) );

            var shift = phase * MathF.PI / 180 + ( wave == Wave.Cosine ? MathF.PI / 2 : 0 );
            switch( wave ) {
                case Wave.Sine or Wave.Cosine:
                    Sample( 8, u => (height * MathF.Sin( MathF.Tau * u + shift ), height * MathF.Tau * MathF.Cos( MathF.Tau * u + shift )) );
                    break;
                case Wave.Tangent: {
                    // One branch, cut off where it reaches the limit.
                    var end = MathF.Atan( MathF.Max( 0.01f, MathF.Abs( limit ) ) / MathF.Max( 1e-4f, MathF.Abs( height ) ) );
                    Sample( 16, u => ( end * ( 2 * u - 1 ) ) is var x ? (height * MathF.Tan( x ), height * 2 * end / ( MathF.Cos( x ) * MathF.Cos( x ) )) : default );
                    break;
                }
                case Wave.Triangle: Corners( KeyType.Linear, (0, 0), (0.25f, 1), (0.75f, -1), (1, 0) ); break;
                case Wave.Square: Corners( KeyType.Step, (0, 1), (0.5f, -1), (1, 1) ); break;
                case Wave.Saw: Corners( KeyType.Linear, (0, -1), (1, 1) ); break;
                default: {
                    var random = new Random();
                    var values = Enumerable.Range( 0, 12 ).Select( _ => ( float )( random.NextDouble() * 2 - 1 ) * height ).ToArray();
                    Sample( 12, u => ( int )MathF.Round( u * 12 ) is var i ? (values[i % 12], ( values[( i + 1 ) % 12] - values[( i + 11 ) % 12] ) * 6) : default );
                    break;
                }
            }
            var done = new List<ICommand>();
            Write( done, curve, points, CurveBehavior.Repeat );
            return done;
        }

        // ===== Offset =====

        public static bool Loops( AvfxCurveData curve ) => curve.PostBehavior.IsAssigned() && curve.PostBehavior.Value is CurveBehavior.Repeat or CurveBehavior.Add;

        /// <summary>
        /// Moves the keys inside a loop by frames, as Spine's offset does: what leaves at the end comes back at the start, with keys
        /// at both ends so that the curve keeps its form. Returns what was done, for undo.
        /// </summary>
        public static List<ICommand> Offset( AvfxCurveData curve, int by, int first, int last ) {
            var length = last - first;
            if( length < 2 || curve.Keys.Count == 0 || ( by = ( by % length + length ) % length ) == 0 ) return [];
            var old = curve.Keys;
            // A rising loop goes on rising: the part that comes back is one rise lower.
            var rise = curve.PostBehavior.IsAssigned() && curve.PostBehavior.Value == CurveBehavior.Add && !curve.IsColor ? old[^1].Data.Value.Z - old[0].Data.Value.Z : 0;
            Vector3 At( float t ) => t <= old[0].Time.Value ? old[0].Data.Value : t >= old[^1].Time.Value ? old[^1].Data.Value : curve.IsColor ? CurveEval.EvalColor( curve, t, default ) : new( 1, 1, CurveEval.Eval( curve, t, 0 ) );
            float SlopeAt( float t ) => old.FindIndex( k => k.Time.Value == t ) is var i and >= 0 ? Slope( old, i ) : ( At( t + 0.1f ).Z - At( t - 0.1f ).Z ) * 5;
            KeyType TypeAt( int t ) => ( old.Find( k => k.Time.Value >= t ) ?? old[^1] ).Type.Value;

            var found = new SortedDictionary<int, (Vector3 Data, float Slope, KeyType Type)>();
            void Put( int at, int from, float lower ) => found.TryAdd( at, (At( from ) - new Vector3( 0, 0, lower ), SlopeAt( from ), TypeAt( from )) );
            Put( first, last - by, rise );
            Put( last, last - by, 0 );
            Put( first + by, last, rise );
            // Where the old end and start differ, the jump stays one.
            var jump = At( last ) - At( first ) - new Vector3( 0, 0, rise );
            if( ( curve.IsColor ? jump.Length() : MathF.Abs( jump.Z ) ) > 1e-4f && by + 1 < length ) Put( first + by + 1, first, 0 );
            foreach( var key in old ) if( key.Time.Value > first && key.Time.Value < last ) {
                var t = key.Time.Value + by;
                Put( t > last ? t - length : t, key.Time.Value, t > last ? rise : 0 );
            }
            var keys = found.Select( k => new AvfxCurveKey( curve, k.Value.Type, k.Key, k.Value.Data.X, k.Value.Data.Y, k.Value.Data.Z ) ).ToList();
            if( !curve.IsColor ) for( var i = 0; i < keys.Count; i++ ) keys[i].Data.Value = WithSlope( keys, i, found[keys[i].Time.Value].Slope );
            return [new ListSetCommand<AvfxCurveKey>( old, keys, curve.Cleanup )];
        }

        // ===== Drawing =====

        /// <summary>The line the game follows, which the arriving key's type decides.</summary>
        public static void Line( AvfxCurveData curve, List<double> xs, List<double> ys ) {
            for( var i = 0; i < curve.Keys.Count; i++ ) {
                var key = curve.Keys[i];
                if( i > 0 && curve.Keys[i - 1] is var last && key.Time.Value > last.Time.Value ) {
                    if( key.Type.Value == KeyType.Step ) { xs.Add( key.DisplayX ); ys.Add( last.DisplayY ); }
                    else if( key.Type.Value == KeyType.Spline ) for( var n = 1; n < 24; n++ ) {
                        var t = last.Time.Value + ( key.Time.Value - last.Time.Value ) * n / 24f;
                        xs.Add( t );
                        ys.Add( curve.ToDegrees( CurveEval.Eval( curve, t, 0 ) ) );
                    }
                }
                xs.Add( key.DisplayX );
                ys.Add( key.DisplayY );
            }
        }
    }
}
