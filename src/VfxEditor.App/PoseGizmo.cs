using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Turns, moves and sizes the chosen bones in the preview with handles, as Blender's pose mode does: rings to turn about
/// an axis (or the outer ring about the view), arrows to move along one (or the middle to move in the view), boxes to
/// size. Axes are the bone's own, its parent's or the world's. Moving the end of a chain with IK on bends the chain.
/// As in Blender, R/G/S over the preview start turning, moving or sizing with the mouse alone; X/Y/Z then lock an
/// axis (again to free it), typed numbers give the exact amount, a click or Enter keeps it, Esc or right click cancels.
/// </summary>
internal sealed class PoseGizmo {
    public enum Tool { Rotate, Move, Scale }
    public enum Space { Local, Parent, World }

    public Tool Mode = Tool.Rotate;
    public Space Frame = Space.Local;
    public bool Dragging => Drag != null;
    /// <summary>The mouse is over a handle (clicks are the gizmo's).</summary>
    public bool Over => Hovered >= 0 || Drag != null || HoldRelease;

    /// <summary>Starts turning, moving or sizing with the mouse alone (no handle to hold), on the next frame drawn.</summary>
    /// <param name="release">Started by dragging a controller: letting go ends it (as a drag does), not a click.</param>
    public void StartModal( Tool tool, bool release = false ) {
        Mode = tool;
        PendingModal = true;
        PendingRelease = release;
    }

    private bool PendingModal, PendingRelease, HoldRelease;

    /// <summary>How changes are made: the frame, keying, what else follows, and IK.</summary>
    public sealed record Context( int Frame, bool Key, PoseTools.Side Side, bool Ik, int IkDepth, int IkIterations, Action Changed );

    private sealed record Start( int Index, string Name, Quaternion Model, Vector3 ModelAt, Quaternion Parent, Vector3 ParentAt, BoneTransform Base, BoneTransform Drawn, PoseLayer.Change Change );

    private sealed class DragState {
        public int Handle;
        public Vector2 Mouse;
        public float LastAngle, Angle;
        public Vector3 Axis;
        public List<Start> Bones = [];
        public BoneTransform[] Locals = [];
        public Dictionary<int, (BoneTransform Base, BoneTransform Drawn, PoseLayer.Change Change)> Chain = [];
        public string Readout = "";
        /// <summary>Started by a key: ends with a click or Enter rather than letting go.</summary>
        public bool Modal;
        /// <summary>Started by dragging a controller: ends when the button is let go.</summary>
        public bool Release;
        public string Typed = "";
    }

    private DragState? Drag;
    private int Hovered = -1;

    private static readonly uint[] Colours = [0xFF4646E8, 0xFF46D046, 0xFFE8803A];
    private const uint Bright = 0xFF40F0FF;

    private static Quaternion RotationOf( Matrix4x4 m ) {
        Matrix4x4.Decompose( m, out _, out var r, out _ );
        return Quaternion.Normalize( r );
    }

    private static float Wrap( float a ) => a > MathF.PI ? a - MathF.Tau : a < -MathF.PI ? a + MathF.Tau : a;

    private static float SegmentDistance( Vector2 p, Vector2 a, Vector2 b ) {
        var ab = b - a;
        var t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp( Vector2.Dot( p - a, ab ) / ab.LengthSquared(), 0, 1 );
        return Vector2.Distance( p, a + ab * t );
    }

