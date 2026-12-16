using System.Text.Json;
using VfxEditor.FileManager;
using VfxEditor.Select;

namespace VfxEditor.App;

/// <summary>
/// Unified recent-files history across every format FFXIV VFX Studio supports:
/// projects (.vfxproj / .vfxworkspace), Penumbra mods (.pmp), Blender specs (.json),
/// and all 17 FFXIV file formats (both local files and game paths).
/// </summary>
internal sealed class RecentFiles {
    public sealed class Entry {
        public string Path { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Extension { get; set; } = "";
        /// <summary>"project", "mod", "spec", "local", or "game".</summary>
        public string Source { get; set; } = "local";
        public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;
    }

    private const int MaxEntries = 30;
    private readonly string StorePath;
    private readonly List<Entry> Entries = [];
    private bool Loaded;

    public RecentFiles() {
        StorePath = Path.Combine( Dalamud.PluginInterface.ConfigDirectory.ToString(), "recent-files.json" );
    }

    public IReadOnlyList<Entry> All {
        get {
            EnsureLoaded();
            return Entries;
        }
    }

    private void EnsureLoaded() {
        if( Loaded ) return;
        Loaded = true;
        if( File.Exists( StorePath ) ) {
            try {
                var loaded = JsonSerializer.Deserialize<List<Entry>>( File.ReadAllText( StorePath ) );
                if( loaded != null ) Entries.AddRange( loaded.Where( e => !string.IsNullOrWhiteSpace( e.Path ) ) );
                return;
            }
            catch { }
        }
        // First time: seed from any existing per-format RecentItems in upstream Configuration
        try {
            var now = DateTime.UtcNow;
            var offset = 0;
            foreach( var group in Plugin.Groups.OfType<FileManagerGroupBase>() ) {
                var mgr = HostUi.FirstManager( group );
                if( mgr?.Configuration?.RecentItems is not { Count: > 0 } items ) continue;
                foreach( var item in Enumerable.Reverse( items ).Take( 6 ) ) {
                    if( string.IsNullOrWhiteSpace( item.Path ) ) continue;
                    var isLocal = item.Type == SelectResultType.Local;
                    var ext = Path.GetExtension( item.Path ).TrimStart( '.' ).ToLowerInvariant();
                    if( string.IsNullOrEmpty( ext ) ) ext = ( group.Extension ?? "" ).Split( ',', '|', ' ' ).FirstOrDefault()?.Trim().TrimStart( '.' ) ?? "";
                    var src = isLocal ? ClassifyLocalSource( ext ) : "game";
                    var display = isLocal ? Path.GetFileName( item.Path ) : ( string.IsNullOrWhiteSpace( item.DisplayString ) ? Path.GetFileName( item.Path ) : item.DisplayString );
                    if( Entries.Any( e => string.Equals( e.Path, item.Path, StringComparison.OrdinalIgnoreCase ) && e.Source == src ) ) continue;
                    Entries.Add( new Entry {
                        Path = item.Path,
                        DisplayName = display,
                        Extension = ext,
                        Source = src,
                        LastOpenedUtc = now.AddMinutes( -( ++offset ) ),
                    } );
                }
            }
            if( Entries.Count > MaxEntries ) Entries.RemoveRange( MaxEntries, Entries.Count - MaxEntries );
            if( Entries.Count > 0 ) Save();
        }
        catch { }
    }

    public void Record( string path, string source, string? displayName = null ) {
        if( string.IsNullOrWhiteSpace( path ) ) return;
        // Skip internal default templates or temp autosave copies
        var norm = path.Replace( '/', '\\' );
        if( norm.Contains( "\\autosave\\", StringComparison.OrdinalIgnoreCase ) ) return;
        if( norm.EndsWith( "\\Files\\default_vfx.avfx", StringComparison.OrdinalIgnoreCase ) ) return;
        if( norm.StartsWith( Path.GetTempPath(), StringComparison.OrdinalIgnoreCase ) ) return;

        EnsureLoaded();
        var ext = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
        if( source == "local" ) source = ClassifyLocalSource( ext );
        var name = !string.IsNullOrWhiteSpace( displayName ) ? displayName : Path.GetFileName( path );
        if( string.IsNullOrWhiteSpace( name ) ) name = path;

        Entries.RemoveAll( e => string.Equals( e.Path, path, StringComparison.OrdinalIgnoreCase ) && e.Source == source );
        Entries.Insert( 0, new Entry {
            Path = path,
            DisplayName = name,
            Extension = ext,
            Source = source,
            LastOpenedUtc = DateTime.UtcNow,
        } );
        if( Entries.Count > MaxEntries ) Entries.RemoveRange( MaxEntries, Entries.Count - MaxEntries );
        Save();
    }

    public void Remove( Entry entry ) {
        EnsureLoaded();
        if( Entries.Remove( entry ) ) Save();
    }

