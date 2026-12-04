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
        private IEnumerable<(EmitterState Emitter, AvfxData Data, float Time)> Effectors => Emitters
            .Where( e => !e.Ended && e.Age > 0 && e.Node.EffectorIdx.Value >= 0 && e.Node.EffectorIdx.Value < File.Main.Effectors.Count )
            .Select( e => (e, File.Main.Effectors[e.Node.EffectorIdx.Value]) )
            .Select( x => (x.e, x.Item2.GetData(), Wrap( x.e.Age - 1, Int( x.Item2.LoopPointStart ), Int( x.Item2.LoopPointEnd ) )) );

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
