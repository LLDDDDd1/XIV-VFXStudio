using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using System;
using System.Numerics;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone {
    /// <summary>The settings of automatic movements, for the curve editor and the outliner.</summary>
    public static class ShapePanel {
        private static readonly string[] Planes = ["XY（竖直，正面）¦XY (upright, front)", "XZ（水平）¦XZ (level)", "YZ（竖直，侧面）¦YZ (upright, side)"];
        private static readonly string[] Kinds = ["一直转¦Keep turning", "来回摆¦Swing", "转一次停下¦Once"];
        private static readonly string[] Waves = ["正弦 sin¦Sine", "余弦 cos¦Cosine", "正切 tan¦Tangent", "三角波¦Triangle", "方波¦Square", "锯齿波¦Saw", "随机起伏¦Random"];

        private static void Pick( string label, string[] names, int now, Action<int> set ) {
            if( !Gui.BeginCombo( label, names[now] ) ) return;
            for( var i = 0; i < names.Length; i++ ) if( Gui.Selectable( names[i], i == now ) ) set( i );
            ImGui.EndCombo();
        }

        private static void Drag( string label, ref float value, float speed, string format = "%.2f" ) => ImGui.DragFloat( Gui.Label( label ), ref value, speed, 0f, 0f, format );

        /// <summary>True when it is to be applied.</summary>
        public static bool DrawOrbit( Orbit orbit, Func<Vector3> here ) {
            ImGui.PushItemWidth( 190 * ImGuiHelpers.GlobalScale );
            Pick( "平面¦Plane", Planes, ( int )orbit.Plane, i => orbit.Plane = ( OrbitPlane )i );
            Pick( "方式¦Movement", Kinds, ( int )orbit.Kind, i => orbit.Kind = ( OrbitKind )i );
            Drag( "半径（米）¦Radius (m)", ref orbit.Radius, 0.01f );
            Drag( "速度（度/秒），负数反向¦Speed (degrees/s), negative reverses", ref orbit.Speed, 1, "%.1f" );
            if( orbit.Kind != OrbitKind.Around ) Drag( "转过的角度¦Degrees covered", ref orbit.Sweep, 1, "%.0f" );
            Drag( "起始角度¦Starts at (degrees)", ref orbit.Start, 1, "%.0f" );
            if( orbit.Kind == OrbitKind.Around ) Drag( "每圈上升（米）¦Rise each turn (m)", ref orbit.Rise, 0.01f );
            if( here != null ) {
                var around = orbit.Centre == null;
                if( Gui.Checkbox( "以现在的位置为圆心¦Around where it is now", ref around ) ) orbit.Centre = around ? null : here();
                if( orbit.Centre is { } centre && ImGui.DragFloat3( Gui.Label( "圆心¦Centre" ), ref centre, 0.01f ) ) orbit.Centre = centre;
            }
            ImGui.PopItemWidth();
            var (frames, turns) = orbit.Loop();
            var seconds = frames / ( float )turns / SkillTimeline.FramesPerSecond;
            Gui.TextDisabled( orbit.Kind == OrbitKind.Around ? $"一圈 {seconds:0.##} 秒¦{seconds:0.##} s a turn" : $"全程 {seconds:0.##} 秒¦{seconds:0.##} s in all" );
            ImGui.SameLine();
            return Gui.Button( "应用¦Apply##orbit" );
        }

        public static bool DrawWave( ref Wave wave, string[] axes, ref int axis, ref float middle, ref float height, ref int frames, ref float phase, ref float limit ) {
            ImGui.PushItemWidth( 190 * ImGuiHelpers.GlobalScale );
            int form = ( int )wave, at = axis;
            Pick( "形状¦Shape", Waves, form, i => form = i );
            if( axes.Length > 1 ) Pick( "曲线¦Curve", axes, at, i => at = i );
            (wave, axis) = (( Wave )form, at);
            Drag( "中间值¦Middle", ref middle, 0.01f );
            Drag( "幅度¦Height", ref height, 0.01f );
            if( wave == Wave.Tangent ) Drag( "最大值¦Cut off at", ref limit, 0.05f );
            ImGui.DragInt( Gui.Label( "一个周期（帧）¦Frames each time" ), ref frames, 1f, 2, 30000 );
            if( wave is Wave.Sine or Wave.Cosine ) Drag( "相位（度）¦Phase (degrees)", ref phase, 1, "%.0f" );
            ImGui.PopItemWidth();
            return Gui.Button( "应用¦Apply##wave" );
        }
    }
}
