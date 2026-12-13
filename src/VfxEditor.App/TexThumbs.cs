using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Formats.TextureFormat;
using VfxEditor.Formats.TextureFormat.Textures;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Pictures of .tex / .atex files (on disk or in the game), made once and kept for a while, to show on hover.</summary>
internal static unsafe class TexThumbs {
    private static readonly Dictionary<string, TexturePreview?> Made = new( StringComparer.OrdinalIgnoreCase );
    private static readonly LinkedList<string> Order = new();
    private static int MadeFrame = -1;

    public static bool IsTexture( string path ) => path.EndsWith( ".tex", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( ".atex", StringComparison.OrdinalIgnoreCase );

    /// <summary>The picture, or null while it is not made (one is made a frame) or cannot be.</summary>
    public static TexturePreview? Get( string path ) {
        if( Made.TryGetValue( path, out var known ) ) return known;
        if( MadeFrame == ImGui.GetFrameCount() ) return null;
        MadeFrame = ImGui.GetFrameCount();
        TexturePreview? picture = null;
        try {
            var data = File.Exists( path ) ? TextureDataFile.LoadFromLocal( path ) : VfxEditor.Dalamud.GameFileExists( path ) ? VfxEditor.Dalamud.DataManager.GetFile<TextureDataFile>( path ) : null;
            if( data is { ValidFormat: true } ) picture = new TexturePreview( data, false, path );
        }
        catch( Exception e ) { VfxEditor.Dalamud.Error( e, $"No picture of {path}" ); }
        Made[path] = picture;
        Order.AddLast( path );
        while( Order.Count > 48 ) {
            var old = Order.First!.Value;
            Order.RemoveFirst();
            if( Made.Remove( old, out var gone ) && gone?.Wrap is { } wrap ) {
                Plugin.TextureManager.Wraps.Remove( wrap );
                wrap.Dispose();
            }
        }
        return picture;
    }

    /// <summary>Draws the picture fitted in a square, with its size and format underneath.</summary>
    public static void Draw( string path, float side = 256 ) {
        var picture = Get( path );
        side *= ImGuiHelpers.GlobalScale;
        if( picture?.Wrap == null ) {
            Gui.TextDisabled( Made.ContainsKey( path ) ? "（无法预览这张贴图）¦(this texture cannot be shown)" : "正在读取贴图…¦Reading the texture…" );
            return;
        }
        var scale = side / Math.Max( picture.Width, picture.Height );
        var size = new Vector2( picture.Width, picture.Height ) * scale;
        var at = ImGui.GetCursorScreenPos();
        // A checkerboard behind shows where it is see-through
        var draw = ImGui.GetWindowDrawList();
        var cell = 12 * ImGuiHelpers.GlobalScale;
        for( var y = 0f; y < size.Y; y += cell )
            for( var x = 0f; x < size.X; x += cell )
                draw.AddRectFilled( at + new Vector2( x, y ), at + Vector2.Min( new Vector2( x + cell, y + cell ), size ), ( ( int )( x / cell ) + ( int )( y / cell ) ) % 2 == 0 ? 0xFF505050u : 0xFF3A3A3Au );
        ImGui.Image( new ImTextureRef( null, new ImTextureID( ( nint )picture.Wrap.Handle.Handle ) ), size );
        Gui.TextDisabled( $"{picture.Width} × {picture.Height}  ·  {picture.Format}  ·  {picture.MipLevels} mip" );
    }

    /// <summary>A tooltip with the picture, for a hovered row.</summary>
    public static void Tooltip( string path, string text ) {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted( text );
        ImGui.Separator();
        Draw( path );
        ImGui.EndTooltip();
    }
}
