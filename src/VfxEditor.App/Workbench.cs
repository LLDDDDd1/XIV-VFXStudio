using System.Numerics;
using System.Text.Json;
using Hexa.NET.ImGui;
using VfxEditor.FileManager;
using DalamudWindow = global::Dalamud.Interface.Windowing.Window;

namespace VfxEditor.App;

/// <summary>
/// The docked interface: outliner left, preview in the middle, editors and curves right, graph and timeline below. Also remembers which interface and
/// language are in use. The classic interface keeps its floating windows, and both keep their own layouts.
/// </summary>
internal sealed unsafe class Workbench {
    private sealed class Settings {
        public bool Modern { get; set; } = true;
        public Language ModernLanguage { get; set; } = Language.Chinese;
        public Language ClassicLanguage { get; set; } = Language.Both;
        public bool Separate { get; set; } = true;
        public uint Left { get; set; }
        public uint Center { get; set; }
        public uint Right { get; set; }
        public uint Bottom { get; set; }
        public int Workspace { get; set; }
        public bool Seconds { get; set; }
    }

    /// <summary>Workspaces, as in After Effects: the same panels, sized for one kind of work. Front = the bottom tab brought forward.</summary>
    public static readonly (string Name, string Tip, float Editors, float Left, float Bottom, string Front)[] Workspaces = [
        ("标准¦Standard", "预览、参数和下方面板各占一块¦Preview, settings and the panels below share the room", 0, 0.18f, 0.46f, NodeGraphWindow.Title),
        ("动画¦Animation", "时间轴放大，用来调关键帧和曲线¦A tall timeline, for keyframes and curves", 0.30f, 0.15f, 0.60f, TimelineWindow.Title),
        ("预览¦Preview", "预览尽量大，其余面板收窄¦The preview as large as can be, the other panels narrow", 0.27f, 0.13f, 0.26f, TimelineWindow.Title),
    ];

    /// <summary>Brings a window's tab forward (set by the host).</summary>
    public Action<string> Front = _ => { };
    private string? FrontNext;

    private static readonly string FilePath = Path.Combine( Dalamud.PluginInterface.ConfigDirectory.ToString(), "interface.json" );
    private readonly Settings Now = Load();
    private readonly float Scale;
    private bool? Next;
    private bool Rebuild;

    /// <summary>Called after a change of interface, to open and place its windows.</summary>
    public Action Switched = () => { };

    /// <summary>Called when the layout goes back to the default, to open the panels that belong to it.</summary>
    public Action Restored = () => { };

    private static Settings Load() {
        try { return File.Exists( FilePath ) ? JsonSerializer.Deserialize<Settings>( File.ReadAllText( FilePath ) ) ?? new() : new(); }
        catch( JsonException ) { return new(); }
    }

    private void Save() => File.WriteAllText( FilePath, JsonSerializer.Serialize( Now, new JsonSerializerOptions { WriteIndented = true } ) );

    public Workbench( float scale, bool? modern = null ) {
        Scale = scale;
        if( modern is { } asked ) Now.Modern = asked;
        // Editor windows sit beside the preview; pickers and dialogs stay free.
        DalamudWindow.DockTo = window => window is FileManagerBase or global::VfxEditor.Formats.TextureFormat.TextureManager ? Place( Now.Right ) : null;
        Gui.DockOf = DockOf;
        Gui.Docks = () => [.. new[] { ("左侧¦On the left", Now.Left), ("中间¦In the middle", Now.Center), ("右侧¦On the right", Now.Right), ("下方¦Below", Now.Bottom) }.Where( d => Place( d.Item2 ) != 0 )];
        Apply();
    }

    private void Apply() {
        Gui.Modern = Now.Modern;
        Gui.Separate = Now.Modern && Now.Separate;
        Gui.Language = Now.Modern ? Now.ModernLanguage : Now.ClassicLanguage;
        Style.Apply( Scale, Now.Modern );
        Playback.Seconds = Now.Seconds;
    }

    public Language Language {
        get => Gui.Language;
        set {
            Gui.Language = value;
            if( Now.Modern ) Now.ModernLanguage = value;
            else Now.ClassicLanguage = value;
            Save();
        }
    }

