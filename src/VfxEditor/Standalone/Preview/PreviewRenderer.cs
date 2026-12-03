using SharpDX;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using VfxEditor.Formats.TextureFormat.Textures;
using static VfxEditor.AvfxFormat.Enums;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;
using NMatrix = System.Numerics.Matrix4x4;

namespace VfxEditor.Standalone.Preview {
    /// <summary>Orbit camera, Y up, right-handed (System.Numerics conventions).</summary>
    public sealed class OrbitCamera {
        // Default: side view framing both the caster (origin) and the target (6 m ahead).
        public NVector3 Target = new( 0, 1, 2.5f );
        public float Yaw = 1.1f;
        public float Pitch = 0.3f;
        public float Distance = 10f;

        public void Reset() {
            Target = new( 0, 1, 2.5f );
            Yaw = 1.1f;
            Pitch = 0.3f;
            Distance = 10f;
        }
        public float Fov = MathF.PI / 4;

        public NVector3 Eye => Target + new NVector3( MathF.Cos( Pitch ) * MathF.Sin( Yaw ), MathF.Sin( Pitch ), MathF.Cos( Pitch ) * MathF.Cos( Yaw ) ) * Distance;
        public NMatrix View => NMatrix.CreateLookAt( Eye, Target, NVector3.UnitY );
        public NMatrix Projection( float aspect ) => NMatrix.CreatePerspectiveFieldOfView( Fov, aspect, 0.05f, 1000f );

        public void Orbit( float dx, float dy ) {
            Yaw -= dx * 0.008f;
            Pitch = Math.Clamp( Pitch + dy * 0.008f, -1.5f, 1.5f );
        }

        public void Pan( float dx, float dy ) {
            var view = View;
            var right = new NVector3( view.M11, view.M21, view.M31 );
            var up = new NVector3( view.M12, view.M22, view.M32 );
            var scale = Distance * 0.0015f;
            Target += ( -right * dx + up * dy ) * scale;
        }

        public void Zoom( float wheel ) => Distance = Math.Clamp( Distance * MathF.Pow( 0.88f, wheel ), 0.2f, 300f );
    }

    /// <summary>
    /// Offscreen D3D11 renderer for the AVFX preview: ground grid plus camera-facing particle quads, batched by
    /// texture and draw mode. Output is a shader resource view usable as an ImGui texture id.
    /// </summary>
    public sealed class PreviewRenderer : IDisposable {
        /// <summary>Texture coordinates for the four layers.</summary>
        [StructLayout( LayoutKind.Sequential )]
        private struct Uvs {
            public NVector2 A, B, C, D;
            public NVector2 this[int i] { set { if( i == 0 ) A = value; else if( i == 1 ) B = value; else if( i == 2 ) C = value; else D = value; } }
        }

        [StructLayout( LayoutKind.Sequential )]
        private struct Vertex {
            public NVector3 Position;
            public Uvs Uv;
            public NVector4 Color;
            public Vertex( NVector3 p, Uvs uv, NVector4 c ) { Position = p; Uv = uv; Color = c; }
        }

        [StructLayout( LayoutKind.Sequential )]
        private struct Constants {
            public NMatrix ViewProjection;
            public NVector4 Flags; // x: soft round sprite, y: premultiply alpha (screen), z: fade to white by alpha (multiply)
            public NVector4 Layer1, Layer2, Layer3, Layer4; // x: on, y: colour mode, z: alpha mode, w: colour to alpha
        }

        // Layer arithmetic as in the game's apricot pixel shaders. The first layer only has switches: colour / alpha mode 0
        // leaves that part of the texture out, anything else multiplies it in. The others combine with the layers before.
        // "Colour to alpha" turns the texture's brightness into alpha and drops its colour. Colours may exceed 1.
        private const string Shader = @"
cbuffer C : register(b0) { row_major float4x4 ViewProj; float4 Flags; float4 L[4]; };
struct VSIn { float3 pos : POSITION; float4 uv : TEXCOORD0; float4 uv2 : TEXCOORD1; float4 col : COLOR0; };
struct PSIn { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float4 uv2 : TEXCOORD1; float4 col : COLOR0; };
Texture2D T0 : register(t0); Texture2D T1 : register(t1); Texture2D T2 : register(t2); Texture2D T3 : register(t3);
SamplerState S0 : register(s0); SamplerState S1 : register(s1); SamplerState S2 : register(s2); SamplerState S3 : register(s3);
PSIn VS(VSIn i) { PSIn o; o.pos = mul(float4(i.pos, 1), ViewProj); o.uv = i.uv; o.uv2 = i.uv2; o.col = i.col; return o; }
float Lum(float3 c) { return dot(c, float3(0.298912, 0.586611, 0.114478)); }
float4 Combine(float4 a, float4 t, float4 l) {
    int cc = (int)l.y; int ac = (int)l.z;
    if (l.w > 0.5) { t.a = Lum(t.rgb); cc = 5; }
    float3 rgb = cc == 0 ? a.rgb * t.rgb : cc == 1 ? a.rgb + t.rgb : cc == 2 ? a.rgb - t.rgb : cc == 3 ? max(a.rgb, t.rgb) : cc == 4 ? min(a.rgb, t.rgb) : a.rgb;
    float alpha = ac == 0 ? a.a * t.a : ac == 1 ? max(a.a, t.a) : ac == 2 ? min(a.a, t.a) : a.a;
    return float4(rgb, alpha);
}
float4 PS(PSIn i) : SV_TARGET {
    float4 a = 1;
    if (L[0].x > 0.5) {
        a = T0.Sample(S0, i.uv.xy);
        if (L[0].w > 0.5) a = float4(1, 1, 1, Lum(a.rgb));
        if (L[0].y < 0.5) a.rgb = 1;
        if (L[0].z < 0.5) a.a = 1;
    }
    if (L[1].x > 0.5) a = Combine(a, T1.Sample(S1, i.uv.zw), L[1]);
    if (L[2].x > 0.5) a = Combine(a, T2.Sample(S2, i.uv2.xy), L[2]);
    if (L[3].x > 0.5) a = Combine(a, T3.Sample(S3, i.uv2.zw), L[3]);
    float4 c = max(a * i.col, 0);
    c.a = min(c.a, 1);
    if (Flags.x > 0.5) { float2 d = i.uv.xy * 2 - 1; c.a *= saturate(1 - dot(d, d)); }
    if (c.a < 1.0 / 255) discard;
    if (Flags.y > 0.5) c.rgb *= c.a;
    if (Flags.z > 0.5) c.rgb = lerp(float3(1, 1, 1), c.rgb, c.a);
    return c;
}";

