using System.Linq;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Textures.TextureWraps;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using System;
using System.Collections.Generic;
using System.IO;

namespace VfxEditor {
    /// <summary>
    /// Standalone replacement for upstream's Dalamud service locator. Same static surface, backed by
    /// Lumina (offline game data) and the standalone host instead of the game process.
    /// </summary>
    public static class Dalamud {
        public static StandaloneDataManager DataManager { get; private set; }
        public static StandaloneFramework Framework { get; } = new();
        public static StandaloneTextureProvider TextureProvider { get; set; } = new();
        public static StandalonePluginInterface PluginInterface { get; private set; }
        public static StandaloneClientState ClientState { get; } = new();
        public static StandaloneKeyState KeyState { get; } = new();
        public static StandaloneObjectTable Objects { get; } = new();

        /// <summary>Raised for every log line; hosts (CLI, GUI, MCP) subscribe to surface diagnostics.</summary>
        public static event Action<string, string> OnLog;

        public static void Initialize( string rootLocation, string configDirectory, string gamePath, Language language ) {
            PluginInterface = new StandalonePluginInterface( rootLocation, configDirectory );
            // A folder that is not a game install (moved, deleted, mistyped) is treated as no game: the files on disk still open
            if( Standalone.Core.GameLocator.IsGameDirectory( gamePath ) ) DataManager = new StandaloneDataManager( gamePath, language );
            else if( !string.IsNullOrEmpty( gamePath ) ) Emit( "warning", $"Not a game install (no game/sqpack/ffxiv): {gamePath}" );
        }

        public static void Error( Exception e, string message ) => Emit( "error", message + ": " + e );
        public static void Error( string message ) => Emit( "error", message );
        public static void Log( string message ) => Emit( "info", message );

        private static void Emit( string level, string message ) {
            VfxEditor.Automation.AutomationLog.Record( level, message );
            OnLog?.Invoke( level, message );
        }

        public static void OkNotification( string content, string title = "VFXEditor" ) { Emit( "info", content ); Standalone.Notices.Tell( new( content, false ) ); }
        public static void InfoNotification( string content, string title = "VFXEditor" ) { Emit( "info", content ); Standalone.Notices.Tell( new( content, false ) ); }
        public static void ErrorNotification( string content, string title = "VFXEditor" ) { Emit( "error", content ); Standalone.Notices.Tell( new( content, true ) ); }
        public static void WarningNotification( string content, string title = "VFXEditor" ) { Emit( "warning", content ); Standalone.Notices.Tell( new( content, true ) ); }

        public static bool GameFileExists( string path ) {
            try {
                return DataManager?.FileExists( path ) == true;
            }
            catch( Exception ) { return false; }
        }
    }

    public sealed class StandaloneDataManager {
        public readonly GameData GameData;
        public readonly Language Language;
        public readonly string GamePath;

        public StandaloneDataManager( string gamePath, Language language ) {
            GamePath = gamePath;
            Language = language;
            var sqpack = Path.Combine( gamePath, "game", "sqpack" );
            if( !Directory.Exists( sqpack ) ) sqpack = Path.Combine( gamePath, "sqpack" );
            if( !Directory.Exists( sqpack ) ) sqpack = gamePath;
            GameData = new GameData( sqpack, new LuminaOptions {
                DefaultExcelLanguage = language,
                PanicOnSheetChecksumMismatch = false,
                CacheFileResources = true,
            } );
            // The client decides the language, not the folder's name: CN installs carry Chinese sheets only, global ones none
            // (a CN install renamed to an English path used to be read as English, and every sheet came back empty).
            try {
                var offered = GameData.GetFile<Lumina.Data.Files.Excel.ExcelHeaderFile>( "exd/stain.exh" )?.Languages;
                if( offered != null && offered.Length > 0 && !offered.Contains( language ) ) {
                    var chosen = new[] { Language.ChineseSimplified, Language.English, Language.Japanese }.FirstOrDefault( offered.Contains, offered[0] );
                    Language = chosen;
                    GameData.Options.DefaultExcelLanguage = chosen;
                }
            }
            catch( Exception ) { }
        }

        public ExcelModule Excel => GameData.Excel;
        public bool FileExists( string path ) => GameData.FileExists( path );
        public FileResource GetFile( string path ) => GameData.GetFile( path );
        public T GetFile<T>( string path ) where T : FileResource => GameData.GetFile<T>( path );
        public ExcelSheet<T> GetExcelSheet<T>( Language? language = null, string name = null ) where T : struct, IExcelRow<T> =>
            GameData.GetExcelSheet<T>( language ?? Language, name );
        public SubrowExcelSheet<T> GetSubrowExcelSheet<T>( Language? language = null, string name = null ) where T : struct, IExcelSubrow<T> =>
            GameData.GetSubrowExcelSheet<T>( language ?? Language, name );
    }

