using System;
using System.IO;
using System.IO.Compression;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.Standalone.Preview;

/// <summary>Copies a render target to the CPU and writes it as PNG (used for self-tests and AI previews).</summary>
public static class FrameCapture {
    public static void SavePng( Device device, Texture2D source, string path ) {
        var png = CapturePng( device, source );
        Directory.CreateDirectory( Path.GetDirectoryName( Path.GetFullPath( path ) )! );
        File.WriteAllBytes( path, png );
    }

    public static byte[] CapturePng( Device device, Texture2D source ) {
        var rgba = ReadRgba( device, source, out var width, out var height );
        return EncodePng( width, height, rgba );
    }

    /// <summary>Copies a GPU texture to CPU memory as tightly packed RGBA8 (alpha forced opaque).</summary>
    public static byte[] ReadRgba( Device device, Texture2D source, out int width, out int height ) {
        var desc = source.Description;
        desc.Usage = ResourceUsage.Staging;
        desc.BindFlags = BindFlags.None;
        desc.CpuAccessFlags = CpuAccessFlags.Read;
        desc.OptionFlags = ResourceOptionFlags.None;
        desc.MipLevels = 1;
        desc.ArraySize = 1;
        desc.SampleDescription = new SampleDescription( 1, 0 );
        using var staging = new Texture2D( device, desc );
        var ctx = device.ImmediateContext;
        ctx.CopyResource( source, staging );

        width = desc.Width;
        height = desc.Height;
        var bgra = desc.Format is Format.B8G8R8A8_UNorm or Format.B8G8R8A8_UNorm_SRgb;
        var rgba = new byte[width * height * 4];
        var box = ctx.MapSubresource( staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None );
        try {
            unsafe {
                for( var y = 0; y < height; y++ ) {
                    var row = new ReadOnlySpan<byte>( ( byte* )box.DataPointer + y * box.RowPitch, width * 4 );
                    row.CopyTo( rgba.AsSpan( y * width * 4, width * 4 ) );
                }
            }
        }
        finally {
            ctx.UnmapSubresource( staging, 0 );
        }
        if( bgra ) for( var i = 0; i < rgba.Length; i += 4 ) ( rgba[i], rgba[i + 2] ) = ( rgba[i + 2], rgba[i] );
        for( var i = 3; i < rgba.Length; i += 4 ) rgba[i] = 255;
        return rgba;
    }

    public static byte[] EncodePng( int width, int height, byte[] rgba ) {
        using var raw = new MemoryStream();
        for( var y = 0; y < height; y++ ) {
            raw.WriteByte( 0 ); // filter: none
            raw.Write( rgba, y * width * 4, width * 4 );
        }
        using var png = new MemoryStream();
        png.Write( [137, 80, 78, 71, 13, 10, 26, 10] );
        var ihdr = new byte[13];
        WriteBE( ihdr, 0, width );
        WriteBE( ihdr, 4, height );
        ihdr[8] = 8; ihdr[9] = 6; // 8-bit RGBA
        Chunk( png, "IHDR", ihdr );
        using( var z = new MemoryStream() ) {
            using( var zs = new ZLibStream( z, CompressionLevel.Fastest, true ) ) raw.WriteTo( zs );
            Chunk( png, "IDAT", z.ToArray() );
        }
        Chunk( png, "IEND", [] );
        return png.ToArray();
    }

    private static void Chunk( Stream s, string type, byte[] data ) {
        var len = new byte[4];
        WriteBE( len, 0, data.Length );
        s.Write( len );
        var typeBytes = System.Text.Encoding.ASCII.GetBytes( type );
        s.Write( typeBytes );
        s.Write( data );
        var crc = new byte[4];
        WriteBE( crc, 0, ( int )Crc( typeBytes, data ) );
        s.Write( crc );
    }

    private static void WriteBE( byte[] b, int o, int v ) { b[o] = ( byte )( v >> 24 ); b[o + 1] = ( byte )( v >> 16 ); b[o + 2] = ( byte )( v >> 8 ); b[o + 3] = ( byte )v; }

    private static uint Crc( byte[] a, byte[] b ) {
        var c = 0xFFFFFFFFu;
        foreach( var arr in new[] { a, b } ) {
            foreach( var x in arr ) {
                c ^= x;
                for( var k = 0; k < 8; k++ ) c = ( c & 1 ) != 0 ? 0xEDB88320u ^ ( c >> 1 ) : c >> 1;
            }
        }
        return c ^ 0xFFFFFFFFu;
    }
}
