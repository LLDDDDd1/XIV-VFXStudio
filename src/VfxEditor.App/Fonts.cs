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

    /// <summary>Flat greys in the manner of Blender, one accent, tighter rows.</summary>
    private static void Docked( ImGuiStylePtr style ) {
        style.WindowRounding = style.ChildRounding = 0;
        style.FrameRounding = style.GrabRounding = style.TabRounding = 4;
        style.PopupRounding = style.ScrollbarRounding = 5;
        style.WindowPadding = new Vector2( 8, 7 );
        style.FramePadding = new Vector2( 7, 3 );
        style.ItemSpacing = new Vector2( 6, 4 );
        style.ItemInnerSpacing = new Vector2( 6, 4 );
        style.IndentSpacing = 16;
        style.ScrollbarSize = 11;
        style.GrabMinSize = 9;
        style.WindowBorderSize = style.FrameBorderSize = style.TabBorderSize = 0;
        style.PopupBorderSize = 1;
        style.DockingSeparatorSize = 2;
        style.TabBarOverlineSize = 0;

        static Vector4 Grey( float v, float a = 1 ) => new( v, v, v * 1.02f, a );
        var accent = Gui.Accent;
        var bright = new Vector4( 0.36f, 0.55f, 0.82f, 1 );
        void Set( Vector4 color, params ImGuiCol[] parts ) { foreach( var part in parts ) ImGui.GetStyle().Colors[( int )part] = color; }
        Set( Grey( 0.88f ), ImGuiCol.Text, ImGuiCol.CheckMark );
        Set( Grey( 0.52f ), ImGuiCol.TextDisabled );
        Set( Grey( 0.19f ), ImGuiCol.WindowBg );
        Set( Grey( 0, 0 ), ImGuiCol.ChildBg );
        Set( Grey( 0.23f, 0.99f ), ImGuiCol.PopupBg ); // lighter than the fields (0.13), so sliders and boxes in menus show
        Set( Grey( 0.10f ), ImGuiCol.MenuBarBg, ImGuiCol.TitleBg, ImGuiCol.TitleBgActive, ImGuiCol.TitleBgCollapsed, ImGuiCol.DockingEmptyBg, ImGuiCol.Separator );
        Set( Grey( 0.30f, 0.6f ), ImGuiCol.Border );
        Set( Grey( 0.13f ), ImGuiCol.FrameBg );
        Set( Grey( 0.17f ), ImGuiCol.FrameBgHovered );
        Set( Grey( 0.21f ), ImGuiCol.FrameBgActive );
        Set( Grey( 0.30f ), ImGuiCol.Button );
        Set( Grey( 0.37f ), ImGuiCol.ButtonHovered );
        Set( accent, ImGuiCol.ButtonActive, ImGuiCol.SliderGrab, ImGuiCol.TextSelectedBg, ImGuiCol.HeaderActive, ImGuiCol.DockingPreview );
        Set( bright, ImGuiCol.SliderGrabActive, ImGuiCol.SeparatorHovered, ImGuiCol.SeparatorActive, ImGuiCol.ResizeGripActive, ImGuiCol.NavCursor );
        Set( new Vector4( 0.24f, 0.33f, 0.46f, 1 ), ImGuiCol.Header );
        Set( Grey( 0.28f ), ImGuiCol.HeaderHovered );
        Set( Grey( 0.10f ), ImGuiCol.Tab, ImGuiCol.TabDimmed );
        Set( Grey( 0.26f ), ImGuiCol.TabHovered );
        Set( Grey( 0.19f ), ImGuiCol.TabSelected, ImGuiCol.TabDimmedSelected );
        Set( Grey( 0, 0 ), ImGuiCol.ScrollbarBg, ImGuiCol.ResizeGrip );
        Set( Grey( 0.32f ), ImGuiCol.ScrollbarGrab );
        Set( Grey( 0.40f ), ImGuiCol.ScrollbarGrabHovered, ImGuiCol.ScrollbarGrabActive );
        Set( Grey( 0.14f ), ImGuiCol.TableHeaderBg );
    }
}
