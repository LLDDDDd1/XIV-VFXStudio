using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Stand-ins for upstream classes that talk to the running game. In the standalone editor these
// behaviours belong to the preview renderer or to the bridge plugin, so here they are inert.

namespace VfxEditor.Spawn {
    public static class TmbSpawn {
        public static bool CanReset => false;
        public static void Apply( string path ) { }
        public static void Apply( uint animationId ) { }
        public static void Reset() { }
        public static void Dispose() { }

        // Pure lookup, copied from upstream TmbSpawn.
        public static uint GetIdFromTmbPath( string path ) {
            if( string.IsNullOrEmpty( path ) || Dalamud.DataManager == null ) return 0;
            var monster = path.Contains( "mon_sp" );
            var trimmed = path.Replace( ".tmb", "" );
            var sheet = Dalamud.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>()
                .Where( x => !string.IsNullOrEmpty( x.Key.ExtractText() ) );

            foreach( var item in sheet ) {
                var key = item.Key.ToString();
                if( monster && key.Contains( "[SKL_ID]" ) ) {
                    var split = key.Split( "[SKL_ID]" )[1];
                    if( trimmed.EndsWith( split ) ) return item.RowId;
                }
                else {
                    if( trimmed.EndsWith( key ) ) return item.RowId;
                }
            }
            return 0;
        }
    }
}

namespace VfxEditor.Interop {
    public static class InteropUtils {
        public static void Run( string exePath, string arguments, bool captureOutput, out string output ) {
            output = "";
            var startInfo = new ProcessStartInfo {
                CreateNoWindow = true,
                UseShellExecute = false,
                FileName = Path.Combine( Plugin.RootLocation, "Files", exePath ),
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = arguments,
                RedirectStandardOutput = true
            };
            try {
                using var process = new Process { StartInfo = startInfo };
                process.Start();
                if( captureOutput ) output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Error executing" );
            }
        }

        public static byte[] GetBgCategory( string expansion, string zone ) {
            var ret = BitConverter.GetBytes( 2u );
            if( expansion == "ffxiv" ) return ret;
            var expansionTrimmed = expansion.Replace( "ex", "" );
            var zoneTrimmed = zone.Split( '_' )[0];
            ret[2] = byte.Parse( zoneTrimmed );
            ret[3] = byte.Parse( expansionTrimmed );
            return ret;
        }

        public static byte[] GetDatCategory( uint prefix, string expansion ) {
            var ret = BitConverter.GetBytes( prefix );
            if( expansion == "ffxiv" ) return ret;
            var expansionTrimmed = expansion.Replace( "ex", "" );
            ret[3] = byte.Parse( expansionTrimmed );
            return ret;
        }
    }

    /// <summary>In-game resource hooks are not available standalone; replacement goes through Penumbra mods + bridge.</summary>
    public class ResourceLoader : IDisposable {
        public void ReloadPath( string path, string localPath, List<string> papIds, List<short> papTypes ) { }
        public void ReRender() { }
        private readonly global::VfxEditor.Standalone.Preview.PreviewSound Sound = new();
        public void PlaySound( string path, int index ) => Sound.Play( path, index );

        // Havok object construction used game function pointers. The standalone Havok layer (phase 3) replaces these.
        public static nint HavokMapperVtbl => throw new NotSupportedException( "Havok editing needs the standalone Havok layer (not implemented yet)" );
        public static nint HavokInterleavedAnimationVtbl => throw new NotSupportedException( "Havok editing needs the standalone Havok layer (not implemented yet)" );
        public unsafe void HavokSplineCtor( void* spline, void* anim ) => throw new NotSupportedException( "Havok editing needs the standalone Havok layer (not implemented yet)" );
        public void Dispose() { }
    }
}

namespace VfxEditor.Tracker {
    public class TrackerManager {
        public bool AnyEnabled => false;
        public readonly TrackerStandIn Vfx = new();
        public readonly TrackerStandIn Tmb = new();
        public readonly TrackerStandIn Sklb = new();
        public void Draw() { }
    }
}

namespace Dalamud.Game.ClientState.Objects.Types {
    public interface IGameObject {
        nint Address { get; }
        ulong GameObjectId { get; }
    }
}

namespace VfxEditor.Tracker {
    /// <summary>"Show what the game is playing" eye toggle; live tracking arrives through the bridge plugin.</summary>
    public class TrackerStandIn {
        public bool Enabled;
        public void DrawEye( System.Numerics.Vector2 size ) { }
    }
}