    /// <summary>Draws the handles on the first bone and takes the mouse when one is used. Returns true while it does.</summary>
    public bool Draw( ImDrawListPtr draw, PreviewWindow preview, ActorRig caster, HavokSkeleton skeleton, IReadOnlyList<string> bones, bool hovered, Context context ) {
        Hovered = -1;
        if( HoldRelease && !ImGui.IsMouseDown( ImGuiMouseButton.Left ) && !ImGui.IsMouseDown( ImGuiMouseButton.Right ) ) HoldRelease = false;
        if( bones.Count == 0 || caster.Pose is not { } pose || pose.Length < skeleton.Count ) { Drag = null; return false; }
        var index = skeleton.IndexOf( bones[0] );
        if( index < 0 ) { Drag = null; return false; }
        var actor = Matrix4x4.CreateFromQuaternion( caster.Rotation ) * Matrix4x4.CreateTranslation( caster.Position );
        var centre = ( pose[index] * actor ).Translation;
        if( preview.ScreenOf( centre ) is not { } middle ) return false;
        var camera = preview.CameraPosition;
        Matrix4x4.Invert( preview.CameraView, out var view );
        Vector3 right = Vector3.Normalize( new Vector3( view.M11, view.M12, view.M13 ) ), up = Vector3.Normalize( new Vector3( view.M21, view.M22, view.M23 ) );
        var pixelsPerMetre = preview.ScreenOf( centre + right * 0.1f ) is { } side ? Vector2.Distance( side, middle ) / 0.1f : 500;
        if( pixelsPerMetre < 1 ) return false;
        var scale = ImGuiHelpers.GlobalScale;
        var radius = 72 * scale;
        var reach = radius / pixelsPerMetre;
        var parent = skeleton.Parents[index];
        var turn = Frame switch {
            Space.Local => caster.Rotation * RotationOf( pose[index] ),
            Space.Parent => caster.Rotation * ( parent < 0 ? Quaternion.Identity : RotationOf( pose[parent] ) ),
            _ => Quaternion.Identity,
        };
        if( Mode == Tool.Scale ) turn = caster.Rotation * RotationOf( pose[index] ); // sizes are along the bone's own axes
        var axes = new[] { Vector3.Transform( Vector3.UnitX, turn ), Vector3.Transform( Vector3.UnitY, turn ), Vector3.Transform( Vector3.UnitZ, turn ) };
        var toCamera = Vector3.Normalize( camera - centre );
        var mouse = ImGui.GetMousePos();

        // ===== Which handle is under the mouse =====
        var rings = new List<(Vector2 At, bool Front)>[3];
        if( Mode == Tool.Rotate ) {
            for( var k = 0; k < 3; k++ ) {
                rings[k] = [];
                var n = axes[k];
                var u = Vector3.Normalize( Vector3.Cross( n, MathF.Abs( n.Y ) < 0.9f ? Vector3.UnitY : Vector3.UnitX ) );
                var v = Vector3.Cross( n, u );
                for( var s = 0; s <= 64; s++ ) {
                    var a = s / 64f * MathF.Tau;
                    var p = u * MathF.Cos( a ) + v * MathF.Sin( a );
                    if( preview.ScreenOf( centre + p * reach ) is { } at ) rings[k].Add( (at, Vector3.Dot( p, toCamera ) >= -0.05f) );
                }
            }
        }
        Vector2 Tip( int k ) => preview.ScreenOf( centre + axes[k] * reach ) ?? middle;
        if( PendingModal ) {
            PendingModal = false;
            if( Drag == null ) {
                Begin( skeleton, pose, bones, context, 3, mouse, middle, toCamera );
                if( Drag != null ) (Drag.Modal, Drag.Release) = (true, PendingRelease);
            }
        }
        if( Drag == null && hovered && !HoldRelease ) {
            var best = 7 * scale;
            if( Mode == Tool.Rotate ) {
                for( var k = 0; k < 3; k++ )
                    for( var s = 1; s < rings[k].Count; s++ ) {
                        if( !rings[k][s].Front ) continue;
                        var d = SegmentDistance( mouse, rings[k][s - 1].At, rings[k][s].At );
                        if( d < best ) (best, Hovered) = (d, k);
                    }
                var outer = MathF.Abs( Vector2.Distance( mouse, middle ) - radius * 1.18f );
                if( outer < best ) (best, Hovered) = (outer, 3);
            }
            else {
                for( var k = 0; k < 3; k++ ) {
                    var d = SegmentDistance( mouse, middle + ( Tip( k ) - middle ) * 0.2f, Tip( k ) );
                    if( d < best ) (best, Hovered) = (d, k);
                }
                if( Vector2.Distance( mouse, middle ) < 10 * scale ) Hovered = 3;
            }
            if( Hovered >= 0 && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) Begin( skeleton, pose, bones, context, Hovered, mouse, middle, Hovered < 3 ? axes[Hovered] : toCamera );
        }

        // ===== Dragging =====
        if( Drag is { } drag ) {
            var cancel = ImGui.IsKeyPressed( ImGuiKey.Escape, false ) || drag.Modal && ImGui.IsMouseClicked( ImGuiMouseButton.Right );
            var enter = ImGui.IsKeyPressed( ImGuiKey.Enter, false ) || ImGui.IsKeyPressed( ImGuiKey.KeypadEnter, false );
            var done = enter || ( drag.Modal && !drag.Release ? ImGui.IsMouseClicked( ImGuiMouseButton.Left ) : !ImGui.IsMouseDown( ImGuiMouseButton.Left ) );
            if( cancel ) {
                PoseLayer.Revert();
                context.Changed();
                Drag = null;
                HoldRelease = true;
            }
            else if( done ) {
                Drag = null;
                HoldRelease = drag.Modal || enter;
            }
            else {
                // X, Y, Z lock an axis (the same again frees it); numbers give the amount
                var io = ImGui.GetIO();
                foreach( var (key, k) in new[] { (ImGuiKey.X, 0), (ImGuiKey.Y, 1), (ImGuiKey.Z, 2) } ) if( !io.KeyCtrl && ImGui.IsKeyPressed( key, false ) ) {
                    if( drag.Handle == k ) (drag.Handle, drag.Axis) = (3, toCamera);
                    else (drag.Handle, drag.Axis) = (k, Vector3.Normalize( axes[k] ));
                }
                for( var i = 0; i < 10; i++ ) if( ImGui.IsKeyPressed( ImGuiKey.Key0 + i, false ) || ImGui.IsKeyPressed( ImGuiKey.Keypad0 + i, false ) ) drag.Typed += i;
                if( ( ImGui.IsKeyPressed( ImGuiKey.Period, false ) || ImGui.IsKeyPressed( ImGuiKey.KeypadDecimal, false ) ) && !drag.Typed.Contains( '.' ) ) drag.Typed += '.';
                if( ImGui.IsKeyPressed( ImGuiKey.Minus, false ) || ImGui.IsKeyPressed( ImGuiKey.KeypadSubtract, false ) ) drag.Typed = drag.Typed.StartsWith( '-' ) ? drag.Typed[1..] : "-" + drag.Typed;
                if( ImGui.IsKeyPressed( ImGuiKey.Backspace ) && drag.Typed.Length > 0 ) drag.Typed = drag.Typed[..^1];
                float? typed = float.TryParse( drag.Typed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number ) ? number : null;
                var lockName = drag.Handle < 3 ? $"{"XYZ"[drag.Handle]}  " : "";
                var typing = drag.Typed.Length > 0 ? $"[{drag.Typed}]  " : "";

                var casterInverse = Quaternion.Inverse( caster.Rotation );
                var snap = ImGui.GetIO().KeyCtrl;
                if( Mode == Tool.Rotate ) {
                    var angle = MathF.Atan2( mouse.Y - middle.Y, mouse.X - middle.X );
                    drag.Angle += Wrap( angle - drag.LastAngle );
                    drag.LastAngle = angle;
                    var sign = Vector3.Dot( drag.Axis, toCamera ) >= 0 ? -1 : 1; // the screen's y goes down
                    var theta = sign * drag.Angle;
                    if( snap ) theta = MathF.Round( theta / ( MathF.PI / 36 ) ) * ( MathF.PI / 36 );
                    if( typed is { } degrees ) theta = degrees * MathF.PI / 180;
                    drag.Readout = $"{lockName}{typing}{theta * 180 / MathF.PI:+0.0;-0.0}°";
                    var world = Quaternion.CreateFromAxisAngle( drag.Axis, theta );
                    var model = casterInverse * world * caster.Rotation;
                    foreach( var b in drag.Bones ) {
                        var local = Quaternion.Normalize( Quaternion.Inverse( b.Parent ) * model * b.Model );
                        Write( skeleton, b.Name, PoseTools.ChangeFor( b.Base, local, b.Drawn.Translation, b.Change.Size ), context, PoseLayer.TurnKey );
                    }
                }
                else if( Mode == Tool.Move ) {
                    var moved = mouse - drag.Mouse;
                    Vector3 world;
                    if( drag.Handle < 3 ) {
                        var screenAxis = Tip( drag.Handle ) - middle;
                        var length = screenAxis.Length();
                        var along = length < 1 ? 0 : Vector2.Dot( moved, screenAxis / length ) * reach / length;
                        if( snap ) along = MathF.Round( along / 0.01f ) * 0.01f;
                        if( typed is { } metres ) along = metres;
                        world = drag.Axis * along;
                    }
                    else world = ( right * moved.X - up * moved.Y ) / pixelsPerMetre;
                    var delta = Vector3.Transform( world, casterInverse );
                    drag.Readout = drag.Handle == 3 && typed != null ? Gui.T( "输入数值前先按 X/Y/Z 选轴¦Press X/Y/Z before typing" ) : $"{lockName}{typing}{delta.Length() * 100:0.0} cm";
                    var first = drag.Bones[0];
                    if( context.Ik && drag.Chain.Count > 0 ) {
                        var local = ( BoneTransform[] )drag.Locals.Clone();
                        foreach( var joint in PoseTools.ReachFor( skeleton, local, first.Index, first.ModelAt + delta, context.IkDepth, context.IkIterations ) ) {
                            var (jointBase, jointDrawn, jointChange) = drag.Chain[joint];
                            Write( skeleton, skeleton.Names[joint], PoseTools.ChangeFor( jointBase, local[joint].Rotation, jointDrawn.Translation, jointChange.Size ), context, PoseLayer.TurnKey );
                        }
                    }
                    else foreach( var b in drag.Bones ) {
                            var local = Vector3.Transform( b.ModelAt + delta - b.ParentAt, Quaternion.Inverse( b.Parent ) );
                            Write( skeleton, b.Name, PoseTools.ChangeFor( b.Base, b.Drawn.Rotation, local, b.Change.Size ), context, PoseLayer.MoveKey );
                        }
                }
                else {
                    var moved = mouse - drag.Mouse;
                    foreach( var b in drag.Bones ) {
                        var size = b.Change.Size;
                        if( drag.Handle < 3 ) {
                            var screenAxis = Tip( drag.Handle ) - middle;
                            var along = screenAxis.Length() < 1 ? 0 : Vector2.Dot( moved, Vector2.Normalize( screenAxis ) ) / ( 120 * scale );
                            size = drag.Handle switch { 0 => size with { X = size.X + along }, 1 => size with { Y = size.Y + along }, _ => size with { Z = size.Z + along } };
                        }
                        else size += new Vector3( moved.X / ( 120 * scale ) );
                        if( snap ) size = new Vector3( MathF.Round( size.X * 20 ) / 20, MathF.Round( size.Y * 20 ) / 20, MathF.Round( size.Z * 20 ) / 20 );
                        if( typed is { } factor ) {
                            var times = ( Vector3.One + b.Change.Size ) * factor - Vector3.One;
                            size = drag.Handle switch { 0 => b.Change.Size with { X = times.X }, 1 => b.Change.Size with { Y = times.Y }, 2 => b.Change.Size with { Z = times.Z }, _ => times };
                        }
                        drag.Readout = $"{lockName}{typing}×{1 + size.X:0.00} {1 + size.Y:0.00} {1 + size.Z:0.00}";
                        Write( skeleton, b.Name, b.Change with { Size = size }, context, PoseLayer.SizeKey );
                    }
                }
                context.Changed();
            }
        }

        // ===== Drawing =====
        var active = Drag?.Handle ?? Hovered;
        if( Mode == Tool.Rotate ) {
            draw.AddCircle( middle, radius * 1.18f, active == 3 ? Bright : 0xC0FFFFFF, 64, active == 3 ? 2.5f : 1.5f );
            draw.AddCircleFilled( middle, radius, 0x18FFFFFF, 48 );
            for( var k = 0; k < 3; k++ ) {
                var colour = active == k ? Bright : Colours[k];
                for( var s = 1; s < rings[k].Count; s++ ) {
                    var front = rings[k][s].Front && rings[k][s - 1].Front;
                    draw.AddLine( rings[k][s - 1].At, rings[k][s].At, front ? colour : colour & 0x50FFFFFF, front ? ( active == k ? 3.5f : 2.5f ) : 1 );
                }
            }
            if( Drag != null ) {
                draw.AddLine( middle, Drag.Mouse, 0x80FFFFFF, 1 );
                draw.AddLine( middle, mouse, 0xFFFFFFFF, 1.5f );
            }
        }
        else {
            for( var k = 0; k < 3; k++ ) {
                var tip = Tip( k );
                var colour = active == k ? Bright : Colours[k];
                var from = middle + ( tip - middle ) * 0.2f;
                draw.AddLine( from, tip, colour, active == k ? 3.5f : 2.5f );
                var direction = tip - middle;
                if( direction.LengthSquared() < 4 ) continue;
                direction = Vector2.Normalize( direction );
                var across = new Vector2( -direction.Y, direction.X );
                if( Mode == Tool.Move ) draw.AddTriangleFilled( tip + direction * 12 * scale, tip + across * 5 * scale, tip - across * 5 * scale, colour );
                else draw.AddRectFilled( tip - new Vector2( 5 * scale ), tip + new Vector2( 5 * scale ), colour );
            }
            var box = new Vector2( 7 * scale );
            if( Mode == Tool.Move ) draw.AddRect( middle - box, middle + box, active == 3 ? Bright : 0xE0FFFFFF, 2, 0, 2 );
            else draw.AddRectFilled( middle - box, middle + box, active == 3 ? Bright : 0xC0FFFFFF, 2 );
        }
        var caption = Drag != null ? Drag.Readout : Hovered >= 0 ? Gui.T( Hovered == 3
            ? Mode == Tool.Rotate ? "沿视线方向旋转¦Turn about the view" : Mode == Tool.Move ? "在画面平面里移动¦Move in the view" : "等比缩放¦Size evenly"
            : $"{"XYZ"[Hovered]} 轴¦{"XYZ"[Hovered]} axis" ) : "";
        if( caption.Length > 0 ) {
            var at = middle + new Vector2( radius * 1.25f, -radius * 1.1f );
            var size = ImGui.CalcTextSize( caption );
            draw.AddRectFilled( at - new Vector2( 4, 2 ), at + size + new Vector2( 4, 2 ), 0xC0101010, 3 );
            draw.AddText( at, 0xFFFFFFFF, caption );
        }
        return Over;
    }

