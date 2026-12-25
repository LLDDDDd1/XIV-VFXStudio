using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Localization;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using VFXEditor.Formats.AvfxFormat.Curve;
using VfxEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.App;

/// <summary>
/// A particle's or emitter's animated properties as After Effects shows them: a stopwatch for each, lit when it has keys.
/// Lighting one gives the property a curve with a key at the start, which the timeline panel then shows; putting it out
/// takes the curve away again. The keys themselves are edited in the timeline.
/// </summary>
internal static class Stopwatches {
    public static void Draw( AvfxNode node, EffectSelection selection ) {
        Gui.TextDisabled( "点亮秒表就开始给这个属性 K 帧，关键帧在下方时间轴里编辑；再点一下删除这条曲线¦Light a stopwatch to start keying the property; the keys are edited in the timeline below. Click again to remove the curve" );
        if( Gui.SmallButton( "在时间轴里看关键帧¦See the keys in the timeline" ) ) { selection.Set( [node] ); Playback.ShowTimeline( true ); }
        ImGui.SameLine();
        if( Gui.SmallButton( "在图表里看曲线¦See the curves in the graph" ) ) { selection.Set( [node] ); Playback.ShowCurves( true ); }
        ImGui.Separator();

        var age = Playback.Host?.AgeOf( node ) ?? 0;
        var sections = CurveGraph.Sections( node );
        var jump = Playback.Jump is { } j && j.Node == node ? j.Curve : null;
        var scroll = jump != null && jump != Picked;
        if( jump != null ) Picked = jump;
        // Each place the node keeps curves (Animation, Data, UV sets, textures...) as a part that folds; lit ones first in each
        foreach( var section in sections ) {
            ImGui.PushID( section.Title );
            var litCount = section.Items.Count( Lit );
            var holdsPicked = Picked != null && section.Items.Any( i => i == Picked || Parts( i ).Contains( Picked ) );
            if( section.Animation || litCount > 0 ) ImGui.SetNextItemOpen( true, ImGuiCond.Once );
            if( holdsPicked && scroll ) ImGui.SetNextItemOpen( true );
            var open = ImGui.CollapsingHeader( $"{section.Title}  ({section.Items.Count}{( litCount > 0 ? $" · {litCount} {Gui.T( "个在 K 帧¦keyed" )}" : "" )})###section" );
            if( open ) DrawRows( node, section.Items, age, scroll, selection );
            ImGui.PopID();
        }
        if( sections.Count == 0 ) Gui.TextDisabled( "这个节点没有可以做动画的属性¦This node has no properties to animate" );
    }

    private static void DrawRows( AvfxNode node, List<AvfxCurveBase> rows, float age, bool scroll, EffectSelection selection ) {
        foreach( var item in rows.OrderBy( r => Lit( r ) ? 0 : 1 ) ) {
            ImGui.PushID( item.Name );
            // The property picked in the timeline: in sight and marked
            var picked = Picked != null && ( item == Picked || Parts( item ).Contains( Picked ) );
            var scrollHere = scroll && picked;
            if( picked ) {
                var at = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddRectFilled( at - new System.Numerics.Vector2( 2, 1 ), at + new System.Numerics.Vector2( ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight() + 1 ), 0x50FFB040, 3 );
                if( scrollHere ) ImGui.SetScrollHereY( 0.3f );
            }
            var lit = Lit( item );
            if( lit ) ImGui.PushStyleColor( ImGuiCol.Text, 0xFF40C8FF );
            var hit = Gui.Tool( FontAwesomeIcon.Stopwatch, lit ? "删除这条曲线（停止 K 帧）¦Remove the curve (stop keying)" : "开始 K 帧¦Start keying", lit );
            if( lit ) ImGui.PopStyleColor();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted( UiText.Text( item.Name ) );
            if( lit ) {
                var parts = Parts( item ).Where( CurveEval.Has ).ToList();
                var keys = parts.Sum( p => p.Keys.Count );
                ImGui.SameLine();
                var now = string.Join( ", ", parts.Where( p => !p.IsColor ).Select( p => $"{( p.Type == CurveType.Angle ? CurveEval.Eval( p, age, 0 ) * 180 / MathF.PI : CurveEval.Eval( p, age, 0 ) ):0.###}" ) );
                Gui.TextDisabled( $"{keys} {Gui.T( "个关键帧¦keys" )}{( now.Length > 0 ? $"  ·  {now}" : "" )}" );
                ImGui.SameLine();
                if( Gui.Tool( FontAwesomeIcon.Cog, "循环前置行为、循环后置行为、随机类型¦Before the first key, after the last key, random type" ) ) ImGui.OpenPopup( "##options" );
                if( ImGui.BeginPopup( "##options" ) ) { Options( item ); ImGui.EndPopup(); }
            }
            if( hit ) Toggle( node.File, item, lit, selection );
            ImGui.PopID();
        }
    }

