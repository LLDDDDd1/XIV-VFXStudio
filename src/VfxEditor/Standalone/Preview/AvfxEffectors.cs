using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>A light an effect casts on characters. Range 0: a directional light, with its direction in Position.</summary>
    public readonly record struct EffectLight( Vector3 Position, float Range, Vector3 Color, PointLightAttenuation Falloff );

    public readonly record struct EffectBlur( Vector3 Center, float Length, float Strength, float Inner, float Outer );

    /// <summary>What emitters do beyond particles: lights, radial blur and camera shake, each for as long as its emitter runs.</summary>
    public sealed partial class AvfxRuntime {
        private IEnumerable<(EmitterState Emitter, AvfxEffector Node)> Running => Emitters
            .Where( e => !e.Ended && e.Age > 0 && e.Node.EffectorIdx.Value >= 0 && e.Node.EffectorIdx.Value < File.Main.Effectors.Count )
            .Select( e => (e, File.Main.Effectors[e.Node.EffectorIdx.Value]) ).Concat( Direct() );

        private IEnumerable<(EmitterState Emitter, AvfxData Data, float Time)> Effectors => Running
            .Select( x => (x.Emitter, x.Node.GetData(), Wrap( x.Emitter.Age - 1, Int( x.Node.LoopPointStart ), Int( x.Node.LoopPointEnd ) )) );

        private static bool HasDirect( AvfxMain main, AvfxTimelineItem item ) => item.EffectorIdx.IsAssigned() && item.EffectorIdx.Value >= 0 && item.EffectorIdx.Value < main.Effectors.Count;

        /// <summary>Effectors a timeline starts itself, without an emitter, as the game's scenery does with its lights.</summary>
        private IEnumerable<(EmitterState, AvfxEffector)> Direct() {
            foreach( var timeline in Timelines.Where( t => !t.Done && t.Age > 0 ) ) foreach( var item in timeline.Node.Items ) {
                if( item.Enabled.IsAssigned() && item.Enabled.Value == false || !HasDirect( File.Main, item ) ) continue;
                var age = timeline.Age - item.StartTime.Value;
                if( age <= 0 || item.EndTime.Value >= 0 && timeline.Age > item.EndTime.Value ) continue;
                var binder = item.BinderIdx.IsAssigned() && item.BinderIdx.Value >= 0 && item.BinderIdx.Value < File.Main.Binders.Count ? File.Main.Binders[item.BinderIdx.Value] : timeline.Binder;
                var world = FrameFor( binder, age );
                yield return (new EmitterState { Binder = binder, Age = age, Bound = world, World = world, Color = RevisedColor( File.Main ) }, File.Main.Effectors[item.EffectorIdx.Value]);
            }
        }

        /// <summary>The space of what hangs on a binder.</summary>
        public Matrix4x4 FrameFor( AvfxBinder binder, float age ) {
            var (origin, facing) = Scene.Evaluate( binder, age );
            return Revised( File.Main ) * Matrix4x4.CreateScale( Scene.BinderScale( binder ) ) * Matrix4x4.CreateFromQuaternion( facing ) * Matrix4x4.CreateTranslation( origin );
        }

        /// <summary>Where the effect's lights are, and the space their own position is measured in.</summary>
        public IEnumerable<(AvfxEffector Node, Vector3 Position, Matrix4x4 Frame)> LightPlaces() {
            foreach( var (e, node) in Running ) if( node.GetData() is AvfxEffectorDataPointLight light )
                yield return (node, Vector3.Transform( CurveEval.Eval3( light.Position, Wrap( e.Age - 1, Int( node.LoopPointStart ), Int( node.LoopPointEnd ) ), Vector3.Zero, e.Units, new Random( ( int )e.Age ) ), e.World ), e.World);
        }

        public IEnumerable<EffectLight> Lights() {
            foreach( var (e, data, t) in Effectors ) {
                if( data is AvfxEffectorDataPointLight point ) {
                    var color = EvalColor( point.Color, t ) * e.Color;
                    var range = CurveEval.Eval( point.DistanceScale, t, 1 );
                    if( range > 0 ) yield return new( Vector3.Transform( CurveEval.Eval3( point.Position, t, Vector3.Zero, e.Units, new Random( ( int )e.Age ) ), e.World ), range, new Vector3( color.X, color.Y, color.Z ) * color.W, point.PointLightAttenuationType.Value );
                }
                else if( data is AvfxEffectorDataDirectionalLight sun ) {
                    var color = EvalColor( sun.Color, t ) * CurveEval.Eval( sun.Power, t, 1 );
                    var from = Vector3.TransformNormal( Vector3.TransformNormal( Vector3.UnitZ, Euler( CurveEval.Eval3( sun.Rotation, t, Vector3.Zero, e.Units, new Random( ( int )e.Age ) ), RotationOrder.XYZ ) ), e.World );
                    if( from.LengthSquared() > 1e-8f ) yield return new( Vector3.Normalize( from ), 0, new Vector3( color.X, color.Y, color.Z ) * color.W, default );
                }
            }
        }

        public IEnumerable<EffectBlur> Blurs( Vector3 eye ) {
            foreach( var (e, data, t) in Effectors ) {
                if( data is not AvfxEffectorDataRadialBlur blur ) continue;
                float near = blur.FadeStartDistance.Value, far = blur.FadeEndDistance.Value, away = Vector3.Distance( eye, e.Position );
                var fade = far > near ? Math.Clamp( ( far - away ) / ( far - near ), 0, 1 ) : 1;
                yield return new( e.Position, CurveEval.Eval( blur.Length, t, 0 ), CurveEval.Eval( blur.Strength, t, 1 ) * fade, CurveEval.Eval( blur.InnerRadius, t, 0 ), CurveEval.Eval( blur.OuterRadius, t, 1 ) );
            }
        }

        /// <summary>How the effect moves a camera at a place: full strength inside the inner radius, none beyond the outer.</summary>
        public Matrix4x4 Shake( Vector3 eye ) {
            var result = Matrix4x4.Identity;
            foreach( var (e, data, t) in Effectors ) {
                if( data is not AvfxEffectorDataCameraQuake quake ) continue;
                float near = CurveEval.Eval( quake.RadiusIn, t, 0 ), far = CurveEval.Eval( quake.RadiusOut, t, 0 ), away = Vector3.Distance( eye, e.Position );
                var strength = CurveEval.Eval( quake.Attenuation, t, 1 ) * ( away <= near ? 1 : far > near ? Math.Clamp( ( far - away ) / ( far - near ), 0, 1 ) : 0 );
                result *= Euler( CurveEval.Eval3( quake.Rotation, t, Vector3.Zero, e.Units, new Random( ( int )e.Age ) ) * strength, RotationOrder.XYZ )
                    * Matrix4x4.CreateTranslation( CurveEval.Eval3( quake.Position, t, Vector3.Zero, e.Units, new Random( ( int )e.Age ) ) * strength );
            }
            return result;
        }
    }
}
