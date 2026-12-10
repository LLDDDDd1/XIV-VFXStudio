using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Hexa.NET.ImGui;
using VfxEditor.FileManager;
using VfxEditor.FileManager.Interfaces;
using VfxEditor.Select;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>
/// Host chrome around the upstream editor windows: main menu, "open game file" search, local file dialog,
/// drag-and-drop routing, status bar. The editor windows themselves are upstream's, drawn by Plugin.Draw().
/// </summary>
internal sealed unsafe class HostUi {
    private readonly string GamePath;
    private readonly string GameVersion;
    private readonly nint Hwnd;
    public bool QuitRequested { get; private set; }

    private bool OpenGameDialog;
    private string GameSearch = "";
    private string GameExtension = "avfx";
    private List<string> GameResults = [];
    private string SelectedGamePath = "";
    private string Message = "";
    private DateTime MessageTime;

    private bool FirstRun;
    private readonly PreviewWindow Preview;

    public HostUi( string gamePath, nint hwnd, bool firstRun, PreviewWindow preview, float scale, bool? modern = null ) {
        FirstRun = firstRun;
        Bench = new( scale, modern ) { Switched = OnSwitch, Restored = OpenPanels };
        Preview = preview;
        global::VfxEditor.Standalone.Editor.PapMotionPanel.Preview = preview.PlayClip;
        global::VfxEditor.Standalone.Editor.PapMotionPanel.PlaySkill = preview.PlaySkill;
        global::VfxEditor.Standalone.Preview.SkillTimeline.Editing = EditingPap;
        preview.EditMotion = ( pap, clip ) => {
            global::VfxEditor.Standalone.Editor.PapMotionPanel.Want = clip;
            OpenGameFile( pap );
        };
        global::VfxEditor.Standalone.Core.SkillIndex.Start();
        global::VfxEditor.Standalone.Preview.CharacterSetup.Opened = OpenSkeletons;
        global::VfxEditor.Standalone.Preview.PhysicsSway.Opened = () => [.. ( Plugin.PhybManager?.Managers ?? [] ).SelectMany( m => m.Documents ).Where( d => d.File != null )
            .Select( d => (d.AutomationSummary()["source"]?.ToString() ?? "", d.File) )];
        Shared = new SharedSession( this );
        Projects = new Projects( Shared.Session, hwnd, Notify );
        if( preview != null ) (preview.ToggleOutliner, preview.OpenGraph) = (ToggleOutliner, OpenGraph);
        GamePath = gamePath;
        Hwnd = hwnd;
        GameVersion = gamePath == null ? null : GameLocator.GameVersion( gamePath );
        Win32.SetWindowText( hwnd, $"FFXIV VFX Studio — {( gamePath == null ? "未找到游戏 / no game install" : $"FFXIV {GameVersion}" )}" );
        Plugin.AvfxManager?.Show();
        if( Gui.Modern ) OnSwitch();
    }

    private readonly Workbench Bench;

    private (bool Outliner, bool Graph) Classic;

    /// <summary>The docked interface has its panels open; the classic one shows its windows where they were.</summary>
    private void OnSwitch() {
        FrameCount = 0;
        if( Preview == null ) return;
        if( !Gui.Modern ) {
            // Only what was open in the classic interface; the graph would cover its editors.
            if( Outliner != null ) Outliner.IsOpen = Classic.Outliner;
            if( Graph != null ) Graph.IsOpen = Classic.Graph;
            if( Timeline != null ) Timeline.IsOpen = false;
            if( Curves != null ) Curves.IsOpen = false;
            return;
        }
        Classic = (Outliner?.IsOpen == true, Graph?.IsOpen == true);
        OpenPanels();
    }

    /// <summary>What the docked interface starts with.</summary>
    private void OpenPanels() {
        if( Preview == null ) return;
        Preview.IsOpen = true;
        ( Outliner ??= new( Preview.Selection ) { Instead = Preview.PhysicsPanel } ).IsOpen = true;
        OpenGraph();
        (Playback.ShowTimeline, Playback.ShowCurves) = (ShowTimeline, ShowCurves);
        Curves ??= new( Preview.Selection ); // closed: the curves show in the editor's page until their panel is asked for
        ShowTimeline( true );
        // The curves share their place with the effect's settings, which come first.
        Plugin.AvfxManager?.Show();
        if( FirstManager( Plugin.AvfxManager ) is { } effect ) Gui.ToFront( effect.WindowName );
    }

