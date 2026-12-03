using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Searchable list of known game paths: upstream's bundled lists (Files/common_*) plus any extra path list
    /// (one path per line, e.g. a ResLogger export) placed in the config directory as paths*.txt.
    /// </summary>
    public static class PathIndex {
        private static List<string> Paths;

        private static List<string> Load() {
            var set = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
            void AddFile( string file ) {
                try {
                    foreach( var line in File.ReadLines( file ) ) {
                        var p = line.Trim();
                        if( p.Length > 0 && p.Contains( '/' ) && !p.StartsWith( '#' ) ) set.Add( p.ToLowerInvariant() );
                    }
                }
                catch( Exception e ) { Dalamud.Error( e, $"Could not read path list {file}" ); }
            }

            var files = Path.Combine( Plugin.RootLocation, "Files" );
            if( Directory.Exists( files ) ) foreach( var f in Directory.GetFiles( files, "common_*" ) ) AddFile( f );
            var config = Dalamud.PluginInterface?.ConfigDirectory;
            if( config != null && Directory.Exists( config ) ) foreach( var f in Directory.GetFiles( config, "paths*.txt" ) ) AddFile( f );
            return [.. set.OrderBy( x => x, StringComparer.Ordinal )];
        }

        public static int Count => ( Paths ??= Load() ).Count;

        public static IEnumerable<string> Search( string query, string extension ) {
            Paths ??= Load();
            var terms = ( query ?? "" ).ToLowerInvariant().Split( ' ', StringSplitOptions.RemoveEmptyEntries );
            var ext = string.IsNullOrWhiteSpace( extension ) ? null : "." + extension.TrimStart( '.' ).ToLowerInvariant();
            return Paths.Where( p => ( ext == null || p.EndsWith( ext, StringComparison.Ordinal ) ) && terms.All( t => p.Contains( t, StringComparison.Ordinal ) ) );
        }
    }
}
