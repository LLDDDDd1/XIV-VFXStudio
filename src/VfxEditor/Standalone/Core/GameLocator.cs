using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace VfxEditor.Standalone.Core {
    /// <summary>Finds the FFXIV install from XIVLauncher / XIVLauncherCN configuration.</summary>
    public static class GameLocator {
        public static string Find() {
            var env = Environment.GetEnvironmentVariable( "VFXEDITOR_GAME_PATH" );
            if( IsGameDirectory( env ) ) return env;

            var appData = Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData );
            foreach( var launcher in new[] { "XIVLauncherCN", "XIVLauncher" } ) {
                try {
                    var config = Path.Combine( appData, launcher, "launcherConfigV3.json" );
                    if( !File.Exists( config ) ) continue;
                    var path = JObject.Parse( File.ReadAllText( config ) )["GamePath"]?.ToString();
                    if( IsGameDirectory( path ) ) return path;
                }
                catch( Exception ) { }
            }
            return null;
        }

        public static bool IsGameDirectory( string path ) =>
            !string.IsNullOrEmpty( path ) && Directory.Exists( Path.Combine( path, "game", "sqpack", "ffxiv" ) );

        public static string GameVersion( string path ) {
            var ver = Path.Combine( path, "game", "ffxivgame.ver" );
            return File.Exists( ver ) ? File.ReadAllText( ver ).Trim() : null;
        }

        /// <summary>Lumina language for the client: CN installs ship Chinese sheets only.</summary>
        public static Lumina.Data.Language GuessLanguage( string path ) {
            if( path == null ) return Lumina.Data.Language.English;
            var exd = Path.Combine( path, "game", "sqpack", "ffxiv" );
            var cn = Directory.Exists( Path.Combine( path, "sdo" ) ) || path.Contains( "最终幻想" );
            return cn ? Lumina.Data.Language.ChineseSimplified : Lumina.Data.Language.English;
        }
    }
}