    public static IEnumerable<FileManagerBase> Managers() => Plugin.Groups.OfType<FileManagerGroupBase>()
        .SelectMany( g => g.GetType().GetField( "Managers", BindingFlags.Public | BindingFlags.Instance )?.GetValue( g ) is System.Collections.IList managers ? managers.OfType<FileManagerBase>() : [] );

    private int FrameCount;

    /// <summary>
    /// Upstream sizes its windows for an in-game overlay (800 px wide). In a dedicated window, editor windows
    /// open filling the work area instead; positions the user changes are kept in imgui.ini afterwards.
    /// </summary>
    private void ApplyDefaultLayout( ImGuiCond condition ) {
        var viewport = ImGui.GetMainViewport();
        var margin = 8 * ImGuiHelpers.GlobalScale;
        var position = viewport.WorkPos + new Vector2( margin, margin );
        var full = viewport.WorkSize - new Vector2( margin * 2, margin * 2 + ImGui.GetFrameHeight() );
        // Editors on the left, live preview on the right.
        var size = new Vector2( MathF.Floor( full.X * 0.58f ), full.Y );
        if( condition == ImGuiCond.Always && Preview != null ) {
            ImGui.SetWindowPos( Gui.Window( PreviewWindow.Title ), position + new Vector2( size.X + margin, 0 ) );
            ImGui.SetWindowSize( Gui.Window( PreviewWindow.Title ), new Vector2( full.X - size.X - margin, full.Y ) );
        }
        foreach( var manager in Managers() ) {
            manager.Position = position;
            manager.PositionCondition = condition;
            manager.Size = size;
            manager.SizeCondition = condition;
        }
    }

    /// <summary>Opens the AVFX editor's "loaded VFX" picker (game items, actions, Penumbra, local files).</summary>
    public void ShowSourcePicker() => FirstManager( Plugin.AvfxManager )?.ShowSource();

    public void Draw() {
        DrawMenuBar();
        Bench.Begin( ImGui.GetFrameHeight() );
        // The viewport work area excludes the menu bar only from the second frame on.
        // On first run the size is forced once (upstream already sized the window on frame 1), then left to the user.
        FrameCount++;
        if( !Gui.Modern && FrameCount == 2 ) ApplyDefaultLayout( FirstRun ? ImGuiCond.Always : ImGuiCond.FirstUseEver );
        if( !Gui.Modern && FrameCount == 3 ) {
            ApplyDefaultLayout( ImGuiCond.FirstUseEver );
            FirstRun = false;
        }
        Plugin.Draw();
        if( Preview != null ) {
            Safely.Draw( "Preview", () => {
                Preview.Update( ImGui.GetIO().DeltaTime );
                Preview.Draw();
            } );
        }
        foreach( var (name, draw) in new (string, Action?)[] { ("Mods", Mods == null ? null : Mods.Draw), ("Export", Exports == null ? null : Exports.Draw), ("Replace", Replacing == null ? null : Replacing.Draw), ("Motions", Motions == null ? null : Motions.Draw),
            ("Lights", Lights == null ? null : Lights.Draw), ("Pose", Pose == null ? null : Pose.Draw), ("Arrange", Arrange == null ? null : Arrange.Draw), ("Library", Library == null ? null : Library.Draw), ("Materials", Materials == null ? null : Materials.Draw), ("Outliner", Outliner == null ? null : Outliner.Draw), ("Graph", Graph == null ? null : Graph.Draw),
            ("Timeline", Timeline == null ? null : Timeline.Draw), ("Curves", Curves == null ? null : Curves.Draw) } ) if( draw != null ) Safely.Draw( name, draw );
        WatchSpec();
        Projects.Draw();
        ShortcutWindow.Draw();
        FollowSelection();
        DrawOpenGameDialog();
        DrawStatusBar();
    }

    private AvfxFormat.AvfxNode Shown;

    /// <summary>The editor beside the preview shows what was selected in the outliner, preview or node graph.</summary>
    private void FollowSelection() {
        if( !Gui.Modern || Preview?.Selection is not { } selection || selection.Active == Shown ) return;
        Shown = selection.Active;
        if( Shown != null ) selection.File?.SelectItem( Shown );
    }

    private ModWindow Mods;
    private ExportWindow Exports;
    // ===== Projects =====

