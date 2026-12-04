using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImPlot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Parsing;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Formats.AvfxFormat.Curve.Lines {
    /// <summary>Box select and Blender's keys for the curve editor. Called by upstream's editor while its plot is open.</summary>
    public partial class LineEditorGroup {
        private Vector2? BoxFrom;
        private char Moving;                       // G or S while keys follow the mouse
        private char OnlyAxis;                     // X or Y
        private Vector2 MoveFrom;
        private List<(AvfxCurveKey Key, int Time, Vector3 Data)> MoveStart = [];
        private List<(AvfxCurveData, AvfxCurveKey)> Keep; // upstream's click handling must not undo a selection made here

        private IEnumerable<(AvfxCurveData, AvfxCurveKey)> AllKeys => AssignedCurves.SelectMany( c => c.Keys.Select( k => (c, k) ) );

        private void StandaloneInput() {
            var io = ImGui.GetIO();
            var mouse = ImGui.GetMousePos();
            var draw = ImPlot.GetPlotDrawList();
            if( Keep != null && !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                Selected.Clear();
                Selected.AddRange( Keep );
                Keep = null;
            }
            if( Moving != default ) { Follow( draw, mouse ); return; }

            var hovering = IsHovering() && ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows );
            var onKey = AllKeys.Any( k => ( ImPlot.PlotToPixels( k.Item2.Point ) - mouse ).Length() < Plugin.Configuration.CurveEditorGrabbingDistance );
            if( hovering && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && !io.KeyCtrl && !onKey ) BoxFrom = mouse;
            if( BoxFrom is { } from ) {
                Vector2 low = Vector2.Min( from, mouse ), high = Vector2.Max( from, mouse );
                var dragged = Vector2.Distance( from, mouse ) > 5;
                if( dragged ) {
                    draw.AddRectFilled( low, high, 0x202C9CFF );
                    draw.AddRect( low, high, 0xFF2C9CFF );
                }
                if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                    BoxFrom = null;
                    if( dragged ) {
                        if( !io.KeyShift ) Selected.Clear();
                        foreach( var key in AllKeys ) {
                            var at = ImPlot.PlotToPixels( key.Item2.Point );
                            if( at.X >= low.X && at.Y >= low.Y && at.X <= high.X && at.Y <= high.Y && !Selected.Contains( key ) ) Selected.Add( key );
                        }
                        Keep = [.. Selected];
                    }
                }
            }
            if( !hovering || io.WantTextInput || io.KeyCtrl ) return;

            bool Key( ImGuiKey key, bool shift = false, bool alt = false ) => io.KeyShift == shift && io.KeyAlt == alt && ImGui.IsKeyPressed( key, false );
            if( Key( ImGuiKey.A ) ) { Selected.Clear(); Selected.AddRange( AllKeys ); }
            else if( Key( ImGuiKey.A, alt: true ) ) Selected.Clear();
            else if( Key( ImGuiKey.Home ) ) DrawOnce = false; // fits again next frame
            else if( Selected.Count == 0 ) return;
            else if( Key( ImGuiKey.X ) || Key( ImGuiKey.Delete ) ) {
                Run( [.. Selected.GroupBy( s => s.Item1 ).Select( g => new ListSetCommand<AvfxCurveKey>( g.Key.Keys, g.Key.Keys.Except( g.Select( s => s.Item2 ) ).ToList() ) )] );
                Selected.Clear();
            }
            else if( Key( ImGuiKey.T ) ) {
                var next = ( KeyType )( ( ( int )Selected[0].Item2.Type.Value + 1 ) % AvfxCurveKey.KeyTypeOptions.Length );
                Run( [.. Selected.Select( s => new ParsedSimpleCommand<KeyType>( s.Item2.Type, next ) )] );
            }
            else if( Key( ImGuiKey.D, shift: true ) ) {
                var copies = Selected.Select( s => (s.Item1, new AvfxCurveKey( s.Item1, s.Item2.CopyPasteData )) ).ToList();
                Run( [.. copies.GroupBy( c => c.Item1 ).Select( g => new ListSetCommand<AvfxCurveKey>( g.Key.Keys, g.Key.Keys.Concat( g.Select( c => c.Item2 ) ).ToList() ) )] );
                Selected.Clear();
                Selected.AddRange( copies );
                Grab( 'G', mouse );
            }
            else if( Key( ImGuiKey.G ) ) Grab( 'G', mouse );
            else if( Key( ImGuiKey.S ) ) Grab( 'S', mouse );
        }

        private void Run( List<ICommand> commands ) => CommandManager.Add( new CompoundCommand( commands, OnUpdate ) );

        private void Grab( char mode, Vector2 mouse ) {
            (Moving, OnlyAxis, MoveFrom) = (mode, IsColor ? 'X' : default, mouse);
            MoveStart = [.. Selected.Select( s => (s.Item2, s.Item2.Time.Value, s.Item2.Data.Value) )];
        }

        private void Follow( ImDrawListPtr draw, Vector2 mouse ) {
            if( !IsColor ) foreach( var (key, axis) in new[] { (ImGuiKey.X, 'X'), (ImGuiKey.Y, 'Y') } ) if( ImGui.IsKeyPressed( key, false ) ) OnlyAxis = OnlyAxis == axis ? default : axis;
            ImPlotPoint from = ImPlot.PixelsToPlot( MoveFrom ), to = ImPlot.PixelsToPlot( mouse );
            Restore();
            // Scaling works around the middle of the selection.
            double midX = MoveStart.Average( s => s.Key.DisplayX ), midY = MoveStart.Average( s => s.Key.DisplayY );
            var middle = ImPlot.PlotToPixels( new ImPlotPoint { X = midX, Y = midY } );
            var factor = Vector2.Distance( mouse, middle ) / Math.Max( 8, Vector2.Distance( MoveFrom, middle ) );
            foreach( var (key, _, _) in MoveStart ) {
                double x = key.DisplayX, y = key.DisplayY;
                if( OnlyAxis != 'Y' ) key.DisplayX = Moving == 'G' ? x + to.X - from.X : midX + ( x - midX ) * factor;
                if( OnlyAxis != 'X' ) key.DisplayY = Moving == 'G' ? y + to.Y - from.Y : midY + ( y - midY ) * factor;
            }
            draw.AddText( ImPlot.GetPlotPos() + new Vector2( 110, 6 ), 0xFFFFFFFF, ( Moving == 'G' ? "移动 Move" : "缩放 Scale" ) + ( OnlyAxis == default ? "" : $" {OnlyAxis}" ) + "   左键/回车确认，右键/Esc 取消" );

            var confirm = ImGui.IsMouseClicked( ImGuiMouseButton.Left ) || ImGui.IsKeyPressed( ImGuiKey.Enter, false );
            var cancel = ImGui.IsMouseClicked( ImGuiMouseButton.Right ) || ImGui.IsKeyPressed( ImGuiKey.Escape, false );
            if( !confirm && !cancel ) return;
            Moving = default;
            Keep = [.. Selected];
            var end = MoveStart.Select( s => (s.Key, Time: s.Key.Time.Value, Data: s.Key.Data.Value) ).ToList();
            Restore();
            if( cancel ) { OnUpdate(); return; }
            var commands = new List<ICommand>();
            foreach( var (key, time, data) in end ) {
                commands.Add( new ParsedSimpleCommand<int>( key.Time, time ) );
                commands.Add( new ParsedSimpleCommand<Vector3>( key.Data, data ) );
            }
            foreach( var curve in Selected.Select( s => s.Item1 ).Distinct() ) curve.Sort( commands );
            Run( commands );
        }

        private void Restore() {
            foreach( var (key, time, data) in MoveStart ) (key.Time.Value, key.Data.Value) = (time, data);
        }
    }
}
