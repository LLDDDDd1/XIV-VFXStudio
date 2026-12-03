using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// The mod being worked on: its files stand in for the game's everywhere (opened documents, textures in editors
    /// and previews), the way Penumbra would serve them. The mod itself is only read; files are unpacked to a cache.
    /// </summary>
    public static class EffectMod {
        public static ModPackage Current { get; private set; }
        private static string Cache = "";

        public static void Use( string path ) {
            var mod = string.IsNullOrEmpty( path ) ? null : ModPackage.Open( path );
            Current?.Dispose();
            Current = mod;
            if( mod != null ) Cache = Path.Combine( Plugin.Configuration.WriteLocation, "mods", Hash( Path.GetFullPath( path ) + File.GetLastWriteTimeUtc( path ).Ticks ) );
            // Cached textures may come from the previous mod (or the game).
            ( typeof( Formats.TextureFormat.TextureManager ).GetField( "Previews", BindingFlags.Instance | BindingFlags.NonPublic )?.GetValue( Plugin.TextureManager ) as System.Collections.IDictionary )?.Clear();
        }

        private static string Hash( string text ) => Convert.ToHexString( SHA256.HashData( Encoding.UTF8.GetBytes( text ) ) )[..16];

        /// <summary>Unpacks one file of the mod and returns its path on disk.</summary>
        public static string Extract( ModPackage.Entry entry ) {
            // Mods choose their own file names, so the cache uses the game file's name under a hashed folder.
            var target = Path.Combine( Cache, Hash( entry.FilePath ), Path.GetFileName( entry.GamePath ) );
            if( !File.Exists( target ) ) {
                var data = Current.Read( entry );
                Directory.CreateDirectory( Path.GetDirectoryName( target )! );
                File.WriteAllBytes( target, data );
            }
            return target;
        }

        /// <summary>The mod's replacement of a game path, as a file on disk; null when it has none.</summary>
        public static string Resolve( string gamePath ) {
            if( Current?.Find( gamePath ) is not { } entry ) return null;
            try { return Extract( entry ); }
            catch( Exception e ) {
                Dalamud.Error( e, $"Could not read {gamePath} from the mod" );
                return null;
            }
        }

        /// <summary>Distinct files (one per packed file), for listing and checking.</summary>
        public static IEnumerable<ModPackage.Entry> Files( string extension = null, string query = null ) => Current == null ? [] :
            Current.Entries.DistinctBy( e => e.FilePath )
                .Where( e => extension == null || e.GamePath.EndsWith( "." + extension ) )
                .Where( e => string.IsNullOrWhiteSpace( query ) || query.Split( ' ' ).All( q => ( e.GamePath + e.Option ).Contains( q, StringComparison.OrdinalIgnoreCase ) ) );
    }
}