    public JsonNode GraphLayout( FileManagerFile file ) => file is AvfxFormat.AvfxFile effect ? Graph?.Save( effect ) : null;
    public void SetGraphLayout( FileManagerFile file, JsonNode layout ) {
        if( file is AvfxFormat.AvfxFile effect ) ( Graph ??= new( Preview.Selection ) ).Load( effect, layout );
    }

    public JsonObject View {
        get => new() { ["preview"] = Preview?.View, ["graph"] = Graph?.IsOpen == true, ["outliner"] = Outliner?.IsOpen == true, ["description"] = string.Join( ";", Specs.Keys ) };
        set {
            if( value["preview"] is JsonObject preview && Preview != null ) Preview.View = preview;
            if( value["graph"]?.GetValue<bool>() == true ) OpenGraph();
            if( value["outliner"]?.GetValue<bool>() == true && Outliner?.IsOpen != true ) ToggleOutliner();
            Specs.Clear();
            foreach( var spec in ( value["description"]?.ToString() ?? "" ).Split( ';' ).Where( File.Exists ) ) Specs[spec] = (File.GetLastWriteTimeUtc( spec ), "");
        }
    }

    public Projects Projects { get; private set; }

    private SkillReplaceWindow Replacing;
    private MotionWindow Motions;
    private LightWindow Lights;
    private PoseWindow Pose;
    private ArrangeWindow Arrange;
    private PenumbraWindow Library;

    public void OpenLibrary() => ( Library ??= new( Hwnd, OpenMod, () => ( Exports ??= new( Hwnd ) ).Changed() ) ).Open();

    public void OpenArrange( bool toggle = false ) {
        Arrange ??= new( Preview ) {
            OpenFile = path => OpenGameFile( path, newTab: true ),
            EditMotion = ( pap, clip ) => Preview.EditMotion( pap, clip ),
            OpenPose = () => OpenPose(),
            OpenTmb = () => { if( Preview.PlayingSkillPath.Length > 0 ) OpenGameFile( Preview.PlayingSkillPath, newTab: true ); },
        };
        Arrange.IsOpen = !toggle || !Arrange.IsOpen;
        if( Arrange.IsOpen ) Gui.ToFront( ArrangeWindow.Title );
    }

    public void OpenPose( string? file ) {
        OpenPose();
        Pose.Pending = file;
    }

    public void OpenPose( bool toggle = false ) {
        Pose ??= new( Preview, Hwnd );
        Pose.IsOpen = !toggle || !Pose.IsOpen;
        Pose.Front = 4;
    }
    private TextureLibraryWindow Materials;

    public void OpenMaterials() => ( Materials ??= new( Hwnd, Plugin.DirectXManager.Device, Preview.Selection ) ).IsOpen = true;

    private OutlinerWindow Outliner;
    private NodeGraphWindow Graph;
    private TimelineWindow Timeline;
    private CurvesWindow Curves;

    private void ShowTimeline( bool open ) {
        ( Timeline ??= new( Preview.Selection ) { Transform = Preview.Tools.Begin } ).IsOpen = open;
        if( open ) Gui.ToFront( TimelineWindow.Title );
    }

    private void ShowCurves( bool open ) {
        ( Curves ??= new( Preview.Selection ) ).IsOpen = open;
        if( open ) Gui.ToFront( CurvesWindow.Title );
    }


    /// <param name="model">Shown to place lights by.</param>
    public void OpenLights( string model = null, bool toggle = false ) {
        Lights ??= new( Hwnd, Preview );
        Lights.IsOpen = !toggle || !Lights.IsOpen;
        Lights.Front = 4;
        if( model != null ) Lights.Load( model );
    }

    public void OpenGraph() => ( Graph ??= new( Preview.Selection ) ).IsOpen = true;

    /// <summary>An effect with nothing in it but its scheduler.</summary>
    private void NewEffect() {
        OpenLocalFile( Path.Combine( Plugin.RootLocation, "Files", "default_vfx.avfx" ) );
        OpenGraph();
    }

    public void ToggleOutliner() {
        Outliner ??= new( Preview.Selection ) { Instead = Preview.PhysicsPanel };
        Outliner.IsOpen = !Outliner.IsOpen;
    }
    public readonly SharedSession Shared;
    private EditorSession Session => Shared.Session;

    /// <summary>Edits made from outside show in a paused preview too.</summary>
    public void Touch() => Preview?.Selection.Touch();

    public void OpenMotions( string path = "" ) => ( Motions ??= new( Hwnd, Session ) ).Open( path );

    // ===== Effects described by Blender =====

