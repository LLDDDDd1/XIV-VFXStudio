using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Poses the preview character bone by bone, as Brio does in the game: pick a bone in the preview or the list, turn and
/// move it, and key it at frames so the change eases over the animation. The changes lie over whatever plays.
/// </summary>
internal sealed class PoseWindow( PreviewWindow preview, IntPtr owner ) {
    public const string Title = "姿势¦Pose###Pose";
    public bool IsOpen;
    public int Front;
    private string? Bone;
    private string Query = "";
    private bool AutoKey = true, ShowBones = true, KeyedOnly;

    private static int Frame => Playback.Host?.Frame ?? 0;

    public void Draw() {
        preview.Above = IsOpen && ShowBones ? DrawBones : null;
        if( !IsOpen ) return;
        if( Front > 0 ) { Front--; ImGui.SetNextWindowFocus(); }
        ImGui.SetNextWindowSize( new Vector2( 520, 940 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen ) ) Body();
        ImGui.End();
    }

    private void Changed() {
        // Posing stops the playback, as in Brio, so the key lands on the frame shown; the pose is worked out again at once
        if( Playback.Host is { } host ) {
            host.Playing = false;
            host.Seek( host.Frame );
        }
    }

    private void Body() {
        if( Pending != null && preview.Caster is { Skeleton: { } ready } rig ) { Load( Pending, rig, ready ); Pending = null; }
        if( preview.Caster is not { Skeleton: { } skeleton } caster ) {
            Gui.TextWrapped( "预览里的角色还没有骨架：在“角色”里选一个种族，或播放一个技能¦The preview character has no skeleton yet: choose a race under Actors, or play a skill" );
            return;
        }
        var on = PoseLayer.Enabled;
        if( Gui.Checkbox( "启用姿势修改¦Use the pose changes", ref on ) ) { PoseLayer.Enabled = on; PoseLayer.Touch(); Changed(); }
        ImGui.SameLine();
        Gui.Checkbox( "自动关键帧¦Auto key", ref AutoKey );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "开：改动记在当前帧，帧之间平滑过渡。关：改动对整段动画都一样（像 LivePose）¦On: a change is keyed at this frame and eases between keys. Off: one change for the whole animation, as LivePose does" );
        ImGui.SameLine();
        Gui.Checkbox( "显示骨骼¦Show bones", ref ShowBones );

