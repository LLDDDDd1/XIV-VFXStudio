#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// A zip a user can attach to a bug report: versions, system, what was open, and the log.
    /// No mod or game files go in, and the user's own folder names are replaced by %USERPROFILE%.
    /// </summary>
    public static class ProblemReport {
        /// <summary>Small text files from the settings folder that tell what happened, without personal content.</summary>
        private static readonly string[] ConfigFiles = [ "XIV-VFXStudio.log", "interface.json", "imgui.ini", "update-state.json" ];

        /// <param name="output">The zip to write.</param>
        /// <param name="configDir">The settings folder (where the log is).</param>
        /// <param name="program">"XIV-VFXStudio" or "vfx".</param>
        /// <param name="extra">Lines the caller knows about: the graphics card, the workspace, the open files…</param>
        /// <returns>How many files went into the zip.</returns>
        public static int Write( string output, string configDir, string program, IEnumerable<(string Name, string Value)> extra ) {
            var install = UpdateService.DetectInstall();
            var lines = new List<(string, string)> {
                ("程序 / Program", program),
                ("版本 / Version", UpdateService.CurrentVersion),
                ("时间 / Time", DateTime.Now.ToString( "yyyy-MM-dd HH:mm:ss zzz" )),
                ("系统 / OS", $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})"),
                (".NET", RuntimeInformation.FrameworkDescription),
                ("安装方式 / Install", install.IsDevBuild ? "开发版 / dev build" : install.HasBundledRuntime ? "完整包 / full package" : "精简包 / no-runtime package"),
                ("程序目录 / App folder", AppContext.BaseDirectory),
                ("数据目录 / Data folder", StudioPaths.LocalRoot),
                ("缓存大小 / Cache size", UpdateService.FormatBytes( StudioPaths.GetCacheSizeBytes() )),
                ("设置目录 / Settings folder", configDir),
            };
            lines.AddRange( extra );

            var text = new StringBuilder();
            text.AppendLine( "XIV-VFXStudio 问题报告 / problem report" );
            text.AppendLine( "不含模组和游戏文件；用户文件夹名已替换为 %USERPROFILE%。 / No mod or game files; the user folder is shown as %USERPROFILE%." );
            text.AppendLine();
            foreach( var (name, value) in lines ) text.AppendLine( $"{name}: {value}" );

            var dir = Path.GetDirectoryName( Path.GetFullPath( output ) );
            if( !string.IsNullOrEmpty( dir ) ) Directory.CreateDirectory( dir );
            if( File.Exists( output ) ) File.Delete( output );
            var count = 0;
            using( var zip = ZipFile.Open( output, ZipArchiveMode.Create ) ) {
                Add( zip, "report.txt", text.ToString() );
                count++;
                foreach( var name in ConfigFiles ) {
                    if( ReadShared( Path.Combine( configDir, name ) ) is { } content ) { Add( zip, name, content ); count++; }
                }
                if( ReadShared( Path.Combine( StudioPaths.CacheRoot, "xiv-vfxstudio-update.log" ) ) is { } update ) { Add( zip, "update.log", update ); count++; }
            }
            return count;
        }

        /// <summary>A file name to suggest: the program, its version and the time.</summary>
        public static string SuggestedName() => $"XIV-VFXStudio-report-{UpdateService.CurrentVersion}-{DateTime.Now:yyyyMMdd-HHmmss}.zip";

        /// <summary>Replaces the user's own folder (and so their account name) with %USERPROFILE%.</summary>
        public static string Redact( string text ) {
            if( string.IsNullOrEmpty( text ) ) return text;
            var profile = Environment.GetFolderPath( Environment.SpecialFolder.UserProfile ).TrimEnd( '\\', '/' );
            if( profile.Length > 3 ) {
                text = text.Replace( profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase );
                text = text.Replace( profile.Replace( '\\', '/' ), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase );
                text = text.Replace( profile.Replace( "\\", "\\\\" ), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase ); // as written in json
            }
            return text;
        }

        private static void Add( ZipArchive zip, string name, string content ) {
            var entry = zip.CreateEntry( name, CompressionLevel.Optimal );
            using var stream = entry.Open();
            var bytes = new UTF8Encoding( true ).GetBytes( Redact( content ) );
            stream.Write( bytes );
        }

        /// <summary>Reads a file another process may be writing (the running editor's log); at most the last 2 MB.</summary>
        private static string? ReadShared( string path ) {
            try {
                if( !File.Exists( path ) ) return null;
                using var stream = new FileStream( path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete );
                const long limit = 2 * 1024 * 1024;
                if( stream.Length > limit ) stream.Seek( -limit, SeekOrigin.End );
                using var reader = new StreamReader( stream, Encoding.UTF8 );
                return reader.ReadToEnd();
            }
            catch { return null; }
        }
    }
}