    private readonly Dictionary<string, (DateTime Time, string Document)> Specs = new( StringComparer.OrdinalIgnoreCase );
    private double SpecChecked;

    /// <summary>Builds the effect and keeps following the file: every export from Blender shows at once.</summary>
    public void OpenSpec( string path ) {
        var before = Specs.GetValueOrDefault( path ).Document ?? "";
        Specs[path] = (File.GetLastWriteTimeUtc( path ), before);
        var result = Session.ImportSpec( path );
        if( result["ok"]!.GetValue<bool>() ) {
            // The new version takes the place of the one before.
            if( before.Length > 0 ) Session.Close( before );
            Specs[path] = (Specs[path].Time, result["data"]!["document"]!["id"]!.ToString());
        }
        else Notify( result["error"]!["message"]!.ToString() );
    }

    private void WatchSpec() {
        if( Specs.Count == 0 || ImGui.GetTime() - SpecChecked < 0.5 ) return;
        SpecChecked = ImGui.GetTime();
        foreach( var (path, (time, _)) in Specs.ToList() ) if( File.Exists( path ) && File.GetLastWriteTimeUtc( path ) != time ) OpenSpec( path );
    }

    public void OpenReplace( string pair = null ) => ( Replacing ??= new( Preview.PlaySkill, () => OpenExport() ) ).Open( pair );

    /// <summary>Reminds of exported mods a game update has overtaken.</summary>
    public void WatchMods() => ( Exports ??= new( Hwnd ) ).Watch();

    public void OpenExport( string output = null ) => ( Exports ??= new( Hwnd ) ).Open( output );

    /// <summary>Partial skeletons open in the skeleton editor, as they are now; a race's base skeleton is already the character's.</summary>
    private static IEnumerable<global::VfxEditor.Standalone.Core.HavokSkeleton> OpenSkeletons() {
        var found = new List<global::VfxEditor.Standalone.Core.HavokSkeleton>();
        foreach( var manager in Plugin.SklbManager?.Managers ?? [] ) foreach( var doc in manager.Documents ) {
            if( doc.File == null ) continue;
            var source = doc.AutomationSummary()["source"]?.ToString() ?? "";
            if( source.Replace( "\\", "/" ).Contains( "/skeleton/base/" ) ) continue;
            try { found.Add( global::VfxEditor.Standalone.Core.HavokSkeleton.FromSklb( doc.File.ToBytes(), source ) ); }
            catch( Exception e ) { Dalamud.Error( $"skeleton {source}: {e.Message}" ); }
        }
        return found;
    }

    /// <summary>A .pap open in the editor for this game path (what it replaces, or where it came from), as it is now.</summary>
    private static byte[] EditingPap( string gamePath ) {
        foreach( var manager in Plugin.PapManager?.Managers ?? [] ) foreach( var doc in manager.Documents ) {
            if( doc.File == null ) continue;
            var summary = doc.AutomationSummary();
            if( gamePath.Equals( summary["replace"]?.ToString(), StringComparison.OrdinalIgnoreCase ) || gamePath.Equals( summary["source"]?.ToString(), StringComparison.OrdinalIgnoreCase ) ) return doc.File.ToBytes();
        }
        return null;
    }

    public void OpenMod( string path ) => ( Mods ??= new( ( file, gamePath ) => OpenModFile( file, gamePath ), path => Preview?.PlaySkill( path ) ) ).Open( path );

    /// <summary>A file of the open mod, in its editor, replacing the game path it replaces in the mod.</summary>
    private void OpenModFile( string file, string gamePath ) {
        if( OpenInEditor( file, new SelectResult( SelectResultType.Local, Path.GetFileName( file ), $"[MOD] {Path.GetFileName( gamePath )}", file ), false ) is { } manager )
            manager.SetReplace( new SelectResult( SelectResultType.GamePath, gamePath, $"[GAME] {gamePath}", gamePath ) );
    }

    // ===== Menu =====

    private static readonly Dictionary<string, string> Formats = new() {
        ["vfx"] = "特效¦Effects", ["tex"] = "贴图¦Textures", ["tmb"] = "时间轴¦Timelines", ["pap"] = "动作¦Animations", ["scd"] = "声音¦Sounds", ["uld"] = "游戏界面¦UI layouts",
        ["sklb"] = "骨架¦Skeletons", ["skp"] = "骨架参数¦Skeleton parameters", ["phyb"] = "物理¦Physics", ["eid"] = "绑定点¦Bind points", ["atch"] = "武器挂点¦Attachments", ["kdb"] = "骨骼驱动¦Kinedrivers",
        ["pbd"] = "体型变形¦Deformers", ["mdl"] = "模型¦Models", ["mtrl"] = "材质¦Materials", ["shpk"] = "着色器包¦Shader packages", ["shcd"] = "着色器¦Shaders",
    };

