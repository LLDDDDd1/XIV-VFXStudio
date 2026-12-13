using System.Numerics;
using Dalamud.Interface;
using VfxEditor.Standalone.Core;
using Hexa.NET.ImGui;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// The pose studio: poses the preview character bone by bone, as Brio does in the game, and keys it over time as Spine
/// does. Bones are picked on a body map in pages (body, face, hands, tail) or in the preview, turned, moved and sized
/// with handles in the preview (Blender's pose mode keys: R, G, S) or by numbers, singly, linked or mirrored, with IK for
/// arms and legs. The keys show in the pose timeline; any frame can be written out as a Brio pose.
/// </summary>
internal sealed partial class PoseWindow {
    public const string Title = "动作¦Pose###Pose";
    public bool IsOpen;
    public int Front;

    private readonly PreviewWindow preview;
    public PreviewWindow Preview => preview;
    private readonly IntPtr owner;
    private readonly PoseGizmo Gizmo = new();
    private readonly PoseTimeline Timeline;

    /// <summary>Chosen bones, the first one the one the handles and fields work on.</summary>
    public readonly List<string> Chosen = [];
    private string? Bone => Chosen.Count > 0 ? Chosen[0] : null;
    public Standalone.Core.HavokSkeleton? Skeleton => preview.Caster?.Skeleton;

    /// <summary>The chosen bones move together by the same amount (else only the first).</summary>
    private bool Together;
    /// <summary>How the other side's bone follows.</summary>
    private PoseTools.Side Follow = PoseTools.Side.Mirror;
    public bool AutoKey = true;
    private bool ShowBones = true, KeyedOnly, PoseMode = true, Ik, ShowList;
    private int IkDepth = 2, IkIterations = 12;
    private PoseTools.Page Page = PoseTools.Page.Body;
    private string Query = "";
    private string Status = "";
    private bool StatusBad;

    public PoseWindow( PreviewWindow preview, IntPtr owner ) {
        this.preview = preview;
        this.owner = owner;
        Timeline = new( this );
    }

    private static int Frame => Playback.Host?.Frame ?? 0;

    public void ShowTimeline( bool curves = false ) => (Timeline.IsOpen, Timeline.Graph) = (true, curves);

    public void Say( string text, bool bad = false ) => (Status, StatusBad) = (Gui.T( text ), bad);

    public void Draw() {
        var posing = IsOpen && PoseMode;
        preview.PoseMode = posing;
        preview.Above = IsOpen && ( ShowBones || posing ) ? Overlay : null;
        preview.Grabbing = () => IsOpen && ( Gizmo.Dragging || IkDrag != null || PointDrag != null || ControllerPress != null || ControllerHovered != null && ImGui.IsMouseDown( ImGuiMouseButton.Left ) );
        if( Skeleton is { } skeleton ) PoseTools.Skeleton = skeleton;
        ExportPending();
        SyncLive();
        if( !IsOpen ) return;
        var raised = Front > 0;
        if( Front > 0 ) { Front--; ImGui.SetNextWindowFocus(); }
        ImGui.SetNextWindowSize( new Vector2( 540, 980 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen ) ) {
            if( ImGui.IsWindowFocused( ImGuiFocusedFlags.RootAndChildWindows ) && !ImGui.GetIO().WantTextInput ) SharedKeys();
            Body();
        }
        ImGui.End();
        LookPopup();
        // The studio docked in the main window comes forward with it; the timeline floating over it stays in sight
        if( raised && Timeline.IsOpen ) ImGui.SetNextWindowFocus();
        Timeline.Draw();
    }

    // ===== Live in the game (through the VFX Studio plugin and Brio) =====

    private bool LiveGame;
    private int LiveBusy;
    private double LiveSum = double.NaN;
    private DateTime LiveSentAt;

    private void ToggleLive() {
        LiveGame = !LiveGame;
        LiveSum = double.NaN;
        if( LiveGame ) { Say( "已开始同步到游戏：在游戏里进入集体动作并选中角色¦Live in game: enter group pose and choose the character" ); return; }
        System.Threading.Tasks.Task.Run( () => {
            try { GameBridge.Pose( "", release: true ); }
            catch { }
        } );
    }

    /// <summary>Each frame: a pose that changed goes to the game, at most ~12 times a second and one at a time.</summary>
    private void SyncLive() {
        if( !LiveGame || preview.Caster is not { Skeleton: { } skeleton, Pose: { } pose } ) return;
        if( LiveBusy != 0 || DateTime.UtcNow - LiveSentAt < TimeSpan.FromSeconds( 0.08 ) ) return;
        var sum = 0.0;
        for( var i = 0; i < pose.Length; i++ ) sum += ( pose[i].M11 + pose[i].M22 * 3 + pose[i].M13 * 7 + pose[i].M41 * 11 + pose[i].M42 * 13 + pose[i].M43 * 17 ) * ( i + 1 );
        if( sum == LiveSum ) return;
        LiveSum = sum;
        LiveSentAt = DateTime.UtcNow;
        var (json, _) = PoseTools.PoseJson( skeleton, ( System.Numerics.Matrix4x4[] )pose.Clone(), "VFX Studio live", indented: false );
        LiveBusy = 1;
        System.Threading.Tasks.Task.Run( () => {
            try { GameBridge.Pose( json ); }
            catch( Exception e ) {
                LiveGame = false;
                Say( $"同步到游戏已停止：{e.Message}¦Live in game stopped: {e.Message}", true );
            }
            finally { LiveBusy = 0; }
        } );
    }

    /// <summary>After a change: playback stops (as in Brio) so the key lands on the frame shown, and the pose is worked out again.</summary>
    public void Changed() {
        if( Playback.Host is { } host ) {
            host.Playing = false;
            host.Seek( host.Frame );
        }
    }

