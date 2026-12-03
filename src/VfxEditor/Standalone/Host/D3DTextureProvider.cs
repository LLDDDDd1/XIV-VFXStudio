using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Hexa.NET.ImGui;
using Lumina.Data.Files;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using Device = SharpDX.Direct3D11.Device;

namespace VfxEditor.Standalone.Host;

/// <summary>A D3D11 texture + shader resource view usable as an ImGui texture id.</summary>
public sealed class D3DTextureWrap : IDalamudTextureWrap {
    private Texture2D Texture;
    private ShaderResourceView View;
    public int Width { get; }
    public int Height { get; }
    public ImTextureID Handle => new( View?.NativePointer ?? 0 );

    public D3DTextureWrap( Device device, int width, int height, int pitch, Format format, ReadOnlySpan<byte> data ) {
        Width = width;
        Height = height;
        unsafe {
            fixed( byte* ptr = data ) {
                Texture = new Texture2D( device, new Texture2DDescription {
                    Width = width,
                    Height = height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = format,
                    SampleDescription = new SampleDescription( 1, 0 ),
                    Usage = ResourceUsage.Immutable,
                    BindFlags = BindFlags.ShaderResource,
                }, new SharpDX.DataRectangle( ( nint )ptr, pitch ) );
            }
        }
        View = new ShaderResourceView( device, Texture );
    }

    public void Dispose() {
        View?.Dispose();
        Texture?.Dispose();
        View = null;
        Texture = null;
    }
}

public sealed class LoadedSharedTexture( IDalamudTextureWrap wrap ) : ISharedImmediateTexture {
    public IDalamudTextureWrap GetWrapOrEmpty() => wrap;
    public IDalamudTextureWrap GetWrapOrDefault( IDalamudTextureWrap defaultWrap = null ) => wrap ?? defaultWrap;
    public bool TryGetWrap( out IDalamudTextureWrap texture, out Exception exception ) {
        texture = wrap;
        exception = null;
        return wrap != null;
    }
}

/// <summary>Texture service for the desktop host: raw uploads and game icons/textures read through Lumina.</summary>
public sealed class D3DTextureProvider( Device device ) : StandaloneTextureProvider {
    private readonly Dictionary<string, ISharedImmediateTexture> Cache = new( StringComparer.OrdinalIgnoreCase );

    public override IDalamudTextureWrap CreateFromRaw( RawImageSpecification spec, ReadOnlySpan<byte> bytes, string debugName = null ) {
        if( spec.Width <= 0 || spec.Height <= 0 || bytes.Length < spec.Pitch * spec.Height ) return null;
        // Single-channel effect textures (A8) decode to RGB = 0 with the shape in alpha. The game uses them as masks,
        // so upload them as white + alpha; otherwise every glow multiplied by them would render black.
        if( spec.DxgiFormat == 28 && IsAlphaOnly( bytes ) ) {
            var copy = bytes.ToArray();
            for( var i = 0; i < copy.Length; i += 4 ) { copy[i] = 255; copy[i + 1] = 255; copy[i + 2] = 255; }
            return new D3DTextureWrap( device, spec.Width, spec.Height, spec.Pitch, ( Format )spec.DxgiFormat, copy );
        }
        return new D3DTextureWrap( device, spec.Width, spec.Height, spec.Pitch, ( Format )spec.DxgiFormat, bytes );
    }

    private static bool IsAlphaOnly( ReadOnlySpan<byte> rgba ) {
        var anyAlpha = false;
        for( var i = 0; i + 3 < rgba.Length; i += 4 ) {
            if( rgba[i] != 0 || rgba[i + 1] != 0 || rgba[i + 2] != 0 ) return false;
            anyAlpha |= rgba[i + 3] != 0;
        }
        return anyAlpha;
    }

    public override ISharedImmediateTexture GetFromGameIcon( GameIconLookup lookup ) {
        var hd = GetIconPath( lookup with { hiRes = true } );
        if( Dalamud.GameFileExists( hd ) ) return GetFromGame( hd );
        return GetFromGame( GetIconPath( lookup with { hiRes = false } ) );
    }

    public override ISharedImmediateTexture GetFromFile( string path ) => GetFromGame( path );

    private ISharedImmediateTexture GetFromGame( string path ) {
        if( Cache.TryGetValue( path, out var cached ) ) return cached;
        IDalamudTextureWrap wrap = null;
        try {
            var tex = File.Exists( path ) ? Dalamud.DataManager?.GameData.GetFileFromDisk<TexFile>( path ) : Dalamud.DataManager?.GetFile<TexFile>( path );
            if( tex != null ) {
                var data = tex.ImageData; // B8G8R8A8
                wrap = new D3DTextureWrap( device, tex.Header.Width, tex.Header.Height, tex.Header.Width * 4, Format.B8G8R8A8_UNorm, data );
            }
        }
        catch( Exception e ) {
            Dalamud.Error( e, $"Could not load texture {path}" );
        }
        var shared = new LoadedSharedTexture( wrap );
        Cache[path] = shared;
        return shared;
    }
}
