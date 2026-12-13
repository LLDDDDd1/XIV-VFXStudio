using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VfxEditor.Interop.Penumbra {
    /// <summary>
    /// Offline replacement for upstream's Penumbra IPC: reads Penumbra's mod directory from its config file
    /// instead of calling into the running plugin. Live resolution (active collection) goes through the bridge plugin.
    /// </summary>
    public class PenumbraIpc {
        public bool PenumbraEnabled { get; private set; }
        private readonly string ModDirectory = "";

        public PenumbraIpc( string penumbraConfigPath = null ) {
            try {
                var path = penumbraConfigPath ?? FindConfig();
                if( path == null || !File.Exists( path ) ) return;
                var json = JObject.Parse( File.ReadAllText( path ) );
                ModDirectory = json["ModDirectory"]?.ToString() ?? "";
                PenumbraEnabled = Directory.Exists( ModDirectory );
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Could not read Penumbra configuration" );
            }
        }

        private static string FindConfig() {
            var appData = Environment.GetFolderPath( Environment.SpecialFolder.ApplicationData );
            foreach( var launcher in new[] { "XIVLauncherCN", "XIVLauncher" } ) {
                // Newer Penumbra keeps it in a folder of its own
                foreach( var path in new[] { Path.Combine( appData, launcher, "pluginConfigs", "Penumbra", "config", "penumbra.json" ), Path.Combine( appData, launcher, "pluginConfigs", "Penumbra.json" ) } )
                    if( File.Exists( path ) ) return path;
            }
            return null;
        }

        public string ResolveDefaultPath( string path ) => "";

        public List<string> GetMods() => PenumbraEnabled ?
            [.. Directory.GetDirectories( ModDirectory ).Select( Path.GetFileName ).OrderBy( x => x )] : [];

        public string GetModDirectory() => ModDirectory;

        public MetaManipulation[] GetPlayerMetaManipulations() => [];

        public bool PenumbraFileExists( string path, out string localPath ) {
            localPath = Standalone.Core.EffectMod.Resolve( path ) ?? Standalone.Core.GameOverlay.Resolve( path );
            return localPath != null;
        }

        public void Dispose() { }
    }
}
