using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Files on disk that stand in for game files in the preview only (a character file's mods): models, materials and
    /// textures are read from here first. Nothing is written to the game or to Penumbra.
    /// </summary>
    public static class GameOverlay {
        private static readonly Dictionary<string, string> Files = new( StringComparer.OrdinalIgnoreCase );
        /// <summary>What the files came from, for the user (a .mcdf name), or "".</summary>
        public static string Source { get; private set; } = "";
        public static int Count => Files.Count;

        public static string Resolve( string gamePath ) {
            if( string.IsNullOrEmpty( gamePath ) ) return null;
            var key = gamePath.Replace( '\\', '/' ).TrimStart( '/' );
            return Files.GetValueOrDefault( key ) ?? Made.GetValueOrDefault( key );
        }

        /// <summary>Files the preview made itself (colour textures baked from a material's colour table), kept apart from any mod.</summary>
        private static readonly Dictionary<string, string> Made = new( StringComparer.OrdinalIgnoreCase );
        public static void AddMade( string gamePath, string local ) => Made[gamePath] = local;
        public static IEnumerable<string> GamePaths => Files.Keys;
        /// <summary>The local files standing in for game files right now (a character file's, the baked colour textures).</summary>
        public static IEnumerable<string> LocalFiles => Files.Values.Concat( Made.Values );

        public static void Set( IReadOnlyDictionary<string, string> files, string source ) {
            var before = Files.Keys.ToList();
            Files.Clear();
            foreach( var (gamePath, local) in files ) if( File.Exists( local ) ) Files[gamePath] = local;
            Source = source ?? "";
            Forget( before.Concat( Files.Keys ) );
        }

        public static void Clear() => Set( new Dictionary<string, string>(), "" );

        /// <summary>Previews made from the old files are thrown away so the new ones show.</summary>
        private static void Forget( IEnumerable<string> gamePaths ) {
            var set = gamePaths.ToHashSet( StringComparer.OrdinalIgnoreCase );
            Plugin.TextureManager?.Forget( set.Contains );
            Preview.MdlMaterials.Forget();
        }
    }
}
