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
internal static unsafe class Style {
    private static ImGuiStyle? Fresh;

    public static void Apply( float scale, bool docked = false ) {
        var style = ImGui.GetStyle();
        // Scaling adds up, so every look starts from the untouched style.
        Fresh ??= *style.Handle;
        *style.Handle = Fresh.Value;
        ImGui.StyleColorsDark();
        if( docked ) {
            Docked( style );
            style.ScaleAllSizes( scale );
            return;
        }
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

    /// <summary>Adobe After Effects Spectrum Dark palette: pure neutral graphite surfaces, 2px dark gutters, Spectrum Blue focus.</summary>
    private static void Docked( ImGuiStylePtr style ) {
        style.WindowRounding = style.ChildRounding = 0;
        style.FrameRounding = style.GrabRounding = 4;
        style.TabRounding = 3;
        style.PopupRounding = style.ScrollbarRounding = 5;
        style.WindowPadding = new Vector2( 8, 7 );
        style.FramePadding = new Vector2( 7, 3 );
        style.ItemSpacing = new Vector2( 6, 4 );
        style.ItemInnerSpacing = new Vector2( 6, 4 );
        style.IndentSpacing = 16;
        style.ScrollbarSize = 10;
        style.GrabMinSize = 10;
        style.WindowBorderSize = 0;
        style.FrameBorderSize = 1;
        style.TabBorderSize = 0;
        style.PopupBorderSize = 1;
        style.DockingSeparatorSize = 2;
        style.TabBarOverlineSize = 2;

        static Vector4 Neutral( float v, float a = 1 ) => new( v, v, v, a );
        var accent = Gui.Accent;
        var activeBlue = Gui.AeBlueActive;
        var scrubBlue = Gui.AeScrubBlue;
        void Set( Vector4 color, params ImGuiCol[] parts ) { foreach( var part in parts ) ImGui.GetStyle().Colors[( int )part] = color; }

        Set( Neutral( 0.937f ), ImGuiCol.Text );
        Set( Neutral( 0.557f ), ImGuiCol.TextDisabled );
        Set( scrubBlue, ImGuiCol.CheckMark );
        Set( Gui.AePanelBg, ImGuiCol.WindowBg );
        Set( Neutral( 0, 0 ), ImGuiCol.ChildBg );
        Set( new Vector4( 0.149f, 0.149f, 0.149f, 0.99f ), ImGuiCol.PopupBg );
        Set( Gui.AeTopbarBg, ImGuiCol.MenuBarBg, ImGuiCol.TitleBg, ImGuiCol.TitleBgActive, ImGuiCol.TitleBgCollapsed, ImGuiCol.Tab, ImGuiCol.TabDimmed, ImGuiCol.TableHeaderBg );
        Set( Gui.AeGutter, ImGuiCol.DockingEmptyBg, ImGuiCol.Separator );
        Set( new Vector4( 0.231f, 0.231f, 0.231f, 0.85f ), ImGuiCol.Border );
        Set( Gui.AeViewportBg, ImGuiCol.FrameBg );
        Set( Neutral( 0.125f ), ImGuiCol.FrameBgHovered );
        Set( Neutral( 0.165f ), ImGuiCol.FrameBgActive );
        Set( Gui.AeInputBg, ImGuiCol.Button );
        Set( Neutral( 0.255f ), ImGuiCol.ButtonHovered );
        Set( accent, ImGuiCol.ButtonActive, ImGuiCol.HeaderActive, ImGuiCol.DockingPreview );
        Set( activeBlue, ImGuiCol.SliderGrab, ImGuiCol.TabSelectedOverline, ImGuiCol.NavCursor, ImGuiCol.SeparatorHovered, ImGuiCol.SeparatorActive, ImGuiCol.ResizeGripActive );
        Set( scrubBlue, ImGuiCol.SliderGrabActive );
        Set( new Vector4( 0.078f, 0.451f, 0.902f, 0.35f ), ImGuiCol.TextSelectedBg );
        Set( Gui.AeSelectedBg, ImGuiCol.Header );
        Set( Gui.AeCardBg, ImGuiCol.HeaderHovered );
        Set( new Vector4( 0.19f, 0.19f, 0.19f, 1 ), ImGuiCol.TabHovered );
        Set( Gui.AePanelBg, ImGuiCol.TabSelected, ImGuiCol.TabDimmedSelected );
        Set( new Vector4( 0.149f, 0.502f, 0.922f, 0.45f ), ImGuiCol.TabDimmedSelectedOverline );
        Set( Neutral( 0, 0 ), ImGuiCol.ScrollbarBg, ImGuiCol.ResizeGrip );
        Set( Neutral( 0.28f ), ImGuiCol.ScrollbarGrab );
        Set( Neutral( 0.38f ), ImGuiCol.ScrollbarGrabHovered, ImGuiCol.ScrollbarGrabActive );
        Set( new Vector4( 1, 1, 1, 0.025f ), ImGuiCol.TableRowBgAlt );
    }
}
