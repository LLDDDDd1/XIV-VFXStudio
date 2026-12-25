using System;
using System.IO;

namespace VfxEditor.Standalone {
    /// <summary>
    /// What the user is told about work done in the editor pages: files written, files that could not be read or written.
    /// Anything may tell, from any thread; the program shows it, the command line only logs.
    /// </summary>
    public static class Notices {
        /// <param name="Written">The file written, to be found in its folder.</param>
        /// <param name="Again">Asks for another place, when it could not be written.</param>
        public sealed record Notice( string Text, bool Problem = false, string Written = null, Action Again = null );

        public static event Action<Notice> Told;
        public static void Tell( Notice notice ) => Told?.Invoke( notice );

        public static void Exported( string path ) {
            Dalamud.Log( $"Exported {path}" );
            Tell( new( $"已导出到 {path}¦Exported to {path}", false, path ) );
        }

        public static void NotWritten( Exception e, string path, Action again = null ) {
            Dalamud.Error( e, $"Could not write {path}" );
            Tell( new( $"没能写到 {path}：{Why( e, true )}¦Could not write {path}: {Why( e, true )}", true, null, again ) );
        }

        /// <summary>A file chosen by the user that could not be used. Nothing was changed by it.</summary>
        public static void NotRead( Exception e, string path = "" ) {
            Dalamud.Error( e, $"Could not import data {path}" );
            var name = Path.GetFileName( path );
            Tell( new( $"没能导入 {name}，原来的内容没有变。{Why( e, false )}¦Could not import {name}; nothing was changed. {Why( e, false )}", true ) );
        }

        /// <summary>The reason in words, where the system's own would not help.</summary>
        public static string Why( Exception e, bool writing ) {
            while( e is AggregateException or System.Reflection.TargetInvocationException && e.InnerException != null ) e = e.InnerException;
            return Gui.T( e switch {
                UnauthorizedAccessException => writing ? "没有权限写到这里，或文件是只读的¦no permission to write there, or the file is read-only" : "没有权限读取这个文件¦No permission to read the file",
                DirectoryNotFoundException => "文件夹不存在¦the folder does not exist",
                FileNotFoundException => "找不到文件¦the file is missing",
                IOException when ( e.HResult & 0xFFFF ) is 32 or 33 => "文件正被别的程序占用¦another program is using the file",
                IOException when ( e.HResult & 0xFFFF ) is 39 or 112 => "磁盘空间不够¦the disk is full",
                IOException and not EndOfStreamException => e.Message,
                InvalidDataException or NotSupportedException => e.Message,
                _ when writing => e.Message,
                _ => "文件损坏，或不是这里要的格式¦The file is damaged, or not of the kind expected here",
            } );
        }
    }
}
