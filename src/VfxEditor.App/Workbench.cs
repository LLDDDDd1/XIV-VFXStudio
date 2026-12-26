using System.Numerics;
using System.Text.Json;
using Dalamud.Interface;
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
        public bool ShowStartPage { get; set; } = true;
        public bool LanguageChosen { get; set; }
    }

    /// <summary>5 AE-style task workspaces matching the Figma redesign. Each workspace has its own layout & panels.</summary>
    public static readonly (FontAwesomeIcon Icon, string Name, string Tip, float Editors, float Left, float Bottom, string Front, bool FullBottom)[] Workspaces = [
        (FontAwesomeIcon.Magic, "特效 VFX¦VFX", "AE 全宽图层合成时间轴 + 左侧大纲 + 右侧特效/贴图编辑器¦Full-width AE layer timeline, Outliner, 3D preview and AVFX/TEX editors", 0.28f, 0.19f, 0.35f, TimelineWindow.Title, true),
        (FontAwesomeIcon.Bone, "动作与骨骼¦Pose & Rig", "左侧完整骨骼与动作属性 + 中间 3D 视口与动作时间轴 + 右侧 PAP/SKLB/PHYB¦Full-height Pose & IK/Physics studio, center 3D + Pose Timeline, PAP/SKLB/PHYB editors", 0.27f, 0.24f, 0.31f, PoseTimeline.Title, false),
        (FontAwesomeIcon.Palette, "材质与着色器¦Material & Shader", "宽屏全高 3D 装备/材质实时预览 + 右侧 MTRL/SHPK/MDL/TEX 检查器¦Widescreen full-height 3D equipment/material LookDev preview and MTRL/SHPK/MDL/TEX editors", 0.43f, 0f, 0f, "", false),
        (FontAwesomeIcon.Film, "技能与模组¦Skill & Mod", "宽屏 3D 技能预览 + 全宽多轨技能排布 + 右侧 TMB/SCD/ULD/替换/导出¦Wide 3D skill preview, full-width skill arrangement, and TMB/SCD/ULD/Mod tools", 0.35f, 0f, 0.36f, ArrangeWindow.Title, true),
        (FontAwesomeIcon.BoxOpen, "打包与 SlotFX¦Pack & SlotFX", "做 Penumbra 模组：选项组、选项和文件，打包成 .pmp；右侧用 SlotFX 做穿上装备才出现的特效¦Make a Penumbra mod: groups, options and files, packed as a .pmp; on the right, gear effects with SlotFX", 0.36f, 0f, 0f, PackWindow.Title, false),
    ];

    /// <summary>Brings a window's tab forward (set by the host).</summary>
    public Action<string> Front = _ => { };
    /// <summary>Called when the user switches one of the top task modes.</summary>
    public Action<int> OnModeChanged = _ => { };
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
        catch( Exception e ) when( e is JsonException or IOException or UnauthorizedAccessException ) { return new(); }
    }

    /// <summary>Where panels are is not worth stopping the work for: the file may be in use by a second window, or the folder read-only.</summary>
    private void Save() {
        try { File.WriteAllText( FilePath, JsonSerializer.Serialize( Now, new JsonSerializerOptions { WriteIndented = true } ) ); }
        catch( Exception e ) when( e is IOException or UnauthorizedAccessException ) { Dalamud.Error( e, "Interface settings not saved" ); }
    }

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

    public bool ShowStartPageOnLaunch {
        get => Now.ShowStartPage;
        set {
            if( Now.ShowStartPage == value ) return;
            Now.ShowStartPage = value;
            Save();
        }
    }

    public bool NeedsLanguageSetup => !Now.LanguageChosen;

    public void ConfirmLanguage( Language language ) {
        Now.ModernLanguage = language;
        Now.ClassicLanguage = language;
        Now.LanguageChosen = true;
        Gui.Language = language;
        Save();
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
        PreviewWindow.Title or TexViewer.Title or PackWindow.Title => Now.Center,
        SideWindow.Title => Gui.Redock.Contains( title ) ? Beside() : 0,
        NodeGraphWindow.Title or TimelineWindow.Title or ArrangeWindow.Title => Now.Bottom,
        CurvesWindow.Title or PresetsWindow.Title => Now.Bottom,
        // The pose timeline under the preview; when that panel has gone (nothing left in it), it is made again
        PoseTimeline.Title => Gui.Redock.Contains( title ) ? Below() : Now.Bottom,
        SlotFxWindow.Title => Now.Right,
        _ when title.EndsWith( "###Lights" ) => Now.Workspace == 2 && Now.Left != 0 ? Now.Left : Now.Right,
        _ when title.EndsWith( "###ExportMod" ) || title.EndsWith( "###EffectMod" ) || title.EndsWith( "###Motions" ) || title.EndsWith( "###ReplaceSkill" ) || title.EndsWith( "###ModelSwap" ) => Now.Right,
        _ => 0,
    } );

    /// <summary>The right half of the preview, split off for the second effect. When that closes, the preview has it all again.</summary>
    private uint Beside() {
        if( Place( Now.Center ) == 0 ) return 0;
        uint right, left;
        ImGuiP.DockBuilderSplitNode( Now.Center, ImGuiDir.Right, 0.5f, &right, &left );
        ImGuiP.DockBuilderGetNode( right ).LocalFlags |= ( ImGuiDockNodeFlags )( 1 << 14 | 1 << 15 );
        Now.Center = left;
        ImGuiP.DockBuilderFinish( right );
        Save();
        return right;
    }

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
        if( !string.IsNullOrEmpty( FrontNext ) ) { Front( FrontNext ); FrontNext = null; }
    }

    private void Build( uint root, Vector2 size ) {
        ImGuiP.DockBuilderRemoveNode( root );
        ImGuiP.DockBuilderAddNode( root, ( ImGuiDockNodeFlags )( 1 << 10 ) ); // a dock space
        ImGuiP.DockBuilderSetNodeSize( root, size );
        uint left = 0, right = 0, bottom = 0, rest = root;
        var space = Workspaces[Math.Clamp( Now.Workspace, 0, Workspaces.Length - 1 )];
        var editors = space.Editors > 0 ? space.Editors : Math.Clamp( 520 * Scale / size.X, 0.27f, 0.38f );
        if( space.FullBottom ) {
            // True After Effects layout: full-width bottom timeline across the entire window width.
            if( space.Bottom > 0 ) ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Down, space.Bottom, &bottom, &rest );
            ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Right, editors, &right, &rest );
            if( space.Left > 0 ) ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Left, space.Left / ( 1 - editors ), &left, &rest );
        }
        else {
            ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Right, editors, &right, &rest );
            if( space.Left > 0 ) ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Left, space.Left / ( 1 - editors ), &left, &rest );
            if( space.Bottom > 0 ) ImGuiP.DockBuilderSplitNode( rest, ImGuiDir.Down, space.Bottom, &bottom, &rest );
        }
        FrontNext = space.Front;
        (Now.Left, Now.Center, Now.Right, Now.Bottom) = (left, rest, right, bottom);
        // Windows that were open before go back to their places too.
        var leftOrRight = left != 0 ? left : right;
        var bottomOrRest = bottom != 0 ? bottom : rest;
        ImGuiP.DockBuilderDockWindow( Gui.Window( OutlinerWindow.Title ), leftOrRight );
        ImGuiP.DockBuilderDockWindow( Gui.Window( PoseWindow.Title ), leftOrRight );
        ImGuiP.DockBuilderDockWindow( Gui.Window( PreviewWindow.Title ), rest );
        ImGuiP.DockBuilderDockWindow( Gui.Window( TexViewer.Title ), rest );
        ImGuiP.DockBuilderDockWindow( Gui.Window( PackWindow.Title ), rest );
        ImGuiP.DockBuilderDockWindow( Gui.Window( SlotFxWindow.Title ), right );
        foreach( var title in new[] { NodeGraphWindow.Title, TimelineWindow.Title, CurvesWindow.Title, ArrangeWindow.Title, PresetsWindow.Title, PoseTimeline.Title } ) ImGuiP.DockBuilderDockWindow( Gui.Window( title ), bottomOrRest );
        foreach( var manager in HostUi.Managers() ) ImGuiP.DockBuilderDockWindow( Gui.Window( manager.WindowName ), right );
        if( Plugin.TextureManager != null ) ImGuiP.DockBuilderDockWindow( Gui.Window( Plugin.TextureManager.WindowName ), right );
        ImGuiP.DockBuilderDockWindow( "###Lights@docked", Now.Workspace == 2 && left != 0 ? left : right );
        foreach( var id in new[] { "ExportMod", "EffectMod", "Motions", "ReplaceSkill", "ModelSwap" } ) ImGuiP.DockBuilderDockWindow( $"###{id}@docked", right );
        ImGuiP.DockBuilderFinish( root );
        // Tabs have their own close buttons.
        foreach( var id in new[] { left, rest, right, bottom } ) if( id != 0 ) ImGuiP.DockBuilderGetNode( id ).LocalFlags |= ( ImGuiDockNodeFlags )( 1 << 14 | 1 << 15 );
        Save();
    }

    public int Workspace => Now.Workspace;

    /// <summary>Lays the panels out for another workspace and switches to its dedicated UI panel set.</summary>
    public void UseWorkspace( int index ) {
        Now.Workspace = Math.Clamp( index, 0, Workspaces.Length - 1 );
        Rebuild = true;
        Save();
        OnModeChanged( Now.Workspace );
    }

    /// <summary>The AE-style task mode pills in the top menu bar.</summary>
    public void DrawSwitcher() {
        if( !Now.Modern ) return;
        ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 4 * Scale );
        ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 9, 2 ) * Scale );
        for( var i = 0; i < Workspaces.Length; i++ ) {
            var on = i == Now.Workspace;
            ImGui.PushStyleColor( ImGuiCol.Button, on ? Gui.Accent : Gui.AeViewportBg );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, on ? Gui.AeBlueActive : Gui.AeCardBg );
            ImGui.PushStyleColor( ImGuiCol.ButtonActive, Gui.AeBlueActive );
            ImGui.PushStyleColor( ImGuiCol.Text, on ? new Vector4( 1, 1, 1, 1 ) : new Vector4( 0.70f, 0.70f, 0.70f, 1 ) );
            if( ImGui.Button( $"{Workspaces[i].Icon.ToIconString()} {Gui.T( Workspaces[i].Name )}###space{i}" ) ) UseWorkspace( i );
            ImGui.PopStyleColor( 4 );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( Workspaces[i].Tip );
            if( i + 1 < Workspaces.Length ) ImGui.SameLine( 0, 3 * Scale );
        }
        ImGui.PopStyleVar( 2 );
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
        if( Gui.MenuItem( "启动时显示启动页¦Show start page on launch", "", Now.ShowStartPage ) ) {
            ShowStartPageOnLaunch = !Now.ShowStartPage;
        }
        ImGui.Separator();
        foreach( var (language, name) in new[] { (Language.Chinese, "中文"), (Language.English, "English"), (Language.Both, "中文 / English") } )
            if( ImGui.MenuItem( name, "", Language == language ) ) Language = language;
        Gui.TextDisabled( "按住 F4 看英文原名¦Hold F4 for the English names" );
    }
}
