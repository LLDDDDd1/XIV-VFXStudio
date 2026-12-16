using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Data;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.Data;
using VfxEditor.DirectX;
using VfxEditor.FileBrowser;
using VfxEditor.FileManager;
using VfxEditor.FileManager.Interfaces;
using VfxEditor.Formats.AtchFormat;
using VfxEditor.Formats.AvfxFormat;
using VfxEditor.Formats.EidFormat;
using VfxEditor.Formats.KdbFormat;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Formats.MtrlFormat;
using VfxEditor.Formats.PapFormat;
using VfxEditor.Formats.PbdFormat;
using VfxEditor.Formats.PhybFormat;
using VfxEditor.Formats.ScdFormat;
using VfxEditor.Formats.ShcdFormat;
using VfxEditor.Formats.ShpkFormat;
using VfxEditor.Formats.SklbFormat;
using VfxEditor.Formats.SkpFormat;
using VfxEditor.Formats.TextureFormat;
using VfxEditor.Formats.TmbFormat;
using VfxEditor.Formats.UldFormat;
using VfxEditor.Interop;
using VfxEditor.Interop.Penumbra;
using VfxEditor.Library;
using VfxEditor.Tracker;
using VfxEditor.Ui.Components;
using VfxEditor.Ui.Export;
using VfxEditor.Ui.Import;
using VfxEditor.Utils;

namespace VfxEditor {
    /// <summary>Options for starting the editor core outside the game.</summary>
    public sealed class StandaloneOptions {
        public string RootLocation;        // directory containing Files/, Shaders/ and native libs
        public string ConfigDirectory;     // where configuration and workspaces live
        public string GamePath;            // FFXIV install (contains game/sqpack); null = local files only
        public Language Language = Language.ChineseSimplified;
        public bool Headless = true;       // true = CLI/MCP, no editor windows
        public nint DeviceHandle;          // ID3D11Device* of the GUI host; 0 = create a private device
    }

    /// <summary>
    /// Standalone composition root. Mirrors upstream Plugin.cs / Plugin.Ui.cs (same static surface) without
    /// Dalamud: no hooks, no game process; game data comes from Lumina.
    /// </summary>
    public unsafe partial class Plugin {
        public static ResourceLoader ResourceLoader { get; private set; }
        public static DirectXManager DirectXManager { get; set; }
        public static Configuration Configuration { get; private set; }
        public static TrackerManager TrackerManager { get; private set; }
        public static TexToolsDialog TexToolsExportDialog { get; private set; }
        public static LibraryManager LibraryManager { get; private set; }
        public static PenumbraIpc PenumbraIpc { get; private set; }
        public static PenumbraDialog PenumbraExportDialog { get; private set; }
        public static PenumbraImportDialog PenumbraImportDialog { get; private set; }
        public static WindowSystem WindowSystem { get; private set; }

        public static List<IFileManagerGroup> Groups => [
            TextureManager, AvfxManager, TmbManager, SklbManager, ScdManager, EidManager, UldManager, PhybManager,
            PapManager, AtchManager, SkpManager, ShpkManager, ShcdManager, MtrlManager, MdlManager, KdbManager, PbdManager,
        ];

        public static AvfxManagerGroup AvfxManager { get; private set; }
        public static TextureManager TextureManager { get; private set; }
        public static TmbManagerGroup TmbManager { get; private set; }
        public static PapManagerGroup PapManager { get; private set; }
        public static ScdManagerGroup ScdManager { get; private set; }
        public static EidManagerGroup EidManager { get; private set; }
        public static UldManagerGroup UldManager { get; private set; }
        public static PhybManagerGroup PhybManager { get; private set; }
        public static SklbManagerGroup SklbManager { get; private set; }
        public static AtchManagerGroup AtchManager { get; private set; }
        public static SkpManagerGroup SkpManager { get; private set; }
        public static ShpkManagerGroup ShpkManager { get; private set; }
        public static ShcdManagerGroup ShcdManager { get; private set; }
        public static MtrlManagerGroup MtrlManager { get; private set; }
        public static MdlManagerGroup MdlManager { get; private set; }
        public static KdbManagerGroup KdbManager { get; private set; }
        public static PbdManagerGroup PbdManager { get; private set; }