        // Characters: the mesh follows its bones on the GPU, lit by a fixed light in actor space.
        private const string CharacterShader = @"
cbuffer C : register(b0) { row_major float4x4 ViewProj; };
struct Bone { row_major float4x4 m; };
StructuredBuffer<Bone> Bones : register(t0);
struct VSIn { float3 pos : POSITION; float3 normal : NORMAL; uint4 b0 : BLENDINDICES0; uint4 b1 : BLENDINDICES1; float4 w0 : BLENDWEIGHT0; float4 w1 : BLENDWEIGHT1; };
struct PSIn { float4 pos : SV_POSITION; float shade : COLOR0; };
PSIn VS(VSIn i) {
    float4x4 m = 0;
    [unroll] for (int k = 0; k < 4; k++) m += Bones[i.b0[k]].m * i.w0[k] + Bones[i.b1[k]].m * i.w1[k];
    float4 p = mul(float4(i.pos, 1), m);
    float3 n = normalize(mul(i.normal, (float3x3)m) + 1e-6);
    PSIn o;
    o.pos = mul(float4(p.xyz, 1), ViewProj);
    o.shade = 0.35 + 0.65 * max(0, dot(n, normalize(float3(0.4, 0.8, 0.45))));
    return o;
}
float4 PS(PSIn i) : SV_TARGET { return float4(float3(0.74, 0.76, 0.80) * i.shade, 1); }";

        [StructLayout( LayoutKind.Sequential )]
        private unsafe struct SkinVertex {
            public NVector3 Position, Normal;
            public fixed ushort Bones[8];
            public fixed byte Weights[8];
        }

        // Final pass: colours up to 0.7 as they are, brighter ones compressed towards 1 so overlapping glows keep their hue.
        private const string ResolveShader = @"
Texture2D Scene : register(t0);
float4 VS(uint id : SV_VertexID) : SV_POSITION { return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, 0, 1); }
float4 PS(float4 pos : SV_POSITION) : SV_TARGET {
    float3 c = max(Scene.Load(int3(pos.xy, 0)).rgb, 0);
    float3 over = max(c - 0.7, 0) / 0.3;
    return float4(min(c, 0.7) + 0.3 * over / (1 + over), 1);
}";

        public readonly Device Device;
        private readonly DeviceContext Ctx;
        private readonly VertexShader Vs;
        private readonly PixelShader Ps;
        private readonly InputLayout Layout;
        private readonly Buffer ConstantBuffer;
        private Buffer VertexBuffer;
        private int VertexCapacity;
        private readonly SamplerState[] Samplers = new SamplerState[9]; // by U, V border type: wrap, clamp, mirror
        private readonly VertexShader CharacterVs;
        private readonly PixelShader CharacterPs;
        private readonly InputLayout CharacterLayout;
        private Buffer BoneBuffer;
        private ShaderResourceView BoneView;
        private readonly VertexShader ResolveVs;
        private readonly PixelShader ResolvePs;
        private readonly RasterizerState Raster;
        private readonly DepthStencilState DepthReadWrite, DepthRead, DepthOff;
        private readonly Dictionary<DrawMode, BlendState> Blends = [];
        private readonly BlendState Opaque;

        // Drawn in floating point (glows exceed 1), then resolved into ColorTexture.
        private Texture2D HdrTexture;
        private RenderTargetView HdrView;
        private ShaderResourceView HdrSrv;
        private Texture2D ColorTexture, DepthTexture;
        private RenderTargetView ColorView;
        private ShaderResourceView ColorSrv;
        private DepthStencilView DepthView;
        public int Width { get; private set; }
        public int Height { get; private set; }
        public nint Output => ColorSrv?.NativePointer ?? 0;
        public Texture2D OutputTexture => ColorTexture;
        public System.Numerics.Vector4 Background = new( 0.11f, 0.115f, 0.13f, 1f );
        public bool ShowGrid = true;
        public bool ShowCharacters = true;
        public bool ShowBindPoints = false;
        public int DrawnParticles { get; private set; }

        private readonly List<Vertex> Vertices = [];

        public PreviewRenderer( Device device ) {
            Device = device;
            Ctx = device.ImmediateContext;

            using var vsCode = ShaderBytecode.Compile( Shader, "VS", "vs_5_0" );
            using var psCode = ShaderBytecode.Compile( Shader, "PS", "ps_5_0" );
            Vs = new VertexShader( device, vsCode );
            Ps = new PixelShader( device, psCode );
            Layout = new InputLayout( device, ShaderSignature.GetInputSignature( vsCode ), [
                new InputElement( "POSITION", 0, Format.R32G32B32_Float, 0, 0 ),
                new InputElement( "TEXCOORD", 0, Format.R32G32B32A32_Float, 12, 0 ),
                new InputElement( "TEXCOORD", 1, Format.R32G32B32A32_Float, 28, 0 ),
                new InputElement( "COLOR", 0, Format.R32G32B32A32_Float, 44, 0 ),
            ] );
            ConstantBuffer = new Buffer( device, Utilities.SizeOf<Constants>(), ResourceUsage.Default, BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0 );
            var borders = new[] { TextureAddressMode.Wrap, TextureAddressMode.Clamp, TextureAddressMode.Mirror };
            for( var i = 0; i < Samplers.Length; i++ ) Samplers[i] = new SamplerState( device, new SamplerStateDescription {
                Filter = Filter.MinMagMipLinear,
                AddressU = borders[i / 3],
                AddressV = borders[i % 3],
                AddressW = TextureAddressMode.Wrap,
                MaximumLod = float.MaxValue,
            } );
            using var characterVs = ShaderBytecode.Compile( CharacterShader, "VS", "vs_5_0" );
            using var characterPs = ShaderBytecode.Compile( CharacterShader, "PS", "ps_5_0" );
            CharacterVs = new VertexShader( device, characterVs );
            CharacterPs = new PixelShader( device, characterPs );
            CharacterLayout = new InputLayout( device, ShaderSignature.GetInputSignature( characterVs ), [
                new InputElement( "POSITION", 0, Format.R32G32B32_Float, 0, 0 ),
                new InputElement( "NORMAL", 0, Format.R32G32B32_Float, 12, 0 ),
                new InputElement( "BLENDINDICES", 0, Format.R16G16B16A16_UInt, 24, 0 ),
                new InputElement( "BLENDINDICES", 1, Format.R16G16B16A16_UInt, 32, 0 ),
                new InputElement( "BLENDWEIGHT", 0, Format.R8G8B8A8_UNorm, 40, 0 ),
                new InputElement( "BLENDWEIGHT", 1, Format.R8G8B8A8_UNorm, 44, 0 ),
            ] );
            using var resolveVs = ShaderBytecode.Compile( ResolveShader, "VS", "vs_5_0" );
            using var resolvePs = ShaderBytecode.Compile( ResolveShader, "PS", "ps_5_0" );
            ResolveVs = new VertexShader( device, resolveVs );
            ResolvePs = new PixelShader( device, resolvePs );
            Raster = new RasterizerState( device, new RasterizerStateDescription { CullMode = CullMode.None, FillMode = FillMode.Solid, IsDepthClipEnabled = true } );
            DepthReadWrite = new DepthStencilState( device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.All, DepthComparison = Comparison.LessEqual } );
            DepthRead = new DepthStencilState( device, new DepthStencilStateDescription { IsDepthEnabled = true, DepthWriteMask = DepthWriteMask.Zero, DepthComparison = Comparison.LessEqual } );
            DepthOff = new DepthStencilState( device, new DepthStencilStateDescription { IsDepthEnabled = false, DepthWriteMask = DepthWriteMask.Zero } );