    private void DrawMenuBar() {
        if( !ImGui.BeginMainMenuBar() ) return;

        if( Gui.BeginMenu( "文件¦File" ) ) {
            if( Preview != null && Gui.MenuItem( "新建特效¦New effect" ) ) NewEffect();
            if( Gui.MenuItem( "打开本地文件…¦Open local file", "Ctrl+O" ) ) OpenLocalFileDialog();
            if( Gui.MenuItem( "打开游戏文件…¦Open game file", "Ctrl+G", false, GamePath != null ) ) OpenGameDialog = true;
            if( Gui.MenuItem( "Penumbra 模组库…¦Penumbra mods…" ) ) OpenLibrary();
            if( Gui.MenuItem( "打开特效模组…¦Open effect mod" ) && NativeDialogs.OpenFile( Hwnd, "Penumbra 模组¦Penumbra mod", "*.pmp" ) is { } modPath ) {
                try { OpenMod( modPath ); }
                catch( Exception e ) { Notify( e.Message ); }
            }
            if( Gui.MenuItem( "打开特效描述（Blender）…¦Open effect description", "", false, GamePath != null ) && NativeDialogs.OpenFile( Hwnd, "特效描述¦Effect description", "*.json" ) is { } specPath ) OpenSpec( specPath );
            ImGui.Separator();
            Projects.DrawMenu();
            if( Gui.MenuItem( "工作区另存为¦Save workspace as" ) ) Plugin.HostSaveAsWorkspace();
            ImGui.Separator();
            if( Gui.MenuItem( "导出模组…¦Export mod", "Ctrl+E" ) ) OpenExport();
            if( Gui.MenuItem( "导出（旧版）¦Export (old)" ) ) Plugin.PenumbraExportDialog?.Show();
            ImGui.Separator();
            if( Gui.MenuItem( "退出¦Exit" ) ) QuitRequested = true;
            ImGui.EndMenu();
        }

        if( Gui.BeginMenu( "编辑器¦Editors" ) ) {
            foreach( var group in Plugin.Groups ) {
                if( group == null ) continue;
                if( Gui.MenuItem( Gui.Modern && Formats.TryGetValue( group.GetName(), out var known ) ? known : group.GetName(), Gui.Modern ? group.GetName() : "", group.AnyWindowsOpen() ) ) {
                    group.Show();
                    if( Gui.Modern && group is FileManagerGroupBase editors ) FirstManager( editors )?.BringToFront();
                }
            }
            ImGui.Separator();
            if( Preview != null && Gui.MenuItem( "节点图¦Node graph", "Tab" ) ) OpenGraph();
            if( Preview != null && Gui.MenuItem( "时间轴¦Timeline", "", Timeline?.IsOpen == true ) ) ShowTimeline( Timeline?.IsOpen != true );
            if( Preview != null && Gui.MenuItem( "曲线¦Curves", "", Curves?.IsOpen == true ) ) ShowCurves( Curves?.IsOpen != true );
            if( Preview != null && Gui.MenuItem( "节点大纲¦Outliner", "N", Outliner?.IsOpen == true ) ) ToggleOutliner();
            if( Preview != null && Gui.MenuItem( "灯光¦Lights", "", Lights?.IsOpen == true ) ) OpenLights( toggle: true );
            if( Preview != null && Gui.MenuItem( "姿势（骨骼）¦Pose (bones)", "", Pose?.IsOpen == true ) ) OpenPose( toggle: true );
            if( Preview != null && Gui.MenuItem( "技能排布¦Skill arrangement", "", Arrange?.IsOpen == true ) ) OpenArrange( toggle: true );
            if( Preview != null && Gui.MenuItem( "素材库…¦Material library…", "", Materials?.IsOpen == true ) ) OpenMaterials();
            if( GamePath != null && Gui.MenuItem( "角色动作¦Animations" ) ) OpenMotions();
            if( GamePath != null && Gui.MenuItem( "技能替换¦Replace skill" ) ) OpenReplace();
            if( Gui.MenuItem( "节点库¦Library" ) ) Plugin.LibraryManager?.Show();
            if( Preview != null && Gui.MenuItem( "实时预览¦Live preview", "", Preview.IsOpen ) ) Preview.IsOpen = !Preview.IsOpen;
            ImGui.EndMenu();
        }

        if( Gui.BeginMenu( "界面¦View" ) ) {
            Bench.DrawMenu();
            ImGui.Separator();
            if( Gui.MenuItem( "设置…¦Settings…" ) ) Plugin.HostSettings();
            ImGui.EndMenu();
        }

        if( Gui.BeginMenu( "帮助¦Help" ) ) {
            if( Gui.MenuItem( "快捷键¦Shortcuts", "F1" ) ) ShortcutWindow.IsOpen = true;
            Gui.TextDisabled( "格式代码来自 VFXEditor (MIT)¦format code from VFXEditor (MIT)" );
            Gui.TextDisabled( $"游戏目录：{GamePath ?? "-"}¦Game: {GamePath ?? "-"}" );
            Gui.TextDisabled( $"配置: {Dalamud.PluginInterface?.ConfigDirectory}¦Config: {Dalamud.PluginInterface?.ConfigDirectory}" );
            ImGui.EndMenu();
        }

        // One click to the other interface, at the far right.
        var other = Gui.T( Gui.Modern ? "经典界面¦Classic interface" : "试用新界面¦Try the new interface" );
        ImGui.SameLine( ImGui.GetWindowWidth() - ImGui.CalcTextSize( other ).X - 28 * ImGuiHelpers.GlobalScale );
        if( ImGui.MenuItem( $"{other}###other" ) ) Bench.Switch( !Gui.Modern );

        ImGui.EndMainMenuBar();

        var io = ImGui.GetIO();
        if( ImGui.IsKeyPressed( ImGuiKey.F1, false ) ) ShortcutWindow.IsOpen = !ShortcutWindow.IsOpen;
        if( io.KeyCtrl && ImGui.IsKeyPressed( ImGuiKey.S, false ) ) Projects.Save( io.KeyShift );
        if( io.KeyCtrl && ImGui.IsKeyPressed( ImGuiKey.E ) ) OpenExport();
        if( io.KeyCtrl && ImGui.IsKeyPressed( ImGuiKey.O ) ) OpenLocalFileDialog();
        if( io.KeyCtrl && ImGui.IsKeyPressed( ImGuiKey.G ) && GamePath != null ) OpenGameDialog = true;
    }

