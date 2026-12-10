using Newtonsoft.Json;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.Standalone.Preview {
    /// <summary>One made texture: which generator, its settings, and what is done to the picture after.</summary>
    public sealed class TextureRecipe {
        public string Type = "Circle";
        public Dictionary<string, float> Values = [];
        public float Time = 1.4f;
        public bool Toon;
        public float ToonDark = 0.8f, ToonLight = 0.95f;
        public bool Polar, Tiling, Normal;
        public float RadialMask = 1, HeightScale = 2;
        public Vector3 Shadows, Midtones, Highlights, Tint = Vector3.One;
        /// <summary>Dark parts become see-through; otherwise the picture is opaque.</summary>
        public bool Alpha = true;
        public int Size = 512;
        /// <summary>More than 1 makes a sheet of frames, that many across and down.</summary>
        public int Columns = 1;
        public float Step = 0.1f;
    }

    /// <summary>
    /// Makes effect textures: the generators of EffectTextureMaker (mebiusbox, MIT), turned into HLSL by tools/texture-maker.
    /// </summary>
    public sealed class TextureMaker( Device device ) : IDisposable {
        public sealed record Setting( string Key, string Zh, string En, float Min, float Max, float Value, float Step );
        public sealed record Generator( string Id, string Zh, string En, string GroupZh, string GroupEn, Setting[] Settings ) {
            public string Name => $"{Zh}¦{En}";
            public string Group => $"{GroupZh}¦{GroupEn}";
        }

        private static string Folder => Path.Combine( Plugin.RootLocation ?? AppContext.BaseDirectory, "Files", "TextureMaker" );
        private static Generator[] all;
        public static Generator[] All => all ??= JsonConvert.DeserializeObject<Generator[]>( File.ReadAllText( Path.Combine( Folder, "list.json" ) ) );

        public static TextureRecipe Start( Generator generator ) => new() { Type = generator.Id, Values = generator.Settings.ToDictionary( s => s.Key, s => s.Value ) };

        // ===== Shaders =====

        private sealed class Program : IDisposable {
            public PixelShader Shader;
            public SharpDX.Direct3D11.Buffer Buffer;
            public int Size, Picture = -1;
            public readonly Dictionary<string, (int Offset, bool Whole)> Variables = [];
            public void Dispose() { Shader?.Dispose(); Buffer?.Dispose(); }
        }

        private readonly Dictionary<string, Task<byte[]>> Compiling = [];
        private readonly Dictionary<string, Program> Programs = [];
        private static string common;
        private VertexShader Corner;
        private SamplerState Wrap;
        private RasterizerState Raster;

        private const string Finish = "Texture2D tDiffuse; float2 resolution; float3 tint; float3 alpha; void effect() { float3 c = saturate(tDiffuse.Load(int3(Place, 0)).rgb * tint); "
            + "float a = max(c.r, max(c.g, c.b)); Out = alpha.x > 0 ? float4(a > 0 ? c / a : c, a) : float4(c, 1); }";

        private static byte[] Compile( string name ) {
            common ??= File.ReadAllText( Path.Combine( Folder, "common.hlsl" ) );
            var head = name == "Finish" ? "static float4 Frag, Out;\nstatic float2 Place;\n" + Finish : common + "static float2 Place;\n" + File.ReadAllText( Path.Combine( Folder, name + ".hlsl" ) );
            using var done = ShaderBytecode.Compile( head + "\nfloat spread;\nfloat4 ps(float4 p : SV_Position) : SV_Target { Place = p.xy; Frag = float4(p.x * spread, resolution.y - p.y * spread, p.z, 1); effect(); return Out; }", "ps", "ps_5_0", ShaderFlags.OptimizationLevel1 );
            return done.Bytecode?.Data ?? throw new InvalidOperationException( done.Message );
        }

        private Program Find( string name, bool wait ) {
            if( Programs.TryGetValue( name, out var program ) ) return program;
            if( !Compiling.TryGetValue( name, out var task ) ) Compiling[name] = task = Task.Run( () => Compile( name ) );
            if( !wait && !task.IsCompleted ) return null;
            var made = new Program();
            Programs[name] = made;
            byte[] code;
            try { code = task.GetAwaiter().GetResult(); }
            catch( Exception e ) {
                Dalamud.Error( e, $"Texture generator {name}" );
                return made;
            }
            made.Shader = new PixelShader( device, code );
            using var about = new ShaderReflection( code );
            for( var i = 0; i < about.Description.ConstantBuffers; i++ ) {
                using var buffer = about.GetConstantBuffer( i );
                made.Size = buffer.Description.Size;
                for( var v = 0; v < buffer.Description.VariableCount; v++ ) {
                    using var variable = buffer.GetVariable( v );
                    using var type = variable.GetVariableType();
                    made.Variables[variable.Description.Name] = (variable.Description.StartOffset, type.Description.Type is ShaderVariableType.Bool or ShaderVariableType.Int);
                }
            }
            for( var i = 0; i < about.Description.BoundResources; i++ ) if( about.GetResourceBindingDescription( i ) is { Name: "tDiffuse" } picture ) made.Picture = picture.BindPoint;
            if( made.Size > 0 ) made.Buffer = new SharpDX.Direct3D11.Buffer( device, new BufferDescription( ( made.Size + 15 ) / 16 * 16, ResourceUsage.Default, BindFlags.ConstantBuffer, CpuAccessFlags.None, ResourceOptionFlags.None, 0 ) );
            return made;
        }

        // ===== Pictures =====

        public sealed class Picture : IDisposable {
            public readonly Texture2D Texture;
            public readonly RenderTargetView Target;
            public readonly ShaderResourceView View;
            public readonly int Size;

            public Picture( Device device, int size ) {
                Size = size;
                Texture = new Texture2D( device, new Texture2DDescription { Width = size, Height = size, MipLevels = 1, ArraySize = 1, Format = Format.R8G8B8A8_UNorm, SampleDescription = new( 1, 0 ), BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource } );
                Target = new RenderTargetView( device, Texture );
                View = new ShaderResourceView( device, Texture );
            }

            public void Dispose() { View.Dispose(); Target.Dispose(); Texture.Dispose(); }
        }

        private readonly Dictionary<int, Picture[]> Steps = [];

        /// <summary>Draws into a picture. False while its shader is still being made ready.</summary>
        public bool Draw( TextureRecipe recipe, Picture output, float time, bool alpha, bool wait = false ) {
            var passes = new List<string> { recipe.Type };
            if( recipe.Polar ) passes.Add( "POLARCONVERSION" );
            if( recipe.Shadows != default || recipe.Midtones != default || recipe.Highlights != default ) passes.Add( "COLORBALANCE" );
            if( recipe.Tiling ) passes.Add( "TILING" );
            if( recipe.Normal ) passes.Add( "HEIGHT2NORMALSOBEL" );
            passes.Add( "Finish" );
            var programs = passes.Select( p => Find( p, wait ) ).ToList();
            if( programs.Any( p => p == null ) ) return false;

            if( !Steps.TryGetValue( output.Size, out var steps ) ) {
                if( Steps.Count > 4 ) { foreach( var old in Steps.Values.SelectMany( s => s ) ) old.Dispose(); Steps.Clear(); }
                Steps[output.Size] = steps = [new( device, output.Size ), new( device, output.Size )];
            }
            Corner ??= new VertexShader( device, ShaderBytecode.Compile( "float4 vs(uint i : SV_VertexID) : SV_Position { return float4((i << 1 & 2) * 2.0 - 1, 1 - (i & 2) * 2.0, 0, 1); }", "vs", "vs_5_0" ).Bytecode.Data );
            Wrap ??= new SamplerState( device, new SamplerStateDescription { Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Wrap, AddressV = TextureAddressMode.Wrap, AddressW = TextureAddressMode.Wrap, MaximumLod = float.MaxValue } );
            Raster ??= new RasterizerState( device, new RasterizerStateDescription { CullMode = CullMode.None, FillMode = FillMode.Solid } );

            var values = new Dictionary<string, float[]> {
                ["resolution"] = [512, 512], ["spread"] = [512f / output.Size], // some count in pixels: the form must not depend on the size
                ["time"] = [time], ["mouse"] = [0.5f, 0.5f], ["cameraPos"] = [0, 0, 3.8f], ["cameraDir"] = [0, 0, -1],
                ["cToonEnable"] = [recipe.Toon ? 1 : 0], ["cToonDark"] = [recipe.ToonDark], ["cToonLight"] = [recipe.ToonLight], ["cRadialMask"] = [recipe.RadialMask], ["cHeightScale"] = [recipe.HeightScale],
                ["cColorBalanceShadows"] = [recipe.Shadows.X, recipe.Shadows.Y, recipe.Shadows.Z], ["cColorBalanceMidtones"] = [recipe.Midtones.X, recipe.Midtones.Y, recipe.Midtones.Z],
                ["cColorBalanceHighlights"] = [recipe.Highlights.X, recipe.Highlights.Y, recipe.Highlights.Z],
                ["cDirection"] = [recipe.Values.GetValueOrDefault( "cDirectionX" ), recipe.Values.GetValueOrDefault( "cDirectionY", 1 )],
                ["tint"] = [recipe.Tint.X, recipe.Tint.Y, recipe.Tint.Z], ["alpha"] = [alpha && !recipe.Normal ? 1 : 0, 0, 0],
                // The original's values for what a generator reads but does not offer.
                ["cNoiseOctave"] = [8], ["cNoiseFrequency"] = [1], ["cNoiseAmplitude"] = [0.65f], ["cNoisePersistence"] = [0.5f],
            };
            foreach( var (key, value) in recipe.Values ) values[key] = [value];

            var ctx = device.ImmediateContext;
            ctx.InputAssembler.InputLayout = null;
            ctx.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            ctx.VertexShader.Set( Corner );
            ctx.GeometryShader.Set( null );
            ctx.Rasterizer.State = Raster;
            ctx.Rasterizer.SetViewport( 0, 0, output.Size, output.Size );
            ctx.OutputMerger.SetBlendState( null );
            ctx.OutputMerger.SetDepthStencilState( null );
            for( var i = 0; i < programs.Count; i++ ) {
                var program = programs[i];
                var target = i == programs.Count - 1 ? output : steps[i % 2];
                if( program.Picture >= 0 ) ctx.PixelShader.SetShaderResource( program.Picture, null );
                ctx.OutputMerger.SetRenderTargets( target.Target );
                ctx.ClearRenderTargetView( target.Target, new SharpDX.Mathematics.Interop.RawColor4( 0, 0, 0, 1 ) );
                if( program.Shader == null ) continue;
                if( program.Buffer != null ) {
                    var data = new byte[program.Buffer.Description.SizeInBytes];
                    foreach( var (name, (offset, whole)) in program.Variables ) if( values.TryGetValue( name, out var value ) )
                        for( var v = 0; v < value.Length; v++ ) BitConverter.TryWriteBytes( data.AsSpan( offset + v * 4 ), whole ? ( int )value[v] : BitConverter.SingleToInt32Bits( value[v] ) );
                    ctx.UpdateSubresource( data, program.Buffer );
                    ctx.PixelShader.SetConstantBuffer( 0, program.Buffer );
                }
                ctx.PixelShader.Set( program.Shader );
                ctx.PixelShader.SetSampler( 0, Wrap );
                if( program.Picture >= 0 && i > 0 ) ctx.PixelShader.SetShaderResource( program.Picture, steps[( i - 1 ) % 2].View );
                ctx.Draw( 3, 0 );
                if( program.Picture >= 0 ) ctx.PixelShader.SetShaderResource( program.Picture, null );
            }
            ctx.OutputMerger.SetRenderTargets( ( RenderTargetView )null );
            return true;
        }

        /// <summary>The finished texture as PNG.</summary>
        public byte[] Png( TextureRecipe recipe ) {
            int size = Math.Clamp( recipe.Size, 8, 2048 ), columns = Math.Clamp( recipe.Columns, 1, 16 ), cell = size / columns;
            using var picture = new Picture( device, cell );
            var whole = new byte[size * size * 4];
            for( var i = 0; i < columns * columns; i++ ) {
                Draw( recipe, picture, recipe.Time + i * recipe.Step, recipe.Alpha, true );
                var part = Read( picture );
                for( var y = 0; y < cell; y++ ) System.Buffer.BlockCopy( part, y * cell * 4, whole, ( ( i / columns * cell + y ) * size + i % columns * cell ) * 4, cell * 4 );
            }
            return FrameCapture.EncodePng( size, size, whole );
        }

        private byte[] Read( Picture picture ) {
            var about = picture.Texture.Description;
            (about.Usage, about.BindFlags, about.CpuAccessFlags) = (ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read);
            using var copy = new Texture2D( device, about );
            device.ImmediateContext.CopyResource( picture.Texture, copy );
            var box = device.ImmediateContext.MapSubresource( copy, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None );
            var pixels = new byte[picture.Size * picture.Size * 4];
            for( var y = 0; y < picture.Size; y++ ) System.Runtime.InteropServices.Marshal.Copy( box.DataPointer + y * box.RowPitch, pixels, y * picture.Size * 4, picture.Size * 4 );
            device.ImmediateContext.UnmapSubresource( copy, 0 );
            return pixels;
        }

        public void Dispose() {
            foreach( var program in Programs.Values ) program.Dispose();
            foreach( var picture in Steps.Values.SelectMany( s => s ) ) picture.Dispose();
            Corner?.Dispose();
            Wrap?.Dispose();
            Raster?.Dispose();
        }
    }
}