    /// <summary>Takes effect before the next frame is drawn.</summary>
    public void Switch( bool modern ) => Next = modern;
    public void ResetLayout() {
        Rebuild = true;
        Restored();
    }

    /// <summary>Where a window goes the first time it is seen; wherever the user puts it, it stays.</summary>
    private static uint Place( uint node ) => node != 0 && ImGuiP.DockBuilderGetNode( node ).Handle != null ? node : 0;

    private uint DockOf( string title ) => Place( title switch {
        OutlinerWindow.Title or PoseWindow.Title => Now.Left,
        PreviewWindow.Title => Now.Center,
        NodeGraphWindow.Title or TimelineWindow.Title or ArrangeWindow.Title => Now.Bottom,
        CurvesWindow.Title or PresetsWindow.Title => Now.Bottom,
        // The pose timeline under the preview; when that panel has gone (nothing left in it), it is made again
        PoseTimeline.Title => Gui.Redock.Contains( title ) ? Below() : Now.Bottom,
        _ when title.EndsWith( "###ExportMod" ) || title.EndsWith( "###EffectMod" ) || title.EndsWith( "###Lights" ) || title.EndsWith( "###Motions" ) || title.EndsWith( "###ReplaceSkill" ) => Now.Right,
        _ => 0,
    } );

    /// <summary>The panel under the preview, split off the preview again if it closed.</summary>
    private uint Below() {
        if( Place( Now.Bottom ) != 0 ) return Now.Bottom;
        if( Place( Now.Center ) == 0 ) return 0;
        uint below, above;
        var space = Workspaces[Math.Clamp( Now.Workspace, 0, Workspaces.Length - 1 )];
        ImGuiP.DockBuilderSplitNode( Now.Center, ImGuiDir.Down, Math.Max( 0.3f, space.Bottom * 0.7f ), &below, &above );
        ImGuiP.DockBuilderGetNode( below ).LocalFlags |= ( ImGuiDockNodeFlags )( 1 << 14 | 1 << 15 );
        (Now.Bottom, Now.Center) = (below, above);
        ImGuiP.DockBuilderFinish( below );
        Save();
        return below;
    }

