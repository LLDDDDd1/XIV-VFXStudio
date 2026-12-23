using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Interop;
using static VfxEditor.Utils.ShaderUtils;

namespace VfxEditor.Formats.ShpkFormat.Shaders {
    public partial class ShpkShader {
        private sealed class DataCommand : ICommand {
            private readonly ShpkShader Shader;
            private readonly byte[] Was, Now;
            public DataCommand( ShpkShader shader, byte[] now ) { (Shader, Was, Now) = (shader, shader.Data, now); Redo(); }
            public void Redo() => Put( Now );
            public void Undo() => Put( Was );
            private void Put( byte[] data ) => (Shader.Data, Shader.BinLoaded, Shader.Lines) = (data, false, null);
        }

        /// <summary>Another program from a compiled file, or from HLSL source, which is compiled. One step to undo.</summary>
        public bool ReplaceWith( string path, CommandManager manager ) {
            byte[] data;
            try {
                if( Path.GetExtension( path ).Equals( ".hlsl", StringComparison.OrdinalIgnoreCase ) ) {
                    File.Delete( TempDxbc ); // or a failure would give the last one again
                    InteropUtils.Run( "d3d/fxc.exe", $"/T {Prefix}_5_0 \"{path}\" /Fo \"{TempDxbc}\" /O3", true, out var output );
                    Dalamud.Log( output );
                    if( output.Contains( "compilation failed" ) || !File.Exists( TempDxbc ) ) {
                        Dalamud.ErrorNotification( Standalone.Gui.T( "编译失败，着色器没有改动¦Could not compile it; the shader stays as it was" ) );
                        return false;
                    }
                    path = TempDxbc;
                }
                data = File.ReadAllBytes( path );
            }
            catch( Exception e ) when( e is IOException or UnauthorizedAccessException ) {
                Dalamud.Error( e, "Could not read the shader" );
                Dalamud.ErrorNotification( Standalone.Gui.T( "读不了这个文件¦Could not read this file" ) );
                return false;
            }
            var command = new DataCommand( this, data );
            manager?.AddAndExecute( command );
            return true;
        }

        private string[] Lines;
        private int Widest;

        /// <summary>The code in a box, however long: only the lines in sight are drawn.</summary>
        public void DrawListing( float height ) {
            if( Lines == null ) {
                try {
                    if( Data.Length == 0 ) BinDump = "";
                    else if( !BinLoaded ) RefreshBin();
                    BinLoaded = true;
                }
                catch( Exception e ) {
                    BinDump = "";
                    Dalamud.Error( e, "Could not read the program" );
                }
                Lines = [.. ( BinDump ?? "" ).TrimEnd( '\n', '\r', '\0' ).Split( '\n' ).Select( l => l.TrimEnd( '\r' ) )];
                Widest = Lines.Max( l => l.Length );
            }
            using var childColor = ImRaii.PushColor( ImGuiCol.ChildBg, 0x8A202020 );
            using var child = ImRaii.Child( "Code", new( -1, height ), true, ImGuiWindowFlags.HorizontalScrollbar );
            if( !child ) return;
            if( Widest == 0 ) {
                Standalone.Gui.TextWrapped( Data.Length == 0 ? "还没有程序，点「替换」选一个¦No program yet: choose one with Replace" : "这不是能读懂的着色器程序¦This is not a shader program that can be read" );
                return;
            }
            using var font = ImRaii.PushFont( UiBuilder.MonoFont );
            using var spacing = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, new Vector2( 0, 0 ) );
            var line = ImGui.GetTextLineHeight();
            var start = ImGui.GetCursorPos();
            var first = Math.Max( 0, ( int )( ( ImGui.GetScrollY() - start.Y ) / line ) );
            var last = Math.Min( Lines.Length - 1, first + ( int )( ImGui.GetWindowSize().Y / line ) + 1 );
            for( var i = first; i <= last; i++ ) {
                ImGui.SetCursorPos( start + new Vector2( 0, i * line ) );
                DrawLine( Lines[i] );
            }
            ImGui.SetCursorPos( start );
            ImGui.Dummy( new Vector2( ( Widest + 1 ) * ImGui.CalcTextSize( "0" ).X, Lines.Length * line ) );
        }
    }
}
