using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Remembers what the game's own files looked like when a mod replacing them was exported. After a game update that changed
    /// one, the mod still brings back the old version, and an old skill timeline or skeleton can break things.
    /// </summary>
    public static class ModWatch {
        public sealed class Export {
            public string Mod, GameVersion;
            public DateTime Time;
            public Dictionary<string, string> Originals = []; // game path -> fingerprint
        }

        public sealed record Outdated( string Mod, string GameVersion, List<string> Changed );

        private static string FilePath => Path.Combine( Dalamud.PluginInterface.ConfigDirectory.ToString(), "exports.json" );
        private static readonly object Lock = new();

        private static List<Export> Load() {
            try { return File.Exists( FilePath ) ? JsonConvert.DeserializeObject<List<Export>>( File.ReadAllText( FilePath ) ) ?? [] : []; }
            catch( JsonException ) { return []; }
        }

        private static void Save( List<Export> exports ) {
            Directory.CreateDirectory( Path.GetDirectoryName( FilePath )! );
            File.WriteAllText( FilePath, JsonConvert.SerializeObject( exports, Formatting.Indented ) );
        }

        private static string Fingerprint( string path ) => Dalamud.GameFileExists( path ) ? Convert.ToHexString( SHA1.HashData( Dalamud.DataManager.GetFile( path ).Data ) ) : "";
        private static string Version => GameLocator.GameVersion( Dalamud.DataManager.GamePath );

        public static void Record( string mod, IEnumerable<string> paths ) {
            if( Dalamud.DataManager == null || mod.StartsWith( Path.GetFullPath( Path.GetTempPath() ), StringComparison.OrdinalIgnoreCase ) ) return;
            lock( Lock ) {
                var exports = Load();
                exports.RemoveAll( e => e.Mod.Equals( mod, StringComparison.OrdinalIgnoreCase ) );
                exports.Insert( 0, new Export { Mod = mod, GameVersion = Version, Time = DateTime.Now, Originals = paths.Distinct().Where( Dalamud.GameFileExists ).ToDictionary( p => p, Fingerprint ) } );
                Save( [.. exports.Take( 200 )] );
            }
        }

        /// <summary>Exported mods that replace files the game has changed since.</summary>
        public static List<Outdated> Check() {
            if( Dalamud.DataManager == null ) return [];
            lock( Lock ) {
                var version = Version;
                return [.. Load().Where( e => e.GameVersion != version )
                    .Select( e => new Outdated( e.Mod, e.GameVersion, [.. e.Originals.Where( o => Fingerprint( o.Key ) != o.Value ).Select( o => o.Key )] ) )
                    .Where( o => o.Changed.Count > 0 )];
            }
        }

        /// <summary>Stops reminding about a mod until the game changes its files again.</summary>
        public static void Accept( string mod ) {
            if( Load().FirstOrDefault( e => e.Mod == mod ) is { } export ) Record( mod, export.Originals.Keys );
        }
    }
}
