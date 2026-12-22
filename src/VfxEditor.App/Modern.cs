using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// The look of the newer windows: rounded cards, coloured pills for state, large buttons with an icon for the main
/// actions, so what can be done is plain to see.
/// </summary>
internal static class Modern {
    public static readonly Vector4 Blue = Gui.Accent;
    public static readonly Vector4 ScrubBlue = Gui.AeScrubBlue;
    public static readonly Vector4 Cyan = Gui.AeCyan;
    public static readonly Vector4 Green = Gui.AeGreen;
    public static readonly Vector4 Amber = Gui.AeAmber;
    public static readonly Vector4 Red = Gui.AeRed;
    public static readonly Vector4 Grey = new( 0.557f, 0.557f, 0.557f, 1 );
    public static readonly Vector4 Purple = Gui.AeLavender;
    public static readonly Vector4 Orchid = Gui.AeOrchid;

    private static float S => ImGuiHelpers.GlobalScale;

    private static Vector4 Mix( Vector4 a, float by ) => new( a.X * by, a.Y * by, a.Z * by, a.W );

    /// <summary>A large coloured button: an icon and its words. Disabled shows it greyed and never pressed.</summary>
    public static bool Primary( FontAwesomeIcon icon, string text, Vector4 colour, bool enabled = true, float width = 0 ) {
        var label = $"{icon.ToIconString()}  {Gui.T( text )}";
        ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 6 * S );
        ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 14, 6 ) * S );
        var shown = enabled ? colour : new Vector4( 0.24f, 0.24f, 0.26f, 1 );
        ImGui.PushStyleColor( ImGuiCol.Button, shown );
        ImGui.PushStyleColor( ImGuiCol.ButtonHovered, enabled ? Mix( colour, 1.15f ) : shown );
        ImGui.PushStyleColor( ImGuiCol.ButtonActive, enabled ? Mix( colour, 0.85f ) : shown );
        ImGui.PushStyleColor( ImGuiCol.Text, enabled ? new Vector4( 1, 1, 1, 1 ) : new Vector4( 0.8f, 0.8f, 0.8f, 0.45f ) );
        var hit = ImGui.Button( $"{label}###{text}", new Vector2( width, 0 ) ) && enabled;
        ImGui.PopStyleColor( 4 );
        ImGui.PopStyleVar( 2 );
        return hit;
    }

    /// <summary>How wide a <see cref="Primary"/> (or, with <paramref name="small"/>, a <see cref="Secondary"/>) button with these words is.</summary>
    public static float Width( string text, bool small = false ) =>
        ImGui.CalcTextSize( $"{FontAwesomeIcon.Check.ToIconString()}  {Gui.T( text )}" ).X + ( small ? 20 : 28 ) * S;

    /// <summary>
    /// Instead of SameLine in a row of buttons: the next one goes on this line if it fits (its width, else as wide as
    /// the last), otherwise on the next, so a narrow panel wraps its buttons instead of cutting them off.
    /// </summary>
    public static void Flow( float next = 0 ) {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        if( next <= 0 ) next = ImGui.GetItemRectSize().X;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X; // the cursor is at the start of the next line now
        if( ImGui.GetItemRectMax().X + spacing + next <= right ) ImGui.SameLine();
    }

    /// <summary>Quiet help text that wraps to the panel instead of running off it.</summary>
    public static void Hint( string text ) {
        ImGui.PushStyleColor( ImGuiCol.Text, ImGui.GetStyle().Colors[( int )ImGuiCol.TextDisabled] );
        Gui.TextWrapped( text );
        ImGui.PopStyleColor();
    }

    public static void Flow( string nextText, bool small = false ) => Flow( Width( nextText, small ) );

    /// <summary>A quieter button for second actions, in the same shape.</summary>
    public static bool Secondary( FontAwesomeIcon icon, string text, bool enabled = true ) {
        ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 6 * S );
        ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 10, 6 ) * S );
        if( !enabled ) ImGui.BeginDisabled();
        var hit = ImGui.Button( $"{icon.ToIconString()}  {Gui.T( text )}###{text}" );
        if( !enabled ) ImGui.EndDisabled();
        ImGui.PopStyleVar( 2 );
        return hit && enabled;
    }

    /// <summary>A small icon button that lights up under the mouse; the words show as a tooltip.</summary>
    public static bool Icon( FontAwesomeIcon icon, string tooltip, string id, Vector4? colour = null ) {
        ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
        ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 4 * S );
        if( colour is { } c ) ImGui.PushStyleColor( ImGuiCol.Text, c );
        var hit = ImGui.Button( $"{icon.ToIconString()}##{id}" );
        if( colour != null ) ImGui.PopStyleColor();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( tooltip );
        return hit;
    }

    /// <summary>A rounded pill with a short state: "12 个文件", "2 个问题".</summary>
    public static void Chip( string text, Vector4 colour, FontAwesomeIcon? icon = null ) {
        var words = ( icon is { } i ? i.ToIconString() + " " : "" ) + Gui.T( text );
        var size = ImGui.CalcTextSize( words ) + new Vector2( 14, 4 ) * S;
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled( at, at + size, ImGui.GetColorU32( new Vector4( colour.X, colour.Y, colour.Z, 0.22f ) ), size.Y / 2 );
        draw.AddRect( at, at + size, ImGui.GetColorU32( new Vector4( colour.X, colour.Y, colour.Z, 0.6f ) ), size.Y / 2 );
        draw.AddText( at + new Vector2( 7, 2 ) * S, ImGui.GetColorU32( Mix( colour, 1.3f ) with { W = 1 } ), words );
        ImGui.Dummy( size );
    }

    /// <summary>An interactive rounded pill button with hover feedback (same look as Chip).</summary>
    public static bool ChipButton( string id, string text, Vector4 colour, FontAwesomeIcon? icon = null ) {
        var words = ( icon is { } i ? i.ToIconString() + " " : "" ) + Gui.T( text );
        var size = ImGui.CalcTextSize( words ) + new Vector2( 16, 4 ) * S;
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton( id, size );
        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        var draw = ImGui.GetWindowDrawList();
        var fillAlpha = active ? 0.42f : hovered ? 0.34f : 0.22f;
        var edgeAlpha = active || hovered ? 0.90f : 0.60f;
        draw.AddRectFilled( at, at + size, ImGui.GetColorU32( new Vector4( colour.X, colour.Y, colour.Z, fillAlpha ) ), size.Y / 2 );
        draw.AddRect( at, at + size, ImGui.GetColorU32( new Vector4( colour.X, colour.Y, colour.Z, edgeAlpha ) ), size.Y / 2 );
        draw.AddText( at + new Vector2( 8, 2 ) * S, ImGui.GetColorU32( Mix( colour, hovered ? 1.55f : 1.3f ) with { W = 1 } ), words );
        return hit;
    }

    /// <summary>A rounded panel; the body is drawn inside it. Height 0 grows with the content.</summary>
    public static void Card( string id, Action body, float height = 0, Vector4? edge = null ) {
        ImGui.PushStyleVar( ImGuiStyleVar.ChildRounding, 8 * S );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 12, 10 ) * S );
        ImGui.PushStyleColor( ImGuiCol.ChildBg, new Vector4( 1, 1, 1, 0.035f ) );
        ImGui.PushStyleColor( ImGuiCol.Border, edge ?? new Vector4( 1, 1, 1, 0.09f ) );
        var flags = ImGuiChildFlags.Borders | ( height == 0 ? ImGuiChildFlags.AutoResizeY : 0 );
        if( ImGui.BeginChild( id, new Vector2( 0, height ), flags ) ) body();
        ImGui.EndChild();
        ImGui.PopStyleColor( 2 );
        ImGui.PopStyleVar( 2 );
    }

    /// <summary>Words larger than the rest, for a title.</summary>
    public static void Title( string text, float scale = 1.35f ) {
        ImGui.PushFont( ImGui.GetFont(), ImGui.GetFontSize() * scale );
        ImGui.TextUnformatted( Gui.T( text ) );
        ImGui.PopFont();
    }

    /// <summary>A hint line: a coloured icon and quiet words.</summary>
    public static void Hint( FontAwesomeIcon icon, string text, Vector4? colour = null ) {
        ImGui.TextColored( colour ?? Blue, icon.ToIconString() );
        ImGui.SameLine();
        ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.72f, 0.74f, 0.78f, 1 ) );
        ImGui.PushTextWrapPos( 0 );
        ImGui.TextUnformatted( Gui.T( text ) );
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>The icon and colour of a kind of game file.</summary>
    public static (FontAwesomeIcon Icon, Vector4 Colour) Kind( string path ) => System.IO.Path.GetExtension( path ).ToLowerInvariant() switch {
        ".avfx" => (FontAwesomeIcon.Magic, Purple),
        ".tmb" => (FontAwesomeIcon.Stream, Purple),
        ".pap" => (FontAwesomeIcon.Running, Green),
        ".tex" or ".atex" => (FontAwesomeIcon.Image, Blue),
        ".mdl" => (FontAwesomeIcon.Cube, Amber),
        ".mtrl" or ".shpk" => (FontAwesomeIcon.Palette, Amber),
        ".scd" => (FontAwesomeIcon.Music, Green),
        ".sklb" or ".skp" or ".kdb" or ".pbd" => (FontAwesomeIcon.Bone, Grey),
        ".phyb" => (FontAwesomeIcon.Wind, Blue),
        _ => (FontAwesomeIcon.File, Grey),
    };
}
