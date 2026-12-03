using Dalamud.Interface;
using Hexa.NET.ImGui;
using System.Numerics;

namespace VfxEditor.App;

/// <summary>
/// Font setup. Dear ImGui 1.92 loads glyphs on demand, so the Chinese UI font needs no glyph ranges.
/// FontAwesome 7.1 matches the icon codepoints upstream uses (FontAwesomeIcon).
/// </summary>
internal static unsafe class Fonts {
    public const float BaseSize = 16f;

    public static void Load( float scale ) {
        var io = ImGui.GetIO();
        var size = MathF.Round( BaseSize * scale );
        var assets = Path.Combine( AppContext.BaseDirectory, "Assets" );
        var iconPath = Path.Combine( assets, "FontAwesome710FreeSolid.otf" );
        var monoPath = Path.Combine( assets, "Inconsolata-Regular.ttf" );

        var ui = FindCjkFont();
        ImFontPtr main = ui != null ? io.Fonts.AddFontFromFileTTF( ui, size ) : io.Fonts.AddFontDefault();
        if( File.Exists( iconPath ) ) Merge( iconPath, size * 0.9f, monoSpaceIcons: true );

        UiBuilder.DefaultFont = main;
        UiBuilder.IconFont = File.Exists( iconPath ) ? io.Fonts.AddFontFromFileTTF( iconPath, size * 0.95f ) : main;
        UiBuilder.MonoFont = File.Exists( monoPath ) ? io.Fonts.AddFontFromFileTTF( monoPath, size ) : main;
        if( File.Exists( monoPath ) && ui != null ) Merge( ui, size, monoSpaceIcons: false ); // CJK inside mono text
        io.FontDefault = main;
    }

    private static void Merge( string path, float size, bool monoSpaceIcons ) {
        var config = ImGui.ImFontConfig();
        config.MergeMode = true;
        config.PixelSnapH = true;
        if( monoSpaceIcons ) config.GlyphMinAdvanceX = size;
        ImGui.GetIO().Fonts.AddFontFromFileTTF( path, size, config );
    }

    private static string FindCjkFont() {
        var fonts = Environment.GetFolderPath( Environment.SpecialFolder.Fonts );
        foreach( var name in new[] { "msyh.ttc", "msyh.ttf", "Deng.ttf", "simhei.ttf" } ) {
            var path = Path.Combine( fonts, name );
            if( File.Exists( path ) ) return path;
        }
        return null;
    }
}

/// <summary>Dark theme close to Dalamud's default so upstream colours read the same.</summary>
internal static class Style {
    public static void Apply( float scale ) {
        ImGui.StyleColorsDark();
        var style = ImGui.GetStyle();
        style.WindowRounding = 4;
        style.ChildRounding = 3;
        style.FrameRounding = 3;
        style.PopupRounding = 3;
        style.GrabRounding = 3;
        style.TabRounding = 3;
        style.ScrollbarRounding = 4;
        style.WindowPadding = new Vector2( 8, 8 );
        style.FramePadding = new Vector2( 6, 4 );
        style.ItemSpacing = new Vector2( 8, 5 );
        style.WindowBorderSize = 1;

        var c = style.Colors;
        c[( int )ImGuiCol.WindowBg] = new Vector4( 0.06f, 0.06f, 0.07f, 0.97f );
        c[( int )ImGuiCol.ChildBg] = new Vector4( 0, 0, 0, 0 );
        c[( int )ImGuiCol.PopupBg] = new Vector4( 0.08f, 0.08f, 0.09f, 0.98f );
        c[( int )ImGuiCol.FrameBg] = new Vector4( 0.18f, 0.18f, 0.19f, 0.6f );
        c[( int )ImGuiCol.FrameBgHovered] = new Vector4( 0.26f, 0.26f, 0.27f, 0.6f );
        c[( int )ImGuiCol.FrameBgActive] = new Vector4( 0.3f, 0.3f, 0.32f, 0.7f );
        c[( int )ImGuiCol.TitleBg] = new Vector4( 0.10f, 0.10f, 0.11f, 1f );
        c[( int )ImGuiCol.TitleBgActive] = new Vector4( 0.16f, 0.16f, 0.18f, 1f );
        c[( int )ImGuiCol.Header] = new Vector4( 0.25f, 0.25f, 0.26f, 0.6f );
        c[( int )ImGuiCol.HeaderHovered] = new Vector4( 0.32f, 0.32f, 0.34f, 0.7f );
        c[( int )ImGuiCol.HeaderActive] = new Vector4( 0.38f, 0.38f, 0.4f, 0.8f );
        c[( int )ImGuiCol.Button] = new Vector4( 0.24f, 0.24f, 0.25f, 0.7f );
        c[( int )ImGuiCol.ButtonHovered] = new Vector4( 0.32f, 0.32f, 0.34f, 0.8f );
        c[( int )ImGuiCol.ButtonActive] = new Vector4( 0.4f, 0.4f, 0.42f, 0.9f );
        c[( int )ImGuiCol.Tab] = new Vector4( 0.16f, 0.16f, 0.17f, 1f );
        c[( int )ImGuiCol.TabHovered] = new Vector4( 0.32f, 0.32f, 0.34f, 1f );
        c[( int )ImGuiCol.TabSelected] = new Vector4( 0.26f, 0.26f, 0.28f, 1f );
        c[( int )ImGuiCol.CheckMark] = new Vector4( 0.86f, 0.86f, 0.86f, 1f );
        c[( int )ImGuiCol.SliderGrab] = new Vector4( 0.6f, 0.6f, 0.62f, 1f );
        c[( int )ImGuiCol.MenuBarBg] = new Vector4( 0.12f, 0.12f, 0.13f, 1f );

        style.ScaleAllSizes( scale );
    }
}
