using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>Environment cube maps for reflections; the editor's own texture code only reads flat ones.</summary>
    internal sealed class CubeTextures( SharpDX.Direct3D11.Device device ) : IDisposable {
        private readonly Dictionary<string, ShaderResourceView> Views = [];

        public ShaderResourceView Get( string path ) {
            path = path.TrimEnd( ( char )0 );
            if( Views.TryGetValue( path, out var view ) ) return view;
            try { view = Load( EffectMod.Resolve( path ) is { } file ? File.ReadAllBytes( file ) : Dalamud.DataManager.GetFile( path )?.Data ); }
            catch( Exception e ) { Dalamud.Error( e, $"Cube map {path}" ); }
            return Views[path] = view;
        }

        private ShaderResourceView Load( byte[] data ) {
            if( data == null || data.Length < 80 || ( BitConverter.ToUInt32( data, 0 ) & 0x02000000 ) == 0 ) return null; // not a cube
            int size = BitConverter.ToUInt16( data, 8 ), mips = data[14];
            var (format, block) = BitConverter.ToUInt32( data, 4 ) switch {
                0x3420 => (Format.BC1_UNorm, 8), 0x3430 => (Format.BC2_UNorm, 16), 0x3431 => (Format.BC3_UNorm, 16), 0x6432 => (Format.BC7_UNorm, 16), _ => (Format.Unknown, 0),
            };
            if( block == 0 || size == 0 || mips == 0 ) return null;
            var pin = GCHandle.Alloc( data, GCHandleType.Pinned );
            try {
                // The file has all six sides of one size, then of the next; the card wants all sizes of one side.
                var parts = new DataRectangle[6 * mips];
                var at = 80;
                for( var mip = 0; mip < mips; mip++ ) {
                    var blocks = Math.Max( 1, ( size >> mip ) + 3 >> 2 );
                    for( var side = 0; side < 6; side++, at += blocks * blocks * block ) {
                        if( at + blocks * blocks * block > data.Length ) return null;
                        parts[side * mips + mip] = new DataRectangle( pin.AddrOfPinnedObject() + at, blocks * block );
                    }
                }
                using var texture = new Texture2D( device, new Texture2DDescription {
                    Width = size, Height = size, MipLevels = mips, ArraySize = 6, Format = format, SampleDescription = new SampleDescription( 1, 0 ),
                    Usage = ResourceUsage.Immutable, BindFlags = BindFlags.ShaderResource, OptionFlags = ResourceOptionFlags.TextureCube,
                }, parts );
                return new ShaderResourceView( device, texture );
            }
            finally { pin.Free(); }
        }

        public void Dispose() { foreach( var view in Views.Values ) view?.Dispose(); }
    }
}
