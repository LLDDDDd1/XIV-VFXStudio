using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.PapFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// Edit layers under an animation: an offset (a bone turned or moved more over some frames) or an amplitude (moving
    /// more or less). Each shows how much it counts over the animation; Preview plays the result without changing the
    /// file, Write bakes it in as one undo step.
    /// </summary>
    public static class MotionLayerPanel {
        public static readonly List<MotionLayers.Layer> Layers = [];

        private static readonly Vector4 Blue = new( 0.27f, 0.52f, 0.93f, 1 ), Green = new( 0.22f, 0.68f, 0.42f, 1 ), Orange = new( 0.91f, 0.48f, 0.13f, 1 ), Purple = new( 0.62f, 0.45f, 0.92f, 1 );
        private static float S => global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

        // The animation shown last: its length and the bones it moves (worked out once)
        private static (PapAnimation Item, int Last, string[] Bones) Known;
        private static string Filter = "", Note = "";

        private static (int Last, string[] Bones) Info( PapAnimation item, int index, string race ) {
            if( Known.Item == item ) return (Known.Last, Known.Bones);
            var last = 1;
            string[] bones = [];
            try {
                var animation = new PapEdit( item.File.ToBytes() ).Animation( index );
                last = Math.Max( 1, ( int )MathF.Round( animation.Duration * 30 ) );
                var skeleton = CharacterSetup.LoadSkeleton( race, vanilla: true );
                bones = [.. animation.Bones.Where( b => b < skeleton.Count ).Select( b => skeleton.Names[b] ).OrderBy( n => n )];
            }
            catch( Exception e ) { Dalamud.Error( e, "Animation layers" ); }
            Known = (item, last, bones);
            return (last, bones);
        }

        private static bool Big( global::Dalamud.Interface.FontAwesomeIcon icon, string text, Vector4 colour, bool enabled = true ) {
            ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 6 * S );
            ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 12, 6 ) * S );
            ImGui.PushStyleColor( ImGuiCol.Button, enabled ? colour : new Vector4( 0.3f, 0.3f, 0.32f, 1 ) );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, enabled ? ( colour * 1.15f ) with { W = 1 } : new Vector4( 0.3f, 0.3f, 0.32f, 1 ) );
            ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 1, 1, 1, enabled ? 1 : 0.5f ) );
            var hit = ImGui.Button( $"{icon.ToIconString()}  {Gui.T( text )}" ) && enabled;
            ImGui.PopStyleColor( 3 );
            ImGui.PopStyleVar( 2 );
            return hit;
        }

        public static void Draw( PapAnimation item, int index, string race, Action<byte[], int, string> preview ) {
            ImGui.Spacing();
            if( !ImGui.CollapsingHeader( Gui.T( "动作编辑层：时间段偏移 / 幅度¦Edit layers: offset over time / amplitude" ) + "###motionlayers", ImGuiTreeNodeFlags.DefaultOpen ) ) return;
            var (last, bones) = Info( item, index, race );
            ImGui.PushStyleColor( ImGuiCol.Text, ImGui.GetStyle().Colors[( int )ImGuiCol.TextDisabled] );
            Gui.TextWrapped( "不用去 Blender：给某根骨骼在一段时间里加一点转动，或把整个动作（或一条胳膊）做得更夸张、更收敛。先预览，满意再写入。¦No Blender needed: turn a bone a little more over some frames, or make the whole animation (or one arm) bigger or smaller. Preview, then write." );
            ImGui.PopStyleColor();
            if( Big( global::Dalamud.Interface.FontAwesomeIcon.Plus, "偏移层¦Offset", Orange ) ) Layers.Add( new MotionLayers.Layer { Kind = MotionLayers.Kind.Offset, Bone = bones.FirstOrDefault( b => b == "j_kubi" ) ?? bones.FirstOrDefault() ?? "", Start = 0, End = -1 } );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "某根骨骼在一段帧里额外转动 / 移动，两端平滑过渡¦A bone turned or moved more over some frames, easing in and out" );
            ImGui.SameLine();
            if( Big( global::Dalamud.Interface.FontAwesomeIcon.Plus, "幅度层¦Amplitude", Purple ) ) Layers.Add( new MotionLayers.Layer { Kind = MotionLayers.Kind.Amplitude, Amount = 1.5f } );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "动作幅度放大或缩小：1.5 = 动作更大，0.5 = 更小；可只改一根骨骼和它下面的骨骼¦Moves bigger or smaller: 1.5 bigger, 0.5 smaller; for every bone or one and those under it" );

            for( var n = 0; n < Layers.Count; n++ ) {
                if( !DrawLayer( Layers[n], n, last, bones ) ) { Layers.RemoveAt( n ); n--; }
            }
            if( Layers.Count == 0 ) return;
            ImGui.Spacing();
            var any = Layers.Any( l => l.On );
            if( preview != null ) {
                if( Big( global::Dalamud.Interface.FontAwesomeIcon.Play, "预览效果¦Preview", Blue, any ) ) Run( () => {
                    var pap = new PapEdit( item.File.ToBytes() );
                    Report( MotionLayers.Apply( pap, index, race, Layers ), false );
                    preview( pap.ToBytes(), index, item.GetName() );
                } );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "在预览里播放加上编辑层后的样子，文件不变¦Plays it with the layers in the preview; the file stays as it is" );
                ImGui.SameLine();
            }
            if( Big( global::Dalamud.Interface.FontAwesomeIcon.Check, "写入这个动作¦Write into this animation", Green, any ) ) Run( () => {
                PapMotionPanel.Edit( item.File, pap => { Report( MotionLayers.Apply( pap, index, race, Layers ), true ); return index; } );
                foreach( var layer in Layers ) layer.On = false; // now in the animation: on again they would count twice
            } );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "烘焙进动作的每一帧（可以撤销）。写入后编辑层会关掉，免得叠加两次¦Bakes into every frame (undoable). The layers switch off afterwards so they do not count twice" );
            if( Note.Length > 0 ) Gui.TextDisabled( Note );
        }

        private static void Run( Action action ) {
            try { action(); }
            catch( Exception e ) {
                Dalamud.Error( e, "Animation layers" );
                Note = e.Message;
            }
        }

        private static void Report( (int Frames, List<string> Skipped) result, bool written ) {
            Note = Gui.T( written ? $"已写入 {result.Frames} 帧¦{result.Frames} frames written" : $"预览中（{result.Frames} 帧）¦Previewing ({result.Frames} frames)" )
                + ( result.Skipped.Count > 0 ? Gui.T( $"；这个动作没有这些骨骼的轨道，没改：{string.Join( ", ", result.Skipped )}¦; the animation has no track for: {string.Join( ", ", result.Skipped )}" ) : "" );
        }

        /// <returns>False when it was removed.</returns>
        private static bool DrawLayer( MotionLayers.Layer layer, int n, int last, string[] bones ) {
            ImGui.PushID( $"layer{n}" );
            var colour = layer.Kind == MotionLayers.Kind.Offset ? Orange : Purple;
            var at = ImGui.GetCursorScreenPos();
            ImGui.Indent( 10 * S );
            ImGui.Spacing();
            var keep = true;
            ImGui.Checkbox( "##on", ref layer.On );
            ImGui.SameLine();
            ImGui.TextColored( colour, Gui.T( layer.Kind == MotionLayers.Kind.Offset ? "偏移层¦Offset" : "幅度层¦Amplitude" ) );
            ImGui.SameLine();
            ImGui.SetNextItemWidth( 200 * S );
            var shown = layer.Bone.Length == 0 ? Gui.T( "全部骨骼¦Every bone" ) : layer.Bone;
            if( ImGui.BeginCombo( "##bone", shown ) ) {
                ImGui.SetNextItemWidth( -1 );
                if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
                ImGui.InputTextWithHint( "##filter", Gui.T( "搜索骨骼¦Search bones" ), ref Filter, 64 );
                if( layer.Kind == MotionLayers.Kind.Amplitude && ImGui.Selectable( Gui.T( "全部骨骼¦Every bone" ), layer.Bone.Length == 0 ) ) layer.Bone = "";
                foreach( var bone in bones.Where( b => Filter.Length == 0 || b.Contains( Filter, StringComparison.OrdinalIgnoreCase ) ) )
                    if( ImGui.Selectable( bone, bone == layer.Bone ) ) layer.Bone = bone;
                ImGui.EndCombo();
            }
            if( layer.Kind == MotionLayers.Kind.Amplitude && layer.Bone.Length > 0 ) {
                ImGui.SameLine();
                ImGui.Checkbox( Gui.Label( "含子骨骼¦With children" ), ref layer.Children );
            }
            ImGui.SameLine( ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 30 * S );
            if( ImGui.SmallButton( global::Dalamud.Interface.FontAwesomeIcon.Times.ToIconString() ) ) keep = false;
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "删除这一层¦Remove this layer" );

            // When it counts
            var end = layer.End < 0 ? last : layer.End;
            ImGui.SetNextItemWidth( 180 * S );
            var range = new[] { layer.Start, end };
            if( ImGui.DragInt2( Gui.Label( "帧范围¦Frames" ), ref range[0], 0.3f, 0, last ) ) {
                layer.Start = Math.Clamp( Math.Min( range[0], range[1] ), 0, last );
                end = Math.Clamp( Math.Max( range[0], range[1] ), 0, last );
                layer.End = end >= last ? -1 : end;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth( 70 * S );
            if( ImGui.DragInt( Gui.Label( "淡入淡出帧¦Fade frames" ), ref layer.Fade, 0.2f, 0, 60 ) ) layer.Fade = Math.Clamp( layer.Fade, 0, 60 );
            Curve( layer, last, colour );

            if( layer.Kind == MotionLayers.Kind.Offset ) {
                ImGui.SetNextItemWidth( 260 * S );
                ImGui.DragFloat3( Gui.Label( "转动（度）¦Turn (degrees)" ), ref layer.Turn, 0.3f, -180, 180, "%.1f" );
                ImGui.SetNextItemWidth( 260 * S );
                ImGui.DragFloat3( Gui.Label( "移动（米）¦Move (metres)" ), ref layer.Move, 0.002f, -1, 1, "%.3f" );
            }
            else {
                ImGui.SetNextItemWidth( 260 * S );
                ImGui.SliderFloat( Gui.Label( "幅度¦Amount" ), ref layer.Amount, 0, 3, "%.2f ×" );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "1 = 不变，大于 1 更夸张，小于 1 更收敛，0 = 停在参考姿势¦1 unchanged, above 1 bigger, below 1 smaller, 0 holds the reference pose" );
                ImGui.SameLine();
                if( ImGui.RadioButton( Gui.T( "相对平均姿势¦From the average pose" ), layer.FromAverage ) ) layer.FromAverage = true;
                ImGui.SameLine();
                if( ImGui.RadioButton( Gui.T( "相对静止姿势¦From the rest pose" ), !layer.FromAverage ) ) layer.FromAverage = false;
            }
            ImGui.Spacing();
            ImGui.Unindent( 10 * S );
            var draw = ImGui.GetWindowDrawList();
            var bottom = ImGui.GetCursorScreenPos().Y;
            draw.AddRectFilled( at, new Vector2( at.X + 3 * S, bottom ), ImGui.GetColorU32( colour ), 2 * S );
            draw.AddRect( at, new Vector2( at.X + ImGui.GetContentRegionAvail().X, bottom ), ImGui.GetColorU32( colour with { W = 0.35f } ), 5 * S );
            ImGui.Spacing();
            ImGui.PopID();
            return keep;
        }

        /// <summary>A strip across the animation showing how much the layer counts at each frame.</summary>
        private static void Curve( MotionLayers.Layer layer, int last, Vector4 colour ) {
            var width = Math.Max( 100 * S, ImGui.GetContentRegionAvail().X - 20 * S );
            var height = 22 * S;
            var at = ImGui.GetCursorScreenPos();
            ImGui.Dummy( new Vector2( width, height ) );
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled( at, at + new Vector2( width, height ), ImGui.GetColorU32( new Vector4( 1, 1, 1, 0.05f ) ), 3 * S );
            var steps = Math.Min( 200, last );
            var previous = Vector2.Zero;
            for( var i = 0; i <= steps; i++ ) {
                var frame = last * i / ( float )steps;
                var w = MotionLayers.Weight( layer, frame, last );
                var point = at + new Vector2( width * i / steps, height - 2 * S - ( height - 4 * S ) * w );
                if( i > 0 ) {
                    draw.AddQuadFilled( previous, point, new Vector2( point.X, at.Y + height ), new Vector2( previous.X, at.Y + height ), ImGui.GetColorU32( colour with { W = 0.25f } ) );
                    draw.AddLine( previous, point, ImGui.GetColorU32( colour ), 2 * S );
                }
                previous = point;
            }
            if( ImGui.IsItemHovered() ) {
                var frame = ( int )MathF.Round( ( ImGui.GetMousePos().X - at.X ) / width * last );
                Gui.SetTooltip( Gui.T( $"第 {frame} 帧：{MotionLayers.Weight( layer, frame, last ) * 100:0}%¦Frame {frame}: {MotionLayers.Weight( layer, frame, last ) * 100:0}%" ) );
            }
        }
    }
}
