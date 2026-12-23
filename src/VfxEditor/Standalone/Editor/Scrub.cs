using Hexa.NET.ImGui;
using System;
using System.Numerics;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// Number fields that are dragged: left and right with the mouse, up and down with the arrow keys over them (Shift for
    /// bigger steps, Ctrl for smaller). A double click or Ctrl+click still types a number in.
    /// </summary>
    public static class Scrub {
        public static bool Float( string label, ref float value, string format = "%.3f" ) {
            Span<float> one = [value];
            var changed = Fields( label, one, format );
            value = one[0];
            return changed;
        }

        public static bool Float2( string label, ref Vector2 value, string format = "%.3f" ) {
            Span<float> parts = [value.X, value.Y];
            var changed = Fields( label, parts, format );
            value = new( parts[0], parts[1] );
            return changed;
        }

        public static bool Float3( string label, ref Vector3 value, string format = "%.3f" ) {
            Span<float> parts = [value.X, value.Y, value.Z];
            var changed = Fields( label, parts, format );
            value = new( parts[0], parts[1], parts[2] );
            return changed;
        }

        public static bool Float4( string label, ref Vector4 value, string format = "%.3f" ) {
            Span<float> parts = [value.X, value.Y, value.Z, value.W];
            var changed = Fields( label, parts, format );
            value = new( parts[0], parts[1], parts[2], parts[3] );
            return changed;
        }

        public static bool Fields( string label, Span<float> values, string format = "%.3f" ) {
            var hash = label.IndexOf( "##", StringComparison.Ordinal );
            var shown = hash < 0 ? label : label[..hash];
            ImGui.PushID( label );
            var spacing = ImGui.GetStyle().ItemInnerSpacing.X;
            var width = ( ImGui.CalcItemWidth() - spacing * ( values.Length - 1 ) ) / values.Length;
            var changed = false;
            for( var i = 0; i < values.Length; i++ ) {
                if( i > 0 ) ImGui.SameLine( 0, spacing );
                ImGui.SetNextItemWidth( MathF.Max( 1, width ) );
                ImGui.PushID( i );
                var speed = MathF.Max( 0.01f, MathF.Abs( values[i] ) * 0.01f );
                changed |= ImGui.DragFloat( "##v", ref values[i], speed, 0, 0, format );
                if( ImGui.IsItemHovered() && !ImGui.IsItemActive() ) {
                    var io = ImGui.GetIO();
                    var step = io.KeyShift ? 1f : io.KeyCtrl ? 0.01f : 0.1f;
                    // Takes the arrows from keyboard navigation while the mouse is over the field
                    var id = ImGui.GetItemID();
                    ImGuiP.SetKeyOwner( ImGuiKey.UpArrow, id );
                    ImGuiP.SetKeyOwner( ImGuiKey.DownArrow, id );
                    if( ImGuiP.IsKeyPressed( ImGuiKey.UpArrow, ImGuiInputFlags.Repeat, id ) ) { values[i] += step; changed = true; }
                    if( ImGuiP.IsKeyPressed( ImGuiKey.DownArrow, ImGuiInputFlags.Repeat, id ) ) { values[i] -= step; changed = true; }
                    ImGui.SetMouseCursor( ImGuiMouseCursor.ResizeEw );
                }
                ImGui.PopID();
            }
            if( shown.Length > 0 ) {
                ImGui.SameLine( 0, spacing );
                ImGui.TextUnformatted( Gui.T( shown ) );
            }
            ImGui.PopID();
            return changed;
        }
    }
}