        public static string RootLocation { get; private set; }
        public static bool IsImguiSafe { get; set; } = false;
        public static bool Headless { get; private set; } = true;
        private static ConfigurationWindow ConfigWindow;

        // No game objects exist outside the game.
        public static bool InGpose => false;
        public static IGameObject PlayerObject => null;
        public static IGameObject TargetObject => null;

        private static readonly List<string> ModalsToOpen = [];
        public static readonly Dictionary<string, Modal> Modals = [];

        // Device created for headless hosts; kept alive for the lifetime of the process.
        private static SharpDX.Direct3D11.Device OwnedDevice;

        public static void Initialize( StandaloneOptions options ) {
            RootLocation = options.RootLocation;
            Headless = options.Headless;

            // Upstream reads ImGui style values while constructing configuration and views, so even headless
            // hosts need a context. Nothing is rendered without a backend.
            if( ImGui.GetCurrentContext().IsNull ) {
                ImGui.CreateContext();
                var io = ImGui.GetIO();
                io.DisplaySize = new System.Numerics.Vector2( 1920, 1080 );
                io.IniFilename = null;
            }
            if( Hexa.NET.ImPlot.ImPlot.GetCurrentContext().IsNull ) {
                Hexa.NET.ImPlot.ImPlot.SetImGuiContext( ImGui.GetCurrentContext() );
                Hexa.NET.ImPlot.ImPlot.CreateContext();
            }
            Directory.CreateDirectory( options.ConfigDirectory );
            Dalamud.Initialize( options.RootLocation, options.ConfigDirectory, options.GamePath, options.Language );
            OtterTex.NativeDll.Initialize( options.RootLocation );

            WindowSystem = new();
            var savedConfig = Dalamud.PluginInterface.GetPluginConfig() as Configuration;
            Configuration = savedConfig ?? new Configuration();
            // Keep standalone temp writes in the portable folder (<InstallRoot>\data\cache\docs)
            // instead of Roaming AppData or XIVLauncher pluginConfigs. Preserve user-customized directories.
            if( savedConfig == null || VfxEditor.Standalone.Core.StudioPaths.IsLegacyDefaultWriteLocation( Configuration.WriteLocation, options.ConfigDirectory ) ) {
                Configuration.WriteLocation = VfxEditor.Standalone.Core.StudioPaths.DocsTempDir;
            }
            Configuration.Setup();
            System.Threading.Tasks.Task.Run( () => VfxEditor.Standalone.Core.StudioPaths.CleanupStaleTempFiles() );
            if( !Headless ) ConfigWindow = new( Configuration );

            // Upstream builds GPU preview resources (gradients, model previews) while parsing files, so a D3D11
            // device must exist even without a window. The GUI host passes its own device in DeviceHandle.
            if( options.DeviceHandle != 0 ) Dalamud.PluginInterface.UiBuilder.DeviceHandle = options.DeviceHandle;
            if( Dalamud.PluginInterface.UiBuilder.DeviceHandle == 0 ) {
                OwnedDevice = new SharpDX.Direct3D11.Device( SharpDX.Direct3D.DriverType.Hardware, SharpDX.Direct3D11.DeviceCreationFlags.BgraSupport );
                Dalamud.PluginInterface.UiBuilder.DeviceHandle = OwnedDevice.NativePointer;
            }
            DirectXManager = new();
            // Headless hosts (CLI / MCP) get the same GPU texture service as the desktop app, so offscreen renders show textures.
            if( Dalamud.TextureProvider?.GetType() == typeof( StandaloneTextureProvider ) )
                Dalamud.TextureProvider = new VfxEditor.Standalone.Host.D3DTextureProvider( DirectXManager.Device );

            TextureManager.LoadLibrary();
            TextureManager = new();
            TmbManager = new();
            AvfxManager = new();
            PapManager = new();
            ScdManager = new();
            EidManager = new();
            UldManager = new();
            PhybManager = new();
            SklbManager = new();
            AtchManager = new();
            SkpManager = new();
            ShpkManager = new();
            ShcdManager = new();
            MtrlManager = new();
            MdlManager = new();
            KdbManager = new();
            PbdManager = new();
            if( !Headless ) AddDefaultDocuments();

            PenumbraIpc = new();
            ResourceLoader = new();
            TrackerManager = new();
            VfxEditor.Standalone.Preview.CharacterSetup.Load();
            if( !Headless ) {
                PenumbraExportDialog = new();
                TexToolsExportDialog = new();
                LibraryManager = new();
                PenumbraImportDialog = new();
            }
        }