    public void Clear() {
        EnsureLoaded();
        Entries.Clear();
        Save();
    }

    private void Save() {
        try {
            var dir = Path.GetDirectoryName( StorePath );
            if( !string.IsNullOrEmpty( dir ) ) Directory.CreateDirectory( dir );
            File.WriteAllText( StorePath, JsonSerializer.Serialize( Entries, new JsonSerializerOptions { WriteIndented = true } ) );
        }
        catch { }
    }

    private static string ClassifyLocalSource( string ext ) => ext switch {
        "vfxproj" or "vfxworkspace" => "project",
        "pmp" => "mod",
        "json" => "spec",
        _ => "local",
    };

    /// <summary>Badge color (ABGR for ImGui DrawList) matching Figma Artboard 11.</summary>
    public static uint ColorOf( string ext, string source ) => ( ext.ToLowerInvariant(), source ) switch {
        ("pmp", _) or (_, "mod") => 0xFFEB8026u,                                 // AE Blue
        ("vfxproj" or "vfxworkspace", _) or (_, "project") => 0xFF7EB338u,       // AE Seafoam Green
        ("avfx" or "json", _) => 0xFFE8A84Fu,                                    // AE Aqua
        ("pap" or "sklb" or "skp" or "atch" or "kdb" or "pbd", _) => 0xFFE88C8Fu,// AE Lavender
        ("phyb", _) => 0xFF6BC98Cu,                                              // Emerald
        ("shpk" or "shcd", _) => 0xFFCE6BC7u,                                    // AE Orchid
        ("mtrl" or "mdl", _) => 0xFFE09F4Fu,                                     // Cyan-Blue
        ("tmb" or "scd", _) => 0xFF5A9FE0u,                                      // AE Sandstone Amber
        ("tex" or "atex" or "png" or "dds", _) => 0xFFD4C24Au,                   // Teal
        ("uld" or "eid", _) => 0xFFB888D8u,                                      // Soft Violet
        _ => 0xFF909090u,
    };

    public static string CategoryLabel( Entry entry ) {
        var ext = entry.Extension.ToLowerInvariant();
        var kind = ext switch {
            "pmp" => "Penumbra 模组¦Penumbra Mod",
            "vfxproj" => "工作室工程¦Studio Project",
            "vfxworkspace" => "旧版工作区¦Legacy Workspace",
            "avfx" => "特效文件¦VFX File",
            "pap" => "动作文件¦Animation (.pap)",
            "tmb" => "技能时间轴¦Skill Timeline (.tmb)",
            "scd" => "音效包¦Sound Package (.scd)",
            "phyb" => "物理摆动¦Physics (.phyb)",
            "sklb" => "骨骼文件¦Skeleton (.sklb)",
            "skp" => "骨架参数¦Skeleton Params (.skp)",
            "shpk" => "DX11 着色器包¦Shader Package (.shpk)",
            "shcd" => "单个着色器¦Shader (.shcd)",
            "mtrl" => "材质文件¦Material (.mtrl)",
            "mdl" => "3D 模型¦3D Model (.mdl)",
            "tex" or "atex" => "游戏贴图¦Texture",
            "uld" => "界面布局¦UI Layout (.uld)",
            "eid" => "绑定点表¦Bind Points (.eid)",
            "atch" => "武器挂点¦Attachments (.atch)",
            "kdb" => "骨骼驱动¦Kinedriver (.kdb)",
            "pbd" => "体型变形¦Deformer (.pbd)",
            "json" => "Blender 特效描述¦Effect Spec (.json)",
            _ => string.IsNullOrEmpty( ext ) ? "文件¦File" : $".{ext} 文件¦.{ext} File",
        };
        var srcTag = entry.Source == "game" ? " · 游戏数据¦ · Game Data" : "";
        return Gui.T( kind ) + Gui.T( srcTag );
    }

    public static string FormatRelativeTime( DateTime utc ) {
        var local = utc.ToLocalTime();
        var today = DateTime.Now.Date;
        var days = ( today - local.Date ).Days;
        if( days <= 0 ) return $"{Gui.T( "今天¦Today" )} {local:HH:mm}";
        if( days == 1 ) return $"{Gui.T( "昨天¦Yesterday" )} {local:HH:mm}";
        if( days < 7 ) return Gui.Chinese ? $"{days} 天前" : $"{days}d ago";
        return $"{local:MM-dd HH:mm}";
    }

    public static int FilterGroupOf( Entry entry ) => entry.Extension.ToLowerInvariant() switch {
        "vfxproj" or "vfxworkspace" or "pmp" => 1,
        "avfx" or "json" or "atex" or "tex" => 2,
        "pap" or "sklb" or "skp" or "phyb" or "eid" or "atch" or "kdb" or "pbd" => 3,
        "mtrl" or "mdl" or "shpk" or "shcd" => 4,
        "tmb" or "scd" or "uld" => 5,
        _ => 0,
    };
}
