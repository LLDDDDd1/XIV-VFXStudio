using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// IK chains that stay on: a card to add hands and feet, pin them, blend IK and FK and set the bend; in the preview an
/// orange diamond for each target and a purple dot for each pole, dragged in the view.
/// </summary>
internal sealed partial class PoseWindow {
    private sealed record IkHold( string Track, bool Pole, Vector2 Mouse, Vector3 From );
    private IkHold? IkDrag;
    private string? IkHovered;
    private bool IkHoveredPole;

    private static readonly Vector4 IkColour = new( 0.95f, 0.55f, 0.20f, 1 );

    /// <summary>Where a chain's end is drawn now, in model space.</summary>
    private Vector3? EndNow( PoseIk.Chain chain ) =>
        preview.Caster is { Skeleton: { } sk, Pose: { } pose } && sk.IndexOf( chain.End ) is >= 0 and var i && i < pose.Length ? pose[i].Translation : null;

    private void SetChain( string track, PoseLayer.Change change, int channel ) {
        PoseLayer.Set( track, Frame, change, true, channel );
        // The other side's chain follows when it is there too
        var other = PoseTools.MirrorBone( track );
        if( Follow != PoseTools.Side.None && other != track && PoseLayer.Bones.ContainsKey( other ) ) PoseLayer.Set( other, Frame, PoseTools.MirrorChange( track, change ), true, channel );
        Changed();
    }