        public static void CheckClearKeyState() { }

        public static void Shutdown() {
            TextureManager.FreeLibrary();
            Groups.ForEach( x => x?.Reset( true ) );
            DirectXManager?.Dispose();
            WindowSystem?.RemoveAllWindows();
            Modals.Clear();
            FileBrowserManager.Dispose();
            ExportDialog.Reset();
        }

        public static void Draw() {
            IsImguiSafe = true;
            if( CheckLoadState() ) return;
            CheckWorkspaceKeybinds();
            WindowSystem.Draw();
            foreach( var group in Groups ) {
                if( group is FileManagerGroupBase g ) g.Draw();
            }
            CheckAutoSave();
            if( ModalsToOpen.Count > 0 ) {
                foreach( var title in ModalsToOpen ) ImGui.OpenPopup( UiText.Label( title ) );
                ModalsToOpen.Clear();
            }
            foreach( var modal in Modals ) modal.Value.Draw();
            FileBrowserManager.Draw();
        }

        private static void CheckWorkspaceKeybinds() {
            if( Configuration.OpenKeybind.KeyPressed() ) OpenWorkspace( true );
            if( Configuration.SaveKeybind.KeyPressed() ) SaveWorkspace();
            if( Configuration.SaveAsKeybind.KeyPressed() ) SaveAsWorkspace();
        }

        public static void DrawFileMenu( FileManagerBase manager, FileManagerGroupBase group ) {
            if( Standalone.Gui.Modern ) return; // the main menu has these
            using var _ = ImRaii.PushId( "Menu" );

            if( ImGui.BeginMenu( UiText.Label( "File" ) ) ) {
                if( ImGui.MenuItem( UiText.Label( "New Window" ) ) ) group.NewWindow();
                group.DrawCloseWindow( manager );

                ImGui.Separator();
                if( ImGui.MenuItem( UiText.Label( "New" ) ) ) NewWorkspace();
                if( ImGui.MenuItem( UiText.Label( "Open" ) ) ) OpenWorkspace( true );
                if( ImGui.BeginMenu( UiText.Label( "Open Recent" ) ) ) {
                    foreach( var (recent, idx) in Configuration.RecentWorkspaces.WithIndex() ) {
                        if( ImGui.MenuItem( UiText.Label( $"{recent.Item1}##{idx}" ) ) ) {
                            if( File.Exists( recent.Item2 ) ) OpenWorkspaceAsync( recent.Item2, true );
                            else Dalamud.Error( $"{recent.Item2} does not exist" );
                            break;
                        }
                    }
                    ImGui.EndMenu();
                }
                if( ImGui.MenuItem( UiText.Label( "Append" ) ) ) OpenWorkspace( false );
                if( ImGui.MenuItem( UiText.Label( "Save" ) ) ) SaveWorkspace();
                if( ImGui.MenuItem( UiText.Label( "Save As" ) ) ) SaveAsWorkspace();

                ImGui.Separator();
                if( ImGui.MenuItem( UiText.Label( "Settings" ) ) ) ConfigWindow?.Show();
                if( ImGui.BeginMenu( UiText.Label( "Penumbra" ) ) ) {
                    if( ImGui.MenuItem( UiText.Label( "Open Mod" ) ) ) OpenWorkspacePenumbra( true );
                    if( ImGui.MenuItem( UiText.Label( "Append Mod" ) ) ) OpenWorkspacePenumbra( false );
                    ImGui.EndMenu();
                }
                ImGui.EndMenu();
            }

            if( ImGui.BeginMenu( UiText.Label( "Export" ) ) ) {
                if( ImGui.MenuItem( UiText.Label( "Penumbra" ) ) ) PenumbraExportDialog?.Show();
                if( ImGui.MenuItem( UiText.Label( "TexTools" ) ) ) TexToolsExportDialog?.Show();
                ImGui.EndMenu();
            }
        }

