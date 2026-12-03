using System;
using System.Runtime.InteropServices;

namespace Penumbra.String {
    /// <summary>Minimal stand-in for Penumbra.String's ByteString as used by upstream D3DCompiler.</summary>
    public sealed class ByteString {
        public static readonly ByteString Empty = new( Array.Empty<byte>() );
        private readonly byte[] Bytes;
        private ByteString( byte[] bytes ) { Bytes = bytes; }
        public unsafe ByteString( byte* ptr ) { Bytes = ptr == null ? [] : new ReadOnlySpan<byte>( ptr, MemoryMarshal.CreateReadOnlySpanFromNullTerminated( ptr ).Length ).ToArray(); }
        public ByteString Clone() => new( ( byte[] )Bytes.Clone() );
        public override string ToString() => System.Text.Encoding.UTF8.GetString( Bytes );
    }
}