    private void Begin( HavokSkeleton skeleton, Matrix4x4[] pose, IReadOnlyList<string> bones, Context context, int handle, Vector2 mouse, Vector2 middle, Vector3 axis ) {
        PoseLayer.Remember();
        var drawn = PoseTools.Locals( skeleton, pose );
        var drag = new DragState { Handle = handle, Mouse = mouse, Axis = Vector3.Normalize( axis ), Locals = drawn, LastAngle = MathF.Atan2( mouse.Y - middle.Y, mouse.X - middle.X ) };
        foreach( var name in bones ) {
            var i = skeleton.IndexOf( name );
            if( i < 0 ) continue;
            var parent = skeleton.Parents[i];
            var change = PoseLayer.At( name, context.Frame );
            drag.Bones.Add( new( i, name, RotationOf( pose[i] ), pose[i].Translation, parent < 0 ? Quaternion.Identity : RotationOf( pose[parent] ), parent < 0 ? Vector3.Zero : pose[parent].Translation,
                PoseTools.Base( drawn[i], change ), drawn[i], change ) );
        }
        if( drag.Bones.Count == 0 ) return;
        // The chain IK may bend, with where each joint started
        var depth = 0;
        for( var p = skeleton.Parents[drag.Bones[0].Index]; p >= 0 && depth < context.IkDepth; p = skeleton.Parents[p], depth++ ) {
            var change = PoseLayer.At( skeleton.Names[p], context.Frame );
            drag.Chain[p] = (PoseTools.Base( drawn[p], change ), drawn[p], change);
        }
        Drag = drag;
    }

    /// <summary>Sets a bone's change, and the other side's too when mirroring.</summary>
    private static void Write( HavokSkeleton skeleton, string bone, PoseLayer.Change change, Context context, int channel ) {
        PoseLayer.Set( bone, context.Frame, change, context.Key, channel );
        if( context.Side == PoseTools.Side.None ) return;
        var other = PoseTools.MirrorBone( bone );
        if( other != bone && skeleton.IndexOf( other ) >= 0 ) PoseLayer.Set( other, context.Frame, PoseTools.OtherSide( context.Side, bone, change ), context.Key, channel );
    }
}