    public sealed class StandaloneFramework {
        public event Action<StandaloneFramework> Update;
        public void Tick() => Update?.Invoke( this );
        public void RunOnFrameworkThread( Action action ) => action();
    }

    public sealed class StandaloneUiBuilder {
        // ID3D11Device* created by the GUI host; zero in headless mode.
        public nint DeviceHandle { get; set; }
        public bool DisableAutomaticUiHide { get; set; }
        public bool DisableUserUiHide { get; set; }
        public bool DisableCutsceneUiHide { get; set; }
        public bool DisableGposeUiHide { get; set; }
    }

    public sealed class StandalonePluginInterface {
        public readonly DirectoryInfo AssemblyLocation;
        public readonly string ConfigDirectory;
        public StandaloneUiBuilder UiBuilder { get; } = new();
        public IEnumerable<object> InstalledPlugins => [];
        private string ConfigPath => Path.Combine( ConfigDirectory, "VFXEditor.json" );

        public StandalonePluginInterface( string rootLocation, string configDirectory ) {
            AssemblyLocation = new DirectoryInfo( rootLocation );
            ConfigDirectory = configDirectory;
        }

        private static readonly Newtonsoft.Json.JsonSerializerSettings JsonSettings = new() {
            TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Objects,
            Formatting = Newtonsoft.Json.Formatting.Indented,
            ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace,
        };

        public object GetPluginConfig() {
            try {
                if( !File.Exists( ConfigPath ) ) return null;
                return Newtonsoft.Json.JsonConvert.DeserializeObject<Configuration>( File.ReadAllText( ConfigPath ), JsonSettings );
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Could not read configuration, using defaults" );
                return null;
            }
        }

        public void SavePluginConfig( object config ) {
            try {
                Directory.CreateDirectory( ConfigDirectory );
                File.WriteAllText( ConfigPath, Newtonsoft.Json.JsonConvert.SerializeObject( config, JsonSettings ) );
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Could not save configuration" );
            }
        }
    }

    public sealed class StandaloneClientState {
        public bool IsGPosing => false;
        public bool IsLoggedIn => false;
    }

    public sealed class StandaloneKeyState {
        // Set by the GUI host from Win32 key state each frame.
        public Func<global::Dalamud.Game.ClientState.Keys.VirtualKey, bool> Query = _ => false;
        public bool this[global::Dalamud.Game.ClientState.Keys.VirtualKey key] => Query( key );
        public void ClearAll() { }
        /// <summary>Keys that ImGui knows too: the others cannot be asked about and would stop the program.</summary>
        public bool IsVirtualKeyValid( global::Dalamud.Game.ClientState.Keys.VirtualKey key ) =>
            ImGuiHelpers.VirtualKeyToImGuiKey( key ) != Hexa.NET.ImGui.ImGuiKey.None;
        public IEnumerable<global::Dalamud.Game.ClientState.Keys.VirtualKey> GetValidVirtualKeys() =>
            System.Linq.Enumerable.Distinct( System.Linq.Enumerable.Where( Enum.GetValues<global::Dalamud.Game.ClientState.Keys.VirtualKey>(), IsVirtualKeyValid ) );
    }

    public sealed class StandaloneObjectTable {
        public int Length => 0;
        public nint GetObjectAddress( int index ) => 0;
    }

    public class StandaloneTextureProvider {
        public virtual IDalamudTextureWrap CreateFromRaw( RawImageSpecification spec, ReadOnlySpan<byte> bytes, string debugName = null ) => null;
        public virtual string GetIconPath( GameIconLookup lookup ) => $"ui/icon/{lookup.IconId / 1000 * 1000:D6}/{lookup.IconId:D6}{( lookup.HiRes ? "_hr1" : "" )}.tex";
        public virtual ISharedImmediateTexture GetFromGameIcon( GameIconLookup lookup ) => EmptySharedTexture.Instance;
        public virtual ISharedImmediateTexture GetFromFile( string path ) => EmptySharedTexture.Instance;
    }

    public sealed class EmptySharedTexture : ISharedImmediateTexture {
        public static readonly EmptySharedTexture Instance = new();
        public IDalamudTextureWrap GetWrapOrEmpty() => null;
        public IDalamudTextureWrap GetWrapOrDefault( IDalamudTextureWrap defaultWrap = null ) => defaultWrap;
        public bool TryGetWrap( out IDalamudTextureWrap texture, out Exception exception ) { texture = null; exception = null; return false; }
    }
}