        if( Gui.Button( "保存姿势…¦Save pose…" ) && NativeDialogs.SaveFile( owner, "姿势¦Pose", "json", "pose.json" ) is { } save ) PoseLayer.Save( save );
        ImGui.SameLine();
        if( Gui.Button( "读取姿势…¦Load pose…" ) && NativeDialogs.OpenFile( owner, "Brio / Anamnesis / Ktisis 姿势或本程序的姿势¦Brio, Anamnesis, Ktisis or this editor's pose", "*.pose;*.json" ) is { Length: > 0 } load ) Load( load, caster, skeleton );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "Brio、Anamnesis、Ktisis 的 .pose 文件，换算成相对站立姿势的改动；自动关键帧开着时记在当前帧¦.pose files of Brio, Anamnesis and Ktisis, taken as changes from standing; keyed at this frame with Auto key on" );
        ImGui.SameLine();
        if( Gui.Button( "全部清除¦Clear all" ) ) { PoseLayer.Clear(); Changed(); }
        // Into the game's animation: the motion of the playing skill at this frame
        var motion = preview.PlayingSkill?.Skill is { } skill ? skill.Motions.Where( m => m.Start <= Frame ).OrderByDescending( m => m.Start ).FirstOrDefault() ?? skill.Motions.FirstOrDefault() : null;
        ImGui.BeginDisabled( motion == null || !PoseLayer.Any );
        if( Gui.Button( motion == null ? "写入动作（先播放一个技能）¦Write into the animation (play a skill first)" : $"写入动作 {motion.Clip.Name}¦Write into {motion.Clip.Name}" ) && motion != null ) {
            if( preview.PlayingSkill!.Skill.PapOf( motion ) is { } pap ) {
                VfxEditor.Standalone.Editor.PapMotionPanel.Bake = (motion.Clip.Name, motion.Start, motion.From, motion.Speed);
                preview.EditMotion( pap, motion.Clip.Name );
                Status = Gui.T( "已在动作编辑器里写入；导出模组时会带上¦Written in the animation editor; it goes into the exported mod" );
            }
            else Status = Gui.T( "找不到这段动作的 pap¦The animation's .pap was not found" );
        }
        ImGui.EndDisabled();
        if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( "把摆的姿势烘焙进游戏动作（pap）的每一帧，相当于 LivePose 的效果做成模组。只能改这段动作本来就动到的骨骼¦Bakes the posing into every frame of the game animation (.pap), so a mod carries it. Only bones the animation already moves can change" );
        if( Status.Length > 0 ) Gui.TextColored( new Vector4( 1, 0.6f, 0.4f, 1 ), Status );
        Gui.TextDisabled( "预览里按住 Alt 点骨骼来选它¦Alt+click a bone in the preview to choose it" );

        // The bones: a filter and a list, changed ones marked
        Map( caster, skeleton );
        ImGui.SetNextItemWidth( -1 );
        Gui.InputTextWithHint( "##query", "筛选骨骼，例如 j_te / 手¦Filter bones, e.g. j_te", ref Query, 64 );
        Gui.Checkbox( "只看改过的¦Only changed ones", ref KeyedOnly );
        var list = ImGui.GetTextLineHeightWithSpacing() * 10;
        ImGui.BeginChild( "##bones", new Vector2( 0, list ), ImGuiChildFlags.Borders );
        for( var i = 0; i < skeleton.Count; i++ ) {
            var name = skeleton.Names[i];
            var keyed = PoseLayer.Bones.ContainsKey( name );
            if( KeyedOnly && !keyed ) continue;
            if( Query.Length > 0 && !name.Contains( Query, StringComparison.OrdinalIgnoreCase ) && !( BoneNames.Of( name )?.Contains( Query ) ?? false ) ) continue;
            var depth = 0;
            for( var p = skeleton.Parents[i]; p >= 0 && depth < 12; p = skeleton.Parents[p] ) depth++;
            var label = $"{new string( ' ', Query.Length > 0 || KeyedOnly ? 0 : depth )}{( keyed ? "● " : "" )}{name}{( BoneNames.Of( name ) is { } cn ? "  " + cn : "" )}";
            if( ImGui.Selectable( $"{label}##{i}", name == Bone ) ) Bone = name;
            if( name == Bone && Reveal ) { ImGui.SetScrollHereY( 0.5f ); Reveal = false; }
        }
        ImGui.EndChild();

        if( Bone == null || skeleton.IndexOf( Bone ) < 0 ) {
            Gui.TextDisabled( "在列表里选一根骨骼，或在预览里点它¦Choose a bone in the list, or click it in the preview" );
            return;
        }
        Gui.SeparatorText( $"{Bone}{( BoneNames.Of( Bone ) is { } c ? "  " + c : "" )}  ·  {Gui.T( "第¦frame" )} {Frame}" );
        var (turn, move) = PoseLayer.At( Bone, Frame );
        var (t, m) = (turn, move);
        if( Trackball( ref t ) ) { PoseLayer.Set( Bone, Frame, t, m, AutoKey ); Changed(); }
        ImGui.SetNextItemWidth( -80 * ImGuiHelpers.GlobalScale );
        var changed = Scrub.Float3( "旋转°¦Turn°", ref t, "%.1f" );
        ImGui.SetNextItemWidth( -80 * ImGuiHelpers.GlobalScale );
        changed |= Scrub.Float3( "移动¦Move", ref m, "%.3f" );
        if( changed ) { PoseLayer.Set( Bone, Frame, t, m, AutoKey ); Changed(); }

        if( Gui.Button( "在这一帧打关键帧¦Key this frame" ) ) { PoseLayer.Set( Bone, Frame, turn, move, true ); Changed(); }
        ImGui.SameLine();
        if( Gui.Button( "归零¦Reset" ) ) { PoseLayer.Set( Bone, Frame, Vector3.Zero, Vector3.Zero, AutoKey ); Changed(); }
        ImGui.SameLine();
        if( Gui.Button( "清除这根骨骼¦Clear this bone" ) ) { PoseLayer.Clear( Bone ); Changed(); }
        if( skeleton.IndexOf( Mirror( Bone ) ) >= 0 && Mirror( Bone ) != Bone ) {
            ImGui.SameLine();
            if( Gui.Button( "镜像到另一侧¦Mirror to the other side" ) ) {
                foreach( var key in PoseLayer.Bones.GetValueOrDefault( Bone ) ?? [] ) PoseLayer.Set( Mirror( Bone ), key.Frame, new Vector3( key.Turn.X, -key.Turn.Y, -key.Turn.Z ), key.Move with { X = -key.Move.X }, true );
                Changed();
            }
        }
        DrawKeys();
    }

    private bool Reveal;

    /// <summary>A posing tool's .pose, or a pose saved here.</summary>
    public void Load( string path, ActorRig caster, Standalone.Core.HavokSkeleton skeleton ) {
        try {
            if( path.EndsWith( ".pose", StringComparison.OrdinalIgnoreCase ) ) {
                var rest = PreviewScene.ActorIdle is { } idle && idle.Length == skeleton.Count ? idle : skeleton.ReferencePose;
                var (changed, missing, tool) = PoseLayer.LoadPoseFile( path, skeleton, rest, Frame, AutoKey );
                Status = $"{Path.GetFileName( path )}（{tool}）：{changed} 根骨骼{( missing > 0 ? $"，{missing} 根这个角色没有（别的种族或武器）" : "" )}¦{Path.GetFileName( path )} ({tool}): {changed} bones{( missing > 0 ? $", {missing} this character has not" : "" )}";
            }
            else {
                PoseLayer.Load( path );
                Status = "";
            }
            KeyedOnly = true;
            Changed();
        }
        catch( Exception e ) { Status = e.Message; }
    }

    /// <summary>A file to load once the preview character has a skeleton (command line).</summary>
    public string? Pending;
    private float MapZoom = 1;
    private Vector2 MapCentre;

    /// <summary>
    /// The character's bones seen from the front, as a map to click: the whole body, or zoomed in on a hand with the wheel.
    /// </summary>
    private void Map( ActorRig caster, Standalone.Core.HavokSkeleton skeleton ) {
        var size = new Vector2( ImGui.GetContentRegionAvail().X, 260 * ImGuiHelpers.GlobalScale );
        var corner = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton( "##map", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight );
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled( corner, corner + size, 0xFF1E1E1E, 4 );
        var inverse = Quaternion.Inverse( caster.Rotation );
        var places = new Vector2[skeleton.Count];
        for( var i = 0; i < skeleton.Count; i++ ) {
            var local = Vector3.Transform( caster.Bone( skeleton.Names[i] ) - caster.Position, inverse );
            places[i] = new Vector2( -local.X, -local.Y ); // seen from the front: its left on the right
        }
        var height = 2f; // metres shown at zoom 1
        var scale = size.Y / height * MapZoom;
        var middle = corner + size / 2;
        Vector2 Screen( Vector2 p ) => middle + ( p - MapCentre - new Vector2( 0, -1 ) ) * scale;
        if( hovered && ImGui.GetIO().MouseWheel != 0 ) {
            var before = ( ImGui.GetMousePos() - middle ) / scale + MapCentre + new Vector2( 0, -1 );
            MapZoom = Math.Clamp( MapZoom * MathF.Pow( 1.25f, ImGui.GetIO().MouseWheel ), 0.5f, 30 );
            scale = size.Y / height * MapZoom;
            MapCentre = before - ( ImGui.GetMousePos() - middle ) / scale - new Vector2( 0, -1 );
        }
        if( hovered && ImGui.IsMouseDragging( ImGuiMouseButton.Right ) ) MapCentre -= ImGui.GetIO().MouseDelta / scale;
        draw.PushClipRect( corner, corner + size, true );
        string? near = null;
        var best = 9f;
        for( var i = 0; i < skeleton.Count; i++ ) {
            var at = Screen( places[i] );
            if( skeleton.Parents[i] >= 0 ) draw.AddLine( Screen( places[skeleton.Parents[i]] ), at, 0x50FFFFFF );
            var name = skeleton.Names[i];
            var chosen = name == Bone;
            draw.AddCircle( at, chosen ? 6 : 4, chosen ? 0xFF40D0FF : PoseLayer.Bones.ContainsKey( name ) ? 0xFF60A0FF : 0xC0D0D0D0, 0, chosen ? 2.5f : 1.2f );
            var d = Vector2.Distance( at, ImGui.GetMousePos() );
            if( d < best ) (best, near) = (d, name);
        }
        if( hovered && near != null ) {
            draw.AddText( ImGui.GetMousePos() + new Vector2( 12, -4 ), 0xFFFFFFFF, near + ( BoneNames.Of( near ) is { } c ? " " + c : "" ) );
            if( ImGui.IsItemClicked( ImGuiMouseButton.Left ) ) { Bone = near; Reveal = true; }
        }
        draw.AddText( corner + new Vector2( 6, 4 ), 0xFF909090, Gui.T( "正面图：点骨骼选中，滚轮放大，右键拖动¦Front view: click a bone, wheel zooms, right drag pans" ) );
        draw.PopClipRect();
    }

    private Vector2? Turning;

    /// <summary>A ball to turn the bone with: drag sideways for Y, up and down for X, with Shift for Z.</summary>
    private bool Trackball( ref Vector3 degrees ) {
        var side = 120 * ImGuiHelpers.GlobalScale;
        var corner = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton( "##ball", new Vector2( side ) );
        var draw = ImGui.GetWindowDrawList();
        var middle = corner + new Vector2( side / 2 );
        var r = side / 2 - 4;
        draw.AddCircleFilled( middle, r, 0xFF262626 );
        var q = PoseLayer.Rotation( degrees );
        // The bone's three axes as rings, turned as it is: red X, green Y, blue Z
        foreach( var (axis, colour) in new[] { (Vector3.UnitX, 0xFF4040E0u), (Vector3.UnitY, 0xFF40D040u), (Vector3.UnitZ, 0xFFE07030u) } ) {
            var normal = Vector3.Transform( axis, q );
            var u = Vector3.Normalize( Vector3.Cross( normal, MathF.Abs( normal.Y ) < 0.9f ? Vector3.UnitY : Vector3.UnitX ) );
            var v = Vector3.Cross( normal, u );
            Vector2? last = null;
            for( var k = 0; k <= 48; k++ ) {
                var a = k / 48f * MathF.Tau;
                var p = u * MathF.Cos( a ) + v * MathF.Sin( a );
                var at = middle + new Vector2( p.X, -p.Y ) * r;
                if( last is { } l ) draw.AddLine( l, at, p.Z >= 0 ? colour : colour & 0x60FFFFFF, p.Z >= 0 ? 2 : 1 );
                last = at;
            }
        }
        ImGui.SameLine();
        ImGui.BeginGroup();
        Gui.TextDisabled( "拖动球来转动：左右 Y，上下 X，按住 Shift 为 Z¦Drag the ball: sideways turns Y, up and down X, Shift for Z" );
        ImGui.EndGroup();
        var active = ImGui.IsMouseDown( ImGuiMouseButton.Left ) && Turning != null;
        if( ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && Vector2.Distance( ImGui.GetMousePos(), middle ) <= r ) Turning = ImGui.GetMousePos();
        if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Turning = null;
        if( !active ) return false;
        var delta = ImGui.GetIO().MouseDelta * 0.6f;
        if( delta == Vector2.Zero ) return false;
        if( ImGui.GetIO().KeyShift ) degrees.Z -= delta.X;
        else { degrees.Y += delta.X; degrees.X += delta.Y; }
        return true;
    }
    private string Status = "";

    /// <summary>The bone of the other side: _l and _r.</summary>
    private static string Mirror( string bone ) => bone.EndsWith( "_l" ) ? bone[..^2] + "_r" : bone.EndsWith( "_r" ) ? bone[..^2] + "_l" : bone;

    /// <summary>A strip of the animation with a mark at each key of the bone; click a mark to go there.</summary>
    private void DrawKeys() {
        var keys = PoseLayer.Bones.GetValueOrDefault( Bone! ) ?? [];
        var length = Math.Max( 1, Math.Max( Playback.Host?.Length ?? 60, keys.Count > 0 ? keys[^1].Frame : 0 ) );
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight();
        ImGui.InvisibleButton( "##strip", new Vector2( width, height ) );
        draw.AddRectFilled( start, start + new Vector2( width, height ), 0xFF2A2A2A, 3 );
        float X( float f ) => start.X + 6 + f / length * ( width - 12 );
        draw.AddLine( new Vector2( X( Frame ), start.Y ), new Vector2( X( Frame ), start.Y + height ), 0xFFE0C040, 2 );
        int? hit = null;
        foreach( var key in keys ) {
            var at = new Vector2( X( key.Frame ), start.Y + height / 2 );
            var over = Vector2.Distance( ImGui.GetMousePos(), at ) < 7;
            if( over ) hit = key.Frame;
            draw.AddQuadFilled( at + new Vector2( 0, -6 ), at + new Vector2( 6, 0 ), at + new Vector2( 0, 6 ), at + new Vector2( -6, 0 ), key.Frame == Frame ? 0xFFFFFFFF : over ? 0xFF80C0FF : 0xFF3080F0 );
        }
        if( ImGui.IsItemClicked( ImGuiMouseButton.Left ) ) Playback.Host?.Seek( hit ?? ( int )MathF.Round( ( ImGui.GetMousePos().X - start.X - 6 ) / ( width - 12 ) * length ) );
        if( hit is { } frame && ImGui.IsItemClicked( ImGuiMouseButton.Right ) ) { PoseLayer.RemoveKey( Bone!, frame ); Changed(); }
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "点击跳到那一帧；右键删掉关键帧¦Click to go to the frame; right click removes a key" );
        Gui.TextDisabled( keys.Count == 0 ? "这根骨骼没有改动¦This bone is unchanged" : keys.Count == 1 ? "一个改动，整段动画都一样¦One change, the same all through" : $"{keys.Count} 个关键帧：{string.Join( ", ", keys.Select( k => k.Frame ) )}¦{keys.Count} keys: {string.Join( ", ", keys.Select( k => k.Frame ) )}" );
    }

    /// <summary>Every bone as a dot over the preview; a click picks the nearest.</summary>
    private void DrawBones( ImDrawListPtr draw, bool hovered ) {
        if( preview.Caster is not { Skeleton: { } skeleton } caster ) return;
        var mouse = ImGui.GetMousePos();
        string? nearest = null;
        var best = 10f;
        for( var i = 0; i < skeleton.Count; i++ ) {
            var name = skeleton.Names[i];
            if( preview.ScreenOf( caster.Bone( name ) ) is not { } at ) continue;
            var parent = skeleton.Parents[i];
            if( parent >= 0 && preview.ScreenOf( caster.Bone( skeleton.Names[parent] ) ) is { } up ) draw.AddLine( up, at, 0x60FFFFFF );
            var chosen = name == Bone;
            var keyed = PoseLayer.Bones.ContainsKey( name );
            draw.AddCircleFilled( at, chosen ? 5 : 2.5f, chosen ? 0xFF40D0FF : keyed ? 0xFF60A0FF : 0xB0FFFFFF );
            var distance = Vector2.Distance( at, mouse );
            if( distance < best ) (best, nearest) = (distance, name);
        }
        if( hovered && nearest != null ) {
            if( preview.ScreenOf( caster.Bone( nearest ) ) is { } at ) draw.AddText( at + new Vector2( 8, -8 ), 0xFFFFFFFF, nearest + ( BoneNames.Of( nearest ) is { } c ? " " + c : "" ) );
            if( ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && ImGui.GetIO().KeyAlt ) { Bone = nearest; Reveal = true; }
        }
    }
}
