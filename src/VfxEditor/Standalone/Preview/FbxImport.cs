using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// FBX motions, through the user's own Blender: it reads the FBX in the background (factory settings, so none of
    /// the user's settings or add-ons are read or changed) and writes the armature's animation as a BVH, which then
    /// goes on as any BVH does.
    /// </summary>
    public static class FbxImport {
        private const string Script = """
import bpy, math, sys
argv = sys.argv[sys.argv.index("--") + 1:]
source, target = argv[0], argv[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=source)
armatures = [o for o in bpy.context.scene.objects if o.type == 'ARMATURE']
if not armatures:
    print("VFXSTUDIO: no armature"); sys.exit(3)
armature = max(armatures, key=lambda o: len(o.data.bones))
action = armature.animation_data.action if armature.animation_data else None
if action is None:
    print("VFXSTUDIO: no animation"); sys.exit(4)
for o in bpy.context.selected_objects:
    o.select_set(False)
armature.select_set(True)
bpy.context.view_layer.objects.active = armature
# The motion's own length: an empty scene is 250 frames long, which the FBX does not change
start, end = math.floor(action.frame_range[0]), math.ceil(action.frame_range[1])
bpy.ops.export_anim.bvh(filepath=target, frame_start=start, frame_end=end, rotate_mode='NATIVE', root_transform_only=False)
print("VFXSTUDIO: done", start, end)
""";

        /// <summary>Blender's program: the one given, the one Windows opens .blend files with, or one in Program Files.</summary>
        public static string FindBlender( string chosen = null ) {
            if( !string.IsNullOrEmpty( chosen ) && File.Exists( chosen ) ) return chosen;
            if( OperatingSystem.IsWindows() ) {
                foreach( var key in new[] { @"Applications\blender.exe\shell\open\command", @"Applications\blender-launcher.exe\shell\open\command", @"blendfile\shell\open\command" } ) {
                    try {
                        using var found = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey( key );
                        if( found?.GetValue( "" ) is string command ) {
                            var exe = command.StartsWith( '"' ) ? command[1..command.IndexOf( '"', 1 )] : command.Split( ' ' )[0];
                            if( exe.EndsWith( "blender-launcher.exe", StringComparison.OrdinalIgnoreCase ) ) exe = Path.Combine( Path.GetDirectoryName( exe )!, "blender.exe" );
                            if( File.Exists( exe ) ) return exe;
                        }
                    }
                    catch( Exception ) { }
                }
            }
            var programs = Environment.GetFolderPath( Environment.SpecialFolder.ProgramFiles );
            var foundation = Path.Combine( programs, "Blender Foundation" );
            if( Directory.Exists( foundation ) )
                return Directory.GetDirectories( foundation ).OrderByDescending( d => d ).Select( d => Path.Combine( d, "blender.exe" ) ).FirstOrDefault( File.Exists );
            return null;
        }

        /// <summary>Turns an FBX into a BVH in the temp folder with Blender, and reads it.</summary>
        public static BvhImport.Motion Read( string fbx, string blender ) {
            if( blender == null || !File.Exists( blender ) ) throw new FileNotFoundException( "导入 FBX 需要 Blender：没有找到 blender.exe / importing FBX needs Blender: blender.exe not found" );
            var folder = VfxEditor.Standalone.Core.StudioPaths.FbxTempDir;
            Directory.CreateDirectory( folder );
            var script = Path.Combine( folder, "fbx_to_bvh.py" );
            var bvh = Path.Combine( folder, $"{Guid.NewGuid():N}.bvh" );
            File.WriteAllText( script, Script );
            var start = new ProcessStartInfo( blender ) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach( var a in new[] { "-b", "--factory-startup", "--python", script, "--", Path.GetFullPath( fbx ), bvh } ) start.ArgumentList.Add( a );
            using var run = Process.Start( start ) ?? throw new InvalidOperationException( "Blender 没有启动 / Blender did not start" );
            var output = run.StandardOutput.ReadToEndAsync();
            var errors = run.StandardError.ReadToEndAsync();
            if( !run.WaitForExit( 180_000 ) ) {
                try { run.Kill( true ); } catch( Exception ) { }
                throw new TimeoutException( "Blender 转换 FBX 超过 3 分钟 / Blender took over 3 minutes" );
            }
            var said = output.Result + errors.Result;
            try {
                if( run.ExitCode == 3 || said.Contains( "VFXSTUDIO: no armature" ) ) throw new InvalidDataException( "这个 FBX 里没有骨架 / the FBX has no armature" );
                if( run.ExitCode == 4 || said.Contains( "VFXSTUDIO: no animation" ) ) throw new InvalidDataException( "这个 FBX 的骨架没有动画 / the FBX's armature has no animation" );
                if( !File.Exists( bvh ) ) throw new InvalidOperationException( $"Blender 没有导出动作：{said.Split( '\n' ).LastOrDefault( l => l.Trim().Length > 0 )?.Trim()} / Blender wrote no motion" );
                return BvhImport.Read( bvh );
            }
            finally {
                try { File.Delete( bvh ); } catch( Exception ) { }
            }
        }
    }
}
