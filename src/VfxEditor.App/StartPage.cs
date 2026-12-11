using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Select;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// What the effect editor shows with nothing open: the ways to begin (a blank effect, a file, a game effect, a skill), the
/// example effects as templates, the files opened last, and a place to drop files on, instead of the original links.
/// </summary>
internal sealed class StartPage( HostUi ui ) {
    private List<(string Name, string Path)>? Templates;

    /// <summary>The example effects that come with the editor: every description (.json) in examples/, found above the program.</summary>
    private static List<(string Name, string Path)> FindTemplates() {
        for( var dir = new DirectoryInfo( AppContext.BaseDirectory ); dir != null; dir = dir.Parent ) {
            var examples = Path.Combine( dir.FullName, "examples" );
            if( !Directory.Exists( examples ) ) continue;
            return [.. Directory.GetDirectories( examples ).OrderBy( d => d )
                .SelectMany( d => Directory.GetFiles( d, "*.json" ).OrderBy( f => f ).Select( f => ($"{Path.GetFileName( d )} / {Path.GetFileNameWithoutExtension( f )}", f) ) )];
        }
        return [];
    }

    public unsafe void Draw() {
        var scale = ImGuiHelpers.GlobalScale;
        var width = MathF.Min( ImGui.GetContentRegionAvail().X - 20, 560 * scale );
        ImGui.SetCursorPosX( ImGui.GetCursorPosX() + MathF.Max( 0, ( ImGui.GetContentRegionAvail().X - width ) / 2 ) );
        ImGui.BeginChild( "##start", new Vector2( width, 0 ) );
        ImGui.Dummy( new Vector2( 0, 12 * scale ) );
        ImGui.PushStyleColor( ImGuiCol.Text, 0xFFE0E0E0 );
        Gui.TextUnformatted( "开始做特效¦Start an effect" );
        ImGui.PopStyleColor();
        ImGui.Separator();
        ImGui.Spacing();

        // The ways to begin, as large buttons two by two
        var half = ( width - ImGui.GetStyle().ItemSpacing.X ) / 2;
        var tall = new Vector2( half, ImGui.GetFrameHeight() * 1.6f );
        if( ImGui.Button( Gui.T( "新建空白特效¦New blank effect" ), tall ) ) ui.NewEffect();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "从一个最简单的特效开始，在大纲和节点图里加东西¦Begins from the simplest effect; add to it in the outliner and the node graph" );
        ImGui.SameLine();
        if( ImGui.Button( Gui.T( "打开文件…（Ctrl+O）¦Open a file… (Ctrl+O)" ), tall ) ) ui.OpenLocalFileDialog();
        if( ImGui.Button( Gui.T( "打开游戏里的特效…（Ctrl+G）¦Open a game effect… (Ctrl+G)" ), tall ) ) ui.OpenGameDialog = true;
        ImGui.SameLine();
        if( ImGui.Button( Gui.T( "从技能开始…¦Start from a skill…" ), tall ) ) ui.OpenReplace();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "选一个职业技能，把它的特效换成自己的¦Pick a job's skill and put your own effects in its place" );
        ImGui.Spacing();
        ImGui.Spacing();

        // Templates
        Templates ??= FindTemplates();
        Gui.TextDisabled( "从模板新建（例子里的特效描述）¦New from a template (the examples' descriptions)" );
        if( Templates.Count == 0 ) Gui.TextDisabled( "  没找到 examples 文件夹¦  No examples folder found" );
        foreach( var (name, path) in Templates ) {
            if( ImGui.Selectable( $"  {name}##{path}" ) ) ui.OpenSpec( path );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( path );
        }
        ImGui.Spacing();
        ImGui.Spacing();

        // The files opened last
        Gui.TextDisabled( "最近打开¦Opened recently" );
        var recent = ( Plugin.AvfxManager == null ? null : HostUi.FirstManager( Plugin.AvfxManager )?.Configuration.RecentItems ) ?? [];
        if( recent.Count == 0 ) Gui.TextDisabled( "  还没有¦  None yet" );
        foreach( var item in Enumerable.Reverse( recent ).Take( 8 ).ToList() ) {
            var local = item.Type == SelectResultType.Local;
            if( ImGui.Selectable( $"  {( local ? Path.GetFileName( item.Path ) : item.DisplayString ?? item.Path )}##{item.Path}" ) ) {
                if( local ) ui.OpenLocalFile( item.Path );
                else ui.OpenGameFile( item.Path );
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( item.Path );
        }
        ImGui.Spacing();
        ImGui.Spacing();

        // Somewhere to drop files (the whole window takes them)
        var at = ImGui.GetCursorScreenPos();
        var box = new Vector2( width, 70 * scale );
        ImGui.Dummy( box );
        var draw = ImGui.GetWindowDrawList();
        for( var x = 0f; x < box.X; x += 12 ) { draw.AddLine( at + new Vector2( x, 0 ), at + new Vector2( MathF.Min( x + 6, box.X ), 0 ), 0x60FFFFFF ); draw.AddLine( at + new Vector2( x, box.Y ), at + new Vector2( MathF.Min( x + 6, box.X ), box.Y ), 0x60FFFFFF ); }
        for( var y = 0f; y < box.Y; y += 12 ) { draw.AddLine( at + new Vector2( 0, y ), at + new Vector2( 0, MathF.Min( y + 6, box.Y ) ), 0x60FFFFFF ); draw.AddLine( at + new Vector2( box.X, y ), at + new Vector2( box.X, MathF.Min( y + 6, box.Y ) ), 0x60FFFFFF ); }
        var text = Gui.T( "把 .avfx、.pmp、.vfxproj 或特效描述 .json 拖进窗口就能打开¦Drop an .avfx, .pmp, .vfxproj or description .json on the window to open it" );
        var size = ImGui.CalcTextSize( text, wrapWidth: box.X - 20 );
        draw.AddText( ImGui.GetFont(), ImGui.GetFontSize(), at + ( box - size ) / 2, 0xA0FFFFFF, text, box.X - 20 );
        ImGui.EndChild();
    }
}