            Opaque = MakeBlend( BlendOption.One, BlendOption.Zero, BlendOperation.Add );
            var alpha = MakeBlend( BlendOption.SourceAlpha, BlendOption.InverseSourceAlpha, BlendOperation.Add );
            var add = MakeBlend( BlendOption.SourceAlpha, BlendOption.One, BlendOperation.Add );
            var sub = MakeBlend( BlendOption.SourceAlpha, BlendOption.One, BlendOperation.ReverseSubtract );
            var mul = MakeBlend( BlendOption.Zero, BlendOption.SourceColor, BlendOperation.Add );
            Blends[DrawMode.Blend] = alpha;
            Blends[DrawMode.Opacity] = Opaque;
            Blends[DrawMode.Add] = add;
            Blends[DrawMode.Unknown_Add_10] = add;
            Blends[DrawMode.Subtract] = sub;
            Blends[DrawMode.Unknown_Subtract_11] = sub;
            Blends[DrawMode.Multiply] = mul;
            Blends[DrawMode.Unknown_Multiply_9] = mul;
            Blends[DrawMode.Screen] = MakeBlend( BlendOption.One, BlendOption.InverseSourceColor, BlendOperation.Add );
            Blends[DrawMode.Unknown_Screen_12] = Blends[DrawMode.Screen];
            Blends[DrawMode.Reverse] = MakeBlend( BlendOption.InverseDestinationColor, BlendOption.Zero, BlendOperation.Add );
            Blends[DrawMode.Min] = MakeBlend( BlendOption.One, BlendOption.One, BlendOperation.Minimum );
            Blends[DrawMode.Max] = MakeBlend( BlendOption.One, BlendOption.One, BlendOperation.Maximum );
        }

        private BlendState MakeBlend( BlendOption src, BlendOption dst, BlendOperation op ) {
            var desc = new BlendStateDescription();
            desc.RenderTarget[0] = new RenderTargetBlendDescription {
                IsBlendEnabled = true,
                SourceBlend = src,
                DestinationBlend = dst,
                BlendOperation = op,
                SourceAlphaBlend = BlendOption.One,
                DestinationAlphaBlend = BlendOption.InverseSourceAlpha,
                AlphaBlendOperation = BlendOperation.Add,
                RenderTargetWriteMask = ColorWriteMaskFlags.All,
            };
            return new BlendState( Device, desc );
        }

        public void Resize( int width, int height ) {
            width = Math.Max( 16, width );
            height = Math.Max( 16, height );
            if( width == Width && height == Height && ColorTexture != null ) return;
            Width = width;
            Height = height;
            HdrSrv?.Dispose(); HdrView?.Dispose(); HdrTexture?.Dispose(); ColorSrv?.Dispose(); ColorView?.Dispose(); ColorTexture?.Dispose(); DepthView?.Dispose(); DepthTexture?.Dispose();
            ColorTexture = new Texture2D( Device, new Texture2DDescription {
                Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = Format.R8G8B8A8_UNorm,
                SampleDescription = new SampleDescription( 1, 0 ), Usage = ResourceUsage.Default,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            } );
            HdrTexture = new Texture2D( Device, ColorTexture.Description with { Format = Format.R16G16B16A16_Float } );
            HdrView = new RenderTargetView( Device, HdrTexture );
            HdrSrv = new ShaderResourceView( Device, HdrTexture );
            ColorView = new RenderTargetView( Device, ColorTexture );
            ColorSrv = new ShaderResourceView( Device, ColorTexture );
            DepthTexture = new Texture2D( Device, new Texture2DDescription {
                Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = Format.D24_UNorm_S8_UInt,
                SampleDescription = new SampleDescription( 1, 0 ), Usage = ResourceUsage.Default, BindFlags = BindFlags.DepthStencil,
            } );
            DepthView = new DepthStencilView( Device, DepthTexture );
        }

        public void Render( AvfxRuntime runtime, OrbitCamera camera ) => Render( runtime == null ? [] : [runtime], runtime?.Scene, camera );

        /// <summary>Renders several effects (a whole skill) in one scene.</summary>
        public void Render( IReadOnlyList<AvfxRuntime> runtimes, PreviewScene scene, OrbitCamera camera ) {
            if( ColorTexture == null ) Resize( 640, 480 );
            var view = camera.View;
            var viewProj = view * camera.Projection( Width / ( float )Height );

            Ctx.OutputMerger.SetRenderTargets( DepthView, HdrView );
            Ctx.Rasterizer.SetViewport( 0, 0, Width, Height );
            Ctx.ClearRenderTargetView( HdrView, new SharpDX.Mathematics.Interop.RawColor4( Background.X, Background.Y, Background.Z, Background.W ) );
            Ctx.ClearDepthStencilView( DepthView, DepthStencilClearFlags.Depth, 1, 0 );
            Ctx.InputAssembler.InputLayout = Layout;
            Ctx.VertexShader.Set( Vs );
            Ctx.VertexShader.SetConstantBuffer( 0, ConstantBuffer );
            Ctx.PixelShader.Set( Ps );
            Ctx.PixelShader.SetConstantBuffer( 0, ConstantBuffer );
            Ctx.Rasterizer.State = Raster;

            scene?.Refresh();
            if( ShowGrid ) DrawGrid( viewProj );
            if( ShowCharacters && scene != null ) DrawCharacters( viewProj, scene );
            Skipped.Clear();
            DrawnParticles = 0;
            foreach( var runtime in runtimes ) DrawnParticles += DrawParticles( runtime, camera, viewProj );

            Ctx.OutputMerger.SetRenderTargets( ColorView );
            Ctx.OutputMerger.SetBlendState( Opaque );
            Ctx.InputAssembler.InputLayout = null;
            Ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            Ctx.VertexShader.Set( ResolveVs );
            Ctx.PixelShader.Set( ResolvePs );
            Ctx.PixelShader.SetShaderResource( 0, HdrSrv );
            Ctx.Draw( 3, 0 );
            Ctx.PixelShader.SetShaderResource( 0, null );
            Ctx.OutputMerger.SetRenderTargets( ( RenderTargetView )null );
        }

        private void DrawGrid( NMatrix viewProj ) {
            Vertices.Clear();
            var minor = new NVector4( 1, 1, 1, 0.07f );
            var major = new NVector4( 1, 1, 1, 0.16f );
            for( var i = -10; i <= 10; i++ ) {
                var c = i % 5 == 0 ? major : minor;
                Vertices.Add( new( new( i, 0, -10 ), default, c ) ); Vertices.Add( new( new( i, 0, 10 ), default, c ) );
                Vertices.Add( new( new( -10, 0, i ), default, c ) ); Vertices.Add( new( new( 10, 0, i ), default, c ) );
            }
            // Axes: X red, Y green, Z blue (1 m) and a 1.7 m character-height marker.
            void Axis( NVector3 a, NVector3 b, NVector4 col ) { Vertices.Add( new( a, default, col ) ); Vertices.Add( new( b, default, col ) ); }
            Axis( NVector3.Zero, NVector3.UnitX, new( 0.9f, 0.3f, 0.3f, 0.9f ) );
            Axis( NVector3.Zero, NVector3.UnitY, new( 0.3f, 0.9f, 0.3f, 0.9f ) );
            Axis( NVector3.Zero, NVector3.UnitZ, new( 0.35f, 0.5f, 1f, 0.9f ) );
            Axis( new( 0.6f, 0, 0 ), new( 0.6f, 1.7f, 0 ), new( 1, 1, 1, 0.12f ) );
            Draw( viewProj, PrimitiveTopology.LineList, Blends[DrawMode.Blend], DepthRead );
        }

        private int DrawParticles( AvfxRuntime runtime, OrbitCamera camera, NMatrix viewProj ) {
            var view = camera.View;
            var right = new NVector3( view.M11, view.M21, view.M31 );
            var up = new NVector3( view.M12, view.M22, view.M32 );
            var eye = camera.Eye;
            var textures = runtime.File.Main.Textures;

            // Painter's order: draw priority, then far to near. Unsupported types are counted, not drawn.
            var models = runtime.File.Main.Models;
            var visible = new List<ParticleState>();
            foreach( var p in runtime.Particles ) {
                if( p.Color.W <= 0.001f ) continue;
                // Screen-copy layers distort what is behind them, which the preview does not model.
                if( p.Layers.Any( l => l.On && l.ScreenCopy ) ) continue;
                if( !IsSupported( p ) ) { Skipped[p.Kind] = Skipped.GetValueOrDefault( p.Kind ) + 1; continue; }
                visible.Add( p );
            }
            visible = visible.OrderBy( p => p.Priority ).ThenByDescending( p => NVector3.DistanceSquared( p.Position, eye ) ).ToList();

            var count = 0;
            var batchStart = 0;
            while( batchStart < visible.Count ) {
                var first = visible[batchStart];
                var batchEnd = batchStart;
                Vertices.Clear();
                while( batchEnd < visible.Count && visible[batchEnd].Layers.AsSpan().SequenceEqual( first.Layers ) && visible[batchEnd].Mode == first.Mode
                    && visible[batchEnd].DepthTest == first.DepthTest && visible[batchEnd].IsBillboard == first.IsBillboard ) {
                    AddGeometry( visible[batchEnd], right, up, eye, models, runtime.Scene );
                    batchEnd++;
                }

                // An enabled layer without a texture samples nothing (0), which hides the particle, as in the game.
                for( var i = 0; i < 4; i++ ) {
                    var layer = first.Layers[i];
                    var srv = layer.On && layer.Texture >= 0 && layer.Texture < textures.Count ? TextureView( textures[layer.Texture].Path.Value ) : 0;
                    Ctx.PixelShader.SetShaderResource( i, srv == 0 ? null : new ShaderResourceView( srv ) ); // borrowed, owned by the texture manager
                    Ctx.PixelShader.SetSampler( i, Samplers[Math.Clamp( layer.WrapU, 0, 2 ) * 3 + Math.Clamp( layer.WrapV, 0, 2 )] );
                }
                // Untextured billboards draw as soft dots so their positions stay readable.
                var untextured = !first.Layers.Any( l => l.On );
                var multiply = first.Mode is DrawMode.Multiply or DrawMode.Unknown_Multiply_9;
                var flags = new NVector4( untextured && first.IsBillboard ? 1 : 0, first.Mode is DrawMode.Screen or DrawMode.Unknown_Screen_12 ? 1 : 0, multiply ? 1 : 0, 0 );
                if( !Blends.TryGetValue( first.Mode, out var blend ) ) blend = Blends[DrawMode.Blend];
                Draw( viewProj, PrimitiveTopology.TriangleList, blend, first.DepthTest ? DepthRead : DepthOff, flags, first.Layers );
                count += batchEnd - batchStart;
                batchStart = batchEnd;
            }
            return count;
        }

        /// <summary>Particle types the preview can draw; the rest are listed in the status line.</summary>
        public readonly Dictionary<ParticleType, int> Skipped = [];

        private static bool IsSupported( ParticleState p ) => p.Kind switch {
            ParticleType.Parameter or ParticleType.Powder or ParticleType.Quad or ParticleType.Windmill
                or ParticleType.Decal or ParticleType.DecalRing or ParticleType.Disc => p.Size.X != 0 || p.Scale3.Z != 0,
            ParticleType.Model or ParticleType.LightModel => p.ModelIndex >= 0,
            ParticleType.Line or ParticleType.Laser or ParticleType.Polyline => p.Length != 0 || p.ConnectTo != null,
            ParticleType.Polygon => p.Size.X != 0,
            ParticleType.ModelSkin or ParticleType.Dissolve => true,
            _ => false,
        } || p.Simple != null;

        private static Uvs Uv( ParticleState p, float x, float y ) {
            var uv = p.UvRect;
            var point = new NVector2( uv.X + ( uv.Z - uv.X ) * x, uv.Y + ( uv.W - uv.Y ) * y ) - new NVector2( 0.5f );
            var result = new Uvs();
            for( var i = 0; i < 4; i++ ) result[i] = p.UvSets[i].Apply( point );
            return result;
        }

        /// <summary>The two in-plane axes (scaled) of a flat particle, from its normal axis.</summary>
        private static (NVector3 A, NVector3 B) PlaneAxes( ParticleState p ) {
            var (a, b) = p.Base switch {
                RotationDirectionBase.X => (NVector3.UnitY, NVector3.UnitZ),
                RotationDirectionBase.Y => (NVector3.UnitX, -NVector3.UnitZ),
                _ => (NVector3.UnitX, NVector3.UnitY),
            };
            return (NVector3.TransformNormal( a, p.World ), NVector3.TransformNormal( b, p.World ));
        }

        /// <summary>The particle's frame with its orientation replaced by one that faces the camera, in the way its type asks.</summary>
        private static NMatrix Face( ParticleState p, NVector3 right, NVector3 up, NVector3 eye ) {
            static NVector3 Unit( NVector3 v, NVector3 fallback ) => v.LengthSquared() > 1e-10f ? NVector3.Normalize( v ) : fallback;
            var back = NVector3.Cross( right, up );
            var toEye = Unit( eye - p.Position, back );
            NVector3 x = right, y = up, z = back;
            switch( p.Base ) {
                case RotationDirectionBase.BillboardAxisY:
                case RotationDirectionBase.CameraBillboardAxisY:
                    z = p.Base == RotationDirectionBase.BillboardAxisY ? back : toEye;
                    z = Unit( z with { Y = 0 }, NVector3.UnitZ );
                    (x, y) = (NVector3.Cross( NVector3.UnitY, z ), NVector3.UnitY);
                    break;
                case RotationDirectionBase.CameraBillboard:
                    z = toEye;
                    x = Unit( NVector3.Cross( up, z ), right );
                    y = NVector3.Cross( z, x );
                    break;
                case RotationDirectionBase.TreeBillboard:
                case RotationDirectionBase.MoveDirectionBillboard:
                    // Keeps its own upright axis (or its movement's) and turns around it.
                    y = Unit( p.Base == RotationDirectionBase.TreeBillboard ? new( p.World.M21, p.World.M22, p.World.M23 ) : p.Velocity, up );
                    x = Unit( NVector3.Cross( y, toEye ), right );
                    z = NVector3.Cross( x, y );
                    break;
            }
            return p.Facing * new NMatrix( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, p.Position.X, p.Position.Y, p.Position.Z, 1 );
        }

        private void AddGeometry( ParticleState p, NVector3 right, NVector3 up, NVector3 eye, List<AvfxFormat.AvfxModel> models, PreviewScene scene ) {
            if( p.Simple != null ) {
                AddSparks( p, right, up, eye );
                return;
            }
            if( p.IsBillboard ) p.World = Face( p, right, up, eye );
            switch( p.Kind ) {
                case ParticleType.Line:
                case ParticleType.Laser:
                case ParticleType.Polyline:
                    AddRibbon( p, eye );
                    return;
                case ParticleType.Polygon:
                    AddPolygon( p );
                    return;
                case ParticleType.ModelSkin:
                case ParticleType.Dissolve:
                    AddSkin( p, eye, scene );
                    return;
                case ParticleType.LightModel:
                case ParticleType.Model:
                    AddModel( p, models, eye );
                    return;
                case ParticleType.Disc:
                case ParticleType.DecalRing:
                    AddRing( p );
                    return;
            }

            var (a, b) = PlaneAxes( p );
            NVector3 r = a * 0.5f * PreviewCalibration.PlaneSize, u = b * 0.5f * PreviewCalibration.PlaneSize;
            if( p.Kind == ParticleType.Windmill ) {
                AddWindmill( p, r, u );
                return;
            }
            var tl = new Vertex( p.Position - r + u, Uv( p, 0, 0 ), p.Color );
            var tr = new Vertex( p.Position + r + u, Uv( p, 1, 0 ), p.Color );
            var bl = new Vertex( p.Position - r - u, Uv( p, 0, 1 ), p.Color );
            var br = new Vertex( p.Position + r - u, Uv( p, 1, 1 ), p.Color );
            Vertices.Add( tl ); Vertices.Add( tr ); Vertices.Add( bl );
            Vertices.Add( tr ); Vertices.Add( br ); Vertices.Add( bl );
        }

        /// <summary>The small particles of a "simple animation" burst: camera-facing (or flat) sprites, or short lines.</summary>
        private void AddSparks( ParticleState p, NVector3 right, NVector3 up, NVector3 eye ) {
            var scale = p.Simple.ScaledByParent ? new NVector2( p.Scale3.X, p.Scale3.Y ) : NVector2.One;
            foreach( ref readonly var spark in p.Simple.Sparks.AsSpan() ) {
                if( !spark.Live ) continue;
                var at = p.Simple.WorldPosition( spark, p.World );
                var tint = p.Simple.Color( spark.Age );
                var color = tint * p.Color;
                if( p.Kind == ParticleType.Line ) {
                    var direction = p.Simple.WorldVelocity( spark, p.World );
                    if( direction.LengthSquared() < 1e-12f ) continue;
                    AddStrip( p, at, at - NVector3.Normalize( direction ) * spark.Length, eye, 0.01f, 0.01f, 0.01f, tint * p.ColorBegin, tint * p.ColorCenter, tint * p.ColorEnd, 2 );
                    continue;
                }
                var (r, u) = p.Simple.Facing switch { 1 => (NVector3.UnitX, -NVector3.UnitZ), 2 => (NVector3.UnitX, NVector3.UnitY), _ => (right, up) };
                var turn = NMatrix.CreateRotationZ( spark.Angles.Z ) * NMatrix.CreateRotationX( spark.Angles.X ) * NMatrix.CreateRotationY( spark.Angles.Y );
                var forward = NVector3.Cross( r, u );
                Vertex Corner( in SimpleParticles.Spark s, float x, float y, float tu, float tv ) {
                    var local = NVector3.Transform( new NVector3( ( x + p.Simple.Pivot.X ) * s.Size.X * scale.X, ( y + p.Simple.Pivot.Y ) * s.Size.Y * scale.Y, 0 ), turn );
                    var uv = p.Simple.Uv( s, tu, tv );
                    return new Vertex( at + r * local.X + u * local.Y + forward * local.Z, new Uvs { A = uv, B = uv, C = uv, D = uv }, color );
                }
                Vertex tl = Corner( spark, -1, 1, 0, 0 ), tr = Corner( spark, 1, 1, 1, 0 ), bl = Corner( spark, -1, -1, 0, 1 ), br = Corner( spark, 1, -1, 1, 1 );
                Vertices.Add( tl ); Vertices.Add( tr ); Vertices.Add( bl );
                Vertices.Add( tr ); Vertices.Add( br ); Vertices.Add( bl );
            }
        }

        /// <summary>Four quarters around the centre, each showing the whole texture turned (or mirrored) into place.</summary>
        private void AddWindmill( ParticleState p, NVector3 r, NVector3 u ) {
            var mirror = p.Node.GetData() is AvfxFormat.AvfxParticleDataWindmill { WindmillUVType.Value: WindmillUVType.Mirror };
            void Quarter( float x, float y, (float U, float V) a, (float U, float V) b, (float U, float V) c, (float U, float V) d ) {
                Vertex At( float dx, float dy, (float U, float V) uv ) => new( p.Position + r * ( x + dx ) + u * ( y - dy ), Uv( p, uv.U, uv.V ), p.Color );
                Vertex tl = At( 0, 0, a ), tr = At( 1, 0, b ), bl = At( 0, 1, c ), br = At( 1, 1, d );
                Vertices.Add( tl ); Vertices.Add( tr ); Vertices.Add( bl );
                Vertices.Add( tr ); Vertices.Add( br ); Vertices.Add( bl );
            }
            Quarter( -1, 1, (0, 0), (1, 0), (0, 1), (1, 1) );
            if( mirror ) { Quarter( 0, 1, (1, 0), (0, 0), (1, 1), (0, 1) ); Quarter( -1, 0, (0, 1), (1, 1), (0, 0), (1, 0) ); }
            else { Quarter( 0, 1, (0, 1), (0, 0), (1, 1), (1, 0) ); Quarter( -1, 0, (1, 0), (1, 1), (0, 0), (0, 1) ); }
            Quarter( 0, 0, (1, 1), (0, 1), (1, 0), (0, 0) );
        }

        /// <summary>Flat ring (inner/outer radius, arc) in the particle's plane; u runs around the ring, v from inner to outer.</summary>
        private void AddRing( ParticleState p ) {
            var (a, b) = PlaneAxes( p );
            const int segments = 64;
            var count = Math.Max( 3, ( int )MathF.Ceiling( segments * p.RingArc / ( MathF.PI * 2 ) ) );
            for( var i = 0; i < count; i++ ) {
                float t0 = i / ( float )count, t1 = ( i + 1 ) / ( float )count;
                float a0 = t0 * p.RingArc, a1 = t1 * p.RingArc;
                NVector3 Point( float angle, float radius ) => p.Position + ( a * MathF.Cos( angle ) + b * MathF.Sin( angle ) ) * radius;
                var i0 = new Vertex( Point( a0, p.RingInner ), Uv( p, t0, 0 ), p.Color );
                var o0 = new Vertex( Point( a0, p.RingOuter ), Uv( p, t0, 1 ), p.Color );
                var i1 = new Vertex( Point( a1, p.RingInner ), Uv( p, t1, 0 ), p.Color );
                var o1 = new Vertex( Point( a1, p.RingOuter ), Uv( p, t1, 1 ), p.Color );
                Vertices.Add( i0 ); Vertices.Add( o0 ); Vertices.Add( i1 );
                Vertices.Add( i1 ); Vertices.Add( o0 ); Vertices.Add( o1 );
            }
        }

        /// <summary>
        /// Camera-facing strip for Line / Laser / Polyline: from the particle along its axis (or to the target when
        /// connected), with begin/centre/end widths and colours; u runs along the strip.
        /// </summary>
        private void AddRibbon( ParticleState p, NVector3 eye ) {
            var start = p.Position;
            var lengthScale = p.Kind == ParticleType.Laser ? p.Scale3.Z : p.Scale3.Y;
            var end = p.ConnectTo ?? start + p.Axis * p.Length * ( lengthScale == 0 ? 1 : lengthScale );
            var widthScale = ( p.Scale3.X == 0 ? 1 : p.Scale3.X ) * PreviewCalibration.RibbonWidth;
            AddStrip( p, start, end, eye, p.WidthBegin * widthScale, p.WidthCenter * widthScale, p.WidthEnd * widthScale, p.ColorBegin, p.ColorCenter, p.ColorEnd, 12 );
        }

        private void AddStrip( ParticleState p, NVector3 start, NVector3 end, NVector3 eye, float w0, float w1, float w2, NVector4 c0, NVector4 c1, NVector4 c2, int segments ) {
            var dir = end - start;
            if( dir.LengthSquared() < 1e-10f ) return;
            Vertex? prevA = null, prevB = null;
            for( var i = 0; i <= segments; i++ ) {
                var t = i / ( float )segments;
                var point = start + dir * t;
                var width = t < 0.5f ? w0 + ( w1 - w0 ) * t * 2 : w1 + ( w2 - w1 ) * ( t * 2 - 1 );
                var color = ( t < 0.5f ? NVector4.Lerp( c0, c1, t * 2 ) : NVector4.Lerp( c1, c2, t * 2 - 1 ) ) * p.Color;
                var side = NVector3.Cross( dir, eye - point );
                side = side.LengthSquared() < 1e-10f ? NVector3.UnitX : NVector3.Normalize( side );
                var a = new Vertex( point - side * width * 0.5f, Uv( p, t, 0 ), color );
                var b = new Vertex( point + side * width * 0.5f, Uv( p, t, 1 ), color );
                if( prevA is { } pa && prevB is { } pb ) {
                    Vertices.Add( pa ); Vertices.Add( pb ); Vertices.Add( a );
                    Vertices.Add( a ); Vertices.Add( pb ); Vertices.Add( b );
                }
                prevA = a;
                prevB = b;
            }
        }

        /// <summary>Filled regular polygon in the particle's plane (radius = half the scale).</summary>
        private void AddPolygon( ParticleState p ) {
            var (a, b) = PlaneAxes( p );
            var center = new Vertex( p.Position, Uv( p, 0.5f, 0.5f ), p.Color );
            for( var i = 0; i < p.PolygonSides; i++ ) {
                float a0 = i * MathF.PI * 2 / p.PolygonSides, a1 = ( i + 1 ) * MathF.PI * 2 / p.PolygonSides;
                NVector3 Point( float angle ) => p.Position + ( a * MathF.Cos( angle ) + b * MathF.Sin( angle ) ) * 0.5f;
                Vertices.Add( center );
                Vertices.Add( new Vertex( Point( a0 ), Uv( p, 0.5f + 0.5f * MathF.Cos( a0 ), 0.5f + 0.5f * MathF.Sin( a0 ) ), p.Color ) );
                Vertices.Add( new Vertex( Point( a1 ), Uv( p, 0.5f + 0.5f * MathF.Cos( a1 ), 0.5f + 0.5f * MathF.Sin( a1 ) ), p.Color ) );
            }
        }

        /// <summary>ModelSkin / Dissolve act on the character's own mesh; the preview draws them as a glow on the caster's bones.</summary>
        private void AddSkin( ParticleState p, NVector3 eye, PreviewScene scene ) {
            if( scene == null ) return;
            var color = p.ColorBegin;
            foreach( var (from, to) in ActorRig.Segments ) {
                AddStrip( p, scene.Caster.Bone( from ), scene.Caster.Bone( to ), eye, 0.16f, 0.16f, 0.16f, color, color, color, 1 );
            }
        }

        /// <summary>Reference figures for the caster and the target, and optionally their bind points.</summary>
        private void DrawCharacters( NMatrix viewProj, PreviewScene scene ) {
            // Character meshes first: opaque, depth-writing, so effects are hidden behind the body where they should be.
            // The mesh is uploaded once per model (shaded in actor space); each actor only supplies its world matrix.
            foreach( var actor in new[] { scene.Caster, scene.Target } ) {
                if( actor.Model == null || actor.Model.Triangles.Count == 0 ) continue;
                var buffer = MeshBuffer( actor.Model );
                UploadBones( actor.Model.SkinMatrices( actor.Pose, weapons: actor == scene.Caster ) );
                var world = NMatrix.CreateFromQuaternion( actor.Rotation ) * NMatrix.CreateTranslation( actor.Position );
                var constants = new Constants { ViewProjection = world * viewProj };
                Ctx.UpdateSubresource( ref constants, ConstantBuffer );
                Ctx.InputAssembler.InputLayout = CharacterLayout;
                Ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
                Ctx.InputAssembler.SetVertexBuffers( 0, new VertexBufferBinding( buffer, Utilities.SizeOf<SkinVertex>(), 0 ) );
                Ctx.VertexShader.Set( CharacterVs );
                Ctx.VertexShader.SetShaderResource( 0, BoneView );
                Ctx.PixelShader.Set( CharacterPs );
                Ctx.OutputMerger.SetBlendState( Opaque );
                Ctx.OutputMerger.SetDepthStencilState( DepthReadWrite );
                Ctx.Draw( actor.Model.Triangles.Count, 0 );
            }
            Ctx.InputAssembler.InputLayout = Layout;
            Ctx.VertexShader.Set( Vs );
            Ctx.PixelShader.Set( Ps );

            Vertices.Clear();
            foreach( var (actor, color) in new[] { (scene.Caster, new NVector4( 0.55f, 0.8f, 1f, 0.55f )), (scene.Target, new NVector4( 1f, 0.55f, 0.5f, 0.45f )) } ) {
                foreach( var (from, to) in ActorRig.Segments ) {
                    Vertices.Add( new( actor.Bone( from ), default, color ) );
                    Vertices.Add( new( actor.Bone( to ), default, color ) );
                }
                // Facing marker on the ground.
                Vertices.Add( new( actor.ToWorld( new( 0, 0.01f, 0 ) ), default, color ) );
                Vertices.Add( new( actor.ToWorld( new( 0, 0.01f, 0.5f ) ), default, color ) );
                if( !ShowBindPoints ) continue;
                var mark = new NVector4( 1, 0.9f, 0.3f, 0.9f );
                foreach( var id in actor.BindPoints.Keys ) {
                    var pt = actor.BindPoint( id );
                    const float s = 0.025f;
                    Vertices.Add( new( pt - NVector3.UnitX * s, default, mark ) ); Vertices.Add( new( pt + NVector3.UnitX * s, default, mark ) );
                    Vertices.Add( new( pt - NVector3.UnitY * s, default, mark ) ); Vertices.Add( new( pt + NVector3.UnitY * s, default, mark ) );
                    Vertices.Add( new( pt - NVector3.UnitZ * s, default, mark ) ); Vertices.Add( new( pt + NVector3.UnitZ * s, default, mark ) );
                }
            }
            Draw( viewProj, PrimitiveTopology.LineList, Blends[DrawMode.Blend], DepthRead );
        }

        /// <summary>The AVFX-embedded mesh: position, UV1 and vertex colour, scaled/rotated/translated by the particle.</summary>
        private void AddModel( ParticleState p, List<AvfxFormat.AvfxModel> models, NVector3 eye ) {
            if( p.ModelIndex < 0 || p.ModelIndex >= models.Count ) return;
            var model = models[p.ModelIndex];
            var vertices = model.Vertexes.Vertexes;
            Vertex Make( int index ) {
                var v = vertices[index];
                var local = new NVector3( v.Position.X, v.Position.Y, v.Position.Z );
                var color = new NVector4( v.Color[0], v.Color[1], v.Color[2], v.Color[3] ) / 255f;
                var position = NVector3.Transform( local, p.World );
                if( p.Fresnel != FresnelType.None ) {
                    var normal = NVector3.TransformNormal( new NVector3( v.Normal[0], v.Normal[1], v.Normal[2] ), p.World );
                    var axis = p.Fresnel == FresnelType.Camera ? eye - position : p.FresnelAxis;
                    var facing = MathF.Abs( NVector3.Dot( normal, axis ) ) / MathF.Max( 1e-6f, normal.Length() * axis.Length() );
                    color *= NVector4.Lerp( p.ColorBegin, p.ColorEnd, MathF.Pow( MathF.Max( facing, 1e-5f ), p.FresnelPower ) );
                }
                var uvs = new Uvs();
                for( var i = 0; i < 4; i++ ) uvs[i] = p.UvSets[i].Apply( p.UvIndex[i] switch { 0 => v.Uv1, 1 => v.Uv2, 2 => v.Uv3, _ => v.Uv4 } );
                return new Vertex( position, uvs, p.Color * color );
            }
            foreach( var tri in model.Indexes.Indexes ) {
                if( tri.I1 >= vertices.Count || tri.I2 >= vertices.Count || tri.I3 >= vertices.Count ) continue;
                Vertices.Add( Make( tri.I1 ) ); Vertices.Add( Make( tri.I2 ) ); Vertices.Add( Make( tri.I3 ) );
            }
        }

        private CharacterModel CachedModel;
        private Buffer CachedMesh;

        /// <summary>Static vertex buffer of a character model in its bind pose, with up to eight bones per vertex.</summary>
        private unsafe Buffer MeshBuffer( CharacterModel model ) {
            if( model == CachedModel && CachedMesh != null ) return CachedMesh;
            CachedMesh?.Dispose();
            var vertices = new SkinVertex[model.Triangles.Count];
            for( var i = 0; i < vertices.Length; i++ ) {
                ref var v = ref vertices[i];
                (v.Position, v.Normal) = model.Triangles[i];
                var skin = model.Skin[i];
                var total = 0f;
                foreach( var (_, weight) in skin ) total += weight;
                for( var k = 0; k < Math.Min( 8, skin.Length ); k++ ) {
                    v.Bones[k] = ( ushort )skin[k].Bone;
                    v.Weights[k] = ( byte )MathF.Round( skin[k].Weight / total * 255 );
                }
            }
            CachedMesh = Buffer.Create( Device, BindFlags.VertexBuffer, vertices );
            CachedModel = model;
            return CachedMesh;
        }

        private void UploadBones( NMatrix[] bones ) {
            if( BoneBuffer == null || BoneBuffer.Description.SizeInBytes < bones.Length * 64 ) {
                BoneView?.Dispose();
                BoneBuffer?.Dispose();
                BoneBuffer = new Buffer( Device, Math.Max( 256, bones.Length ) * 64, ResourceUsage.Dynamic, BindFlags.ShaderResource, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, 64 );
                BoneView = new ShaderResourceView( Device, BoneBuffer );
            }
            var box = Ctx.MapSubresource( BoneBuffer, 0, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None );
            Utilities.Write( box.DataPointer, bones, 0, bones.Length );
            Ctx.UnmapSubresource( BoneBuffer, 0 );
        }

        private void Draw( NMatrix viewProj, PrimitiveTopology topology, BlendState blend, DepthStencilState depth, NVector4 flags = default, TextureLayer[] layers = null ) {
            if( Vertices.Count == 0 ) return;
            EnsureVertexBuffer( Vertices.Count );
            var box = Ctx.MapSubresource( VertexBuffer, 0, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None );
            var span = CollectionsMarshal.AsSpan( Vertices );
            unsafe {
                fixed( Vertex* src = span ) {
                    System.Buffer.MemoryCopy( src, ( void* )box.DataPointer, VertexCapacity * sizeof( Vertex ), span.Length * sizeof( Vertex ) );
                }
            }
            Ctx.UnmapSubresource( VertexBuffer, 0 );

            var constants = new Constants { ViewProjection = viewProj, Flags = flags };
            if( layers != null ) {
                static NVector4 Pack( TextureLayer l ) => new( l.On ? 1 : 0, l.Color, l.Alpha, l.ColorToAlpha ? 1 : 0 );
                (constants.Layer1, constants.Layer2, constants.Layer3, constants.Layer4) = (Pack( layers[0] ), Pack( layers[1] ), Pack( layers[2] ), Pack( layers[3] ));
            }
            Ctx.UpdateSubresource( ref constants, ConstantBuffer );
            Ctx.InputAssembler.PrimitiveTopology = topology;
            Ctx.InputAssembler.SetVertexBuffers( 0, new VertexBufferBinding( VertexBuffer, Utilities.SizeOf<Vertex>(), 0 ) );
            Ctx.OutputMerger.SetBlendState( blend );
            Ctx.OutputMerger.SetDepthStencilState( depth );
            Ctx.Draw( Vertices.Count, 0 );
        }

        private void EnsureVertexBuffer( int count ) {
            if( VertexBuffer != null && count <= VertexCapacity ) return;
            VertexBuffer?.Dispose();
            VertexCapacity = Math.Max( count, Math.Max( 4096, VertexCapacity * 2 ) );
            VertexBuffer = new Buffer( Device, VertexCapacity * Utilities.SizeOf<Vertex>(), ResourceUsage.Dynamic, BindFlags.VertexBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0 );
        }

        // ===== Textures (decoded and uploaded by upstream's TextureManager) =====

        private static readonly MethodInfo GetPreviewMethod = typeof( TextureDrawable ).GetMethod( "GetPreview", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public );

        private static nint TextureView( string path ) {
            try {
                var drawable = Plugin.TextureManager?.GetTexture( path );
                var preview = drawable as TexturePreview ?? GetPreviewMethod?.Invoke( drawable, null ) as TexturePreview;
                return preview?.Wrap?.Handle.Handle is { } handle ? ( nint )handle : 0;
            }
            catch( Exception ) {
                return 0;
            }
        }

        public void Dispose() {
            foreach( var blend in Blends.Values.Distinct() ) blend.Dispose();
            Opaque.Dispose();
            DepthReadWrite.Dispose(); DepthRead.Dispose(); DepthOff.Dispose();
            Raster.Dispose(); foreach( var sampler in Samplers ) sampler.Dispose(); ResolveVs.Dispose(); ResolvePs.Dispose(); CharacterVs.Dispose(); CharacterPs.Dispose(); CharacterLayout.Dispose(); BoneView?.Dispose(); BoneBuffer?.Dispose(); CachedMesh?.Dispose(); ConstantBuffer.Dispose(); VertexBuffer?.Dispose();
            Layout.Dispose(); Vs.Dispose(); Ps.Dispose();
            HdrSrv?.Dispose(); HdrView?.Dispose(); HdrTexture?.Dispose(); ColorSrv?.Dispose(); ColorView?.Dispose(); ColorTexture?.Dispose(); DepthView?.Dispose(); DepthTexture?.Dispose();
        }
    }
}
