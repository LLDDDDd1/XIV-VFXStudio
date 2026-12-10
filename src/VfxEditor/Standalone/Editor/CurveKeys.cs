using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImPlot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Parsing;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Core;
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
            DrawPlayhead();
            if( Keep != null && !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                Selected.Clear();
                Selected.AddRange( Keep );
                Keep = null;
            }
            if( Moving != default ) { Follow( draw, mouse ); return; }
            if( Zoom( mouse ) || Handles( draw, mouse ) ) return;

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
            if( !hovering || io.WantTextInput ) return;
            Gui.TakesClipboard = true;
            if( io.KeyCtrl ) {
                if( ImGui.IsKeyPressed( ImGuiKey.C, false ) ) CopyChosen();
                else if( ImGui.IsKeyPressed( ImGuiKey.X, false ) ) { CopyChosen(); DeleteSelected(); }
                else if( ImGui.IsKeyPressed( ImGuiKey.V, false ) ) PasteAt( ( int )Math.Max( 0, Math.Round( ImPlot.GetPlotMousePos().X ) ) );
                return;
            }

            bool Key( ImGuiKey key, bool shift = false, bool alt = false ) => io.KeyShift == shift && io.KeyAlt == alt && ImGui.IsKeyPressed( key, false );
            if( Key( ImGuiKey.A ) ) { Selected.Clear(); Selected.AddRange( AllKeys ); }
            else if( Key( ImGuiKey.A, alt: true ) ) Selected.Clear();
            else if( Key( ImGuiKey.I ) && !IsColor ) AddKeys( ( int )Math.Max( 0, Math.Round( ImPlot.GetPlotMousePos().X ) ), null );
            else if( Key( ImGuiKey.K ) && !IsColor && Playhead is { } now ) AddKeys( now, null );
            else if( Key( ImGuiKey.O ) ) OpenOffset = true;
            else if( Key( ImGuiKey.Home ) ) DrawOnce = false; // fits again next frame
            else if( Selected.Count == 0 ) return;
            else if( Key( ImGuiKey.X ) || Key( ImGuiKey.Delete ) ) DeleteSelected();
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

        // ===== Copying =====

        private void DeleteSelected() {
            if( Selected.Count == 0 ) return;
            Run( [.. Selected.GroupBy( s => s.Item1 ).Select( g => new ListSetCommand<AvfxCurveKey>( g.Key.Keys, g.Key.Keys.Except( g.Select( s => s.Item2 ) ).ToList() ) )] );
            Selected.Clear();
        }

        /// <summary>The same clipboard as the buttons'.</summary>
        private void CopyChosen() {
            CopiedKeys.Clear();
            foreach( var group in Chosen.GroupBy( c => c.Curve ) ) CopiedKeys[group.Key.GetAvfxName()] = [.. group.OrderBy( c => c.Key.Time.Value ).Select( c => c.Key.CopyPasteData )];
        }

        /// <summary>Puts the copied keys in with the first of them at a frame, in place of keys that are there.</summary>
        private void PasteAt( int frame ) {
            if( CopiedKeys.Count == 0 || CopiedKeys.Values.All( k => k.Count == 0 ) ) return;
            var shift = frame - ( int )CopiedKeys.Values.SelectMany( k => k ).Min( k => k.Item2.X );
            var commands = new List<ICommand>();
            var made = new List<(AvfxCurveData, AvfxCurveKey)>();
            foreach( var (name, keys) in CopiedKeys ) {
                // One copied curve goes wherever something is selected; several go by name.
                var curve = CopiedKeys.Count == 1 && Selected.Select( s => s.Item1 ).Distinct().Count() == 1 ? Selected[0].Item1
                    : Curves.FirstOrDefault( c => c.GetAvfxName() == name ) ?? ( CopiedKeys.Count == 1 ? AssignedCurves.FirstOrDefault() : null );
                if( curve == null ) continue;
                var added = keys.Select( k => new AvfxCurveKey( curve, (k.Item1, k.Item2 with { X = k.Item2.X + shift }) ) ).ToList();
                Insert( commands, curve, added );
                made.AddRange( added.Select( k => (curve, k) ) );
            }
            if( made.Count == 0 ) return;
            Run( commands );
            Selected.Clear();
            Selected.AddRange( made );
        }

        private static void Insert( List<ICommand> commands, AvfxCurveData curve, List<AvfxCurveKey> keys ) {
            if( !curve.IsAssigned() ) commands.Add( new Assign.AvfxAssignCommand( curve, true, recurse: true ) );
            var times = keys.Select( k => k.Time.Value ).ToHashSet();
            commands.Add( new ListSetCommand<AvfxCurveKey>( curve.Keys, curve.Keys.Where( k => !times.Contains( k.Time.Value ) ).Concat( keys ).OrderBy( k => k.Time.Value ).ToList() ) );
        }

        // ===== Adding =====

        /// <summary>What these curves belong to, "Position" or "Scale".</summary>
        public string Owner = "";
        private int NewFrame, LastFrame = -1, Gap = 10;
        private Vector3 NewValue;
        private bool Again;

        private float ValueAt( AvfxCurveData curve, int frame ) => ( float )curve.ToDegrees( Standalone.Preview.CurveEval.Eval( curve, frame, Owner.Contains( "Scale" ) ? 1 : 0 ) );

        /// <summary>A key at one frame on every curve that is on: with these values, or where the curves are now.</summary>
        private void AddKeys( int frame, Vector3? values ) {
            var commands = new List<ICommand>();
            var made = new List<(AvfxCurveData, AvfxCurveKey)>();
            foreach( var curve in AssignedCurves.ToList() ) {
                var value = ( float )curve.ToRadians( values is { } v ? v[Math.Min( 2, Curves.IndexOf( curve ) )] : ValueAt( curve, frame ) );
                var type = curve.Keys.LastOrDefault( k => k.Time.Value <= frame )?.Type.Value ?? KeyType.Linear;
                var key = new AvfxCurveKey( curve, type, Math.Min( frame, short.MaxValue ), 1, 1, value );
                Insert( commands, curve, [key] );
                made.Add( (curve, key) );
            }
            Run( commands );
            Selected.Clear();
            Selected.AddRange( made );
            Keep = [.. made];
        }

        /// <summary>The curve a new point was put closest to.</summary>
        private AvfxCurveData NearestCurve( ImPlotPoint point ) => AssignedCurves.Where( c => c.Keys.Count > 0 ).MinBy( c => Math.Abs( ValueAt( c, ( int )Math.Max( 0, Math.Round( point.X ) ) ) - point.Y ) );

        /// <summary>Frame, X, Y, Z, Enter: the next frame is ready to type.</summary>
        private void DrawNewKeys() {
            var width = 78 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            var enter = false;
            void Done() => enter |= ImGui.IsItemDeactivated() && ( ImGui.IsKeyPressed( ImGuiKey.Enter, false ) || ImGui.IsKeyPressed( ImGuiKey.KeypadEnter, false ) );
            if( LastFrame != NewFrame ) {
                LastFrame = NewFrame;
                for( var i = 0; i < Math.Min( 3, Curves.Count ); i++ ) NewValue[i] = ValueAt( Curves[i], NewFrame );
            }
            if( Again ) ImGui.SetKeyboardFocusHere();
            Again = false;
            ImGui.SetNextItemWidth( width );
            ImGui.InputInt( "##frame", ref NewFrame, 0, 0 );
            NewFrame = Math.Clamp( NewFrame, 0, short.MaxValue );
            Done();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "帧。Tab 到下一格，回车加帧¦Frame. Tab to the next box, Enter adds the keys" );
            for( var i = 0; i < Math.Min( 3, Curves.Count ); i++ ) {
                if( !Curves[i].IsAssigned() ) continue;
                var value = NewValue[i];
                ImGui.SameLine();
                ImGui.SetNextItemWidth( width );
                if( ImGui.InputFloat( $"##value{i}", ref value, 0f, 0f, Curves.Count > 1 ? ( Curves[i].Name.Length < 2 || Curves[i].Name[^2] == ' ' ? Curves[i].Name[^1..] : UiText.Text( Curves[i].Name ) ) + " %.3f" : "%.3f" ) ) NewValue[i] = value;
                Done();
            }
            ImGui.SameLine();
            if( Gui.Button( "加帧¦Add keys" ) || enter ) {
                AddKeys( NewFrame, NewValue );
                if( Curves.SelectMany( c => c.Keys ).Select( k => k.Time.Value ).Distinct().OrderDescending().ToList() is [var a, var b, ..] && a == NewFrame ) Gap = a - b;
                NewFrame = LastFrame = Math.Min( NewFrame + Gap, short.MaxValue ); // the values stay, ready to change
                Again = enter;
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "所有开着的轴一起加。也可以把鼠标放在图上按 I¦On every axis that is on. Or press I over the graph" );
            if( Curves.Count > 1 && Curves.Any( c => !c.IsAssigned() ) ) {
                ImGui.SameLine();
                if( Gui.Button( "开启 XYZ¦All axes" ) ) {
                    var commands = new List<ICommand>();
                    foreach( var curve in Curves.Where( c => !c.IsAssigned() ).ToList() ) Insert( commands, curve, [new AvfxCurveKey( curve, KeyType.Linear, 0, 1, 1, Owner.Contains( "Scale" ) ? 1 : 0 )] );
                    Run( commands );
                    LastFrame = -1;
                }
            }
        }

        // ===== Zooming =====

        private int KeyCount;
        private (double Left, double Right, double Low, double High)? NextView;

        /// <summary>The wheel zooms both axes; with Ctrl only time, with Shift only values. Ctrl + middle drag does both at their own pace.</summary>
        private void StandaloneView() {
            // A whole movement was put in or taken away elsewhere.
            var count = AllKeys.Count();
            if( Math.Abs( count - KeyCount ) > 2 ) ImPlot.SetNextAxesToFit();
            KeyCount = count;
            var io = ImGui.GetIO();
            ImPlot.GetInputMap().ZoomRate = io.KeyCtrl || io.KeyShift ? 0 : 0.25f;
            if( NextView is not { } view ) return;
            ImPlot.SetNextAxisLimits( ImAxis.X1, view.Left, view.Right, ImPlotCond.Always );
            if( !IsColor ) ImPlot.SetNextAxisLimits( ImAxis.Y1, view.Low, view.High, ImPlotCond.Always );
            NextView = null;
        }

        private bool Zoom( Vector2 mouse ) {
            var io = ImGui.GetIO();
            if( !IsHovering() || !io.KeyCtrl && !io.KeyShift || !ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows ) ) return false;
            var wheel = io.MouseWheel + io.MouseWheelH; // Shift turns the wheel sideways
            double x = io.KeyCtrl ? Math.Pow( 0.75, wheel ) : 1, y = io.KeyShift ? Math.Pow( 0.75, wheel ) : 1;
            var dragging = io.KeyCtrl && ImGui.IsMouseDragging( ImGuiMouseButton.Middle );
            if( dragging ) (x, y) = (Math.Exp( -io.MouseDelta.X * 0.01 ), Math.Exp( io.MouseDelta.Y * 0.01 ));
            if( x == 1 && y == 1 ) return dragging;
            var view = ImPlot.GetPlotLimits();
            var at = ImPlot.PixelsToPlot( dragging ? ImPlot.GetPlotPos() + ImPlot.GetPlotSize() / 2 : mouse );
            NextView = (at.X + ( view.X.Min - at.X ) * x, at.X + ( view.X.Max - at.X ) * x, at.Y + ( view.Y.Min - at.Y ) * y, at.Y + ( view.Y.Max - at.Y ) * y);
            return dragging;
        }

        // ===== Handles =====

        private (AvfxCurveData Curve, AvfxCurveKey Key, bool Right, Vector3 Before)? Handle;

        /// <summary>Selected keys show how the curve leaves and enters them; dragging an end bends it.</summary>
        private bool Handles( ImDrawListPtr draw, Vector2 mouse ) {
            if( IsColor || Selected.Count > 60 ) return false;
            if( Handle is { } held ) {
                var (curve, key, right, before) = held;
                var at = ImPlot.PixelsToPlot( mouse );
                var away = right ? Math.Max( 0.2, at.X - key.Time.Value ) : Math.Min( -0.2, at.X - key.Time.Value );
                key.Data.Value = CurveShapes.WithSlope( curve.Keys, curve.Keys.IndexOf( key ), ( float )( ( curve.ToRadians( at.Y ) - key.Data.Value.Z ) / away ) );
                if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) {
                    Handle = null;
                    Run( [new ParsedSimpleCommand<Vector3>( key.Data, before, key.Data.Value )] );
                }
                Keep = [.. Selected];
            }
            draw.PushClipRect( ImPlot.GetPlotPos(), ImPlot.GetPlotPos() + ImPlot.GetPlotSize(), true );
            foreach( var (curve, key) in Selected ) {
                var i = curve.Keys.IndexOf( key );
                foreach( var side in new[] { -1, 1 } ) {
                    if( i < 0 || i + side < 0 || i + side >= curve.Keys.Count || curve.Keys[side > 0 ? i + 1 : i].Type.Value != KeyType.Spline ) continue;
                    var reach = ( curve.Keys[i + side].Time.Value - key.Time.Value ) / 3d;
                    var end = ImPlot.PlotToPixels( new ImPlotPoint { X = key.Time.Value + reach, Y = curve.ToDegrees( key.Data.Value.Z + CurveShapes.Slope( curve.Keys, i ) * reach ) } );
                    draw.AddLine( ImPlot.PlotToPixels( key.Point ), end, 0xA0FFFFFF );
                    var near = Vector2.Distance( end, mouse ) < 9;
                    draw.AddCircleFilled( end, near ? 5.5f : 4, 0xFF9CD4FF );
                    if( near && Handle == null && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && !ImGui.GetIO().KeyCtrl ) {
                        Handle = (curve, key, side > 0, key.Data.Value);
                        Keep = [.. Selected];
                    }
                }
            }
            draw.PopClipRect();
            return Handle != null;
        }

        // ===== Tools =====

        private static readonly Orbit Circle = new();
        private static Wave Form;
        private static int WaveAxis, WaveFrames = 60;
        private static float WaveMiddle, WaveHeight = 1, WavePhase, WaveLimit = 5;

        private static int? Playhead => Standalone.Playback.Host?.AgeOf( Standalone.Playback.Drawing ) is { } age ? ( int )age : null;

        /// <summary>Where the preview is, in the time of what the curve belongs to.</summary>
        private static void DrawPlayhead() {
            if( Playhead is not { } frame ) return;
            var draw = ImPlot.GetPlotDrawList();
            var (from, size) = (ImPlot.GetPlotPos(), ImPlot.GetPlotSize());
            var x = ImPlot.PlotToPixels( new ImPlotPoint { X = frame, Y = 0 } ).X;
            if( x < from.X || x > from.X + size.X ) return;
            draw.AddLine( new Vector2( x, from.Y ), new Vector2( x, from.Y + size.Y ), 0xFF5050FF, 2 );
            draw.AddTriangleFilled( new Vector2( x - 6, from.Y ), new Vector2( x + 6, from.Y ), new Vector2( x, from.Y + 9 ), 0xFF5050FF );
        }

        private void StandaloneTools() {
            Standalone.Playback.DrawBar();
            if( IsColor ) return;
            using var id = global::Dalamud.Interface.Utility.Raii.ImRaii.PushId( "Shapes" );
            if( Curves.Count == 3 && ConnectType is AvfxEnum<AxisConnect3> && Curves[0].Type == CurveType.Base ) {
                if( Gui.Button( "圆周运动…¦Circle…" ) ) Gui.OpenPopup( "##circle" );
                ImGui.SameLine();
            }
            if( Gui.Button( "波形…¦Wave…" ) ) {
                WaveAxis = Math.Min( WaveAxis, Curves.Count - 1 );
                Gui.OpenPopup( "##wave" );
            }
            foreach( var (name, help, action) in new (string, string, Action)[] {
                ("平滑¦Smooth", "贝塞尔曲线：选中关键帧后拖动手柄改弧度¦Bezier: select a key and drag its handles", () => Shape( KeyType.Spline, null )),
                ("缓动¦Ease", "在关键帧处慢下来¦Slows down at the keys", () => Shape( KeyType.Spline, 0 )),
                ("直线¦Linear", "匀速变化¦At an even pace", () => Shape( KeyType.Linear, null )),
                ("阶梯¦Step", "到下一帧才跳变¦Jumps at the next key", () => Shape( KeyType.Step, null )),
                ("左右翻转¦Reverse", "倒过来播放¦Plays backwards", () => Flip( true )),
                ("上下翻转¦Invert", "以中间为轴翻转数值¦Turns values upside down", () => Flip( false )),
                ("循环¦Loop", "播完从头重复¦Repeats after its last key", () => Run( [.. AssignedCurves.Select( c => new ParsedSimpleCommand<CurveBehavior>( c.PostBehavior.Parsed, CurveBehavior.Repeat ) )] )),
            } ) {
                ImGui.SameLine();
                if( ImGui.GetContentRegionAvail().X < Gui.CalcTextSize( name ).X + 16 ) ImGui.NewLine();
                if( Gui.Button( name ) ) action();
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( help );
            }
            DrawOffset();
            DrawNewKeys();
            if( ImGui.BeginPopup( "##circle" ) ) {
                if( ShapePanel.DrawOrbit( Circle, () => new Vector3( CurveShapes.Middle( Curves[0] ), CurveShapes.Middle( Curves[1] ), CurveShapes.Middle( Curves[2] ) ) ) ) {
                    Run( CurveShapes.Apply( Circle, Curves[0], Curves[1], Curves[2], ( AvfxEnum<AxisConnect3> )ConnectType ) );
                    DrawOnce = false;
                }
                ImGui.EndPopup();
            }
            if( ImGui.BeginPopup( "##wave" ) ) {
                if( ShapePanel.DrawWave( ref Form, [.. Curves.Select( c => c.Name )], ref WaveAxis, ref WaveMiddle, ref WaveHeight, ref WaveFrames, ref WavePhase, ref WaveLimit ) ) {
                    Run( CurveShapes.Apply( Form, Curves[WaveAxis], WaveMiddle, WaveHeight, WaveFrames, WavePhase, WaveLimit ) );
                    DrawOnce = false;
                }
                ImGui.EndPopup();
            }
        }

        private int Shift;
        private AvfxCurveKey Shifted; // a key of the last preview, to know whether it is still there

        /// <summary>Spine's offset: the keys go round inside the loop, and the curve keeps its form.</summary>
        private void DrawOffset() {
            ImGui.SameLine();
            if( ImGui.GetContentRegionAvail().X < Gui.CalcTextSize( "偏移…¦Offset…" ).X + 16 ) ImGui.NewLine();
            if( Gui.Button( "偏移…¦Offset…" ) || OpenOffset ) {
                (Shift, Shifted, OpenOffset) = (0, null, false);
                Turning = [.. ( Selected.Count > 0 ? Selected.Select( s => s.Item1 ).Distinct() : AssignedCurves ).Where( c => c.Keys.Count > 1 )];
                Gui.OpenPopup( "##offset" );
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "在循环里整体前后移动关键帧，移出末尾的回到开头（O）¦Moves the keys round inside the loop (O)" );
            if( !ImGui.BeginPopup( "##offset" ) ) return;
            var curves = Turning.Where( c => c.IsAssigned() && c.Keys.Count > 1 ).ToList();
            if( curves.Count == 0 ) Gui.TextDisabled( "曲线至少要有两个关键帧¦The curve needs two keys" );
            else {
                // A looping curve turns in its own loop, the others within what they cover together.
                int first = curves.Min( c => c.Keys[0].Time.Value ), last = curves.Max( c => c.Keys[^1].Time.Value );
                var shift = Shift;
                ImGui.SetNextItemWidth( 260 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale );
                if( ImGui.SliderInt( Gui.Label( "帧¦frames" ), ref shift, first - last, last - first ) && shift != Shift ) {
                    // Always from the curve as it was, so it stays one undo step and loses nothing.
                    if( Shifted != null && AllKeys.Any( k => k.Item2 == Shifted ) ) CommandManager.Undo();
                    (Shift, Shifted) = (shift, null);
                    var commands = curves.SelectMany( c => CurveShapes.Loops( c ) ? CurveShapes.Offset( c, shift, c.Keys[0].Time.Value, c.Keys[^1].Time.Value ) : CurveShapes.Offset( c, shift, first, last ) ).ToList();
                    if( commands.Count > 0 ) {
                        Run( commands );
                        Shifted = curves.Select( c => c.Keys.FirstOrDefault() ).FirstOrDefault( k => k != null );
                        Selected.Clear();
                    }
                }
                Gui.TextDisabled( "拖动时实时预览，点别处结束。先选中关键帧，就只移动那条曲线¦Click elsewhere when done. With keys selected, only their curves move" );
            }
            ImGui.EndPopup();
        }

        private bool OpenOffset;
        private List<AvfxCurveData> Turning = [];

        /// <summary>The selected keys, or all when none are.</summary>
        private List<(AvfxCurveData Curve, AvfxCurveKey Key)> Chosen => [.. Selected.Count > 0 ? Selected : AllKeys];

        private void Shape( KeyType type, float? slope ) {
            var commands = new List<ICommand>();
            foreach( var (curve, key) in Chosen ) {
                var i = curve.Keys.IndexOf( key );
                commands.Add( new ParsedSimpleCommand<KeyType>( key.Type, type ) );
                // A key's type is about the way to it; a lone key's handles need the way from it too.
                if( type == KeyType.Spline && i + 1 < curve.Keys.Count ) commands.Add( new ParsedSimpleCommand<KeyType>( curve.Keys[i + 1].Type, type ) );
                if( type == KeyType.Spline ) commands.Add( new ParsedSimpleCommand<Vector3>( key.Data, slope == 0 ? key.Data.Value with { X = 0, Y = 0 } : key.Data.Value with { X = 1, Y = 1 } ) );
            }
            Run( commands );
        }

        private void Flip( bool time ) {
            var commands = new List<ICommand>();
            foreach( var group in Chosen.GroupBy( c => c.Curve ) ) {
                var keys = group.Select( g => g.Key ).ToList();
                if( time ) {
                    int first = keys.Min( k => k.Time.Value ), last = keys.Max( k => k.Time.Value );
                    var types = keys.Select( k => k.Type.Value ).ToList();
                    for( var i = 0; i < keys.Count; i++ ) {
                        commands.Add( new ParsedSimpleCommand<int>( keys[i].Time, first + last - keys[i].Time.Value ) );
                        commands.Add( new ParsedSimpleCommand<KeyType>( keys[i].Type, types[Math.Min( i + 1, keys.Count - 1 )] ) ); // the way to a key was the way from it
                        commands.Add( new ParsedSimpleCommand<Vector3>( keys[i].Data, keys[i].Data.Value with { X = keys[i].Data.Value.Y, Y = keys[i].Data.Value.X } ) );
                    }
                    group.Key.Sort( commands );
                }
                else {
                    var sum = keys.Min( k => k.Data.Value.Z ) + keys.Max( k => k.Data.Value.Z );
                    foreach( var key in keys ) commands.Add( new ParsedSimpleCommand<Vector3>( key.Data, key.Data.Value with { Z = sum - key.Data.Value.Z } ) );
                }
            }
            Run( commands );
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
            draw.AddText( ImPlot.GetPlotPos() + new Vector2( 110, 6 ), 0xFFFFFFFF, Standalone.Gui.T( Moving == 'G' ? "移动¦Move" : "缩放¦Scale" ) + ( OnlyAxis == default ? "" : $" {OnlyAxis}" ) + Standalone.Gui.T( "   左键/回车确认，右键/Esc 取消¦   left click or Enter confirms, right click or Esc cancels" ) );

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