    /// <summary>Before anything else is drawn.</summary>
    public void Begin( float statusBar ) {
        Gui.Original = ImGui.IsKeyDown( ImGuiKey.F4 );
        if( Playback.Seconds != Now.Seconds ) {
            Now.Seconds = Playback.Seconds;
            Save();
        }
        if( Next is { } modern && modern != Now.Modern ) {
            Now.Modern = modern;
            Save();
            Apply();
            Switched();
        }
        Next = null;
        if( !Now.Modern ) return;

        var viewport = ImGui.GetMainViewport();
        var size = viewport.WorkSize - new Vector2( 0, statusBar );
        ImGui.SetNextWindowViewport( viewport.ID );
        ImGui.SetNextWindowPos( viewport.WorkPos );
        ImGui.SetNextWindowSize( size );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, Vector2.Zero );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowBorderSize, 0 );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowRounding, 0 );
        ImGui.Begin( "##Workbench", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoDocking );
        ImGui.PopStyleVar( 3 );
        var root = ImGui.GetID( "Workbench" );
        if( Rebuild || ImGuiP.DockBuilderGetNode( root ).Handle == null ) Build( root, size );
        Rebuild = false;
        ImGui.DockSpace( root, Vector2.Zero, ImGuiDockNodeFlags.None );
        ImGui.End();
        if( FrontNext != null ) { Front( FrontNext ); FrontNext = null; }
    }

    private void Build( uint root, Vector2 size ) {
        ImGuiP.DockBuilderRemoveNode( root );
        ImGuiP.DockBuilderAddNode( root, ( ImGuiDockNodeFlags )( 1 << 10 ) ); // a dock space
        ImGuiP.DockBuilderSetNodeSize( root, size );
        uint left, right, bottom, rest = root;
        // Half of the width for the preview; on small screens the editors keep what their pages need.
        var space = Workspaces[Math.Clamp( Now.Workspace, 0, Workspaces.Length - 1 )];
        var editors = space.Editors > 0 ? space.Editors : Math.Clamp( 560 * Scale / size.X, 0.315f, 0.42f );
        ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Right, editors, &right, &rest );
        ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Left, space.Left / ( 1 - editors ), &left, &rest );
        ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Down, space.Bottom, &bottom, &rest );
        FrontNext = space.Front;
        (Now.Left, Now.Center, Now.Right, Now.Bottom) = (left, rest, right, bottom);
        // Windows that were open before go back to their places too.
        ImGuiP.DockBuilderDockWindow( Gui.Window( OutlinerWindow.Title ), left );
        ImGuiP.DockBuilderDockWindow( Gui.Window( PoseWindow.Title ), left ); // the pose studio a tab beside the outliner
        ImGuiP.DockBuilderDockWindow( Gui.Window( PreviewWindow.Title ), rest );
        // The curves' tab right beside the timeline's
        foreach( var title in new[] { NodeGraphWindow.Title, TimelineWindow.Title, CurvesWindow.Title, ArrangeWindow.Title, PresetsWindow.Title, PoseTimeline.Title } ) ImGuiP.DockBuilderDockWindow( Gui.Window( title ), bottom );
        foreach( var manager in HostUi.Managers() ) ImGuiP.DockBuilderDockWindow( Gui.Window( manager.WindowName ), right );
        if( Plugin.TextureManager != null ) ImGuiP.DockBuilderDockWindow( Gui.Window( Plugin.TextureManager.WindowName ), right ); // the texture editor is a window of its own kind
        foreach( var id in new[] { "ExportMod", "EffectMod", "Motions", "ReplaceSkill", "Lights" } ) ImGuiP.DockBuilderDockWindow( $"###{id}@docked", right );
        ImGuiP.DockBuilderFinish( root );
        // Tabs have their own close buttons.
        foreach( var id in new[] { left, rest, right, bottom } ) ImGuiP.DockBuilderGetNode( id ).LocalFlags |= ( ImGuiDockNodeFlags )( 1 << 14 | 1 << 15 );
        Save();
    }

    public int Workspace => Now.Workspace;

    /// <summary>Lays the panels out for another workspace (each has its proportions; panels open stay open).</summary>
    public void UseWorkspace( int index ) {
        Now.Workspace = index;
        ResetLayout();
    }

    /// <summary>The workspaces as tabs in the menu bar.</summary>
    public void DrawSwitcher() {
        if( !Now.Modern ) return;
        Gui.TextDisabled( "工作区¦Workspace" );
        for( var i = 0; i < Workspaces.Length; i++ ) {
            var on = i == Now.Workspace;
            if( on ) ImGui.PushStyleColor( ImGuiCol.Text, 0xFF6CD8FF );
            if( ImGui.MenuItem( $"{Gui.T( Workspaces[i].Name )}###space{i}", "", false ) ) UseWorkspace( i );
            if( on ) ImGui.PopStyleColor();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( Workspaces[i].Tip );
        }
    }

    public void DrawMenu() {
        if( Gui.MenuItem( "停靠界面（新）¦Docked interface (new)", "", Now.Modern ) ) Switch( true );
        if( Gui.MenuItem( "经典界面¦Classic interface", "", !Now.Modern ) ) Switch( false );
        if( Now.Modern && Gui.MenuItem( "恢复默认布局¦Reset layout" ) ) ResetLayout();
        if( Now.Modern && Gui.BeginMenu( "工作区¦Workspace" ) ) {
            for( var i = 0; i < Workspaces.Length; i++ ) if( Gui.MenuItem( Workspaces[i].Name, "", i == Now.Workspace ) ) UseWorkspace( i );
            ImGui.EndMenu();
        }
        if( Now.Modern && Gui.MenuItem( "弹出窗口用独立窗口¦Separate windows for pickers", "", Now.Separate ) ) {
            Gui.Separate = Now.Separate = !Now.Separate;
            Save();
        }
        ImGui.Separator();
        foreach( var (language, name) in new[] { (Language.Chinese, "中文"), (Language.English, "English"), (Language.Both, "中文 / English") } )
            if( ImGui.MenuItem( name, "", Language == language ) ) Language = language;
        Gui.TextDisabled( "按住 F4 看英文原名¦Hold F4 for the English names" );
    }
}