    private void IkChains() {
        var s = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        Modern.Title( "常驻 IK¦IK that stays on", 1.1f );
        Modern.Hint( "手或脚始终去够一个目标：可以钉住脚、让手扶在某处，身体怎么动它都不离开¦A hand or foot always reaches a target: pin a foot or rest a hand, and it stays however the body moves" );
        foreach( var chain in PoseIk.Chains ) {
            var track = PoseIk.Track( chain );
            var on = PoseLayer.Bones.ContainsKey( track );
            if( Modern.Primary( chain.Leg ? FontAwesomeIcon.ShoePrints : FontAwesomeIcon.HandPaper, chain.Name, on ? Modern.Green : Modern.Grey ) ) {
                PoseLayer.Remember();
                if( on ) PoseLayer.Clear( track );
                else if( EndNow( chain ) is { } at ) PoseLayer.Set( track, Frame, default, at, true, null, PoseLayer.MoveKey );
                Changed();
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( on ? "点击去掉这条 IK 链¦Click to take this IK chain off" : "点击加上 IK：目标先放在现在的位置¦Click to add IK, its target where the limb is now" );
            if( chain != PoseIk.Chains[^1] ) Modern.Flow();
        }
        foreach( var track in PoseIk.Tracks.ToList() ) {
            if( PoseIk.Of( track ) is not { } chain ) continue;
            var (target, pole, weight) = PoseIk.At( track, Frame );
            ImGui.PushID( track );
            Modern.Card( "ik", () => {
                Modern.Chip( PoseIk.Label( track ), IkColour, chain.Leg ? FontAwesomeIcon.ShoePrints : FontAwesomeIcon.HandPaper );
                ImGui.SameLine();
                Modern.Chip( pole == null ? "膝肘朝向：自动¦Bend: automatic" : "膝肘朝向：手动¦Bend: set", pole == null ? Modern.Grey : Modern.Purple, FontAwesomeIcon.Compass );
                if( pole != null ) {
                    ImGui.SameLine();
                    if( ImGui.SmallButton( Gui.T( "改回自动¦Automatic" ) ) ) { PoseLayer.Remember(); PoseLayer.RemoveChannels( PoseLayer.Bones[track].Select( k => (track, k.Frame, PoseLayer.SizeKey) ) ); Changed(); }
                }
                // IK and FK: how much the chain reaches (keyed)
                ImGui.SetNextItemWidth( Math.Min( 200 * s, ImGui.GetContentRegionAvail().X - 70 * s ) );
                var percent = weight * 100;
                if( Gui.SliderFloat( "IK ⇄ FK", ref percent, 0, 100, "IK %.0f%%" ) ) {
                    if( !IkWeighting ) PoseLayer.Remember();
                    IkWeighting = true;
                    SetChain( track, new( new Vector3( percent / 100, 0, 0 ), target ?? default, pole ?? default ), PoseLayer.TurnKey );
                }
                if( !ImGui.IsItemActive() ) IkWeighting = false;
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "100%：完全用 IK（去够目标）；0%：完全用原来的动作（FK）。在不同帧设不同的值，就能在 IK 和 FK 之间过渡¦100%: all IK (reaches the target); 0%: all the pose as it was (FK). Key different values to blend between them" );
                if( Modern.Primary( FontAwesomeIcon.Thumbtack, "钉在这里¦Pin here", IkColour ) && EndNow( chain ) is { } here ) {
                    // From this frame on the target holds still (a planted foot) until the next key
                    PoseLayer.Remember();
                    SetChain( track, new( new Vector3( 1, 0, 0 ), here, pole ?? default ), PoseLayer.MoveKey | PoseLayer.TurnKey );
                    PoseLayer.SetEase( [(track, Frame)], PoseLayer.Hold );
                    Changed();
                    Say( $"第 {Frame} 帧起钉住 {chain.Name.Split( '¦' )[0]}¦{chain.Name.Split( '¦' )[^1]} pinned from frame {Frame}" );
                }
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把目标放在手/脚现在的位置并从这一帧起保持不动，直到下一个关键帧（脚踩地、手扶墙）¦Puts the target where the hand or foot is now and holds it from this frame to the next key (a foot on the ground, a hand on a wall)" );
                Modern.Flow( "从这一帧起跟随动画¦Follow the animation from here", true );
                if( Modern.Secondary( FontAwesomeIcon.Running, "从这一帧起跟随动画¦Follow the animation from here" ) ) {
                    PoseLayer.Remember();
                    SetChain( track, new( Vector3.Zero, target ?? default, pole ?? default ), PoseLayer.TurnKey );
                }
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "在这一帧把 IK 设为 0%，手脚回到原动作的位置（和前面的关键帧之间平滑过渡）¦Keys IK at 0% here, so the limb goes back to the animation (easing from the key before)" );
                Modern.Flow( 32 * s );
                if( Modern.Icon( FontAwesomeIcon.Trash, "去掉这条 IK 链¦Take this chain off", "remove", Modern.Red ) ) { PoseLayer.Remember(); PoseLayer.Clear( track ); Changed(); }
            }, edge: IkColour );
            ImGui.PopID();
        }
        if( PoseIk.Tracks.Any() ) Modern.Hint( "预览里拖橙色菱形移动目标，拖紫色圆点改变膝盖或手肘朝向¦In the preview drag an orange diamond to move a target, a purple dot to turn the knee or elbow" );
    }

    private bool IkWeighting;

    /// <summary>The chains' targets and poles over the preview; true while one is held or under the mouse.</summary>
    private bool IkHandles( ImDrawListPtr draw, ActorRig caster, Standalone.Core.HavokSkeleton skeleton, bool hovered ) {
        var s = ImGuiHelpers.GlobalScale;
        var mouse = ImGui.GetMousePos();
        var actor = Matrix4x4.CreateFromQuaternion( caster.Rotation ) * Matrix4x4.CreateTranslation( caster.Position );
        Vector2? Screen( Vector3 model ) => preview.ScreenOf( Vector3.Transform( model, actor ) );
        IkHovered = null;
        if( caster.Pose is not { } pose ) return false;
        foreach( var track in PoseIk.Tracks.ToList() ) {
            if( PoseIk.Of( track ) is not { } chain ) continue;
            int a = skeleton.IndexOf( chain.Upper ), b = skeleton.IndexOf( chain.Middle ), c = skeleton.IndexOf( chain.End );
            if( a < 0 || b < 0 || c < 0 || c >= pose.Length ) continue;
            var (target, pole, weight) = PoseIk.At( track, Frame );
            var bend = pole ?? PoseIk.NaturalPole( pose[a].Translation, pose[b].Translation, pose[c].Translation, chain.Leg );
            var faded = weight <= 0 ? 0x60u : 0xFFu;
            if( Screen( bend ) is { } p && Screen( pose[b].Translation ) is { } joint ) {
                for( var t = 0f; t < 1; t += 0.1f ) draw.AddLine( Vector2.Lerp( joint, p, t ), Vector2.Lerp( joint, p, t + 0.05f ), 0x00F070C0 | faded << 24, 1.2f );
                var over = Vector2.Distance( p, mouse ) < 8 * s;
                if( pole != null ) draw.AddCircleFilled( p, ( over ? 7 : 5.5f ) * s, 0x00F070C0 | faded << 24 );
                draw.AddCircle( p, ( over ? 7 : 5.5f ) * s, 0x00F070C0 | faded << 24, 0, 2 );
                if( over ) (IkHovered, IkHoveredPole) = (track, true);
            }
            if( target is { } goal && Screen( goal ) is { } g ) {
                if( Screen( pose[c].Translation ) is { } end && Vector2.Distance( end, g ) > 3 ) draw.AddLine( end, g, 0x9040A0F0, 1 );
                var over = Vector2.Distance( g, mouse ) < 9 * s;
                var r = ( over ? 9 : 7 ) * s;
                var colour = 0x0030A0F0 | faded << 24;
                draw.AddQuadFilled( g + new Vector2( 0, -r ), g + new Vector2( r, 0 ), g + new Vector2( 0, r ), g + new Vector2( -r, 0 ), colour );
                draw.AddQuad( g + new Vector2( 0, -r ), g + new Vector2( r, 0 ), g + new Vector2( 0, r ), g + new Vector2( -r, 0 ), 0xFF101010, 1.5f );
                if( over ) (IkHovered, IkHoveredPole) = (track, false);
            }
        }

        // Dragging in the view's plane
        if( IkDrag == null && hovered && IkHovered != null && !Gizmo.Over && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) {
            var (target, pole, _) = PoseIk.At( IkHovered, Frame );
            Vector3 from;
            if( IkHoveredPole ) {
                var chain = PoseIk.Of( IkHovered )!;
                int a = skeleton.IndexOf( chain.Upper ), b = skeleton.IndexOf( chain.Middle ), c = skeleton.IndexOf( chain.End );
                from = pole ?? PoseIk.NaturalPole( pose[a].Translation, pose[b].Translation, pose[c].Translation, chain.Leg );
            }
            else from = target ?? Vector3.Zero;
            PoseLayer.Remember();
            IkDrag = new( IkHovered, IkHoveredPole, mouse, from );
        }
        if( IkDrag is { } drag ) {
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) IkDrag = null;
            else {
                Matrix4x4.Invert( preview.CameraView, out var view );
                Vector3 right = Vector3.Normalize( new Vector3( view.M11, view.M12, view.M13 ) ), up = Vector3.Normalize( new Vector3( view.M21, view.M22, view.M23 ) );
                var centre = Vector3.Transform( drag.From, actor );
                var perMetre = preview.ScreenOf( centre ) is { } m && preview.ScreenOf( centre + right * 0.1f ) is { } side ? Vector2.Distance( m, side ) / 0.1f : 500;
                var moved = mouse - drag.Mouse;
                var world = ( right * moved.X - up * moved.Y ) / Math.Max( perMetre, 1 );
                var model = drag.From + Vector3.Transform( world, Quaternion.Inverse( caster.Rotation ) );
                var (target, pole, weight) = PoseIk.At( drag.Track, Frame );
                if( drag.Pole ) SetChain( drag.Track, new( new Vector3( weight, 0, 0 ), target ?? default, model ), PoseLayer.SizeKey );
                else SetChain( drag.Track, new( new Vector3( weight, 0, 0 ), model, pole ?? default ), PoseLayer.MoveKey );
                Gui.SetTooltip( drag.Pole ? Gui.T( "膝肘朝向¦Bend towards" ) : $"{Gui.T( "目标¦Target" )}  {model.X:0.00}, {model.Y:0.00}, {model.Z:0.00}" );
            }
        }
        else if( IkHovered != null && hovered ) Gui.SetTooltip( $"{Gui.T( PoseIk.Label( IkHovered ) )}: {Gui.T( IkHoveredPole ? "拖动改变膝盖/手肘朝向¦drag to turn the knee or elbow" : "拖动移动目标¦drag to move the target" )}" );
        return IkDrag != null || IkHovered != null;
    }
}
