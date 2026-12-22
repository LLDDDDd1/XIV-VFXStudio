using Lumina.Misc;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using VfxEditor.Formats.ShpkFormat;
using Buffer = SharpDX.Direct3D11.Buffer;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.Standalone.Preview {
    /// <summary>A piece of a model whose material has a shader package of its own: its vertices as the game would feed them, and the bones its table lists.</summary>
    public sealed class ShaderPart {
        [StructLayout( LayoutKind.Sequential, Pack = 4 )]
        public struct Vertex {
            public Vector3 Position;
            public ulong Weights, Bones; // four shorts each, holding eight bytes: the first four below, the others above
            public Vector4 Normal;
            public uint Binormal, Colour;
            public Vector4 Uv;
        }

        public readonly List<Vertex> Vertices = [];
        /// <summary>What each of the bone table's entries is: a bone of the model, or once assembled a matrix of the character.</summary>
        public int[] Bones = [];

        public ShaderPart In( int start, bool rigid ) {
            var moved = new ShaderPart { Bones = [.. Bones.Select( b => rigid ? start : b + start )] };
            moved.Vertices.AddRange( Vertices );
            return moved;
        }

        /// <summary>Eight bytes the way the game reads them out of four shorts.</summary>
        public static ulong Pack( byte[] eight ) {
            ulong all = 0;
            for( var i = 0; i < Math.Min( 8, eight?.Length ?? 0 ); i++ ) all |= ( ulong )eight[i] << ( i % 4 * 16 + i / 4 * 8 );
            return all;
        }
    }

    /// <summary>
    /// A material with a shader package that the game does not have (a mod's own): runs the package's very programs, those that blend a
    /// skinned model into the finished picture, with the material's keys, values and textures. What the game's lighting would add is not there.
    /// </summary>
    public sealed class ModShader : IDisposable {
        public string Problem { get; private set; } = "";
        private VertexShader Vs;
        private PixelShader Ps;
        private InputLayout Layout;
        private Buffer Material, Ones;
        private string[] VsBindings = [], PsBindings = [];
        private readonly Dictionary<uint, string> Textures = [];

        private ModShader() { }

        public static ModShader Load( Device device, byte[] mtrl, byte[] shpk ) {
            var result = new ModShader();
            try { result.Read( device, mtrl, shpk ); }
            catch( Exception e ) {
                Dalamud.Error( e, "A mod's shader package could not be used in the preview" );
                result.Problem = e.Message;
            }
            return result;
        }

        private void Read( Device device, byte[] mtrl, byte[] shpk ) {
            var (keys, values) = ReadMaterial( mtrl );
            var file = new ShpkFile( new BinaryReader( new MemoryStream( shpk ) ), false );
            var (vertex, pixel) = file.Drawn( keys );
            Vs = new VertexShader( device, vertex.Program );
            Ps = new PixelShader( device, pixel.Program );
            (VsBindings, PsBindings) = ([.. vertex.Bindings], [.. pixel.Bindings]);

            using var code = new ShaderBytecode( vertex.Program );
            using var look = new ShaderReflection( code );
            var elements = new List<InputElement>();
            for( var i = 0; i < look.Description.InputParameters; i++ ) {
                var p = look.GetInputParameterDescription( i );
                if( p.SemanticName.StartsWith( "SV_", StringComparison.OrdinalIgnoreCase ) ) continue; // counted by the graphics card
                var whole = p.ComponentType == RegisterComponentType.UInt32;
                var (format, offset) = (p.SemanticName.ToUpperInvariant(), p.SemanticIndex) switch {
                    ("POSITION", 0) => (Format.R32G32B32_Float, 0),
                    ("BLENDWEIGHT", _) => (Format.R16G16B16A16_UInt, 12),
                    ("BLENDINDICES", _) => (Format.R16G16B16A16_UInt, 20),
                    ("NORMAL", _) => (Format.R32G32B32A32_Float, 28),
                    ("COLOR", _) => (Format.R8G8B8A8_UNorm, 48),
                    ("TEXCOORD", _) => (Format.R32G32B32A32_Float, 52),
                    _ => (whole ? Format.R8G8B8A8_UInt : Format.R8G8B8A8_UNorm, 44),
                };
                elements.Add( new( p.SemanticName, p.SemanticIndex, format, offset, 0 ) );
            }
            Layout = new InputLayout( device, vertex.Program, [.. elements] );

            // The material's values: the package's own, then what the material says
            var parameters = new float[Math.Max( 64, file.MaterialParameters.Select( p => p.Offset.Value / 4 + 4 ).DefaultIfEmpty( 0 ).Max() + 3 ) / 4 * 4 + 4];
            foreach( var p in file.MaterialParameters ) {
                var value = values.GetValueOrDefault( p.Id.Value ) ?? ( file.HasDefaultMaterialValues.Value ? p.Default : null );
                for( var i = 0; i < Math.Min( value?.Length ?? 0, ( int )p.Size.Value / 4 ); i++ ) parameters[p.Offset.Value / 4 + i] = value[i];
            }
            Material = Buffer.Create( device, BindFlags.ConstantBuffer, parameters );
            Ones = Buffer.Create( device, BindFlags.ConstantBuffer, Enumerable.Repeat( 1f, 1024 ).ToArray() );
        }

        /// <summary>A material's choices for its shader; its textures are kept by the sampler they are for.</summary>
        private (Dictionary<uint, uint> Keys, Dictionary<uint, float[]> Values) ReadMaterial( byte[] b ) {
            int tables = BitConverter.ToUInt16( b, 6 ), strings = BitConverter.ToUInt16( b, 8 ), entries = b[12] + b[13] + b[14], text = 16 + entries * 4;
            string Text( int at ) { var end = Array.IndexOf( b, ( byte )0, text + at ); return Encoding.UTF8.GetString( b, text + at, end - text - at ); }
            var textures = Enumerable.Range( 0, b[12] ).Select( i => Text( BitConverter.ToUInt16( b, 16 + i * 4 ) ) ).ToArray();
            var o = text + strings + b[15] + tables;
            int count = BitConverter.ToUInt16( b, o + 2 ), constants = BitConverter.ToUInt16( b, o + 4 ), samplers = BitConverter.ToUInt16( b, o + 6 );
            o += 12;
            var keys = new Dictionary<uint, uint>();
            for( var i = 0; i < count; i++, o += 8 ) keys[BitConverter.ToUInt32( b, o )] = BitConverter.ToUInt32( b, o + 4 );
            var data = o + constants * 8 + samplers * 12;
            var values = new Dictionary<uint, float[]>();
            for( var i = 0; i < constants; i++, o += 8 ) {
                int from = data + BitConverter.ToUInt16( b, o + 4 ), size = BitConverter.ToUInt16( b, o + 6 );
                if( from + size <= b.Length ) values[BitConverter.ToUInt32( b, o )] = MemoryMarshal.Cast<byte, float>( b.AsSpan( from, size / 4 * 4 ) ).ToArray();
            }
            for( var i = 0; i < samplers; i++, o += 12 ) if( b[o + 8] < textures.Length ) Textures[BitConverter.ToUInt32( b, o )] = textures[b[o + 8]];
            return (keys, values);
        }

        /// <param name="texture">The picture behind a game path, plain white for none.</param>
        public void Draw( DeviceContext ctx, Buffer vertices, int count, ShaderResourceView joints, Buffer camera, Buffer common, SamplerState sampler, Func<string, ShaderResourceView> texture ) {
            if( Layout == null ) return;
            ctx.InputAssembler.InputLayout = Layout;
            ctx.InputAssembler.SetVertexBuffers( 0, new VertexBufferBinding( vertices, Marshal.SizeOf<ShaderPart.Vertex>(), 0 ) );
            ctx.VertexShader.Set( Vs );
            ctx.PixelShader.Set( Ps );
            var used = new List<(CommonShaderStage, int)>();
            foreach( var (stage, bindings) in new (CommonShaderStage, string[])[] { (ctx.VertexShader, VsBindings), (ctx.PixelShader, PsBindings) } ) foreach( var binding in bindings ) {
                var equals = binding.IndexOf( '=' );
                var (kind, slot, name) = (binding[0], int.Parse( binding.AsSpan( 1, equals - 1 ) ), binding[( equals + 1 )..]);
                if( kind == 'C' ) stage.SetConstantBuffer( slot, name switch { "g_CameraParameter" => camera, "g_PbrParameterCommon" => common, "g_MaterialParameter" => Material, _ => Ones } );
                else if( kind == 'S' ) stage.SetSampler( slot, sampler );
                else {
                    stage.SetShaderResource( slot, name.StartsWith( "g_JointMatrixArray" ) ? joints : Textures.TryGetValue( Crc32.Get( name, 0xFFFFFFFFu ), out var path ) ? texture( path ) : name.StartsWith( "g_SamplerLight" ) ? texture( null ) : null ); // evenly lit
                    used.Add( (stage, slot) );
                }
            }
            ctx.Draw( count, 0 );
            foreach( var (stage, slot) in used ) stage.SetShaderResource( slot, null );
        }

        public void Dispose() { Vs?.Dispose(); Ps?.Dispose(); Layout?.Dispose(); Material?.Dispose(); Ones?.Dispose(); }
    }
}