    private void DrawStatusBar() {
        var viewport = ImGui.GetMainViewport();
        var height = ImGui.GetFrameHeight();
        ImGui.SetNextWindowViewport( viewport.ID );
        ImGui.SetNextWindowPos( new Vector2( viewport.WorkPos.X, viewport.WorkPos.Y + viewport.WorkSize.Y - height ) );
        ImGui.SetNextWindowSize( new Vector2( viewport.WorkSize.X, height ) );
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoDocking;
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 8, 2 ) );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowBorderSize, 0 );
        if( Gui.Begin( "##StatusBar", flags ) ) {
            Gui.TextDisabled( GamePath == null ? "未找到游戏目录¦Game install not found (local files only)" : $"FFXIV {GameVersion}  ·  {GamePath}" );
            if( !string.IsNullOrEmpty( Message ) && ( DateTime.Now - MessageTime ).TotalSeconds < 8 ) {
                ImGui.SameLine();
                Gui.TextUnformatted( "  ·  " + Message );
            }
            if( Shared.Clients > 0 ) {
                ImGui.SameLine();
                Gui.TextColored( new Vector4( 0.5f, 0.9f, 0.6f, 1 ), "  ·  AI 已连接¦  ·  AI connected" );
            }
            var fps = $"{ImGui.GetIO().Framerate:F0} FPS";
            ImGui.SameLine( ImGui.GetWindowWidth() - Gui.CalcTextSize( fps ).X - 12 );
            Gui.TextDisabled( fps );
        }
        ImGui.End();
        ImGui.PopStyleVar( 2 );
    }

    private void Notify( string message ) {
        Message = message;
        MessageTime = DateTime.Now;
    }

    // ===== Opening files =====

    /// <summary>Routes a file to the editor group for its extension and loads it into that editor's active document.</summary>
    public void OpenLocalFile( string path, bool newTab = false ) {
        if( path.EndsWith( ".vfxworkspace", StringComparison.OrdinalIgnoreCase ) ) { Projects.Open( path ); return; }
        OpenInEditor( path, new SelectResult( SelectResultType.Local, Path.GetFileName( path ), $"[LOCAL] {Path.GetFileName( path )}", path ), newTab );
    }

    /// <summary>Opens a game path: the open mod's version of it when there is one.</summary>
    public void OpenGameFile( string gamePath, bool newTab = false ) {
        if( EffectMod.Resolve( gamePath ) is { } modFile ) {
            OpenLocalFile( modFile, newTab );
            Notify( $"已打开 {gamePath}（替换后的）¦Opened {gamePath} (replaced)" );
        }
        else if( !Dalamud.DataManager.FileExists( gamePath ) ) Notify( $"找不到文件: {gamePath}¦Not found: {gamePath}" );
        else OpenInEditor( gamePath, new SelectResult( SelectResultType.GamePath, gamePath, $"[GAME] {gamePath}", gamePath ), newTab );
    }

    private FileManagerBase OpenInEditor( string path, SelectResult result, bool newTab ) {
        var ext = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
        var group = Plugin.Groups.OfType<FileManagerGroupBase>().FirstOrDefault( g => g.Extension?.Split( ',', '|', ' ' ).Any( x => x.Trim().TrimStart( '.' ).Equals( ext, StringComparison.OrdinalIgnoreCase ) ) == true );
        if( group == null ) {
            Notify( $"不支持的文件类型: .{ext}¦Unsupported file type: .{ext}" );
            return null;
        }
        var manager = FirstManager( group );
        if( manager == null ) {
            Notify( $"没有 .{ext} 的编辑器窗口¦No editor window for .{ext}" );
            return null;
        }
        manager.Show();
        if( Gui.Modern ) Gui.ToFront( manager.WindowName ); // after whatever was asked to the front before it
        else manager.BringToFront();
        if( ( ( dynamic )manager ).ActiveDocument == null || newTab && ( ( dynamic )manager ).ActiveFile != null ) ( ( dynamic )manager ).AddDocument();
        manager.SetSource( result );
        Notify( $"已打开 {path}¦Opened {path}" );
        return manager;
    }

    private static FileManagerBase FirstManager( FileManagerGroupBase group ) {
        // FileManagerGroup<M, …>.Managers is a List<M> of FileManagerBase; reach it without knowing M.
        var field = group.GetType().GetField( "Managers", BindingFlags.Public | BindingFlags.Instance );
        if( field?.GetValue( group ) is not System.Collections.IList managers ) return null;
        if( managers.Count == 0 ) group.NewWindow();
        return managers.Count > 0 ? managers[0] as FileManagerBase : null;
    }

    private void OpenLocalFileDialog() {
        var path = NativeDialogs.OpenFile( Hwnd, "FFXIV 文件¦FFXIV files", "*.avfx;*.vfxworkspace;*.tmb;*.pap;*.scd;*.eid;*.atch;*.uld;*.phyb;*.sklb;*.skp;*.kdb;*.pbd;*.shpk;*.shcd;*.mtrl;*.mdl;*.atex;*.tex" );
        if( path != null ) OpenLocalFile( path );
    }

    private void DrawOpenGameDialog() {
        if( OpenGameDialog ) {
            Gui.OpenPopup( "打开游戏文件¦Open game file" );
            OpenGameDialog = false;
            RefreshSearch();
        }

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize( new Vector2( 760, 520 ) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing );
        ImGui.SetNextWindowPos( viewport.WorkPos + viewport.WorkSize * 0.5f, ImGuiCond.Appearing, new Vector2( 0.5f, 0.5f ) );
        var open = true;
        if( !Gui.BeginPopupModal( "打开游戏文件¦Open game file", ref open ) ) return;

        Gui.TextDisabled( "输入完整游戏路径直接打开，或用关键字搜索内置路径列表¦Type a full game path, or search the bundled path lists" );
        ImGui.SetNextItemWidth( -220 * ImGuiHelpers.GlobalScale );
        if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
        var changed = Gui.InputTextWithHint( "##search", "例如 mon_sp fire，或 vfx/common/eff/cmc_d0m.avfx¦e.g. mon_sp fire, or vfx/common/eff/cmc_d0m.avfx", ref GameSearch, 512 );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 100 * ImGuiHelpers.GlobalScale );
        if( Gui.BeginCombo( "##ext", GameExtension == "" ? "全部¦all" : GameExtension ) ) {
            foreach( var ext in new[] { "", "avfx", "tmb", "pap", "scd", "uld", "shpk", "mtrl", "mdl" } ) {
                if( Gui.Selectable( ext == "" ? "全部¦all" : ext, ext == GameExtension ) ) { GameExtension = ext; changed = true; }
            }
            ImGui.EndCombo();
        }
        if( changed ) RefreshSearch();

        var exact = GameSearch.Trim().Contains( '/' ) && Dalamud.GameFileExists( GameSearch.Trim() );
        ImGui.SameLine();
        if( Gui.Button( "打开¦Open" ) || ( exact && ImGui.IsKeyPressed( ImGuiKey.Enter ) ) ) {
            var target = exact ? GameSearch.Trim() : SelectedGamePath;
            if( !string.IsNullOrEmpty( target ) ) {
                OpenGameFile( target );
                ImGui.CloseCurrentPopup();
            }
        }

        Gui.TextDisabled( exact ? "✓ 游戏中存在该路径¦path exists in the game" : $"{GameResults.Count}{( GameResults.Count >= 500 ? "+" : "" )} 条结果¦{GameResults.Count}{( GameResults.Count >= 500 ? "+" : "" )} results" );
        if( ImGui.BeginChild( "##results", new Vector2( 0, 0 ), ImGuiChildFlags.Borders ) ) {
            foreach( var path in GameResults ) {
                if( Gui.Selectable( path, path == SelectedGamePath, ImGuiSelectableFlags.AllowDoubleClick ) ) {
                    SelectedGamePath = path;
                    if( ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) {
                        OpenGameFile( path );
                        ImGui.CloseCurrentPopup();
                    }
                }
            }
        }
        ImGui.EndChild();
        ImGui.EndPopup();
    }

    private void RefreshSearch() {
        GameResults = PathIndex.Search( GameSearch.Trim().Contains( '/' ) ? GameSearch.Trim() : GameSearch, GameExtension ).Take( 500 ).ToList();
    }
}

