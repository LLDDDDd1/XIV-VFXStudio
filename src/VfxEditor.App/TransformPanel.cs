using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Under the preview: where the selected emitter, particle, light or binder is, typed or dragged in. Local values are the
/// node's own curves (a child relative to the emitter that makes it); world values are where the preview shows it now.
/// A change moves every key by the same amount, so the motion keeps its shape.
/// </summary>
internal sealed class TransformPanel( EffectSelection selection, ViewportTools tools ) {
    public bool World;
    public static float Height => ImGui.GetFrameHeightWithSpacing() * 2;

    public void Draw() {
        var node = selection.Active;
        var parts = node == null ? null : EffectBatch.Transforms( node );
        var scale = ImGuiHelpers.GlobalScale;

        // The tools that follow the mouse in the viewport, as G, R and S do
        if( Gui.Tool( FontAwesomeIcon.ArrowsAlt, "移动（G）¦Move (G)" ) ) tools.Begin( 1 );
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.SyncAlt, "旋转（R）¦Rotate (R)" ) ) tools.Begin( 2 );
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.ExpandArrowsAlt, "缩放（S）¦Scale (S)" ) ) tools.Begin( 3 );
        ImGui.SameLine();
        if( Gui.RadioButton( "本地¦Local", !World ) ) World = false;
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "节点自己的曲线值；子节点相对发射它的发射器¦The node's own curves; a child is relative to the emitter that makes it" );
        ImGui.SameLine();
        if( Gui.RadioButton( "世界¦World", World ) ) World = true;
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "预览里现在所在的位置（米）¦Where the preview shows it now, in metres" );
        ImGui.SameLine();
        if( parts is not { } t ) {
            Gui.TextDisabled( node == null ? "选中发射器、粒子、灯光或绑定点后可在这里输入位置¦Select an emitter, particle, light or binder to type where it is" : "这个节点没有位置¦This node has no place" );
            ImGui.NewLine();
            return;
        }
        Gui.TextDisabled( selection.Nodes.Count > 1 ? $"{EffectSelection.NameOf( node )} 等 {selection.Nodes.Count} 个（一起改）¦{EffectSelection.NameOf( node )} and {selection.Nodes.Count - 1} more, together" : EffectSelection.NameOf( node ) );

        var width = ( ImGui.GetContentRegionAvail().X - 3 * 60 * scale ) / 3;
        var keyAt = Playback.AutoKey ? Playback.LocalFrame( node ) : null; // auto key: the values at the frame shown, keyed there
        void Label( string text ) { ImGui.SameLine(); Gui.TextUnformatted( text ); ImGui.SameLine(); }
        Gui.TextUnformatted( "位置¦Pos" );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( width );
        if( World ) {
            var world = tools.WorldOf( node );
            if( world is { } at ) {
                var next = at;
                if( Scrub.Float3( "##world", ref next ) && next != at ) tools.MoveTo( next );
            }
            else {
                ImGui.BeginDisabled();
                var none = Vector3.Zero;
                Scrub.Float3( "##world", ref none );
                ImGui.EndDisabled();
            }
        }
        else {
            var position = EffectBatch.Rest( t.Position, 0, keyAt );
            var next = position;
            if( Scrub.Float3( "##pos", ref next ) && next != position ) selection.Movable.AddToKeys( 0, next - position );
        }

        Label( "旋转°¦Rot°" );
        ImGui.SetNextItemWidth( width );
        ImGui.BeginDisabled( t.Rotation == null );
        var degrees = t.Rotation == null ? Vector3.Zero : EffectBatch.Rest( t.Rotation, 0, keyAt ) * ( 180 / MathF.PI );
        var turned = degrees;
        if( Scrub.Float3( "##rot", ref turned, "%.1f" ) && turned != degrees ) selection.Movable.AddToKeys( 1, turned - degrees );
        ImGui.EndDisabled();

        Label( "缩放¦Scale" );
        ImGui.SetNextItemWidth( width );
        ImGui.BeginDisabled( t.Scale == null );
        var size = t.Scale == null ? Vector3.One : EffectBatch.Rest( t.Scale, 1, keyAt );
        var sized = size;
        if( Scrub.Float3( "##scale", ref sized ) && sized != size ) selection.Movable.AddToKeys( 2, sized - size );
        ImGui.EndDisabled();
    }
}
