using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using System;
using VfxEditor.AvfxFormat;

namespace VfxEditor.Standalone {
    /// <summary>The preview, as far as the editors need it: where it is, and taking it elsewhere.</summary>
    public interface IPlayback {
        int Frame { get; }
        int Length { get; }
        bool Playing { get; set; }
        bool Loop { get; set; }
        void Seek( int frame );
        /// <summary>Frames a node has been there for, or null when it is not there now.</summary>
        float? AgeOf( AvfxNode node );
    }

    public static class Playback {
        public static IPlayback Host { get; set; }
        /// <summary>The node whose settings are being drawn.</summary>
        public static AvfxNode Drawing { get; set; }

        // ===== Panels below =====

        /// <summary>The timeline and the curves have windows of their own.</summary>
        public static bool TimelineBelow { get; set; }
        public static bool CurvesBelow { get; set; }
        public static Action<bool> ShowTimeline { get; set; } = _ => { };
        public static Action<bool> ShowCurves { get; set; } = _ => { };
        /// <summary>One of those is being drawn: wide and low.</summary>
        public static bool Wide { get; private set; }
        /// <summary>The timeline panel draws its bars only; the chosen row's settings have a column of their own.</summary>
        public static bool BarsOnly { get; set; }

        public static void InPanel( Action draw ) {
            Wide = true;
            try { draw(); }
            finally { Wide = false; }
        }

        /// <summary>In the editor's own page: true when the thing is in its panel instead, which the page then says.</summary>
        public static bool Elsewhere( bool below, string text, Action<bool> show ) {
            if( Wide ) return false;
            if( !below ) {
                if( Gui.SmallButton( "在下方面板里打开（图表）¦Open in the panel below (graph)" ) ) show( true );
                return false;
            }
            Gui.TextWrapped( text );
            if( Gui.Button( "在面板里显示¦Show it there" ) ) show( true );
            ImGui.SameLine();
            if( Gui.Button( "放回这里¦Keep it here" ) ) show( false );
            return true;
        }

        /// <summary>The preview's controls and time, for use beside what is being edited.</summary>
        public static void DrawBar() {
            if( Wide || Host is not { } host ) return; // a panel has it at its top
            ImGui.PushID( "Playback" );
            if( Gui.Tool( host.Playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, host.Playing ? "暂停¦Pause" : "播放¦Play" ) ) host.Playing = !host.Playing;
            ImGui.SameLine();
            if( Gui.Tool( FontAwesomeIcon.StepBackward, "回到开头¦To the start" ) ) host.Seek( 0 );
            ImGui.SameLine();
            if( Gui.Tool( FontAwesomeIcon.StepForward, "下一帧¦Next frame" ) ) host.Seek( host.Frame + 1 );
            ImGui.SameLine();
            var loop = host.Loop;
            Gui.Toggle( FontAwesomeIcon.Redo, "循环¦Loop", ref loop );
            if( loop != host.Loop ) host.Loop = loop;
            ImGui.SameLine();
            var frame = host.Frame;
            ImGui.SetNextItemWidth( -1 );
            if( Gui.SliderInt( "##time", ref frame, 0, host.Length, "帧 %d¦frame %d" ) ) host.Seek( frame );
            ImGui.PopID();
        }

        /// <summary>When the scheduler starts a timeline, in frames of the preview.</summary>
        public static int StartOf( AvfxTimeline timeline ) {
            foreach( var scheduler in timeline.File.Main.Schedulers ) foreach( var item in scheduler.Items ) if( item.TimelineSelect.Selected == timeline ) return Math.Max( 0, item.StartTime.Value );
            return 0;
        }
    }
}