/// <summary>Win32 common open-file dialog.</summary>
internal static unsafe class NativeDialogs {
    [StructLayout( LayoutKind.Sequential, CharSet = CharSet.Unicode )]
    private struct OPENFILENAME {
        public int lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public string lpstrFilter;
        public nint lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public nint lpstrFile;
        public int nMaxFile;
        public nint lpstrFileTitle;
        public int nMaxFileTitle;
        public string lpstrInitialDir;
        public string lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string lpstrDefExt;
        public nint lCustData;
        public nint lpfnHook;
        public string lpTemplateName;
        public nint pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport( "comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW" )]
    private static extern bool GetOpenFileName( ref OPENFILENAME ofn );

    [DllImport( "comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetSaveFileNameW" )]
    private static extern bool GetSaveFileName( ref OPENFILENAME ofn );

    /// <summary>Asks where to save; Windows confirms before an existing file is chosen.</summary>
    public static string SaveFile( nint owner, string description, string extension, string name ) => Show( owner, description, "*." + extension, name, extension );

    public static string OpenFile( nint owner, string description, string patterns ) => Show( owner, description, patterns, "", null );

    private static string Show( nint owner, string description, string patterns, string name, string saveAs ) {
        const int size = 4096;
        var buffer = Marshal.AllocHGlobal( size * 2 );
        try {
            foreach( var c in Path.GetInvalidFileNameChars() ) name = name.Replace( c, '_' );
            Marshal.Copy( ( name + ( char )0 ).ToCharArray(), 0, buffer, name.Length + 1 );
            var ofn = new OPENFILENAME {
                lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                hwndOwner = owner,
                lpstrFilter = $"{Gui.T( description )}\0{patterns}\0所有文件 All files\0*.*\0\0",
                nFilterIndex = 1,
                lpstrFile = buffer,
                nMaxFile = size,
                lpstrDefExt = saveAs,
                Flags = 0x00000800 | 0x00080000 | 0x00000008 | ( saveAs == null ? 0x00001000 : 0x00000002 ), // PATHMUSTEXIST | EXPLORER | NOCHANGEDIR, FILEMUSTEXIST or OVERWRITEPROMPT
            };
            return ( saveAs == null ? GetOpenFileName( ref ofn ) : GetSaveFileName( ref ofn ) ) ? Marshal.PtrToStringUni( buffer ) : null;
        }
        finally {
            Marshal.FreeHGlobal( buffer );
        }
    }
}
