using System;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>How a particle or emitter hangs on the emitter that created it.</summary>
    public sealed class ChildLink {
        public EmitterState Parent;
        public AvfxEmitterItem Item;
        public Matrix4x4 Birth;      // the parent's frame when this was created
        public Matrix4x4 Injected;   // turned a step further for each sibling ("by injection angle")
        public Vector3 Position;     // where on the emitter's shape
        public Vector3 Velocity;
        public Vector4 BirthColor = Vector4.One;
        public float Delay;          // frames before it appears
        public float StartFrame;
    }

    /// <summary>
    /// Creation, inheritance and movement of emitters and particles, following the rules the offline glamour previewer
    /// recovered from the game: items fire at their emitter's birth, on its interval or at its end; transforms compose as
    /// whole matrices in the authored order; travel, gravity and velocity rotation integrate per frame.
    /// </summary>
    public sealed partial class AvfxRuntime {
        private static int Int( AvfxInt value, int fallback = 0 ) => value.IsAssigned() ? value.Value : fallback;

        /// <summary>A rotation in an authored axis order.</summary>
        private static Matrix4x4 Euler( Vector3 r, RotationOrder order ) {
            Matrix4x4 x = Matrix4x4.CreateRotationX( r.X ), y = Matrix4x4.CreateRotationY( r.Y ), z = Matrix4x4.CreateRotationZ( r.Z );
            return order switch {
                RotationOrder.YZX => y * z * x, RotationOrder.ZXY => z * x * y, RotationOrder.XZY => x * z * y,
                RotationOrder.YXZ => y * x * z, RotationOrder.ZYX => z * y * x, _ => x * y * z,
            };
        }

        private static Matrix4x4 Compose( Vector3 scale, Vector3 rotation, Vector3 position, CoordComputeOrder order, RotationOrder rotationOrder ) {
            Matrix4x4 s = Matrix4x4.CreateScale( scale ), r = Euler( rotation, rotationOrder ), t = Matrix4x4.CreateTranslation( position );
            return order switch {
                CoordComputeOrder.Translate_Scale_Rot => t * s * r, CoordComputeOrder.Rot_Translate_Scale => r * t * s, CoordComputeOrder.Translate_Rot_Scale => t * r * s,
                CoordComputeOrder.Scale_Translate_Rot => s * t * r, CoordComputeOrder.Rot_Scale_Translate => r * s * t, _ => s * r * t,
            };
        }

        private static Vector3 Lengths( Matrix4x4 m ) => new( new Vector3( m.M11, m.M12, m.M13 ).Length(), new Vector3( m.M21, m.M22, m.M23 ).Length(), new Vector3( m.M31, m.M32, m.M33 ).Length() );

        /// <summary>The frame a child gets from its parent emitter: all of it, or the binder's with chosen parts of the parent's.</summary>
        private static Matrix4x4 Inherit( AvfxEmitterItem item, Matrix4x4 parent, Matrix4x4 bound ) {
            var mode = item.ParentInfluenceCoord.IsAssigned() ? item.ParentInfluenceCoord.Value : ParentInfluenceCoordOptions.InitialPosition_WithOptions;
            switch( mode ) {
                case ParentInfluenceCoordOptions.AllAlways:
                case ParentInfluenceCoordOptions.AllInitial: return parent;
                case ParentInfluenceCoordOptions.AllAlways_NoPosition:
                case ParentInfluenceCoordOptions.AllInitial_NoPosition: parent.Translation = bound.Translation; return parent;
                case ParentInfluenceCoordOptions.None: return bound;
                case ParentInfluenceCoordOptions.InitialPosition: bound.Translation = parent.Translation; return bound;
            }
            var at = mode == ParentInfluenceCoordOptions.WithOptions_NoPosition ? bound.Translation : parent.Translation;
            var relative = Matrix4x4.Invert( bound, out var inverse ) ? parent * inverse : parent;
            relative.Translation = Vector3.Zero;
            var scale = Lengths( relative );
            var basis = item.InfluenceCoordRot.On() && scale.X * scale.Y * scale.Z > 1e-12f ? Matrix4x4.CreateScale( Vector3.One / scale ) * relative : Matrix4x4.Identity;
            if( item.InfluenceCoordScale.On() ) basis = Matrix4x4.CreateScale( scale ) * basis;
            var result = basis * ( bound with { M41 = 0, M42 = 0, M43 = 0 } );
            result.Translation = at;
            return result;
        }

        /// <summary>Whether a child keeps following its parent, or stays in the frame it was created in.</summary>
        private static bool Follows( AvfxEmitterItem item ) => ( item.ParentInfluenceCoord.IsAssigned() ? item.ParentInfluenceCoord.Value : ParentInfluenceCoordOptions.InitialPosition_WithOptions ) switch {
            ParentInfluenceCoordOptions.AllAlways or ParentInfluenceCoordOptions.AllAlways_NoPosition or ParentInfluenceCoordOptions.None => true,
            ParentInfluenceCoordOptions.InitialPosition_WithOptions => item.InfluenceCoordPos.On(),
            _ => false,
        };

        private static Matrix4x4 Carrier( ChildLink link, Vector3 travel ) =>
            Matrix4x4.CreateTranslation( link.Position + travel ) * link.Injected * ( Follows( link.Item ) ? Inherit( link.Item, link.Parent.World, link.Parent.Bound ) : link.Birth );

        /// <summary>The space a particle's or emitter's own position is measured in.</summary>
        public Matrix4x4 FrameOf( ParticleState p ) => p.Link == null ? p.Owner?.World ?? Matrix4x4.Identity : Carrier( p.Link, Vector3.Zero );
        public Matrix4x4 FrameOf( EmitterState e ) => e.Link == null ? e.Bound : Carrier( e.Link, Vector3.Zero );

        private static Vector4 ParentColor( ChildLink link ) => ( link.Item.ParentInfluenceColor.IsAssigned() ? link.Item.ParentInfluenceColor.Value : ParentInfluenceColorOptions.Initial ) switch {
            ParentInfluenceColorOptions.None => Vector4.One,
            ParentInfluenceColorOptions.Always => link.Parent.Color,
            _ => link.BirthColor,
        };

        /// <summary>Time on a looping clock: once past the loop's end, it repeats from the loop's start.</summary>
        private static float Wrap( float t, int start, int end ) =>
            end > start ? t >= end ? start + ( t - start ) % ( end - start ) : t : end > 0 && t > start ? start : t; // an end before the start holds there

        /// <summary>The whole effect's own scale, and its offset and rotation when it adjusts globally.</summary>
        private static Matrix4x4 Revised( AvfxMain main ) {
            static float F( AvfxFloat v, float fallback ) => v.IsAssigned() ? v.Value : fallback;
            var result = Matrix4x4.CreateScale( F( main.RevisedValuesScaleX, 1 ), F( main.RevisedValuesScaleY, 1 ), F( main.RevisedValuesScaleZ, 1 ) );
            if( !main.AGSEnabled.On() ) return result;
            return result * Euler( new( F( main.RevisedValuesRotX, 0 ), F( main.RevisedValuesRotY, 0 ), F( main.RevisedValuesRotZ, 0 ) ), RotationOrder.XYZ ) *
                Matrix4x4.CreateTranslation( F( main.RevisedValuesPosX, 0 ), F( main.RevisedValuesPosY, 0 ), F( main.RevisedValuesPosZ, 0 ) );
        }

        private static Vector4 RevisedColor( AvfxMain main ) => new( main.RevisedValuesR.IsAssigned() ? main.RevisedValuesR.Value : 1,
            main.RevisedValuesG.IsAssigned() ? main.RevisedValuesG.Value : 1, main.RevisedValuesB.IsAssigned() ? main.RevisedValuesB.Value : 1, 1 );

        // ===== Emitters =====

        private EmitterState SpawnEmitter( AvfxEmitter node, AvfxBinder binder, ChildLink link ) {
            if( Emitters.Count >= MaxEmitters ) { Warning = "Emitter limit reached / 发射器数量达到上限"; return null; }
            if( SoloHides( node ) ) return null;
            var life = node.Life.Value.IsAssigned() ? node.Life.Value.Value : -1;
            if( life >= 0 && node.Life.ValRandom.IsAssigned() ) life += NextUnit() * node.Life.ValRandom.Value;
            var state = new EmitterState {
                Node = node, Life = life, Binder = binder, Link = link, Depth = link == null ? 0 : link.Parent.Depth + 1,
                BindScale = link == null ? Scene.BinderScale( binder ) : 1,
                Created = new int[node.Particles.Count + node.Emitters.Count],
                Units = new Vector3( NextUnit(), NextUnit(), NextUnit() ),
            };
            Emitters.Add( state );
            return state;
        }

        private void UpdateEmitter( AvfxMain main, EmitterState e ) {
            if( e.Dead ) return;
            if( e.Link is { Delay: > 0 } ) { e.Link.Delay -= 1; return; }
            var node = e.Node;
            if( e.Age == 0 && node.Sound.IsAssigned() ) Heard?.Invoke( node.Sound.Value, Math.Max( 0, Int( node.SoundNumber ) ) );
            var t = e.Free ? e.Age : Wrap( e.Age, Int( node.LoopStart ), Int( node.LoopEnd ) );

            if( e.Link == null ) {
                var (origin, facing) = Scene.Evaluate( e.Binder, e.Age );
                e.Bound = Revised( main ) * Matrix4x4.CreateScale( e.BindScale ) * Matrix4x4.CreateFromQuaternion( facing ) * Matrix4x4.CreateTranslation( origin );
            }
            else e.Bound = e.Link.Parent.Bound;
            e.World = Compose( CurveEval.Eval3( node.Scale, t, Vector3.One, e.Units, Rng ), CurveEval.Eval3( node.Rotation, t, Vector3.Zero, e.Units, Rng ), CurveEval.Eval3( node.Position, t, Vector3.Zero, e.Units, Rng ),
                node.CoordComputeOrderType.Value, node.RotationOrderType.Value ) * ( e.Link == null ? e.Bound : Carrier( e.Link, Vector3.Zero ) );
            e.Color = EvalColor( node.Color, t ) * ( e.Link == null ? RevisedColor( main ) : ParentColor( e.Link ) );

            var ended = e.Life >= 0 && t > e.Life || e.Age >= e.StopEmittingAt;
            if( !ended && !e.Ended ) {
                float Interval() => CurveEval.EvalWithRandom( node.CreateInterval, node.CreateIntervalRandom, t, 1, NextUnit(), Rng );
                void Emit( float carry ) {
                    Fire( main, e, 0, t, ( int )CurveEval.EvalWithRandom( node.CreateCount, node.CreateCountRandom, t, 1, NextUnit(), Rng ) );
                    e.Remaining = Interval() + carry;
                }
                if( e.Age == 0 ) {
                    Fire( main, e, 1, t, -1 );
                    Emit( 0 );
                }
                else if( e.Remaining > 0 ) {
                    e.Remaining -= 1;
                    if( e.Remaining <= 0 ) Emit( e.Remaining );
                }
                else if( ( e.Remaining = Interval() ) > 0 ) Emit( 0 );
            }
            else if( !e.Ended ) {
                e.Ended = true;
                Fire( main, e, 2, t, -1 );
            }

            e.Age += 1;
            if( e.Ended && !Particles.Any( p => p.Owner == e ) && !Emitters.Any( c => c.Link?.Parent == e && !c.Dead ) ) e.Dead = true;
        }

        /// <summary>Creates the children that answer an event: 1 = the emitter's birth, 0 = its interval, 2 = its end. The
        /// interval's count comes from the emitter (count ≥ 0), the others' from the item.</summary>
        private void Fire( AvfxMain main, EmitterState e, int when, float t, int count ) {
            // How many children may be there at once. The game's own effects give exactly what they need: 120 for 120, 240 for 240.
            var limit = IgnoreLimits ? -1 : Int( e.Node.ChildLimit, -1 );
            var alive = limit > 0 ? Particles.Count( p => p.Owner == e ) + Emitters.Count( c => c.Link?.Parent == e && !c.Dead ) : 0;
            for( var i = 0; i < e.Created.Length; i++ ) {
                var isParticle = i < e.Node.Particles.Count;
                var item = isParticle ? e.Node.Particles[i] : e.Node.Emitters[i - e.Node.Particles.Count];
                if( item.Enabled.Value == false || Int( item.CreateTime, 1 ) != when ) continue;
                var target = Int( item.TargetIdx, -1 );
                if( target < 0 || target >= ( isParticle ? main.Particles.Count : main.Emitters.Count ) ) continue;
                var total = count >= 0 ? count : Int( item.CreateCount, 1 );
                for( var n = 0; n < total; n++ ) {
                    if( Int( item.CreateProbability, 100 ) < 100 && Rng.Next( 100 ) >= item.CreateProbability.Value ) continue;
                    if( limit > 0 && alive >= limit ) { Held[e.Node] = limit; break; }
                    alive++;
                    var ordinal = e.Created[i]++;
                    var link = new ChildLink {
                        Parent = e, Item = item, BirthColor = e.Color,
                        Birth = Inherit( item, e.World, e.Bound ),
                        Injected = Euler( new Vector3( item.ByInjectionAngleX.Value, item.ByInjectionAngleY.Value, item.ByInjectionAngleZ.Value ) * ordinal, RotationOrder.XYZ ),
                        Delay = Int( item.GenerateDelay ) * ( item.GenerateDelayByOne.On() ? n : 1 ),
                        StartFrame = Math.Max( 0, Int( item.StartFrame ) ),
                    };
                    Shape( main, e.Node, t, ordinal, link );
                    if( isParticle ) SpawnParticle( main.Particles[target], link );
                    else if( e.Depth < 8 ) SpawnEmitter( main.Emitters[target], null, link );
                }
            }
        }

        /// <summary>Position on the emitter's shape and the velocity a child leaves it with, in the emitter's frame.</summary>
        private void Shape( AvfxMain main, AvfxEmitter node, float t, int ordinal, ChildLink link ) {
            int Pick( int count, GenerateMethod method ) => ( int )method % 2 == 1 ? ordinal % count : Rng.Next( count );
            Vector3 direction = Vector3.UnitY, position = Vector3.Zero;
            var speed = 0f;
            Matrix4x4 Turn( AvfxCurve1Axis x, AvfxCurve1Axis y, AvfxCurve1Axis z, RotationOrder order ) => Euler( new( CurveEval.Eval( x, t, 0 ), CurveEval.Eval( y, t, 0 ), CurveEval.Eval( z, t, 0 ) ), order );
            switch( node.GetData() ) {
                case AvfxEmitterDataSphereModel sphere: {
                    int u = Math.Max( 1, sphere.DivideX.Value ), v = Math.Max( 1, sphere.DivideY.Value );
                    var index = Pick( u * v, sphere.GenerateMethodType.Value ) + u - 1;
                    float latitude = index / u * MathF.PI / v, longitude = index % u * 2 * MathF.PI / u;
                    direction = new( MathF.Sin( latitude ) * MathF.Sin( longitude ), MathF.Cos( latitude ), MathF.Sin( latitude ) * MathF.Cos( longitude ) );
                    direction = Vector3.TransformNormal( direction, Turn( sphere.AX, sphere.AY, sphere.AZ, sphere.RotationOrderType.Value ) );
                    if( OnVertex( sphere.GenerateMethodType.Value ) ) position = direction * CurveEval.Eval( sphere.Radius, t, 1 );
                    speed = CurveEval.EvalWithRandom( sphere.InjectionSpeed, sphere.InjectionSpeedRandom, t, 0, NextUnit(), Rng );
                    break;
                }
                case AvfxEmitterDataCylinderModel cylinder: {
                    int u = Math.Max( 1, cylinder.DivideX.Value ), v = Math.Max( 0, cylinder.DivideY.Value );
                    var index = Pick( u * ( v + 1 ), cylinder.GenerateMethodType.Value );
                    var phase = index % u * 2 * MathF.PI / u;
                    var length = CurveEval.Eval( cylinder.Length, t, 0 );
                    var turn = Turn( cylinder.AX, cylinder.AY, cylinder.AZ, cylinder.RotationOrderType.Value );
                    var around = new Vector3( MathF.Sin( phase ), 0, MathF.Cos( phase ) );
                    var point = around * CurveEval.Eval( cylinder.Radius, t, 1 ) + Vector3.UnitY * ( v == 0 ? 0 : index / u * length / v - length / 2 );
                    var on = OnVertex( cylinder.GenerateMethodType.Value );
                    direction = Vector3.TransformNormal( on || point.LengthSquared() < 1e-8f ? around : Vector3.Normalize( point ), turn );
                    if( on ) position = Vector3.TransformNormal( point, turn );
                    speed = CurveEval.EvalWithRandom( cylinder.InjectionSpeed, cylinder.InjectionSpeedRandom, t, 0, NextUnit(), Rng );
                    break;
                }
                case AvfxEmitterDataModel model: {
                    if( model.ModelIdx.Value < 0 || model.ModelIdx.Value >= main.Models.Count ) break;
                    var points = main.Models[model.ModelIdx.Value].AllEmitVertexes;
                    if( points.Count == 0 ) break;
                    var method = ( int )model.GenerateMethodType.Value;
                    var point = points[Pick( points.Count, model.GenerateMethodType.Value )];
                    var turn = Turn( model.AX, model.AY, model.AZ, model.RotationOrderType.Value );
                    position = Vector3.TransformNormal( point.Position, turn );
                    direction = method % 4 < 2 ? position : Vector3.TransformNormal( point.Normal, turn );
                    direction = direction.LengthSquared() > 1e-10f ? Vector3.Normalize( direction ) : Vector3.UnitY;
                    speed = CurveEval.EvalWithRandom( model.InjectionSpeed, model.InjectionSpeedRandom, t, 0, NextUnit(), Rng );
                    break;
                }
                case AvfxEmitterDataCone cone: {
                    var inner = CurveEval.EvalWithRandom( cone.InnerSize, cone.InnerSizeRandom, t, 0, NextUnit(), Rng );
                    var outer = CurveEval.EvalWithRandom( cone.OuterSize, cone.OuterSizeRandom, t, 0, NextUnit(), Rng );
                    var tilt = ( float )Rng.NextDouble() * MathF.Abs( CurveEval.EvalWithRandom( cone.InjectionAngle, cone.InjectionAngleRandom, t, 0, NextUnit(), Rng ) );
                    var around = ( float )( Rng.NextDouble() * Math.PI * 2 );
                    var turn = Turn( cone.AX, cone.AY, cone.AZ, cone.RotationOrderType.Value );
                    direction = Vector3.TransformNormal( new( MathF.Sin( tilt ) * MathF.Cos( around ), MathF.Sin( tilt ) * MathF.Sin( around ), MathF.Cos( tilt ) ), turn ); // forward
                    position = Vector3.TransformNormal( new Vector3( MathF.Cos( around ), MathF.Sin( around ), 0 ) * ( inner + ( float )Rng.NextDouble() * MathF.Max( 0, outer - inner ) ), turn );
                    speed = CurveEval.EvalWithRandom( cone.InjectionSpeed, cone.InjectionSpeedRandom, t, 0, NextUnit(), Rng );
                    break;
                }
                case AvfxEmitterDataConeModel cone: {
                    // A round cap in front: DivideX points around, DivideY rings out to the angle, at a distance of Radius.
                    int u = Math.Max( 1, cone.DivideX.Value ), v = Math.Max( 1, cone.DivideY.Value );
                    var index = Pick( u * v, cone.GenerateMethodType.Value );
                    var phase = index % u * 2 * MathF.PI / u;
                    var tilt = CurveEval.EvalWithRandom( cone.InjectionAngle, cone.InjectionAngleRandom, t, 0, NextUnit(), Rng ) * ( index / u + 1 ) / v;
                    direction = Vector3.TransformNormal( new( MathF.Sin( tilt ) * MathF.Sin( phase ), MathF.Sin( tilt ) * MathF.Cos( phase ), MathF.Cos( tilt ) ), Turn( cone.AX, cone.AY, cone.AZ, cone.RotationOrderType.Value ) );
                    if( OnVertex( cone.GenerateMethodType.Value ) ) position = direction * CurveEval.EvalWithRandom( cone.Radius, cone.RadiusRandom, t, 0, NextUnit(), Rng );
                    speed = CurveEval.EvalWithRandom( cone.InjectionSpeed, cone.InjectionSpeedRandom, t, 0, NextUnit(), Rng );
                    break;
                }
            }
            link.Position = position;
            link.Velocity = direction * speed;
        }

        private static bool OnVertex( GenerateMethod method ) => ( int )method % 4 >= 2;

        // ===== Particles =====

        private void SpawnParticle( AvfxParticle node, ChildLink link ) {
            if( Particles.Count >= MaxParticles ) { Warning = "Particle limit reached / 粒子数量达到上限"; return; }
            if( SoloHides( node ) ) return;
            var authored = node.Life.Value.IsAssigned() ? node.Life.Value.Value : -1;
            float life = authored, rate = 1;
            if( authored > 0 && node.Life.ValRandom.IsAssigned() && node.Life.ValRandom.Value != 0 ) {
                life = MathF.Max( 1, authored + NextUnit() * node.Life.ValRandom.Value );
                rate = authored / life;
            }
            if( link.Item.OverrideLife.On() ) {
                // A different lifetime plays the same curves faster or slower.
                life = link.Item.OverrideLifeValue.Value + MathF.Round( NextUnit() * Int( link.Item.OverrideLifeRandom ) );
                if( authored > 0 && life > 0 ) rate = authored / life;
            }
            // A loop inside the lifetime repeats for as long as the emitter lives.
            var loopEnd = Int( node.LoopEnd );
            if( loopEnd > Int( node.LoopStart ) && ( authored < 0 || loopEnd <= authored ) ) life = -1;
            Particles.Add( new ParticleState {
                Node = node, Owner = link.Parent, Link = link, Life = life, Rate = rate, Age = link.StartFrame,
                RandomUnits = new Vector3( NextUnit(), NextUnit(), NextUnit() ),
                RandomUnit = NextUnit(),
                Seed = Seed * 7919 + SeedCounter++,
            } );
        }

        /// <summary>Places a particle for its frame. Returns its time on its own clock.</summary>
        private float MoveParticle( ParticleState p ) {
            var node = p.Node;
            var t = p.Free ? p.Age * p.Rate : Wrap( p.Age * p.Rate, Int( node.LoopStart ), Int( node.LoopEnd ) );
            p.GravityVelocity += CurveEval.EvalWithRandom( node.Gravity, node.GravityRandom, t, 0, p.RandomUnit, Rng );
            p.Fall += p.GravityVelocity;
            var velocity = p.Link.Velocity;
            if( velocity != Vector3.Zero ) {
                var turn = new Vector3( CurveEval.EvalWithRandom( node.RotVelX, node.RotVelXRandom, t, 0, p.RandomUnits.X, Rng ),
                    CurveEval.EvalWithRandom( node.RotVelY, node.RotVelYRandom, t, 0, p.RandomUnits.Y, Rng ), CurveEval.EvalWithRandom( node.RotVelZ, node.RotVelZRandom, t, 0, p.RandomUnits.Z, Rng ) );
                if( turn != Vector3.Zero ) velocity = Vector3.TransformNormal( velocity, Euler( turn, RotationOrder.XYZ ) );
                p.Travel += velocity * CurveEval.EvalWithRandom( node.AirResistance, node.AirResistanceRandom, t, 1, p.RandomUnit, Rng );
            }

            var rotation = CurveEval.Eval3( node.Rotation, t, Vector3.Zero, p.RandomUnits, Rng );
            var world = Compose( CurveEval.Eval3( node.Scale, t, Vector3.One, p.RandomUnits, Rng ), rotation, CurveEval.Eval3( node.Position, t, Vector3.Zero, p.RandomUnits, Rng ),
                node.CoordComputeOrderType.Value, node.RotationOrderType.Value ) * Carrier( p.Link, p.Travel );
            world.M42 += p.Fall;
            p.World = world;
            p.Velocity = Vector3.TransformNormal( velocity, p.Owner.World );
            p.Position = world.Translation;
            p.Scale3 = Lengths( world );
            p.Size = new Vector2( p.Scale3.X, p.Scale3.Y );
            p.Facing = Matrix4x4.CreateScale( p.Scale3 ) * Euler( rotation, node.RotationOrderType.Value );
            var basis = Matrix4x4.CreateScale( 1 / MathF.Max( p.Scale3.X, 1e-6f ), 1 / MathF.Max( p.Scale3.Y, 1e-6f ), 1 / MathF.Max( p.Scale3.Z, 1e-6f ) ) * ( world with { M41 = 0, M42 = 0, M43 = 0 } );
            if( basis.GetDeterminant() < 0 ) basis = Matrix4x4.CreateScale( -1, 1, 1 ) * basis; // mirrored
            p.Orientation = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( basis ) );
            return t;
        }
    }
}