    public void Choose( string bone, bool add, bool reveal = true ) {
        if( add ) {
            if( !Chosen.Remove( bone ) ) Chosen.Insert( 0, bone );
        }
        else {
            Chosen.Clear();
            Chosen.Add( bone );
        }
        if( reveal ) Reveal = true;
        if( PoseTools.PageOf( bone ) is var page && !PoseTools.OnPage( bone, Page ) ) { Page = page; Framed = false; }
    }

    /// <summary>The studio's keys, where it or the preview has the keyboard: Blender's R G S for the handles, T for their axes, K to key.</summary>
    public void SharedKeys() {
        var frame = ImGui.GetFrameCount();
        if( EffectSelection.Key( ImGuiKey.Z, ctrl: true ) && Playback.LastUndoFrame != frame ) { Playback.LastUndoFrame = frame; PoseLayer.Undo(); Changed(); }
        else if( ( EffectSelection.Key( ImGuiKey.Y, ctrl: true ) || EffectSelection.Key( ImGuiKey.Z, ctrl: true, shift: true ) ) && Playback.LastUndoFrame != frame ) { Playback.LastUndoFrame = frame; PoseLayer.Redo(); Changed(); }
        else if( EffectSelection.Key( ImGuiKey.R ) ) Gizmo.Mode = PoseGizmo.Tool.Rotate;
        else if( EffectSelection.Key( ImGuiKey.G ) || EffectSelection.Key( ImGuiKey.W ) ) Gizmo.Mode = PoseGizmo.Tool.Move;
        else if( EffectSelection.Key( ImGuiKey.S ) ) Gizmo.Mode = PoseGizmo.Tool.Scale;
        else if( EffectSelection.Key( ImGuiKey.T ) ) Gizmo.Frame = ( PoseGizmo.Space )( ( ( int )Gizmo.Frame + 1 ) % 3 );
        else if( EffectSelection.Key( ImGuiKey.K ) && Chosen.Count > 0 ) { PoseLayer.Remember(); PoseLayer.KeyAll( Frame, Chosen ); Changed(); }
        else if( EffectSelection.Key( ImGuiKey.M ) ) Follow = ( PoseTools.Side )( ( ( int )Follow + 1 ) % 4 );
        else if( EffectSelection.Key( ImGuiKey.UpArrow, ctrl: true ) && Bone != null && Skeleton is { } sk && sk.IndexOf( Bone ) is >= 0 and var i && sk.Parents[i] >= 0 ) Choose( sk.Names[sk.Parents[i]], false );
    }

    // ===== The window =====

    private void Body() {
        if( Pending != null && preview.Caster is { Skeleton: { } ready } rig ) {
            Load( Pending, rig, ready );
            Pending = null;
            if( PendingFrame is { } goTo && Playback.Host is { } host ) { host.Playing = false; host.Seek( goTo ); PendingFrame = null; }
        }
        if( preview.Caster is not { Skeleton: { } skeleton } caster ) {
            Modern.Hint( FontAwesomeIcon.InfoCircle, "预览里的角色还没有骨架：在“角色”里选一个种族，或播放一个技能¦The preview character has no skeleton yet: choose a race under Actors, or play a skill", Modern.Amber );
            return;
        }
        Toolbar( caster, skeleton );
        if( Status.Length > 0 ) {
            ImGui.PushStyleColor( ImGuiCol.Text, StatusBad ? Modern.Red : Modern.Green );
            ImGui.TextWrapped( Status );
            ImGui.PopStyleColor();
        }
        ImGui.Spacing();
        Pages();
        BodyMap( caster, skeleton );
        Search( skeleton );
        ImGui.Spacing();
        Inspector( skeleton );
        ImGui.Spacing();
        LayersCard( skeleton );
        LibraryCard( caster, skeleton );
        IkCard( skeleton );
        PhysicsCard( caster, skeleton );
        ConstraintsCard( caster, skeleton );
        FeetCard( caster, skeleton );
        MocapCard( skeleton );
        Bake();
    }

