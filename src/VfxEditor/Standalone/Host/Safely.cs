using Hexa.NET.ImGui;
using Hexa.NET.ImPlot;
using System;
using System.Collections.Generic;

namespace VfxEditor.Standalone {
    /// <summary>Keeps a fault in one window from ending the program: the window says what happened, everything else goes on.</summary>
    public static unsafe class Safely {
        private static readonly HashSet<string> Logged = [];

        public static void Draw( string where, Action draw ) {
            ImGuiErrorRecoveryState state = default;
            ImGuiP.ErrorRecoveryStoreState( ref state );
            var start = FrameProfile.Now;
            try { draw(); }
            catch( Exception e ) {
                // Whatever was begun in there and not ended.
                if( ImPlot.GetCurrentContext() is { Handle: not null } plots && plots.CurrentPlot.Handle != null ) {
                    plots.CurrentPlot = default;
                    ImPlot.ResetCtxForNextPlot( plots );
                }
                ImGuiP.ErrorRecoveryTryToRecoverState( ref state );
                if( Logged.Add( where + e ) ) Dalamud.Error( e, $"{where} could not be drawn" );
                // At the window's foot, whatever had been laid out by then.
                var text = Gui.T( $"这里出错了，其他内容不受影响：{e.Message}¦Something went wrong here; the rest is not affected: {e.Message}" );
                var line = ImGui.GetFrameHeight();
                var at = ImGui.GetWindowPos() + new System.Numerics.Vector2( 0, ImGui.GetWindowSize().Y - line );
                var over = ImGui.GetForegroundDrawList( ImGui.GetWindowViewport() );
                over.AddRectFilled( at, at + new System.Numerics.Vector2( ImGui.GetWindowSize().X, line ), 0xFF202090 );
                over.AddText( at + new System.Numerics.Vector2( 8, line * 0.15f ), 0xFFFFFFFF, text );
            }
            finally { FrameProfile.Add( where, start ); }
        }
    }
}