    /// <summary>
    /// What a curve does outside its keys and how its random part is added: the original editor's three settings above
    /// each curve, here for a property keyed in the timeline. A property of several axes has them for each axis.
    /// </summary>
    internal static void Options( AvfxCurveBase item ) {
        // Only the axes with keys: the others have nothing to loop
        var parts = Parts( item ).ToList();
        if( parts.Any( CurveEval.Has ) ) parts.RemoveAll( p => !CurveEval.Has( p ) );
        foreach( var part in parts ) {
            ImGui.PushID( part.Name );
            if( parts.Count > 1 || part != item ) { ImGui.SeparatorText( UiText.Text( part.Name ) ); }
            else ImGui.SeparatorText( UiText.Text( item.Name ) );
            ImGui.PushItemWidth( 160 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale );
            part.PreBehavior.Draw();
            part.PostBehavior.Draw();
            part.Random.Draw();
            ImGui.PopItemWidth();
            ImGui.PopID();
        }
    }

    private static object? Picked;

    private static IEnumerable<AvfxCurveData> Parts( AvfxCurveBase item ) =>
        item is AvfxCurveData data ? [data] : EffectBatch.Children( item ).OfType<AvfxCurveData>();

    internal static bool Lit( AvfxCurveBase item ) => item.IsAssigned() && Parts( item ).Any( CurveEval.Has );

    internal static void Toggle( AvfxFile file, AvfxCurveBase item, bool lit, EffectSelection selection ) {
        var commands = new List<ICommand>();
        if( lit ) commands.Add( new AvfxAssignCommand( item, false ) );
        else {
            if( !item.IsAssigned() ) commands.Add( new AvfxAssignCommand( item, true, recurse: true ) );
            foreach( var part in Parts( item ) ) {
                if( !part.IsAssigned() ) commands.Add( new AvfxAssignCommand( part, true, recurse: true ) );
                if( part.Keys.Count > 0 ) continue;
                // One key at the start, with a value that changes nothing: 1 for sizes and colours, 0 for the rest
                var one = part.IsColor || item.Name.Contains( "Scale" ) || part.Name.Contains( "Scale" ) || item.Name.Contains( "Alpha" );
                var key = part.IsColor ? new AvfxCurveKey( part, KeyType.Linear, 0, 1, 1, 1 ) : new AvfxCurveKey( part, KeyType.Linear, 0, 1, 1, one ? 1 : 0 );
                commands.Add( new ListSetCommand<AvfxCurveKey>( part.Keys, [key], part.Cleanup ) );
            }
        }
        if( commands.Count == 0 ) return;
        file.Command.AddAndExecute( new CompoundCommand( commands ) );
        selection.Touch();
        selection.Say( lit ? $"已删除“{UiText.Text( item.Name )}”的曲线，Ctrl+Z 撤销¦Removed the curve of {item.Name}, Ctrl+Z to undo" : $"“{UiText.Text( item.Name )}”开始 K 帧：在时间轴里双击加关键帧¦Keying {item.Name}: double click in the timeline to add keys" );
    }
}
