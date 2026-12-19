#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Centralized portable storage layout for XIV-VFXStudio temporary files, caches, autosaves, and backups.
    /// Defaults to &lt;InstallRoot&gt;\data (next to XIV-VFXStudio.exe / vfx.exe, outside app/ so updates never wipe it).
    /// Falls back to %LOCALAPPDATA%\XIV-VFXStudio\data if the install folder is read-only (e.g. Program Files),
    /// and can be overridden anytime via VFXSTUDIO_CACHE_DIR.
    /// </summary>
    public static class StudioPaths {
        private static string? CachedLocalRoot;

        /// <summary>
        /// Portable root data directory (&lt;InstallRoot&gt;\data, or VFXSTUDIO_CACHE_DIR, or %LOCALAPPDATA%\XIV-VFXStudio\data if read-only).
        /// </summary>
        public static string LocalRoot {
            get {
                var env = Environment.GetEnvironmentVariable( "VFXSTUDIO_CACHE_DIR" );
                if( !string.IsNullOrWhiteSpace( env ) ) return Path.GetFullPath( env.Trim() );
                return CachedLocalRoot ??= ResolveDefaultLocalRoot();
            }
        }

        private static string ResolveDefaultLocalRoot() {
            var install = UpdateService.DetectInstall();
            if( !string.IsNullOrWhiteSpace( install.InstallRoot ) ) {
                var portable = Path.Combine( install.InstallRoot, "data" );
                if( IsDirectoryWritable( portable ) ) return portable;
            }
            return Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "XIV-VFXStudio", "data" );
        }

        private static bool IsDirectoryWritable( string dir ) {
            try {
                Directory.CreateDirectory( dir );
                var probe = Path.Combine( dir, $".write-probe-{Environment.ProcessId}.tmp" );
                File.WriteAllBytes( probe, Array.Empty<byte>() );
                File.Delete( probe );
                return true;
            }
            catch {
                return false;
            }
        }

        /// <summary>Disposable cache &amp; temporary workspace root (&lt;InstallRoot&gt;\data\cache). Safe to wipe anytime.</summary>
        public static string CacheRoot => Path.Combine( LocalRoot, "cache" );

        /// <summary>Automatic .vfxproj project autosave copies (&lt;InstallRoot&gt;\data\autosave).</summary>
        public static string AutosaveDir => Ensure( Path.Combine( LocalRoot, "autosave" ) );

        /// <summary>Editor document temp write location (&lt;InstallRoot&gt;\data\cache\docs).</summary>
        public static string DocsTempDir => Ensure( Path.Combine( CacheRoot, "docs" ) );

        /// <summary>Temporary unpacked files when browsing/previewing Penumbra .pmp mods.</summary>
        public static string ModsTempDir => Ensure( Path.Combine( CacheRoot, "mods" ) );

        /// <summary>Temporary staging files sent to the running game or read from the in-game character.</summary>
        public static string GameTempDir => Ensure( Path.Combine( CacheRoot, "game" ) );

        /// <summary>Temporary exchange files for Blender round-trip.</summary>
        public static string BridgeTempDir => Ensure( Path.Combine( CacheRoot, "bridge" ) );

        /// <summary>Temporary conversion directory for FBX motion imports.</summary>
        public static string FbxTempDir => Ensure( Path.Combine( CacheRoot, "fbx" ) );

        /// <summary>Baked model/material preview cache.</summary>
        public static string BakedCacheDir => Ensure( Path.Combine( CacheRoot, "baked" ) );

        /// <summary>Extracted Mare .mcdf character cache.</summary>
        public static string McdfCacheDir => Ensure( Path.Combine( CacheRoot, "mcdf" ) );

        /// <summary>Short-lived scratch files (workspace unpack, transient texture/node files, CLI self-checks).</summary>
        public static string WorkTempDir => Ensure( Path.Combine( CacheRoot, "work" ) );

        /// <summary>Staging directory for self-updater downloads and extraction.</summary>
        public static string UpdateTempDir => Ensure( Path.Combine( CacheRoot, "update" ) );

        /// <summary>Automatic pre-edit backups for Penumbra mods (&lt;InstallRoot&gt;\data\backups\mods, separate from disposable cache).</summary>
        public static string ModBackupsDir => Ensure( Path.Combine( LocalRoot, "backups", "mods" ) );

        /// <summary>Returns true if <paramref name="writeLocation"/> is one of the old default temp locations that should migrate to DocsTempDir.</summary>
        public static bool IsLegacyDefaultWriteLocation( string? writeLocation, string configDirectory ) {
            if( string.IsNullOrWhiteSpace( writeLocation ) ) return true;
            if( writeLocation.Contains( Path.Combine( "pluginConfigs", "VFXEditor" ), StringComparison.OrdinalIgnoreCase ) ) return true;
            try {
                var norm = Path.GetFullPath( writeLocation ).TrimEnd( '\\', '/' );
                var legacyCandidates = new[] {
                    Path.Combine( configDirectory, "Temp" ),
                    Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "XIV-VFXStudio", "cache", "docs" ),
                    Path.Combine( Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData ), "XIV-VFXStudio", "data", "cache", "docs" ),
                };
                foreach( var cand in legacyCandidates ) {
                    if( string.Equals( norm, Path.GetFullPath( cand ).TrimEnd( '\\', '/' ), StringComparison.OrdinalIgnoreCase ) ) return true;
                }
            }
            catch { }
            return false;
        }

        public static string Ensure( string path ) {
            try { Directory.CreateDirectory( path ); }
            catch { }
            return path;
        }

        /// <summary>Returns true if the path resides in the studio cache root or OS temp directory.</summary>
        public static bool IsTemporaryPath( string? path ) {
            if( string.IsNullOrWhiteSpace( path ) ) return false;
            try {
                var full = Path.GetFullPath( path );
                var cacheFull = Path.GetFullPath( CacheRoot ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) + Path.DirectorySeparatorChar;
                var osTemp = Path.GetFullPath( Path.GetTempPath() ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) + Path.DirectorySeparatorChar;
                return full.StartsWith( cacheFull, StringComparison.OrdinalIgnoreCase )
                    || full.StartsWith( osTemp, StringComparison.OrdinalIgnoreCase );
            }
            catch {
                return false;
            }
        }

        /// <summary>Computes total disk size of disposable cache files under CacheRoot.</summary>
        public static long GetCacheSizeBytes() {
            if( !Directory.Exists( CacheRoot ) ) return 0;
            long total = 0;
            try {
                foreach( var f in Directory.EnumerateFiles( CacheRoot, "*", SearchOption.AllDirectories ) ) {
                    try { total += new FileInfo( f ).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        /// <summary>
        /// Deletes disposable files inside CacheRoot (skipping any currently locked files).
        /// Does not touch user configs, project autosaves (data\autosave), or Penumbra mod backups (data\backups).
        /// </summary>
        /// <param name="keep">Files still in use, which are left alone (null: delete everything that is not locked).</param>
        public static (long FreedBytes, int DeletedFiles, int KeptFiles) ClearCache( Func<string, bool>? keep = null ) {
            long freed = 0;
            int deleted = 0, kept = 0;
            if( !Directory.Exists( CacheRoot ) ) return (0, 0, 0);

            foreach( var file in Directory.EnumerateFiles( CacheRoot, "*", SearchOption.AllDirectories ).ToList() ) {
                if( keep?.Invoke( file ) == true ) { kept++; continue; }
                try {
                    var len = new FileInfo( file ).Length;
                    File.Delete( file );
                    freed += len;
                    deleted++;
                }
                catch { }
            }
            RemoveEmptySubdirs( CacheRoot );
            Ensure( DocsTempDir );
            return (freed, deleted, kept);
        }

        /// <summary>
        /// Background startup housekeeping: removes orphaned scratch/temp files older than 3 days
        /// (and cleans up legacy %TEMP%\ffxiv-vfx-* / vfxstudio-fbx leftover folders older than 3 days).
        /// </summary>
        public static void CleanupStaleTempFiles( int maxAgeDays = 3 ) {
            var cutoff = DateTime.UtcNow.AddDays( -Math.Max( 1, maxAgeDays ) );
            foreach( var sub in new[] { "work", "fbx", "update", "mods", "bridge", "docs" } ) {
                PruneOlderThan( Path.Combine( CacheRoot, sub ), cutoff );
            }
            // Clean up legacy scattered OS temp folders if stale
            var osTemp = Path.GetTempPath();
            foreach( var legacy in new[] { "ffxiv-vfx-mods", "ffxiv-vfx-game", "ffxiv-vfx-bridge", "vfxstudio-fbx", "FFXIV-VFX-Studio-Update", "XIV-VFXStudio-Update" } ) {
                PruneOlderThan( Path.Combine( osTemp, legacy ), cutoff, removeRootIfEmpty: true );
            }
        }

        /// <summary>
        /// What a running editor still needs: files written since it started (open mods, game files, documents)
        /// and the given files in use (a loaded character file's, the baked colour textures).
        /// </summary>
        public static Func<string, bool> InUseSince( DateTime startedUtc, IEnumerable<string> inUse ) {
            var used = new HashSet<string>( inUse.Where( p => !string.IsNullOrEmpty( p ) ).Select( p => { try { return Path.GetFullPath( p ); } catch { return p; } } ), StringComparer.OrdinalIgnoreCase );
            return file => {
                try { return used.Contains( Path.GetFullPath( file ) ) || File.GetLastWriteTimeUtc( file ) >= startedUtc; }
                catch { return true; }
            };
        }

        public static void OpenDataFolder() {
            var dir = Ensure( LocalRoot );
            try {
                Process.Start( new ProcessStartInfo { FileName = dir, UseShellExecute = true } );
            }
            catch { }
        }

        public static void OpenCacheFolder() {
            var dir = Ensure( CacheRoot );
            try {
                Process.Start( new ProcessStartInfo { FileName = dir, UseShellExecute = true } );
            }
            catch { }
        }

        private static void PruneOlderThan( string dir, DateTime cutoffUtc, bool removeRootIfEmpty = false ) {
            if( !Directory.Exists( dir ) ) return;
            try {
                foreach( var file in Directory.EnumerateFiles( dir, "*", SearchOption.AllDirectories ).ToList() ) {
                    try {
                        if( File.GetLastWriteTimeUtc( file ) < cutoffUtc ) File.Delete( file );
                    }
                    catch { }
                }
                RemoveEmptySubdirs( dir );
                if( removeRootIfEmpty && !Directory.EnumerateFileSystemEntries( dir ).Any() ) {
                    try { Directory.Delete( dir, false ); } catch { }
                }
            }
            catch { }
        }

        private static void RemoveEmptySubdirs( string root ) {
            try {
                foreach( var sub in Directory.EnumerateDirectories( root, "*", SearchOption.AllDirectories ).OrderByDescending( d => d.Length ).ToList() ) {
                    try {
                        if( !Directory.EnumerateFileSystemEntries( sub ).Any() ) Directory.Delete( sub, false );
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