    private void Toolbar( ActorRig caster, Standalone.Core.HavokSkeleton skeleton ) {
        // Files and the whole pose
        if( Modern.Icon( FontAwesomeIcon.Undo, "撤销 (Ctrl+Z)¦Undo (Ctrl+Z)", "undo" ) && PoseLayer.CanUndo ) { PoseLayer.Undo(); Changed(); }
        Modern.Flow();
        if( Modern.Icon( FontAwesomeIcon.Redo, "重做 (Ctrl+Y)¦Redo (Ctrl+Y)", "redo" ) && PoseLayer.CanRedo ) { PoseLayer.Redo(); Changed(); }
        Modern.Flow( "导入姿势…¦Import pose…", true );
        if( Modern.Secondary( FontAwesomeIcon.FileImport, "导入姿势…¦Import pose…" ) && NativeDialogs.OpenFile( owner, "Brio / Anamnesis / Ktisis 姿势或本程序的姿势¦Brio, Anamnesis, Ktisis or this editor's pose", "*.pose;*.json" ) is { Length: > 0 } load ) {
            PoseLayer.Remember();
            Load( load, caster, skeleton );
        }
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "Brio、Anamnesis、Ktisis 的 .pose，或这里保存的 .json。自动关键帧开着时记在当前帧¦A .pose of Brio, Anamnesis or Ktisis, or a .json saved here. Keyed at this frame with Auto key on" );
        Modern.Flow( "导出 Brio 姿势…¦Export Brio pose…" );
        if( Modern.Primary( FontAwesomeIcon.FileExport, "导出 Brio 姿势…¦Export Brio pose…", Modern.Blue ) ) ExportAt( Frame );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把当前帧的整个姿势存成 Brio 的 .pose，在游戏里用 Brio 直接读取。时间轴上也可以选任意一帧导出¦Saves the whole pose at this frame as a Brio .pose to load in the game. Any frame can be exported from the timeline too" );
        Modern.Flow( "同步到游戏¦Live in game" );
        if( Modern.Primary( LiveGame ? FontAwesomeIcon.Link : FontAwesomeIcon.Unlink, "同步到游戏¦Live in game", LiveGame ? Modern.Green : Modern.Grey ) ) ToggleLive();
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "开着时，这里的姿势（包括播放中的每一帧）实时摆到游戏里集体动作中选中的角色身上。需要游戏里装好 VFX Studio 和 Brio 插件并进入集体动作。关掉时角色恢复原样¦While on, the pose here (every frame while playing too) is put on the character chosen in the game's group pose, live. Needs the VFX Studio and Brio plugins in the game and group pose. Turning it off lets the character go" );
        Modern.Flow( 32 * ImGuiHelpers.GlobalScale );
        if( Modern.Icon( FontAwesomeIcon.Save, "保存关键帧（.json，可以再读回来）¦Save the keys (.json, to load again)", "save" ) && NativeDialogs.SaveFile( owner, "姿势关键帧¦Pose keys", "json", "pose.json" ) is { } save ) {
            PoseLayer.Save( save );
            Say( $"已保存 {Path.GetFileName( save )}¦Saved {Path.GetFileName( save )}" );
        }
        Modern.Flow( 32 * ImGuiHelpers.GlobalScale );
        if( Modern.Icon( FontAwesomeIcon.ExchangeAlt, "镜像姿势…¦Mirror the pose…", "mirror", Modern.Purple ) ) ImGui.OpenPopup( "##mirror" );
        if( ImGui.BeginPopup( "##mirror" ) ) {
            if( Gui.Selectable( "左侧 → 右侧¦Left → right" ) ) { PoseLayer.Remember(); PoseTools.MirrorPose( "_l" ); Changed(); }
            if( Gui.Selectable( "右侧 → 左侧¦Right → left" ) ) { PoseLayer.Remember(); PoseTools.MirrorPose( "_r" ); Changed(); }
            if( Gui.Selectable( "整体翻转¦Flip the whole pose" ) ) { PoseLayer.Remember(); PoseTools.MirrorPose(); Changed(); }
            ImGui.EndPopup();
        }
        Modern.Flow( 32 * ImGuiHelpers.GlobalScale );
        if( Modern.Icon( FontAwesomeIcon.TrashRestore, "重置姿势（清除所有改动）¦Reset the pose (clear every change)", "reset", Modern.Red ) ) { PoseLayer.Remember(); PoseLayer.Clear(); Changed(); }
        Modern.Flow( 32 * ImGuiHelpers.GlobalScale );
        var playing = Playback.Host?.Playing == true;
        if( Modern.Icon( playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, playing ? "冻结（暂停播放）¦Freeze (pause)" : "播放¦Play", "play", playing ? Modern.Green : null ) && Playback.Host is { } host ) host.Playing = !host.Playing;
        Modern.Flow( "时间轴¦Timeline" );
        if( Modern.Primary( FontAwesomeIcon.Stream, "时间轴¦Timeline", Timeline.IsOpen ? Modern.Amber : Modern.Grey ) ) Timeline.IsOpen = !Timeline.IsOpen;

        // The handles: tool, axes, what follows, keying
        ImGui.Spacing();
        var s = ImGuiHelpers.GlobalScale;
        foreach( var (tool, icon, name) in new[] { (PoseGizmo.Tool.Rotate, FontAwesomeIcon.SyncAlt, "旋转 R¦Turn R"), (PoseGizmo.Tool.Move, FontAwesomeIcon.ArrowsAlt, "移动 G¦Move G"), (PoseGizmo.Tool.Scale, FontAwesomeIcon.Expand, "缩放 S¦Size S") } ) {
            if( tool != PoseGizmo.Tool.Rotate ) Modern.Flow( name );
            if( Modern.Primary( icon, name, Gizmo.Mode == tool ? Modern.Blue : Modern.Grey ) ) Gizmo.Mode = tool;
        }
        foreach( var (space, name) in new[] { (PoseGizmo.Space.Local, "本地¦Local"), (PoseGizmo.Space.Parent, "父级¦Parent"), (PoseGizmo.Space.World, "世界¦World") } ) {
            Modern.Flow( name );
            if( Modern.Primary( FontAwesomeIcon.Crosshairs, name, Gizmo.Frame == space ? Modern.Green : Modern.Grey ) ) Gizmo.Frame = space;
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "手柄的轴向（T 键切换）¦The handles' axes (T switches)" );
        }
        FollowButtons();
        Modern.Flow( "自动关键帧¦Auto key" );
        var autoKey = AutoKey;
        if( Modern.Primary( FontAwesomeIcon.Circle, "自动关键帧¦Auto key", autoKey ? Playback.RecordColorV : Modern.Grey ) ) AutoKey = !AutoKey;
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "开：改动记在当前帧，帧之间过渡。关：没有关键帧的骨骼改动对整段动画都一样（像 LivePose）¦On: a change is keyed at this frame and eases between keys. Off: a bone without keys changes the same all through, as LivePose does" );
        Modern.Flow( "姿势模式¦Pose mode" );
        if( Modern.Primary( FontAwesomeIcon.Bone, "姿势模式¦Pose mode", PoseMode ? Modern.Blue : Modern.Grey ) ) PoseMode = !PoseMode;
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "开：预览里点骨骼选中，拖手柄摆姿势（特效的选择暂停）。关：预览照常选特效¦On: clicks in the preview choose bones and the handles pose them (effect picking pauses). Off: the preview picks effects as usual" );
        ViewButtons();
        _ = s;
    }

    // ===== Pages and the body map =====

    private bool Framed;
    private bool MapFollowsView = true;
    private Vector3 MapFacing;
    private float MapZoom = 1;
    private Vector2 MapCentre;

    private void Pages() {
        foreach( var (page, icon, name) in new[] { (PoseTools.Page.Body, FontAwesomeIcon.Child, "身体¦Body"), (PoseTools.Page.Face, FontAwesomeIcon.Smile, "脸¦Face"), (PoseTools.Page.Hands, FontAwesomeIcon.HandPaper, "手¦Hands"), (PoseTools.Page.Tail, FontAwesomeIcon.Feather, "尾巴¦Tail"), (PoseTools.Page.Extra, FontAwesomeIcon.PuzzlePiece, "扩展¦Extra"), (PoseTools.Page.Ivcs, FontAwesomeIcon.Dna, "IVCS"), (PoseTools.Page.All, FontAwesomeIcon.Sitemap, "全部¦All") } ) {
            // The IVCS page only with an IVCS skeleton (a base mod in the character panel)
            if( page == PoseTools.Page.Ivcs && Skeleton?.Names.Any( n => PoseTools.PageOf( n ) == PoseTools.Page.Ivcs ) != true ) continue;
            if( Modern.Primary( icon, name, Page == page ? Modern.Blue : new Vector4( 0.25f, 0.27f, 0.31f, 1 ) ) ) { Page = page; Framed = false; }
            Modern.Flow( page == PoseTools.Page.All ? 30 * ImGuiHelpers.GlobalScale : Modern.Width( "扩展¦Extra" ) );
        }
        if( Modern.Icon( FontAwesomeIcon.Expand, "重新框选这一页的骨骼¦Frame this page's bones again", "frame" ) ) Framed = false;
        ImGui.SameLine();
        if( Modern.Icon( MapFollowsView ? FontAwesomeIcon.Video : FontAwesomeIcon.User, MapFollowsView ? "骨架图：跟预览窗同一个视角（点击改成固定正面）¦Bone map: seen as the preview sees it (click for the front)" : "骨架图：固定从正面看（点击改成跟预览窗同一个视角）¦Bone map: from the front (click to see it as the preview does)", "mapview", MapFollowsView ? Modern.Blue : null ) ) { MapFollowsView = !MapFollowsView; Framed = false; }
    }

    /// <summary>
    /// The page's bones seen from the front, as Brio's posing pages show them: left side blue, right side orange, the
    /// middle white; keyed bones ringed, chosen ones yellow. Click to choose, Ctrl-click to add, wheel zooms, right drag pans.
    /// </summary>
    private void BodyMap( ActorRig caster, Standalone.Core.HavokSkeleton skeleton ) {
        var s = ImGuiHelpers.GlobalScale;
        var size = new Vector2( ImGui.GetContentRegionAvail().X, 340 * s );
        var corner = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton( "##map", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight );
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled( corner, corner + size, 0xFF1B1C20, 8 * s );
        draw.AddRect( corner, corner + size, 0xFF34363C, 8 * s );
        // Seen as the preview sees it (its camera's turn, without the perspective), or straight from the front
        var view = preview.CameraView;
        var inverse = Quaternion.Inverse( caster.Rotation );
        var places = new Vector2[skeleton.Count];
        var shown = new bool[skeleton.Count];
        for( var i = 0; i < skeleton.Count; i++ ) {
            var offset = caster.Bone( skeleton.Names[i] ) - caster.Position;
            if( MapFollowsView ) {
                var seen = Vector3.TransformNormal( offset, view );
                places[i] = new Vector2( seen.X, -seen.Y );
            }
            else {
                var local = Vector3.Transform( offset, inverse );
                places[i] = new Vector2( -local.X, -local.Y ); // from the front: its left on the right
            }
            shown[i] = PoseTools.OnPage( skeleton.Names[i], Page );
        }
        // The camera turned: frame the page again as it is now seen
        var facing = MapFollowsView ? Vector3.Normalize( new Vector3( view.M13, view.M23, view.M33 ) ) : Vector3.UnitZ;
        if( Vector3.Dot( facing, MapFacing ) < 0.9995f ) { MapFacing = facing; Framed = false; }
        if( !Framed ) {
            // Fit the page: the hands page shows both hands, the face page the head
            var on = Enumerable.Range( 0, skeleton.Count ).Where( i => shown[i] ).Select( i => places[i] ).ToList();
            if( on.Count > 0 ) {
                Vector2 min = on.Aggregate( Vector2.Min ), max = on.Aggregate( Vector2.Max );
                var extent = Vector2.Max( max - min, new Vector2( 0.05f ) ) * 1.15f;
                MapZoom = Math.Min( size.X / extent.X, size.Y / extent.Y ) / ( size.Y / 2f );
                MapCentre = ( min + max ) / 2;
            }
            Framed = true;
        }
        var scale = size.Y / 2f * MapZoom;
        var middle = corner + size / 2;
        Vector2 Screen( Vector2 p ) => middle + ( p - MapCentre ) * scale;
        if( hovered && ImGui.GetIO().MouseWheel != 0 ) {
            var before = ( ImGui.GetMousePos() - middle ) / scale + MapCentre;
            MapZoom = Math.Clamp( MapZoom * MathF.Pow( 1.2f, ImGui.GetIO().MouseWheel ), 0.2f, 60 );
            scale = size.Y / 2f * MapZoom;
            MapCentre = before - ( ImGui.GetMousePos() - middle ) / scale;
        }
        if( hovered && ImGui.IsMouseDragging( ImGuiMouseButton.Right ) ) MapCentre -= ImGui.GetIO().MouseDelta / scale;
        draw.PushClipRect( corner, corner + size, true );
        string? near = null;
        var best = 11f * s;
        for( var i = 0; i < skeleton.Count; i++ ) {
            if( !shown[i] ) continue;
            var parent = skeleton.Parents[i];
            if( parent >= 0 && shown[parent] ) draw.AddLine( Screen( places[parent] ), Screen( places[i] ), 0x70FFFFFF, 1.5f * s );
        }
        for( var i = 0; i < skeleton.Count; i++ ) {
            if( !shown[i] ) continue;
            var name = skeleton.Names[i];
            var at = Screen( places[i] );
            var chosen = Chosen.Contains( name );
            var colour = chosen ? 0xFF30E0FFu : PoseTools.IsLeft( name ) ? 0xFFF0A050u : PoseTools.IsRight( name ) ? 0xFF4090F0u : 0xFFE8E8E8u;
            var radius = ( chosen ? 7.5f : 5.5f ) * s;
            draw.AddCircleFilled( at, radius, colour & 0xD0FFFFFF );
            draw.AddCircle( at, radius, 0xFF101010, 0, 1.5f );
            if( PoseLayer.Bones.ContainsKey( name ) ) draw.AddCircle( at, radius + 3 * s, 0xFF3A3AE0, 0, 2 * s );
            if( name == Bone ) draw.AddCircle( at, radius + 6 * s, 0xFF30E0FF, 0, 1.5f * s );
            var d = Vector2.Distance( at, ImGui.GetMousePos() );
            if( d < best ) (best, near) = (d, name);
        }
        if( hovered && near != null ) {
            var label = near + ( BoneNames.Of( near ) is { } c ? "  " + c : "" );
            var at = ImGui.GetMousePos() + new Vector2( 14, -6 );
            draw.AddRectFilled( at - new Vector2( 4, 2 ), at + ImGui.CalcTextSize( label ) + new Vector2( 4, 2 ), 0xE0101010, 4 );
            draw.AddText( at, 0xFFFFFFFF, label );
            if( ImGui.IsItemClicked( ImGuiMouseButton.Left ) ) Choose( near, ImGui.GetIO().KeyCtrl, reveal: true );
        }
        // A legend
        var y = corner.Y + size.Y - ImGui.GetTextLineHeight() - 6 * s;
        var x = corner.X + 8 * s;
        foreach( var (colour, text) in new[] { (0xFFF0A050u, "左¦Left"), (0xFF4090F0u, "右¦Right"), (0xFFE8E8E8u, "中¦Middle"), (0xFF3A3AE0u, "已改动¦Posed") } ) {
            draw.AddCircleFilled( new Vector2( x + 5 * s, y + ImGui.GetTextLineHeight() / 2 ), 4.5f * s, colour );
            draw.AddText( new Vector2( x + 13 * s, y ), 0xFFB0B0B0, Gui.T( text ) );
            x += ImGui.CalcTextSize( Gui.T( text ) ).X + 30 * s;
        }
        draw.AddText( corner + new Vector2( 8, 6 ) * s, 0xFF909090, Gui.T( "点骨骼选中 · Ctrl 多选 · 滚轮缩放 · 右键拖动¦Click a bone · Ctrl adds · wheel zooms · right drag pans" ) );
        draw.PopClipRect();
    }

    private bool Reveal;

    private void Search( Standalone.Core.HavokSkeleton skeleton ) {
        ImGui.SetNextItemWidth( Math.Min( 240 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X ) );
        Gui.InputTextWithHint( "##query", $"{FontAwesomeIcon.Search.ToIconString()}  {Gui.T( "搜索骨骼，例如 j_te / 手¦Search bones, e.g. j_te" )}", ref Query, 64 );
        float Box( string text ) => ImGui.CalcTextSize( Gui.T( text ) ).X + ImGui.GetFrameHeight() + 12 * ImGuiHelpers.GlobalScale;
        Modern.Flow( Box( "只看改过的¦Posed only" ) );
        Gui.Checkbox( "只看改过的¦Posed only", ref KeyedOnly );
        Modern.Flow( Box( "列表¦List" ) );
        Gui.Checkbox( "列表¦List", ref ShowList );
        if( Bone != null && skeleton.IndexOf( Bone ) is >= 0 and var at && skeleton.Parents[at] >= 0 ) {
            Modern.Flow( 32 * ImGuiHelpers.GlobalScale );
            if( Modern.Icon( FontAwesomeIcon.LevelUpAlt, "选父骨骼 (Ctrl+↑)¦Choose the parent (Ctrl+Up)", "parent" ) ) Choose( skeleton.Names[skeleton.Parents[at]], false );
        }
        if( !ShowList && Query.Length == 0 && !KeyedOnly ) return;
        var list = ImGui.GetTextLineHeightWithSpacing() * 9;
        ImGui.BeginChild( "##bones", new Vector2( 0, list ), ImGuiChildFlags.Borders );
        for( var i = 0; i < skeleton.Count; i++ ) {
            var name = skeleton.Names[i];
            var keyed = PoseLayer.Bones.ContainsKey( name );
            if( KeyedOnly && !keyed ) continue;
            if( Query.Length > 0 && !name.Contains( Query, StringComparison.OrdinalIgnoreCase ) && !( BoneNames.Of( name )?.Contains( Query ) ?? false ) ) continue;
            var depth = 0;
            for( var p = skeleton.Parents[i]; p >= 0 && depth < 12; p = skeleton.Parents[p] ) depth++;
            var label = $"{new string( ' ', Query.Length > 0 || KeyedOnly ? 0 : depth )}{( keyed ? "● " : "" )}{name}{( BoneNames.Of( name ) is { } cn ? "  " + cn : "" )}";
            if( ImGui.Selectable( $"{label}##{i}", Chosen.Contains( name ) ) ) Choose( name, ImGui.GetIO().KeyCtrl, reveal: false );
            if( name == Bone && Reveal ) { ImGui.SetScrollHereY( 0.5f ); Reveal = false; }
        }
        ImGui.EndChild();
    }

    // ===== The chosen bone =====

    private void Inspector( Standalone.Core.HavokSkeleton skeleton ) {
        if( Bone == null || skeleton.IndexOf( Bone ) < 0 ) {
            Modern.Hint( FontAwesomeIcon.MousePointer, "在上面的图里点一根骨骼，或在预览里点它¦Click a bone on the map above, or in the preview" );
            return;
        }
        Modern.Card( "##inspector", () => {
            var s = ImGuiHelpers.GlobalScale;
            Modern.Title( $"{Bone}{( BoneNames.Of( Bone ) is { } c ? "  " + c : "" )}", 1.15f );
            Modern.Chip( PoseTools.IsLeft( Bone ) ? "左侧¦Left" : PoseTools.IsRight( Bone ) ? "右侧¦Right" : "中间¦Middle", PoseTools.IsLeft( Bone ) ? Modern.Blue : PoseTools.IsRight( Bone ) ? Modern.Amber : Modern.Grey );
            ImGui.SameLine();
            Modern.Chip( $"第 {Frame} 帧¦Frame {Frame}", Modern.Grey, FontAwesomeIcon.Clock );
            if( Chosen.Count > 1 ) { ImGui.SameLine(); Modern.Chip( $"另选了 {Chosen.Count - 1} 根¦{Chosen.Count - 1} more chosen", Modern.Amber, FontAwesomeIcon.Link ); }
            if( PoseLayer.Bones.TryGetValue( Bone, out var keys ) ) { ImGui.SameLine(); Modern.Chip( $"{keys.Count} 个关键帧¦{keys.Count} keys", Playback.RecordColorV, FontAwesomeIcon.Key ); }

            var now = PoseLayer.At( Bone, Frame );
            var (t, m, z) = (now.Turn, now.Move, now.Size);
            var changed = Trackball( ref t );
            ImGui.SetNextItemWidth( -90 * s );
            changed |= Scrub.Float3( "旋转°¦Turn°", ref t, "%.1f" );
            ImGui.SetNextItemWidth( -90 * s );
            changed |= Scrub.Float3( "移动¦Move", ref m, "%.3f" );
            var size = Vector3.One + z;
            ImGui.SetNextItemWidth( -90 * s );
            if( Scrub.Float3( "缩放¦Size", ref size, "%.2f" ) ) { z = size - Vector3.One; changed = true; }
            if( changed ) {
                if( !Editing ) PoseLayer.Remember();
                Editing = true;
                Apply( skeleton, now, new( t, m, z ) );
            }
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Editing = false;

            BreakdownRow();
            if( Modern.Primary( FontAwesomeIcon.Key, "打关键帧 (K)¦Key (K)", Playback.RecordColorV ) ) { PoseLayer.Remember(); PoseLayer.KeyAll( Frame, Chosen ); Changed(); }
            ImGui.SameLine();
            if( Modern.Secondary( FontAwesomeIcon.Undo, "归零¦Reset" ) ) { PoseLayer.Remember(); Apply( skeleton, now, default ); }
            ImGui.SameLine();
            if( Modern.Secondary( FontAwesomeIcon.Eraser, "清除这根骨骼¦Clear bone" ) ) { PoseLayer.Remember(); foreach( var b in Chosen ) PoseLayer.Clear( b ); Changed(); }
            var other = PoseTools.MirrorBone( Bone );
            if( other != Bone && skeleton.IndexOf( other ) >= 0 ) {
                ImGui.SameLine();
                if( Modern.Secondary( FontAwesomeIcon.ExchangeAlt, "镜像到另一侧¦Mirror across" ) ) {
                    PoseLayer.Remember();
                    PoseLayer.Clear( other );
                    foreach( var key in PoseLayer.Bones.GetValueOrDefault( Bone ) ?? [] ) {
                        PoseLayer.Set( other, key.Frame, PoseTools.MirrorChange( Bone, new( key.Turn, key.Move, key.Size ) ), true, key.Channels );
                        var made = PoseLayer.Bones[other].Find( k => k.Frame == key.Frame )!;
                        (made.Ease, made.Curve) = (key.Ease, key.Curve?.ToArray());
                    }
                    Changed();
                }
            }
        } );
    }

    private bool Editing;

    /// <summary>Sets the first chosen bone's change, and what follows it: the other chosen bones by the same amount, or the other side.</summary>
    private void Apply( Standalone.Core.HavokSkeleton skeleton, PoseLayer.Change before, PoseLayer.Change after ) {
        var bones = Together ? Chosen : [Bone!];
        foreach( var bone in bones ) {
            var was = PoseLayer.At( bone, Frame );
            var change = bone == Bone ? after : new PoseLayer.Change( was.Turn + after.Turn - before.Turn, was.Move + after.Move - before.Move, was.Size + after.Size - before.Size );
            var channels = PoseLayer.Differs( before, after ) | PoseLayer.Differs( was, change );
            if( channels == 0 ) channels = PoseLayer.AllKeys;
            PoseLayer.Set( bone, Frame, change, AutoKey, channels );
            var other = PoseTools.MirrorBone( bone );
            if( Follow != PoseTools.Side.None && other != bone && skeleton.IndexOf( other ) >= 0 ) PoseLayer.Set( other, Frame, PoseTools.OtherSide( Follow, bone, change ), AutoKey, channels );
        }
        Changed();
    }

    private void IkCard( Standalone.Core.HavokSkeleton skeleton ) {
        if( ShowCard == "ik" ) ImGui.SetNextItemOpen( true );
        var open = ImGui.CollapsingHeader( $"{FontAwesomeIcon.ProjectDiagram.ToIconString()}  IK / FK", ImGuiTreeNodeFlags.DefaultOpen );
        if( ShowCard == "ik" ) { ImGui.SetScrollHereY( 0 ); ShowCard = null; }
        if( !open ) return;
        IkChains( skeleton );
        ImGui.Spacing();
        Modern.Title( "拖动时的临时 IK¦IK while dragging", 1.1f );
        Gui.Checkbox( "IK：拖动末端骨骼时带动整条骨骼链¦IK: moving an end bone bends its chain", ref Ik );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "关（FK）：每根骨骼单独旋转。开（IK）：用移动工具 (G) 拖手、脚这样的末端骨骼，上面几节骨骼会跟着弯曲去够它¦Off (FK): each bone turns by itself. On (IK): drag an end bone such as a hand or foot with the move tool (G) and the bones above bend to reach" );
        var sliderWidth = Math.Min( 160 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize( Gui.T( "迭代¦Iterations" ) ).X - 16 * ImGuiHelpers.GlobalScale );
        ImGui.SetNextItemWidth( sliderWidth );
        Gui.SliderInt( "链长¦Chain length", ref IkDepth, 1, 6 );
        Modern.Flow( sliderWidth + ImGui.CalcTextSize( Gui.T( "迭代¦Iterations" ) ).X + 8 * ImGuiHelpers.GlobalScale );
        ImGui.SetNextItemWidth( sliderWidth );
        Gui.SliderInt( "迭代¦Iterations", ref IkIterations, 1, 40 );
        if( Bone != null && skeleton.IndexOf( Bone ) is >= 0 and var i ) {
            var chain = new List<string>();
            for( var p = skeleton.Parents[i]; p >= 0 && chain.Count < IkDepth; p = skeleton.Parents[p] ) chain.Add( skeleton.Names[p] );
            Gui.TextDisabled( $"会弯曲：{string.Join( " → ", chain )}¦Bends: {string.Join( " → ", chain )}" );
            if( Ik && Gizmo.Mode != PoseGizmo.Tool.Move ) {
                ImGui.SameLine();
                if( Gui.SmallButton( "切到移动工具¦Use the move tool" ) ) Gizmo.Mode = PoseGizmo.Tool.Move;
            }
        }
    }

    private void Bake() {
        if( !ImGui.CollapsingHeader( $"{FontAwesomeIcon.FileVideo.ToIconString()}  {Gui.T( "写入游戏动作 (pap)¦Write into the game animation (.pap)" )}" ) ) return;
        var motion = preview.PlayingSkill?.Skill is { } skill ? skill.Motions.Where( m => m.Start <= Frame ).OrderByDescending( m => m.Start ).FirstOrDefault() ?? skill.Motions.FirstOrDefault() : null;
        ImGui.BeginDisabled( motion == null || !PoseLayer.Any );
        if( Gui.Button( motion == null ? "写入动作（先播放一个技能）¦Write into the animation (play a skill first)" : $"写入动作 {motion.Clip.Name}¦Write into {motion.Clip.Name}" ) && motion != null ) {
            if( preview.PlayingSkill!.Skill.PapOf( motion ) is { } pap ) {
                PapMotionPanel.Bake = (motion.Clip.Name, motion.Start, motion.From, motion.Speed);
                preview.EditMotion( pap, motion.Clip.Name );
                Say( "已在动作编辑器里写入；导出模组时会带上¦Written in the animation editor; it goes into the exported mod" );
            }
            else Say( "找不到这段动作的 pap¦The animation's .pap was not found", true );
        }
        ImGui.EndDisabled();
        if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( "把摆的姿势和关键帧烘焙进游戏动作（pap）的每一帧，做成模组。只能改这段动作本来就动到的骨骼¦Bakes the posing and its keys into every frame of the game animation (.pap), so a mod carries it. Only bones the animation already moves can change" );
    }

    // ===== Files =====

    /// <summary>A posing tool's .pose, or a pose saved here.</summary>
    public void Load( string path, ActorRig caster, Standalone.Core.HavokSkeleton skeleton ) {
        try {
            if( path.EndsWith( ".pose", StringComparison.OrdinalIgnoreCase ) ) {
                var rest = PreviewScene.ActorIdle is { } idle && idle.Length == skeleton.Count ? idle : skeleton.ReferencePose;
                var (changed, missing, tool) = PoseLayer.LoadPoseFile( path, skeleton, rest, Frame, AutoKey );
                Say( $"{Path.GetFileName( path )}（{tool}）：{changed} 根骨骼{( missing > 0 ? $"，{missing} 根这个角色没有（别的种族或武器）" : "" )}¦{Path.GetFileName( path )} ({tool}): {changed} bones{( missing > 0 ? $", {missing} this character has not" : "" )}" );
            }
            else {
                PoseLayer.Load( path );
                Say( $"已读取 {Path.GetFileName( path )}¦Loaded {Path.GetFileName( path )}" );
            }
            Changed();
        }
        catch( Exception e ) { Say( e.Message, true ); }
    }

    /// <summary>A file to load once the preview character has a skeleton (command line).</summary>
    public string? Pending;
    /// <summary>A frame to stop at once the pending file is on (self-test).</summary>
    public int? PendingFrame;

    private (int Frame, string Path, int Wait)? Exporting;

    /// <summary>Writes the pose at a frame as a Brio .pose: the preview goes there first, and the file is written once it shows it.</summary>
    public void ExportAt( int frame ) {
        if( Skeleton == null ) { Say( "预览里的角色还没有骨架¦The preview character has no skeleton", true ); return; }
        var name = $"{( preview.PlayingSkill?.Skill is { } skill ? Path.GetFileNameWithoutExtension( skill.ToString() ) : "pose" )}_f{frame}.pose";
        if( NativeDialogs.SaveFile( owner, "Brio 姿势¦Brio pose", "pose", name ) is not { } path ) return;
        if( Playback.Host is { } host ) {
            host.Playing = false;
            host.Seek( frame );
        }
        Exporting = (frame, path, 3);
    }

    private void ExportPending() {
        if( Exporting is not { } job ) return;
        if( job.Wait > 0 && ( Playback.Host?.Frame ?? job.Frame ) != job.Frame ) { Exporting = job with { Wait = job.Wait - 1 }; return; }
        if( job.Wait > 0 ) { Exporting = job with { Wait = job.Wait - 1 }; return; } // let the pose be worked out for that frame
        Exporting = null;
        try {
            if( preview.Caster is not { Skeleton: { } skeleton, Pose: { } pose } ) throw new InvalidOperationException( "预览里的角色还没有骨架 / no skeleton" );
            var count = PoseTools.ExportPose( job.Path, skeleton, pose, $"Frame {job.Frame}" );
            Say( $"已导出第 {job.Frame} 帧：{Path.GetFileName( job.Path )}（{count} 根骨骼，可在 Brio 里导入）¦Exported frame {job.Frame}: {Path.GetFileName( job.Path )} ({count} bones, ready for Brio)" );
        }
        catch( Exception e ) { Say( e.Message, true ); }
    }

    // ===== In the preview =====

    private Vector2? Turning;

    /// <summary>A ball to turn the bone with: drag sideways for Y, up and down for X, with Shift for Z.</summary>
    private bool Trackball( ref Vector3 degrees ) {
        var side = 110 * ImGuiHelpers.GlobalScale;
        var corner = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton( "##ball", new Vector2( side ) );
        var draw = ImGui.GetWindowDrawList();
        var middle = corner + new Vector2( side / 2 );
        var r = side / 2 - 4;
        draw.AddCircleFilled( middle, r, 0xFF262626 );
        var q = PoseLayer.Rotation( degrees );
        foreach( var (axis, colour) in new[] { (Vector3.UnitX, 0xFF4646E8u), (Vector3.UnitY, 0xFF46D046u), (Vector3.UnitZ, 0xFFE8803Au) } ) {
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
        Modern.Hint( "拖动球来转动：左右 Y，上下 X，按住 Shift 为 Z¦Drag the ball: sideways turns Y, up and down X, Shift for Z" );
        Modern.Hint( "预览里：R 旋转 · G 移动 · S 缩放 · T 切换轴向 · K 打关键帧 · Ctrl 吸附¦In the preview: R turn · G move · S size · T axes · K key · Ctrl snaps" );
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

    /// <summary>The bones over the preview, the handles on the chosen one; a click picks a bone, Ctrl-click adds one.</summary>
    private void Overlay( ImDrawListPtr draw, bool hovered ) {
        if( preview.Caster is not { Skeleton: { } skeleton } caster ) return;
        var mouse = ImGui.GetMousePos();
        string? nearest = null;
        var best = 10f * ImGuiHelpers.GlobalScale;
        if( ShowBones || PoseMode ) {
            for( var i = 0; i < skeleton.Count; i++ ) {
                var name = skeleton.Names[i];
                if( preview.ScreenOf( caster.Bone( name ) ) is not { } at ) continue;
                var onPage = PoseTools.OnPage( name, Page ) || Page == PoseTools.Page.All;
                var parent = skeleton.Parents[i];
                if( parent >= 0 && preview.ScreenOf( caster.Bone( skeleton.Names[parent] ) ) is { } up ) draw.AddLine( up, at, onPage ? 0x70FFFFFFu : 0x28FFFFFFu );
                var chosen = Chosen.Contains( name );
                var keyed = PoseLayer.Bones.ContainsKey( name );
                var colour = chosen ? 0xFF30E0FFu : keyed ? 0xFF6060FFu : PoseTools.IsLeft( name ) ? 0xC0F0A050u : PoseTools.IsRight( name ) ? 0xC04090F0u : 0xB0FFFFFFu;
                draw.AddCircleFilled( at, chosen ? 5 : onPage ? 3 : 1.8f, onPage || chosen ? colour : colour & 0x50FFFFFF );
                if( !onPage && !chosen ) continue;
                var distance = Vector2.Distance( at, mouse );
                if( distance < best ) (best, nearest) = (distance, name);
            }
        }
        DrawGhosts( draw, caster, skeleton );
        DrawBalance( draw, caster, skeleton );
        DrawPhysicsDebug( draw, caster );
        var gizmo = DrawControllers( draw, caster, skeleton, hovered && !Gizmo.Over );
        if( PoseMode && Chosen.Count > 0 && hovered && !Gizmo.Dragging && !ImGui.GetIO().WantTextInput && !ImGui.GetIO().KeyCtrl ) {
            // As in Blender: R, G or S over the preview turn, move or size with the mouse alone
            if( EffectSelection.Key( ImGuiKey.R ) ) Gizmo.StartModal( PoseGizmo.Tool.Rotate );
            else if( EffectSelection.Key( ImGuiKey.G ) ) Gizmo.StartModal( PoseGizmo.Tool.Move );
            else if( EffectSelection.Key( ImGuiKey.S ) ) Gizmo.StartModal( PoseGizmo.Tool.Scale );
        }
        if( PoseMode && Chosen.Count > 0 ) {
            var bones = Together ? Chosen : [Bone!];
            gizmo = Gizmo.Draw( draw, preview, caster, skeleton, bones, hovered, new( Frame, AutoKey, Follow, Ik, IkDepth, IkIterations, Changed ) );
        }
        if( hovered && PoseMode && !ImGui.GetIO().WantTextInput && !Gizmo.Over ) SharedKeys();
        if( PoseMode && IkHandles( draw, caster, skeleton, hovered ) ) gizmo = true;
        if( PoseMode && ConstraintHandles( draw, caster, hovered ) ) gizmo = true;
        if( !hovered || gizmo || nearest == null ) return;
        if( preview.ScreenOf( caster.Bone( nearest ) ) is { } there ) {
            var label = nearest + ( BoneNames.Of( nearest ) is { } c ? " " + c : "" );
            draw.AddRectFilled( there + new Vector2( 6, -10 ), there + new Vector2( 10, -6 ) + ImGui.CalcTextSize( label ), 0xC0101010, 3 );
            draw.AddText( there + new Vector2( 8, -8 ), 0xFFFFFFFF, label );
        }
        // A click (not a drag that turns the camera) picks the bone
        var picked = PoseMode ? ImGui.IsMouseReleased( ImGuiMouseButton.Left ) && ImGui.GetMouseDragDelta( ImGuiMouseButton.Left, 0 ).Length() < 4 : ImGui.IsMouseClicked( ImGuiMouseButton.Left ) && ImGui.GetIO().KeyAlt;
        if( picked ) Choose( nearest, ImGui.GetIO().KeyCtrl );
    }
}
