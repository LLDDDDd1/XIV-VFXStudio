using System;
using System.Numerics;
using VfxEditor.AvfxFormat;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    public static class AvfxValues {
        /// <summary>Whether a switch is on. Files store "on" as 1 or 0xff; upstream reads the latter as null, shown as a filled box.</summary>
        public static bool On( this AvfxBool value ) => value.IsAssigned() && value.Value != false;
    }

    /// <summary>
    /// "Simple animation": one Powder or Line particle that bursts into many small ones with their own movement. Steps,
    /// damping and random ranges follow the offline glamour previewer's effect_simple.py; what each field means also from
    /// the community's avfx notes.
    /// </summary>
    public sealed class SimpleParticles {
        public struct Spark {
            public Vector3 Position, Velocity;
            public Vector3 Angles;
            public Vector2 Size;
            public float Age, Length;
            public int Cell;
            public bool Reverse, Live;
            internal bool Dead;
            internal float Delay;
            internal Vector3 StartPosition, StartVelocity, StartAngles, Spin;
            internal Vector2 RandomScale;
            internal int FirstCell;
        }

        public readonly Spark[] Sparks;
        public bool Finished { get; private set; }
        private readonly AvfxParticleSimple Source;
        private readonly float Life;
        private readonly bool Repeat, Bound;

        public SimpleParticles( AvfxMain main, AvfxParticleSimple s, Random rng ) {
            Source = s;
            Life = Math.Max( 1, s.CreateIntervalLife.Value );
            Repeat = s.CreateNewAfterDelete.On();
            Bound = s.BindParent.On();
            Sparks = new Spark[Math.Clamp( s.CreateCount.Value, 1, 512 )];
            float Between( float a, float b ) => a + ( b - a ) * ( float )rng.NextDouble();
            Vector3 Spread( float x, float y, float z ) => new( Between( -x, x ), Between( -y, y ), Between( -z, z ) );
            var emission = s.InjectionPositionType.Value == 1 && s.InjectionModelIdx.Value >= 0 && s.InjectionModelIdx.Value < main.Models.Count ? main.Models[s.InjectionModelIdx.Value].AllEmitVertexes : [];
            for( var i = 0; i < Sparks.Length; i++ ) {
                ref var p = ref Sparks[i];
                var point = emission.Count > 0 ? emission[i % emission.Count] : null;
                p.StartPosition = Spread( s.CreateAreaX.Value, s.CreateAreaY.Value, s.CreateAreaZ.Value ) + ( point?.Position ?? Vector3.Zero );
                // A direction between two angles from straight up, all around.
                Vector3 Cone( float from, float to ) {
                    float y = Between( MathF.Cos( from ), MathF.Cos( to ) ), around = Between( 0, MathF.PI * 2 ), radius = MathF.Sqrt( MathF.Max( 0, 1 - y * y ) );
                    return new( MathF.Sin( around ) * radius, y, MathF.Cos( around ) * radius );
                }
                var direction = s.InjectionDirectionType.Value switch {
                    0 => Cone( 0, MathF.PI ),
                    1 => Cone( s.InjectionRadialDir0.Value, s.InjectionRadialDir1.Value ),
                    2 => Vector3.UnitX, 3 => Vector3.UnitY, 4 => Vector3.UnitZ,
                    _ => point != null && point.Normal.LengthSquared() > 1e-8f ? Vector3.Normalize( point.Normal ) : Vector3.Zero,
                };
                p.FirstCell = s.UvNoRandom.Value > 0 ? rng.Next( s.UvNoRandom.Value + 1 ) : 0;
                var x = Between( s.ScaleRandX0.Value, s.ScaleRandX1.Value );
                p.RandomScale = new( x, s.ScaleRandomLink.On() ? x : Between( s.ScaleRandY0.Value, s.ScaleRandY1.Value ) );
                p.StartVelocity = direction * Between( s.VelMin.Value, s.VelMax.Value );
                p.StartAngles = Spread( s.RotXBase.Value, s.RotYBase.Value, s.RotZBase.Value ) + new Vector3( s.RotXStart.Value, s.RotYStart.Value, s.RotZStart.Value );
                p.Spin = Spread( s.RotXVel.Value, s.RotYVel.Value, s.RotZVel.Value ) + new Vector3( s.RotXAdd.Value, s.RotYAdd.Value, s.RotZAdd.Value );
                p.Delay = i / Math.Max( 1, s.CreateIntervalCount.Value ) * Math.Max( 0, s.CreateIntervalVal.Value ) + ( s.CreateIntervalRandom.Value > 0 ? rng.Next( s.CreateIntervalRandom.Value + 1 ) : 0 );
                p.Reverse = s.UvReverse.On() && rng.Next( 2 ) == 1;
                p.Length = Between( s.LineLengthMin.Value, s.LineLengthMax.Value );
            }
        }

        private void Birth( ref Spark p, Matrix4x4 world ) {
            p.Position = Bound ? p.StartPosition : Vector3.Transform( p.StartPosition, world );
            p.Velocity = Bound ? p.StartVelocity : Vector3.TransformNormal( p.StartVelocity, world );
            p.Age = 0;
            p.Live = true;
        }

        /// <summary>Advances one frame, in tenths, as the game does.</summary>
        public void Step( Matrix4x4 world ) {
            var damping = new Vector3( Source.CoordAccuracyX.Value, Source.CoordAccuracyY.Value, Source.CoordAccuracyZ.Value );
            var scaleCurve = MathF.Max( 0, Source.ScaleCurve.Value );
            var scaleStart = new Vector2( Source.ScaleXStart.Value, Source.ScaleYStart.Value );
            var scaleEnd = new Vector2( Source.ScaleXEnd.Value, Source.ScaleYEnd.Value );
            var cells = Math.Max( 1, Source.UvCellU.Value ) * Math.Max( 1, Source.UvCellV.Value );
            var uvInterval = Source.UvInterval.Value;
            var invLife = 1f / Life;
            Finished = !Repeat;
            for( var i = 0; i < Sparks.Length; i++ ) {
                ref var p = ref Sparks[i];
                for( var step = 0; step < 10 && !p.Dead; step++ ) {
                    p.Age += 0.1f;
                    if( p.Live ) {
                        p.Velocity *= damping;
                        p.Position += p.Velocity * 0.1f;
                        if( p.Age < Life ) continue;
                        if( Repeat ) Birth( ref p, world );
                        else { p.Live = false; p.Dead = true; }
                    }
                    else if( p.Age >= p.Delay ) Birth( ref p, world );
                }
                if( !p.Dead ) Finished = false;
                if( !p.Live ) continue;
                var u = scaleCurve == 1f ? Math.Clamp( p.Age * invLife, 0, 1 ) : MathF.Pow( Math.Clamp( p.Age * invLife, 0, 1 ), scaleCurve );
                p.Size = Vector2.Lerp( scaleStart, scaleEnd, u ) * p.RandomScale;
                p.Angles = p.StartAngles + p.Spin * p.Age;
                p.Cell = ( p.FirstCell + ( uvInterval > 0 ? ( int )( p.Age / uvInterval ) : 0 ) ) % cells;
            }
        }

        /// <summary>World position including gravity (which falls along the world's, or the bound parent's, axes).</summary>
        public Vector3 WorldPosition( in Spark p, Matrix4x4 world ) {
            var position = p.Position + new Vector3( Source.CoordGraX.Value, Source.CoordGraY.Value, Source.CoordGraZ.Value ) * ( p.Age * p.Age * 0.5f );
            return Bound ? Vector3.Transform( position, world ) : position;
        }

        public Vector3 WorldVelocity( in Spark p, Matrix4x4 world ) {
            var velocity = p.Velocity + new Vector3( Source.CoordGraX.Value, Source.CoordGraY.Value, Source.CoordGraZ.Value ) * p.Age;
            return Bound ? Vector3.TransformNormal( velocity, world ) : velocity;
        }

        public bool ScaledByParent => Source.ScaleByParent.On();
        public int Facing => Source.BaseDirectionType.Value; // 0 camera, 1 flat, 2 upright
        public Vector2 Pivot => new( Source.PivotX.Value, Source.PivotY.Value );
        public bool IsBound => Bound;
        public Vector3 Gravity => new( Source.CoordGraX.Value, Source.CoordGraY.Value, Source.CoordGraZ.Value );
        public (int U, int V) UvGrid => (Math.Max( 1, Source.UvCellU.Value ), Math.Max( 1, Source.UvCellV.Value ));

        public readonly struct ColorRamp {
            public readonly float F0, F1, F2, F3;
            public readonly Vector4 C0, C1, C2, C3;
            public ColorRamp( AvfxParticleSimple s ) {
                F0 = s.Frames.Frame1.Value; F1 = s.Frames.Frame2.Value; F2 = s.Frames.Frame3.Value; F3 = s.Frames.Frame4.Value;
                C0 = s.Colors.Color1.Value; C1 = s.Colors.Color2.Value; C2 = s.Colors.Color3.Value; C3 = s.Colors.Color4.Value;
            }
            public Vector4 Eval( float age ) {
                if( age <= F0 ) return C0;
                if( age < F1 && F1 > F0 ) return Vector4.Lerp( C0, C1, ( age - F0 ) / ( F1 - F0 ) );
                if( age < F2 && F2 > F1 ) return Vector4.Lerp( C1, C2, ( age - F1 ) / ( F2 - F1 ) );
                if( age < F3 && F3 > F2 ) return Vector4.Lerp( C2, C3, ( age - F2 ) / ( F3 - F2 ) );
                return C3;
            }
        }

        public ColorRamp GetColorRamp() => new( Source );

        /// <summary>Colour at an age: four keys, eased between, held outside them.</summary>
        public Vector4 Color( float age ) => new ColorRamp( Source ).Eval( age );

        /// <summary>Corner of a spark's cell in its sprite sheet.</summary>
        public Vector2 Uv( in Spark p, float x, float y ) {
            int u = Math.Max( 1, Source.UvCellU.Value ), v = Math.Max( 1, Source.UvCellV.Value );
            return new( ( p.Cell % u + ( p.Reverse ? 1 - x : x ) ) / u, ( p.Cell / u + y ) / v );
        }
    }
}