        public static void DrawManagersMenu( IFileManager currentManager ) {
            if( Standalone.Gui.Modern ) return;
            using var _ = ImRaii.PushId( "Menu" );
            var categories = new List<IFileManagerGroup[]> {
                new IFileManagerGroup[]{ AvfxManager, TextureManager },
                new IFileManagerGroup[]{ TmbManager, PapManager },
                new IFileManagerGroup[]{ ScdManager },
                new IFileManagerGroup[]{ UldManager },
                new IFileManagerGroup[]{ SklbManager, SkpManager, PhybManager, EidManager, AtchManager, KdbManager, PbdManager },
                new IFileManagerGroup[]{ MdlManager, MtrlManager, ShpkManager, ShcdManager }
            };

            var dropdown = false;
            var managerCount = categories.Sum( x => x.Length );
            var managerIdx = 0;

            foreach( var (category, categoryIdx) in categories.WithIndex() ) {
                foreach( var manager in category ) {
                    if( !dropdown && managerIdx < ( managerCount - 1 ) ) {
                        var width = ImGui.CalcTextSize( UiText.Text( manager.GetName() ) ).X + ( 2 * ImGui.GetStyle().ItemSpacing.X ) + 10;
                        if( width > ImGui.GetContentRegionAvail().X ) {
                            dropdown = true;
                            using var font = ImRaii.PushFont( UiBuilder.IconFont );
                            if( !ImGui.BeginMenu( UiText.Label( FontAwesomeIcon.EllipsisH.ToIconString() ) ) ) return;
                        }
                    }
                    using var disabled = ImRaii.Disabled( manager == currentManager );
                    if( ImGui.MenuItem( UiText.Label( manager.GetName() ) ) ) manager.Show();
                    managerIdx++;
                }
                if( categoryIdx < categories.Count - 1 ) ImGui.Separator();
            }
            if( dropdown ) ImGui.EndMenu();
        }

        public static void AddModal( Modal modal ) {
            Modals[modal.Title] = modal;
            ModalsToOpen.Add( modal.Title );
        }

        public static void AddDefaultDocuments() {
            foreach( var group in Groups ) {
                if( group is FileManagerGroupBase g ) g.AddDefaultDocument();
            }
        }
    }
}

namespace VfxEditor {
    public unsafe partial class Plugin {
        /// <summary>Endpoint description shown in settings; the standalone AI interface is the MCP server (see VfxEditor.Mcp).</summary>
        public sealed class AutomationEndpoint {
            public string PipeName { get; init; } = "";
        }

        public static AutomationEndpoint Automation { get; set; }
        public static void ConfigureAutomation() { }
    }
}

namespace VfxEditor {
    public partial class Plugin {
        // Public entry points for the desktop host's menu (upstream keeps these private and drives them from its own menu).
        public static void HostSettings() => ConfigWindow?.Show();
        public static void HostNewWorkspace() => NewWorkspace();
        public static void HostOpenWorkspace() => OpenWorkspace( true );

        /// <summary>Opens a .vfxworkspace made in VFXEditor. Nothing is written next to it.</summary>
        public static void HostOpenWorkspace( string path, bool reset ) {
            var temp = Path.Combine( VfxEditor.Standalone.Core.StudioPaths.WorkTempDir, $"vfx-workspace-{System.Guid.NewGuid():N}" );
            try {
                System.IO.Compression.ZipFile.ExtractToDirectory( path, temp );
                if( !OpenWorkspaceFolder( temp, reset ) ) throw new InvalidDataException( "不是 VFXEditor 的工程 / not a VFXEditor workspace" );
                Configuration.AddRecentWorkspace( path );
            }
            finally { if( Directory.Exists( temp ) ) Directory.Delete( temp, true ); }
        }
        public static void HostSaveWorkspace() => SaveWorkspace();
        public static void HostSaveAsWorkspace() => SaveAsWorkspace();
    }
}
