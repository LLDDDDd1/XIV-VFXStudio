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

    private readonly bool FirstRun;
    private readonly PreviewWindow Preview;

    public HostUi( string gamePath, nint hwnd, bool firstRun, PreviewWindow preview ) {
        FirstRun = firstRun;
        Preview = preview;
        global::VfxEditor.Standalone.Editor.PapMotionPanel.Preview = preview.PlayClip;
        Shared = new SharedSession( this );
        Projects = new Projects( Shared.Session, hwnd, Notify );
        if( preview != null ) (preview.ToggleOutliner, preview.OpenGraph) = (ToggleOutliner, OpenGraph);
        GamePath = gamePath;
        Hwnd = hwnd;
        GameVersion = gamePath == null ? null : GameLocator.GameVersion( gamePath );
        Win32.SetWindowText( hwnd, $"VFX Editor Standalone — {( gamePath == null ? "未找到游戏 / no game install" : $"FFXIV {GameVersion}" )}" );
        Plugin.AvfxManager?.Show();
    }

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
            ImGui.SetWindowPos( PreviewWindow.Title, position + new Vector2( size.X + margin, 0 ) );
            ImGui.SetWindowSize( PreviewWindow.Title, new Vector2( full.X - size.X - margin, full.Y ) );
        }
        foreach( var group in Plugin.Groups.OfType<FileManagerGroupBase>() ) {
            var field = group.GetType().GetField( "Managers", BindingFlags.Public | BindingFlags.Instance );
            if( field?.GetValue( group ) is not System.Collections.IList managers ) continue;
            foreach( var manager in managers.OfType<FileManagerBase>() ) {
                manager.Position = position;
                manager.PositionCondition = condition;
                manager.Size = size;
                manager.SizeCondition = condition;
            }
        }
    }

    /// <summary>Opens the AVFX editor's "loaded VFX" picker (game items, actions, Penumbra, local files).</summary>
    public void ShowSourcePicker() => FirstManager( Plugin.AvfxManager )?.ShowSource();

    public void Draw() {
        DrawMenuBar();
        // The viewport work area excludes the menu bar only from the second frame on.
        // On first run the size is forced once (upstream already sized the window on frame 1), then left to the user.
        FrameCount++;
        if( FrameCount == 2 ) ApplyDefaultLayout( FirstRun ? ImGuiCond.Always : ImGuiCond.FirstUseEver );
        if( FrameCount == 3 ) ApplyDefaultLayout( ImGuiCond.FirstUseEver );
        Plugin.Draw();
        if( Preview != null ) {
            Preview.Update( ImGui.GetIO().DeltaTime );
            Preview.Draw();
        }
        Mods?.Draw();
        Exports?.Draw();
        Replacing?.Draw();
        Motions?.Draw();
        WatchSpec();
        Projects.Draw();
        Outliner?.Draw();
        Graph?.Draw();
        ShortcutWindow.Draw();
        DrawOpenGameDialog();
        DrawStatusBar();
    }

    private ModWindow Mods;
    private ExportWindow Exports;
    // ===== Projects =====

    public JsonNode GraphLayout( FileManagerFile file ) => file is AvfxFormat.AvfxFile effect ? Graph?.Save( effect ) : null;
    public void SetGraphLayout( FileManagerFile file, JsonNode layout ) {
        if( file is AvfxFormat.AvfxFile effect ) ( Graph ??= new( Preview.Selection ) ).Load( effect, layout );
    }

    public JsonObject View {
        get => new() { ["preview"] = Preview?.View, ["graph"] = Graph?.IsOpen == true, ["outliner"] = Outliner?.IsOpen == true, ["description"] = SpecPath };
        set {
            if( value["preview"] is JsonObject preview && Preview != null ) Preview.View = preview;
            if( value["graph"]?.GetValue<bool>() == true ) OpenGraph();
            if( value["outliner"]?.GetValue<bool>() == true && Outliner?.IsOpen != true ) ToggleOutliner();
            SpecPath = value["description"]?.ToString() is { Length: > 0 } spec && File.Exists( spec ) ? spec : "";
            if( SpecPath.Length > 0 ) SpecTime = File.GetLastWriteTimeUtc( SpecPath );
        }
    }

    public Projects Projects { get; private set; }

    private SkillReplaceWindow Replacing;
    private MotionWindow Motions;
    private OutlinerWindow Outliner;
    private NodeGraphWindow Graph;

    public void OpenGraph() => ( Graph ??= new( Preview.Selection ) ).IsOpen = true;

    /// <summary>An effect with nothing in it but its scheduler.</summary>
    private void NewEffect() {
        OpenLocalFile( Path.Combine( Plugin.RootLocation, "Files", "default_vfx.avfx" ) );
        OpenGraph();
    }

    public void ToggleOutliner() {
        Outliner ??= new( Preview.Selection );
        Outliner.IsOpen = !Outliner.IsOpen;
    }
    public readonly SharedSession Shared;
    private EditorSession Session => Shared.Session;

    /// <summary>Edits made from outside show in a paused preview too.</summary>
    public void Touch() => Preview?.Selection.Touch();

    public void OpenMotions( string path = "" ) => ( Motions ??= new( Hwnd, Session ) ).Open( path );

    // ===== Effects described by Blender =====

    private string SpecPath = "", SpecDocument = "";
    private DateTime SpecTime;
    private double SpecChecked;

    /// <summary>Builds the effect and keeps following the file: every export from Blender shows at once.</summary>
    public void OpenSpec( string path ) {
        SpecPath = path;
        SpecTime = File.GetLastWriteTimeUtc( path );
        var result = Session.ImportSpec( path );
        if( result["ok"]!.GetValue<bool>() ) {
            // The new version takes the place of the one before.
            if( SpecDocument.Length > 0 ) Session.Close( SpecDocument );
            SpecDocument = result["data"]!["document"]!["id"]!.ToString();
        }
        else Notify( result["error"]!["message"]!.ToString() );
    }

    private void WatchSpec() {
        if( SpecPath.Length == 0 || ImGui.GetTime() - SpecChecked < 0.5 ) return;
        SpecChecked = ImGui.GetTime();
        if( File.Exists( SpecPath ) && File.GetLastWriteTimeUtc( SpecPath ) != SpecTime ) OpenSpec( SpecPath );
    }

    public void OpenReplace( string pair = null ) => ( Replacing ??= new( Preview.PlaySkill, () => OpenExport() ) ).Open( pair );

    /// <summary>Reminds of exported mods a game update has overtaken.</summary>
    public void WatchMods() => ( Exports ??= new( Hwnd ) ).Watch();

    public void OpenExport( string output = null ) => ( Exports ??= new( Hwnd ) ).Open( output );

    public void OpenMod( string path ) => ( Mods ??= new( file => OpenLocalFile( file ), path => Preview?.PlaySkill( path ) ) ).Open( path );

    // ===== Menu =====

    private void DrawMenuBar() {
        if( !ImGui.BeginMainMenuBar() ) return;

        if( ImGui.BeginMenu( "文件 File" ) ) {
            if( Preview != null && ImGui.MenuItem( "新建特效 New effect" ) ) NewEffect();
            if( ImGui.MenuItem( "打开本地文件… Open local file", "Ctrl+O" ) ) OpenLocalFileDialog();
            if( ImGui.MenuItem( "打开游戏文件… Open game file", "Ctrl+G", false, GamePath != null ) ) OpenGameDialog = true;
            if( ImGui.MenuItem( "打开特效模组… Open effect mod" ) && NativeDialogs.OpenFile( Hwnd, "Penumbra 模组 / Penumbra mod", "*.pmp" ) is { } modPath ) {
                try { OpenMod( modPath ); }
                catch( Exception e ) { Notify( e.Message ); }
            }
            if( ImGui.MenuItem( "打开特效描述（Blender）… Open effect description", "", false, GamePath != null ) && NativeDialogs.OpenFile( Hwnd, "特效描述 / Effect description", "*.json" ) is { } specPath ) OpenSpec( specPath );
            ImGui.Separator();
            Projects.DrawMenu();
            if( ImGui.MenuItem( "工作区另存为 Save workspace as" ) ) Plugin.HostSaveAsWorkspace();
            ImGui.Separator();
            if( ImGui.MenuItem( "导出模组… Export mod", "Ctrl+E" ) ) OpenExport();
            if( ImGui.MenuItem( "导出（旧版，可分组）Export with groups" ) ) Plugin.PenumbraExportDialog?.Show();
            ImGui.Separator();
            if( ImGui.MenuItem( "退出 Exit" ) ) QuitRequested = true;
            ImGui.EndMenu();
        }

        if( ImGui.BeginMenu( "编辑器 Editors" ) ) {
            foreach( var group in Plugin.Groups ) {
                if( group == null ) continue;
                if( ImGui.MenuItem( group.GetName(), "", group.AnyWindowsOpen() ) ) group.Show();
            }
            ImGui.Separator();
            if( Preview != null && ImGui.MenuItem( "节点图 Node graph", "Tab" ) ) OpenGraph();
            if( Preview != null && ImGui.MenuItem( "节点大纲 Outliner", "N", Outliner?.IsOpen == true ) ) ToggleOutliner();
            if( GamePath != null && ImGui.MenuItem( "角色动作 Animations" ) ) OpenMotions();
            if( GamePath != null && ImGui.MenuItem( "技能替换 Replace skill" ) ) OpenReplace();
            if( ImGui.MenuItem( "节点库 Library" ) ) Plugin.LibraryManager?.Show();
            if( Preview != null && ImGui.MenuItem( "实时预览 Live preview", "", Preview.IsOpen ) ) Preview.IsOpen = !Preview.IsOpen;
            ImGui.EndMenu();
        }

        if( ImGui.BeginMenu( "帮助 Help" ) ) {
            if( ImGui.MenuItem( "快捷键 Shortcuts", "F1" ) ) ShortcutWindow.IsOpen = true;
            ImGui.TextDisabled( "格式代码来自 VFXEditor (MIT) / format code from VFXEditor (MIT)" );
            ImGui.TextDisabled( $"游戏目录 Game: {GamePath ?? "-"}" );
            ImGui.TextDisabled( $"配置 Config: {Dalamud.PluginInterface?.ConfigDirectory}" );
            ImGui.EndMenu();
        }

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
        ImGui.SetNextWindowPos( new Vector2( viewport.WorkPos.X, viewport.WorkPos.Y + viewport.WorkSize.Y - height ) );
        ImGui.SetNextWindowSize( new Vector2( viewport.WorkSize.X, height ) );
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoDocking;
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 8, 2 ) );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowBorderSize, 0 );
        if( ImGui.Begin( "##StatusBar", flags ) ) {
            ImGui.TextDisabled( GamePath == null ? "未找到游戏目录 / Game install not found (local files only)" : $"FFXIV {GameVersion}  ·  {GamePath}" );
            if( !string.IsNullOrEmpty( Message ) && ( DateTime.Now - MessageTime ).TotalSeconds < 8 ) {
                ImGui.SameLine();
                ImGui.TextUnformatted( "  ·  " + Message );
            }
            if( Shared.Clients > 0 ) {
                ImGui.SameLine();
                ImGui.TextColored( new Vector4( 0.5f, 0.9f, 0.6f, 1 ), "  ·  AI 已连接 AI connected" );
            }
            var fps = $"{ImGui.GetIO().Framerate:F0} FPS";
            ImGui.SameLine( ImGui.GetWindowWidth() - ImGui.CalcTextSize( fps ).X - 12 );
            ImGui.TextDisabled( fps );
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
        OpenInEditor( path, new SelectResult( SelectResultType.Local, Path.GetFileName( path ), $"[LOCAL] {Path.GetFileName( path )}", path ), newTab );
    }

    /// <summary>Opens a game path: the open mod's version of it when there is one.</summary>
    public void OpenGameFile( string gamePath, bool newTab = false ) {
        if( EffectMod.Resolve( gamePath ) is { } modFile ) OpenLocalFile( modFile, newTab );
        else if( !Dalamud.DataManager.FileExists( gamePath ) ) Notify( $"找不到文件 Not found: {gamePath}" );
        else OpenInEditor( gamePath, new SelectResult( SelectResultType.GamePath, gamePath, $"[GAME] {gamePath}", gamePath ), newTab );
    }

    private void OpenInEditor( string path, SelectResult result, bool newTab ) {
        var ext = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
        var group = Plugin.Groups.OfType<FileManagerGroupBase>().FirstOrDefault( g => g.Extension?.Split( ',', '|', ' ' ).Any( x => x.Trim().TrimStart( '.' ).Equals( ext, StringComparison.OrdinalIgnoreCase ) ) == true );
        if( group == null ) {
            Notify( $"不支持的文件类型 Unsupported file type: .{ext}" );
            return;
        }
        var manager = FirstManager( group );
        if( manager == null ) {
            Notify( $"没有可用的编辑器窗口 No editor window for .{ext}" );
            return;
        }
        manager.Show();
        if( ( ( dynamic )manager ).ActiveDocument == null || newTab && ( ( dynamic )manager ).ActiveFile != null ) ( ( dynamic )manager ).AddDocument();
        manager.SetSource( result );
        Notify( $"已打开 Opened {path}" );
    }

    private static FileManagerBase FirstManager( FileManagerGroupBase group ) {
        // FileManagerGroup<M, …>.Managers is a List<M> of FileManagerBase; reach it without knowing M.
        var field = group.GetType().GetField( "Managers", BindingFlags.Public | BindingFlags.Instance );
        if( field?.GetValue( group ) is not System.Collections.IList managers ) return null;
        if( managers.Count == 0 ) group.NewWindow();
        return managers.Count > 0 ? managers[0] as FileManagerBase : null;
    }

    private void OpenLocalFileDialog() {
        var path = NativeDialogs.OpenFile( Hwnd, "FFXIV 文件 / FFXIV files", "*.avfx;*.tmb;*.pap;*.scd;*.eid;*.atch;*.uld;*.phyb;*.sklb;*.skp;*.kdb;*.pbd;*.shpk;*.shcd;*.mtrl;*.mdl;*.atex;*.tex" );
        if( path != null ) OpenLocalFile( path );
    }

    private void DrawOpenGameDialog() {
        if( OpenGameDialog ) {
            ImGui.OpenPopup( "打开游戏文件 Open game file" );
            OpenGameDialog = false;
            RefreshSearch();
        }

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize( new Vector2( 760, 520 ) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing );
        ImGui.SetNextWindowPos( viewport.WorkPos + viewport.WorkSize * 0.5f, ImGuiCond.Appearing, new Vector2( 0.5f, 0.5f ) );
        var open = true;
        if( !ImGui.BeginPopupModal( "打开游戏文件 Open game file", ref open ) ) return;

        ImGui.TextDisabled( "输入完整游戏路径直接打开，或用关键字搜索内置路径列表 / Type a full game path, or search the bundled path lists" );
        ImGui.SetNextItemWidth( -220 * ImGuiHelpers.GlobalScale );
        if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
        var changed = ImGui.InputTextWithHint( "##search", "例如 e.g. mon_sp fire / vfx/common/eff/cmc_d0m.avfx", ref GameSearch, 512 );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 100 * ImGuiHelpers.GlobalScale );
        if( ImGui.BeginCombo( "##ext", GameExtension == "" ? "全部 all" : GameExtension ) ) {
            foreach( var ext in new[] { "", "avfx", "tmb", "pap", "scd", "uld", "shpk", "mtrl", "mdl" } ) {
                if( ImGui.Selectable( ext == "" ? "全部 all" : ext, ext == GameExtension ) ) { GameExtension = ext; changed = true; }
            }
            ImGui.EndCombo();
        }
        if( changed ) RefreshSearch();

        var exact = GameSearch.Trim().Contains( '/' ) && Dalamud.GameFileExists( GameSearch.Trim() );
        ImGui.SameLine();
        if( ImGui.Button( "打开 Open" ) || ( exact && ImGui.IsKeyPressed( ImGuiKey.Enter ) ) ) {
            var target = exact ? GameSearch.Trim() : SelectedGamePath;
            if( !string.IsNullOrEmpty( target ) ) {
                OpenGameFile( target );
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.TextDisabled( exact ? "✓ 游戏中存在该路径 / path exists in the game" : $"{GameResults.Count}{( GameResults.Count >= 500 ? "+" : "" )} 条结果 results" );
        if( ImGui.BeginChild( "##results", new Vector2( 0, 0 ), ImGuiChildFlags.Borders ) ) {
            foreach( var path in GameResults ) {
                if( ImGui.Selectable( path, path == SelectedGamePath, ImGuiSelectableFlags.AllowDoubleClick ) ) {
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
                lpstrFilter = $"{description}\0{patterns}\0所有文件 All files\0*.*\0\0",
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
