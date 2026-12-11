using Dalamud.Interface;
using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command;
using VfxEditor.Standalone.Core;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>The effect's timeline across the bottom. A row chosen here shows its emitter's settings on the right.</summary>
internal sealed class TimelineWindow( EffectSelection selection ) {
    public const string Title = "时间轴¦Timeline###EffectTimeline";
    public bool IsOpen;
    private AvfxFile? File;
    private AvfxTimeline? Shown;
    private AvfxNode? Seen;
    /// <summary>Starts moving (1), rotating (2) or scaling (3) in the preview.</summary>
    public Action<int>? Transform;

    /// <summary>Layers (bars and keyframes, as After Effects has them), the curves' graph, or the timeline's own settings.</summary>
    private enum View { Layers, Graph, Settings }
    private View Mode = View.Layers;
    private LayerView? layers;
    private CurveGraph? graph;
    private LayerView Layers => layers ??= new LayerView( selection ) { ShowGraph = node => { selection.Set( [node] ); Mode = View.Graph; } };
    private CurveGraph Graph => graph ??= new CurveGraph( selection );

    public void Draw() {
        Playback.TimelineBelow = Gui.Modern && IsOpen;
        // The graph is here now: the curve editors in the settings pages send people to it
        Playback.CurvesBelow = Gui.Modern && IsOpen;
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 1200, 420 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar ) ) {
            if( selection.File is { } file ) {
                ModeButtons();
                // Every view starts with the play bar, on this same line
                if( Mode == View.Settings ) DrawBody( file );
                else {
                    if( Mode == View.Layers ) Playback.DrawBar();
                    using( new CommandRaii( file.Command ) ) {
                        if( Mode == View.Layers ) Layers.Draw( file );
                        else Graph.Draw();
                    }
                }
            }
            else Gui.TextDisabled( "先打开一个特效¦Open an effect first" );
        }
        ImGui.End();
    }

    /// <summary>Shows the graph (the curves' own window used to).</summary>
    public void ShowGraphView() { IsOpen = true; Mode = View.Graph; }

    private void ModeButtons() {
        void One( View view, FontAwesomeIcon icon, string text, string help ) {
            if( Gui.Tool( icon, text, Mode == view, help ) ) Mode = view;
            ImGui.SameLine();
        }
        One( View.Layers, FontAwesomeIcon.Bars, "图层¦Layers", "每个发射器一行，展开看属性和关键帧（像 After Effects）¦A row per emitter, opened to its properties and keyframes (as After Effects)" );
        One( View.Graph, FontAwesomeIcon.ChartLine, "图表¦Graph", "选中的发射器和粒子的曲线画在一张图里¦The curves of what is selected in one graph" );
        One( View.Settings, FontAwesomeIcon.SlidersH, "设置¦Settings", "调度器、时间轴和每一行的设置¦The scheduler, the timeline and each row's settings" );
    }

    private static bool Plays( AvfxTimelineItem item, AvfxNode node ) => item.EmitterSelect.Selected is { } emitter && ( emitter == node || emitter.Particles.Any( p => p.ParticleSelect.Selected == node ) ) || item.EffectorSelect.Selected == node && node != null;

    private void DrawBody( AvfxFile file ) {
        var all = file.Main.Timelines;
        if( file != File || Shown == null || !all.Contains( Shown ) ) (File, Shown, Seen) = (file, all.FirstOrDefault( t => t.Items.Count > 0 ) ?? all.FirstOrDefault(), null);
        // What was chosen elsewhere is marked here too.
        if( selection.Active is { } active && active != Seen ) {
            if( active is AvfxTimeline timeline ) Shown = timeline;
            else if( Shown?.Items.Any( i => Plays( i, active ) ) != true && all.FirstOrDefault( t => t.Items.Any( i => Plays( i, active ) ) ) is { } holder ) Shown = holder;
            if( Shown?.Items.FirstOrDefault( i => Plays( i, active ) ) is { } row ) Shown.ItemSplit.Selected = row;
        }
        Seen = selection.Active;
        if( Shown == null ) { Gui.TextDisabled( "这个特效没有时间轴¦This effect has no timeline" ); return; }

        if( all.Count > 1 ) {
            ImGui.SetNextItemWidth( 170 * ImGuiHelpers.GlobalScale );
            if( Gui.BeginCombo( "##timeline", EffectSelection.NameOf( Shown ) ) ) {
                foreach( var timeline in all ) if( ImGui.Selectable( $"{EffectSelection.NameOf( timeline )}##{timeline.GetIdx()}", timeline == Shown ) ) Shown = timeline;
                ImGui.EndCombo();
            }
            ImGui.SameLine();
        }
        Playback.DrawBar();
        // The move and rotate tools at the right end of the row
        if( Transform != null ) {
            var buttons = 3 * ( ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X );
            ImGui.SameLine( MathF.Max( ImGui.GetCursorPosX(), ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - buttons ) );
            if( Gui.Tool( global::Dalamud.Interface.FontAwesomeIcon.ArrowsAlt, "移动（G）¦Move (G)" ) ) Transform( 1 );
            ImGui.SameLine();
            if( Gui.Tool( global::Dalamud.Interface.FontAwesomeIcon.SyncAlt, "旋转（R）¦Rotate (R)" ) ) Transform( 2 );
            ImGui.SameLine();
            if( Gui.Tool( global::Dalamud.Interface.FontAwesomeIcon.ExpandArrowsAlt, "缩放（S）¦Scale (S)" ) ) Transform( 3 );
        }

        var split = Shown.ItemSplit;
        var before = split.Selected;
        var flags = ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp;
        if( !ImGui.BeginTable( "##columns", 3, flags, ImGui.GetContentRegionAvail() ) ) return;
        ImGui.TableSetupColumn( "##scheduler", ImGuiTableColumnFlags.WidthStretch, 0.22f );
        ImGui.TableSetupColumn( "##bars", ImGuiTableColumnFlags.WidthStretch, 0.48f );
        ImGui.TableSetupColumn( "##settings", ImGuiTableColumnFlags.WidthStretch, 0.30f );
        ImGui.TableNextRow( 0, ImGui.GetContentRegionAvail().Y );
        using( new CommandRaii( file.Command ) ) {
            // Left: the scheduler, what starts each timeline, and the triggers
            ImGui.TableNextColumn();
            ImGui.BeginChild( "##sched" );
            if( file.Main.Schedulers.FirstOrDefault() is { } scheduler ) {
                ImGui.PushID( "sched" );
                scheduler.Draw();
                ImGui.PopID();
            }
            ImGui.EndChild();

            // Middle: the rows of the timeline, and what the chosen row plays
            ImGui.TableNextColumn();
            var links = ImGui.GetFrameHeightWithSpacing();
            ImGui.BeginChild( "##barsChild", new Vector2( 0, -links ) );
            ImGui.PushID( Shown.GetIdx() );
            Playback.BarsOnly = true;
            try { Playback.InPanel( split.Draw ); }
            finally { Playback.BarsOnly = false; }
            ImGui.PopID();
            ImGui.EndChild();
            var item = split.Selected;
            void Jump( string label, AvfxNode? node ) {
                ImGui.BeginDisabled( node == null );
                if( Gui.Button( label ) && node != null ) { selection.Set( [node] ); file.SelectItem( node ); }
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            Jump( "绑定点¦Binder", item?.BinderSelect.Selected );
            Jump( "发射器¦Emitter", item?.EmitterSelect.Selected );
            Jump( "效果器¦Effector", item?.EffectorSelect.Selected );
            ImGui.NewLine();

            // Right: the timeline's settings, the chosen row's, and the clips
            ImGui.TableNextColumn();
            ImGui.PushID( "settings" + Shown.GetIdx() );
            if( ImGui.BeginTabBar( "##tabs" ) ) {
                if( Gui.BeginTabItem( "时间轴参数¦Timeline" ) ) {
                    ImGui.BeginChild( "##t" );
                    Shown.DrawSettings();
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                if( Gui.BeginTabItem( "项目参数¦Item", item != null && item != before ? ImGuiTabItemFlags.SetSelected : 0 ) ) {
                    ImGui.BeginChild( "##i" );
                    if( item != null ) item.Draw();
                    else Gui.TextDisabled( "在中间选一行¦Choose a row in the middle" );
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                if( Gui.BeginTabItem( "片段¦Clips" ) ) {
                    ImGui.BeginChild( "##c" );
                    Shown.ClipSplit.Draw();
                    ImGui.EndChild();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
        if( split.Selected is { } chosen && chosen != before && ( ( AvfxNode? )chosen.EmitterSelect.Selected ?? chosen.EffectorSelect.Selected ) is { } node && !Plays( chosen, selection.Active! ) ) {
            selection.Set( [node] );
            Seen = node;
        }
    }
}

/// <summary>The curves of the selected particle or emitter, across the bottom.</summary>
internal sealed class CurvesWindow( EffectSelection selection ) {
    public const string Title = "曲线¦Curves###EffectCurves";
    public bool IsOpen;
    private bool List;
    private readonly CurveGraph Graph = new( selection );

    public void Draw() {
        Playback.CurvesBelow = Gui.Modern && IsOpen;
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 1200, 420 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar ) ) {
            if( Gui.RadioButton( "图表¦Graph", !List ) ) List = false;
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "所有曲线画在一张图里，像 Spine 的图表¦Every curve in one graph, as in Spine" );
            ImGui.SameLine();
            if( Gui.RadioButton( "逐条¦One by one", List ) ) List = true;
            ImGui.SameLine();
            var curves = selection.Active switch { AvfxParticle p => p.AnimationSplitDisplay, AvfxEmitter e => e.AnimationSplitDisplay, _ => null };
            if( selection.File == null ) {
                ImGui.NewLine();
                Gui.TextDisabled( "先打开一个特效¦Open an effect first" );
            }
            else if( !List ) {
                ImGui.NewLine();
                using( new CommandRaii( selection.File.Command ) ) Graph.Draw();
            }
            else if( curves == null ) Gui.TextDisabled( "选中一个粒子或发射器，这里显示它的曲线¦Select a particle or an emitter to see its curves" );
            else {
                var node = selection.Active!;
                Gui.TextUnformatted( EffectSelection.NameOf( node ) );
                ImGui.SameLine();
                Playback.DrawBar();
                Playback.Drawing = node;
                ImGui.PushID( node.GetWorkspaceId() );
                using( new CommandRaii( selection.File!.Command ) ) Playback.InPanel( curves.Draw );
                ImGui.PopID();
            }
        }
        ImGui.End();
    }
}
