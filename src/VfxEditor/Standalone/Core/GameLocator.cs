using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace VfxEditor.Standalone.Core {
    /// <summary>Finds the FFXIV install: the folder the user chose, VFXEDITOR_GAME_PATH, XIVLauncher / XIVLauncherCN, the usual install places.</summary>
    public static class GameLocator {
        private const string ChosenFile = "game-path.txt";

        /// <param name="configDir">The settings folder, where a folder the user chose is kept (null: not looked at).</param>
        public static string Find( string configDir = null ) {
            if( Chosen( configDir ) is { } chosen ) return chosen;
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
            // The official launchers' and Steam's usual places, on any drive
            foreach( var drive in SafeDrives() ) {
                foreach( var relative in UsualPlaces ) {
                    var path = Path.Combine( drive, relative );
                    if( IsGameDirectory( path ) ) return path;
                }
            }
            return null;
        }

        private static readonly string[] UsualPlaces = [
            @"Program Files (x86)\上海数龙科技有限公司\最终幻想XIV",
            @"Program Files\上海数龙科技有限公司\最终幻想XIV",
            @"Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn",
            @"Program Files\SquareEnix\FINAL FANTASY XIV - A Realm Reborn",
            @"Program Files (x86)\Steam\steamapps\common\FINAL FANTASY XIV Online",
            @"SteamLibrary\steamapps\common\FINAL FANTASY XIV Online",
            @"最终幻想XIV",
            @"FINAL FANTASY XIV - A Realm Reborn",
        ];

        private static IEnumerable<string> SafeDrives() {
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch( Exception ) { yield break; }
            foreach( var d in drives ) {
                bool ready;
                try { ready = d.DriveType == DriveType.Fixed && d.IsReady; }
                catch( Exception ) { ready = false; }
                if( ready ) yield return d.RootDirectory.FullName;
            }
        }

        /// <summary>The folder the user chose in the editor, if it is still a game install.</summary>
        public static string Chosen( string configDir ) {
            if( string.IsNullOrEmpty( configDir ) ) return null;
            try {
                var file = Path.Combine( configDir, ChosenFile );
                if( !File.Exists( file ) ) return null;
                var path = File.ReadAllText( file ).Trim();
                return IsGameDirectory( path ) ? path : null;
            }
            catch( Exception ) { return null; }
        }

        /// <summary>
        /// The install a picked file or folder belongs to: the install folder itself, its game or boot folder,
        /// or a file in them (ffxiv_dx11.exe, ffxivgame.ver, ffxivboot.exe…). Null when it is not part of an install.
        /// </summary>
        public static string RootOf( string picked ) {
            if( string.IsNullOrEmpty( picked ) ) return null;
            var dir = File.Exists( picked ) ? Path.GetDirectoryName( picked ) : picked;
            for( var i = 0; i < 4 && !string.IsNullOrEmpty( dir ); i++ ) {
                if( IsGameDirectory( dir ) ) return dir;
                dir = Path.GetDirectoryName( dir );
            }
            return null;
        }

        /// <summary>Keeps the folder the user chose, so the next start uses it.</summary>
        public static void Remember( string configDir, string gamePath ) {
            Directory.CreateDirectory( configDir );
            File.WriteAllText( Path.Combine( configDir, ChosenFile ), gamePath ?? "" );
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
