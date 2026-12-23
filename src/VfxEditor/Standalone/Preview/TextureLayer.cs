using System;
using System.Numerics;
using VfxEditor.AvfxFormat;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Preview {
    /// <summary>One of a particle's four texture layers (TC1-TC4): what it samples, how it combines, where it wraps.</summary>
    public readonly record struct TextureLayer( bool On, int Texture, bool ScreenCopy, bool ColorToAlpha, int Color, int Alpha, int WrapU, int WrapV );

    /// <summary>A layer's animated UV set: scale about the centre, rotate, then scroll.</summary>
    public struct UvTransform {
        public Vector2 Scale, Scroll;
        public float Rotation, Cos, Sin;
        public bool ByPixel, IsIdentity; // starts from the place on screen instead of the mesh's coordinates
        public static readonly UvTransform Identity = new() { Scale = Vector2.One, Cos = 1, Sin = 0, IsIdentity = true };

        /// <summary>Takes coordinates relative to the texture centre (as AVFX models store them).</summary>
        public readonly Vector2 Apply( Vector2 centred ) {
            if( IsIdentity ) return new Vector2( centred.X + 0.5f, centred.Y + 0.5f );
            return new Vector2( Scale.X * ( Cos * centred.X - Sin * centred.Y ) + Scroll.X + 0.5f, Scale.Y * ( Sin * centred.X + Cos * centred.Y ) + Scroll.Y + 0.5f );
        }
    }

    public static class TextureLayers {
        /// <summary>Fills a particle's layers and UV transforms for frame t.</summary>
        public static void Evaluate( AvfxParticle node, ParticleState p, float t, Random rng ) {
            var tc1 = node.TC1;
            p.Layers[0] = default;
            if( tc1.IsAssigned() && tc1.Enabled.On() ) {
                var index = tc1.TextureIdx.IsAssigned() ? tc1.TextureIdx.Value : -1;
                var list = tc1.MaskTextureIdx.GetItems();
                if( index < 0 && list.Count > 0 ) {
                    // Without a fixed texture, a curve picks from the list.
                    var pick = ( int )CurveEval.EvalWithRandom( tc1.TexN, tc1.TexNRandom, t, 0, p.RandomUnit, rng );
                    index = list[( pick % list.Count + list.Count ) % list.Count];
                }
                p.Layers[0] = new( true, index, tc1.UseScreenCopy.On(), tc1.ColorToAlpha.On(), ( int )tc1.TextureCalculateColor.Value, ( int )tc1.TextureCalculateAlpha.Value, ( int )tc1.TextureBorderU.Value, ( int )tc1.TextureBorderV.Value );
                p.UvSets[0] = Uv( node, p, tc1.UvSetIdx, t, rng, out p.UvIndex[0] );
            }
            var allowExtra = p.Kind is not (ParticleType.Powder or ParticleType.Windmill);
            EvalExtraLayer( node, p, node.TC2, 1, allowExtra, t, rng );
            EvalExtraLayer( node, p, node.TC3, 2, allowExtra, t, rng );
            EvalExtraLayer( node, p, node.TC4, 3, allowExtra, t, rng );

            var td = node.TD;
            p.Distortion = default;
            p.DistortPower = 0;
            if( allowExtra && td.IsAssigned() && td.Enabled.On() && td.TextureIdx.IsAssigned() && td.TextureIdx.Value >= 0 ) {
                p.Distortion = new( true, td.TextureIdx.Value, false, false, 0, 0, ( int )td.TextureBorderU.Value, ( int )td.TextureBorderV.Value );
                p.DistortPower = CurveEval.Eval( td.DPow, t, 0 );
                p.UvSets[4] = Uv( node, p, td.UvSetIdx, t, rng, out p.UvIndex[4] );
                // The switches name UV sets; layers follow the set they read.
                bool s0 = td.TargetUv1.On(), s1 = td.TargetUv2.On(), s2 = td.TargetUv3.On(), s3 = td.TargetUv4.On();
                static float Pick( int idx, bool b0, bool b1, bool b2, bool b3 ) => ( idx switch { 0 => b0, 1 => b1, 2 => b2, _ => b3 } ) ? 1f : 0f;
                p.Distorted = new( Pick( p.UvIndex[0], s0, s1, s2, s3 ), Pick( p.UvIndex[1], s0, s1, s2, s3 ), Pick( p.UvIndex[2], s0, s1, s2, s3 ), Pick( p.UvIndex[3], s0, s1, s2, s3 ) );
            }
            var tn = node.TN;
            p.Normal = default;
            if( p.Kind is ParticleType.Model or ParticleType.LightModel && tn.IsAssigned() && tn.Enabled.On() && tn.TextureIdx.Value >= 0 ) {
                p.Normal = new( true, tn.TextureIdx.Value, false, false, 0, 0, ( int )tn.TextureBorderU.Value, ( int )tn.TextureBorderV.Value );
                p.NormalPower = CurveEval.Eval( tn.NPow, t, 1 );
                p.UvSets[5] = Uv( node, p, tn.UvSetIdx, t, rng, out p.UvIndex[5] );
            }
            var tr = node.TR;
            p.Reflection = default;
            if( p.Kind is ParticleType.Model or ParticleType.LightModel && tr.IsAssigned() && tr.Enabled.On() && tr.TextureIdx.Value >= 0 && !tr.UseScreenCopy.On() ) {
                p.Reflection = new( true, tr.TextureIdx.Value, false, false, ( int )tr.TextureCalculateColorType.Value, 0, 0, 0 );
                p.ReflectionRate = CurveEval.Eval( tr.Rate, t, 1 );
            }
            var tp = node.TP;
            p.Palette = default;
            if( tp.IsAssigned() && tp.Enabled.On() && tp.TextureIdx.Value >= 0 ) {
                p.Palette = new( true, tp.TextureIdx.Value, false, false, 0, 0, ( int )tp.TextureBorder.Value, 0 );
                p.PaletteOffset = CurveEval.EvalWithRandom( tp.Offset, tp.OffsetRandom, t, 0, p.RandomUnit, rng );
            }
            p.PixelUv = false;
            p.HasScreenCopy = false;
            for( var n = 0; n < 4; n++ ) {
                var layer = p.Layers[n];
                if( layer.On ) {
                    p.PixelUv |= p.UvSets[n].ByPixel;
                    p.HasScreenCopy |= layer.ScreenCopy;
                }
            }
            p.PixelUv |= p.Distortion.On && p.UvSets[4].ByPixel || p.Normal.On && p.UvSets[5].ByPixel;
            var main = node.File.Main;
            p.SoftRange = node.IsSoftParticle.On() && main.SoftParticleFadeRange.IsAssigned() ? main.SoftParticleFadeRange.Value : 0;
        }

        private static void EvalExtraLayer( AvfxParticle node, ParticleState p, AvfxParticleTextureColor2 tc, int slot, bool allowExtra, float t, Random rng ) {
            p.Layers[slot] = default;
            if( allowExtra && tc.IsAssigned() && tc.Enabled.On() ) {
                p.Layers[slot] = new( true, tc.TextureIdx.IsAssigned() ? tc.TextureIdx.Value : -1, tc.UseScreenCopy.On(), tc.ColorToAlpha.On(), ( int )tc.TextureCalculateColor.Value, ( int )tc.TextureCalculateAlpha.Value, ( int )tc.TextureBorderU.Value, ( int )tc.TextureBorderV.Value );
                p.UvSets[slot] = Uv( node, p, tc.UvSetIdx, t, rng, out p.UvIndex[slot] );
            }
        }

        private static UvTransform Uv( AvfxParticle node, ParticleState p, AvfxInt set, float t, Random rng, out int index ) {
            index = set.IsAssigned() ? Math.Clamp( set.Value, 0, 3 ) : 0;
            if( index >= node.UvSets.Count || p.Kind is ParticleType.Powder or ParticleType.Windmill ) return UvTransform.Identity; // powder has no UV sets
            var uv = node.UvSets[index];
            var scale = CurveEval.Eval2( uv.Scale, t, CurveEval.Has( uv.Scale.X ) || CurveEval.Has( uv.Scale.Y ) ? Vector2.Zero : Vector2.One ) + CurveEval.Random2( uv.Scale, t, p.Seed, index * 2 );
            var scroll = CurveEval.Eval2( uv.Scroll, t, Vector2.Zero ) + CurveEval.Random2( uv.Scroll, t, p.Seed, index * 2 + 1 );
            var rot = CurveEval.EvalWithRandom( uv.Rot, uv.RotRandom, t, 0, p.RandomUnit, rng );
            var isId = scale == Vector2.One && scroll == Vector2.Zero && rot == 0;
            return new UvTransform {
                ByPixel = uv.CalculateUVType.IsAssigned() && uv.CalculateUVType.Value == TextureCalculateUV.ByPixelPosition,
                Scale = scale,
                Scroll = scroll,
                Rotation = rot,
                Cos = isId ? 1f : MathF.Cos( rot ),
                Sin = isId ? 0f : MathF.Sin( rot ),
                IsIdentity = isId,
            };
        }

        /// <summary>
        /// Colour a Model particle takes on by facing angle: Begin where the surface faces the axis edge-on, End where it
        /// points along it. The axis is the view direction, or the particle's own.
        /// </summary>
        public static void Fresnel( AvfxParticleDataModel model, ParticleState p, float t, Random rng, Func<AvfxCurveColor, float, Vector4> color ) {
            p.Fresnel = model.FresnelType.IsAssigned() ? model.FresnelType.Value : FresnelType.None;
            if( p.Fresnel == FresnelType.None ) return;
            p.FresnelPower = CurveEval.Eval( model.FresnelCurve, t, 1 );
            p.ColorBegin = color( model.ColorBegin, t );
            p.ColorEnd = color( model.ColorEnd, t );
            if( p.Fresnel == FresnelType.Camera ) return;
            var r = CurveEval.Eval3( model.FresnelRotation, t, Vector3.Zero, Vector3.Zero, rng );
            float sx = MathF.Sin( r.X ), cx = MathF.Cos( r.X ), sy = MathF.Sin( r.Y ), cy = MathF.Cos( r.Y ), sz = MathF.Sin( r.Z ), cz = MathF.Cos( r.Z );
            var local = p.Fresnel == FresnelType.AnyAxisWithWorldRotation;
            var (a, b, c) = local ? (-cx * sy, sx, -cx * cy) : (-sx * sy, -cx, -sx * cy);
            var axis = new Vector3( a * cz - b * sz, a * sz + b * cz, c );
            p.FresnelAxis = Vector3.Normalize( local ? Vector3.Transform( axis, p.Orientation ) : axis );
        }
    }
}
