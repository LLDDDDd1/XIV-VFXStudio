using global::Dalamud.Interface;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.FileManager;
using VfxEditor.Standalone.Preview;
using VfxEditor.Standalone.Core;
using Device = SharpDX.Direct3D11.Device;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Live preview of the AVFX file open in the active VFX editor. The runtime reads the parsed file directly,
/// so parameter edits show up on the next frame without reloading.
/// </summary>
internal sealed unsafe class PreviewWindow : IDisposable {
    public const string Title = "预览¦Preview###LivePreview";

    private readonly PreviewRenderer Renderer;
    private readonly OrbitCamera Camera = new();
    private AvfxRuntime Runtime;
    /// <summary>The other open effects, played with this one when asked.</summary>
    private readonly List<AvfxRuntime> Others = [];
    private bool PlayAll;
    private bool ShowTransform => Skill == null && Runtime != null;
    private TransformPanel Transform;
    public AvfxRuntime Effect => Skill == null ? Runtime : null;
    private AvfxFile CurrentFile;

    public bool IsOpen = true;
    private bool Playing = true;
    private bool Loop = true;
    private float Speed = 1f;
    private const int FramesPerSecond = SkillTimeline.FramesPerSecond; // AVFX files and skill timelines share the clock
    private int LoopLength = 300;         // frames before restarting an effect that never ends
    private double Accumulator;
    private int SeekTarget = -1;
    private readonly PreviewSound Sound = new();
    private bool SoundOn = !Environment.GetCommandLineArgs().Contains( "--capture" ); // self-tests stay quiet

    private void Hear( string path, int index ) {
        if( SoundOn && Playing && SeekTarget < 0 ) Sound.Play( path, index );
    }

    private readonly CharacterPanel Characters;
    public readonly EffectSelection Selection = new();
    internal readonly ViewportTools Tools;
    private int SeenVersion;
    public Action ToggleOutliner, OpenGraph;

    public PreviewWindow( Device device, nint hwnd ) {
        Renderer = new PreviewRenderer( device );
        Playback.Host = new Controls( this );
        Characters = new CharacterPanel( hwnd );
        Tools = new ViewportTools( Selection, Camera ) { Seen = place => Renderer.Pick( Runtime, Camera, place ) };
        Transform = new TransformPanel( Selection, Tools );
    }

    public nint Output => Renderer.Output;
    public PreviewRenderer RendererForCapture => Renderer;

    /// <summary>What is being looked at, for projects.</summary>
    public JsonObject View {
        get => new() {
            ["camera"] = new JsonArray( Camera.Target.X, Camera.Target.Y, Camera.Target.Z, Camera.Yaw, Camera.Pitch, Camera.Distance ),
            ["skill"] = Skill == null || !SkillPath.EndsWith( ".tmb", StringComparison.OrdinalIgnoreCase ) ? null : SkillPath, ["speed"] = Speed, ["loop"] = Loop, ["physics"] = PhysicsSway.Enabled,
        };
        set {
            if( value["camera"] is JsonArray { Count: 6 } c ) {
                float At( int i ) => c[i]!.GetValue<float>();
                (Camera.Target, Camera.Yaw, Camera.Pitch, Camera.Distance) = (new Vector3( At( 0 ), At( 1 ), At( 2 ) ), At( 3 ), At( 4 ), At( 5 ));
            }
            Speed = value["speed"]?.GetValue<float>() ?? 1;
            Loop = value["loop"]?.GetValue<bool>() ?? true;
            PhysicsSway.Enabled = value["physics"]?.GetValue<bool>() ?? true;
            if( value["skill"]?.ToString() is { Length: > 0 } skill ) PlaySkill( skill );
            else CloseSkill();
        }
    }

    /// <summary>Drawn over the preview in either mode, with whether the mouse is over it.</summary>
    public Action<ImDrawListPtr, bool>? Above;
    private Vector2 LastCorner, LastSize = Vector2.One;

    /// <summary>Where a point in the scene is on the screen.</summary>
    public Vector2? ScreenOf( Vector3 world ) {
        var clip = Vector4.Transform( new Vector4( world, 1 ), Camera.View * Camera.Projection( LastSize.X / LastSize.Y ) );
        if( clip.W <= 0.01f ) return null;
        var ndc = new Vector2( clip.X, clip.Y ) / clip.W;
        return LastCorner + new Vector2( ( ndc.X + 1 ) / 2 * LastSize.X, ( 1 - ndc.Y ) / 2 * LastSize.Y );
    }

    /// <summary>The character the pose window moves, and the frame it is at.</summary>
    public ActorRig? Caster => Skill?.Scene.Caster ?? Runtime?.Scene.Caster;
    private (int Version, float Time, bool Any) Posed;

    /// <summary>With an effect alone the character stands still; hand-made pose changes still show on it.</summary>
    private void PoseCaster() {
        if( Runtime?.Scene.Caster is not { Skeleton: { } skeleton } caster ) return;
        var now = (PoseLayer.Version, Runtime.Time, PoseLayer.Any);
        if( now == Posed || !now.Any && !Posed.Any ) return;
        Posed = now;
        var idle = PreviewScene.ActorIdle is { } i && i.Length == skeleton.Count ? i : skeleton.ReferencePose;
        var local = ( VfxEditor.Standalone.Core.BoneTransform[] )idle.Clone();
        PoseLayer.Apply( local, skeleton, Runtime.Time );
        caster.SetPose( skeleton.WorldMatrices( local ) );
    }

    /// <summary>Every other open effect gets its own copy of the simulation, started with this one.</summary>
    private void SyncOthers( AvfxFile main ) {
        var wanted = PlayAll ? ( Plugin.AvfxManager?.Managers.SelectMany( m => m.Documents ).Select( d => d.File ).Where( f => f != null && f != main ).Distinct().ToList() ?? [] ) : [];
        if( wanted.Count == Others.Count && wanted.Zip( Others ).All( p => p.First == p.Second.File ) ) return;
        Others.Clear();
        foreach( var file in wanted ) {
            var other = new AvfxRuntime( file );
            for( var i = 0; i < ( int )Runtime.Time; i++ ) other.Step();
            Others.Add( other );
        }
    }

    private static AvfxFile ActiveFile() {
        var group = Plugin.AvfxManager;
        if( group == null ) return null;
        var manager = group.LastFocusedManager;
        if( manager?.ActiveFile != null ) return manager.ActiveFile;
        return group.Managers.Select( m => m.ActiveFile ).FirstOrDefault( f => f != null );
    }

    /// <summary>The game path of the open effect: what it replaces, or where it was read from in the game.</summary>
    private static string ActivePath() {
        var group = Plugin.AvfxManager;
        var manager = group?.LastFocusedManager?.ActiveFile != null ? group.LastFocusedManager : group?.Managers.FirstOrDefault( m => m.ActiveFile != null );
        if( manager?.ActiveDocument?.AutomationSummary() is not { } doc ) return null;
        var replace = doc["replace"]?.ToString();
        if( !string.IsNullOrEmpty( replace ) ) return replace;
        return doc["sourceType"]?.ToString() == "Local" ? null : doc["source"]?.ToString();
    }

    /// <summary>Opens the .pap of the skill's animation at that animation.</summary>
    public Action<string, string> EditMotion = ( _, _ ) => { };

    /// <summary>Advances the simulation by real time and renders the frame (called once per UI frame).</summary>
    private string SeenSkeletons = "";

    public void Update( float deltaSeconds ) {
        Selection.Follow( ActiveFile() );
        // A skeleton opened or closed in its editor: the character takes its bones, or drops them
        var skeletons = string.Join( "|", Plugin.SklbManager?.Managers.SelectMany( m => m.Documents ).Where( d => d.File != null ).Select( d => d.AutomationSummary()["source"]?.ToString() ) ?? [] );
        if( skeletons != SeenSkeletons ) {
            var first = SeenSkeletons.Length == 0 && skeletons.Length == 0;
            SeenSkeletons = skeletons;
            if( !first ) CharacterSetup.Current.Apply();
        }
        // A physics file that is opened on its own is shown at work, as an effect is.
        var physics = PhysicsView.Open();
        if( physics?.File != SeenPhysics ) {
            SeenPhysics = physics?.File;
            if( physics is { } opened && ( Physics.Path.Length > 0 || Skill == null && ActiveFile() == null ) ) PlayPhysics( opened.Path );
            else if( physics == null && Physics.Path.Length > 0 ) CloseSkill();
        }
        if( !Playing || !SoundOn ) Sound.Stop();
        if( Skill != null ) {
            UpdateSkill( deltaSeconds );
            return;
        }
        var file = ActiveFile();
        if( file != CurrentFile ) {
            CurrentFile = file;
            Runtime = file == null ? null : new AvfxRuntime( file ) { Heard = Hear };
            Sound.Refresh();
            Accumulator = 0;
        }
        if( Runtime == null ) { Others.Clear(); return; }
        SyncOthers( file );
        PoseCaster();
        // Edits made with the tools show in a paused preview too.
        if( SeenVersion != Selection.Version && !Playing && SeekTarget < 0 ) SeekTarget = ( int )Runtime.Time;
        SeenVersion = Selection.Version;

        if( SeekTarget >= 0 ) {
            Runtime.Reset();
            foreach( var other in Others ) other.Reset();
            for( var i = 0; i < SeekTarget; i++ ) { Runtime.Step(); foreach( var other in Others ) other.Step(); }
            SeekTarget = -1;
            Accumulator = 0;
        }
        else if( Playing ) {
            Accumulator += deltaSeconds * FramesPerSecond * Speed;
            var steps = Math.Min( ( int )Accumulator, 8 );
            var length = Length;
            Accumulator -= ( int )Accumulator;
            for( var i = 0; i < steps; i++ ) {
                Runtime.Step();
                foreach( var other in Others ) other.Step();
                if( Loop && ( Runtime.Finished || Runtime.Time >= length && !( Runtime.Endless && Runtime.Particles.Count > 0 ) ) ) {
                    Runtime.Reset();
                    foreach( var other in Others ) other.Reset();
                    Sound.Stop();
                }
            }
        }
    }

    public void Draw() {
        if( !IsOpen ) return;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize( new Vector2( 640, 560 ) * scale, ImGuiCond.FirstUseEver );
        if( !Gui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse ) ) {
            ImGui.End();
            return;
        }

        DrawToolbar();

        var avail = ImGui.GetContentRegionAvail();
        var statusHeight = ImGui.GetFrameHeightWithSpacing() + ( ShowTransform ? TransformPanel.Height : 0 );
        var size = new Vector2( MathF.Max( 16, avail.X ), MathF.Max( 16, avail.Y - statusHeight ) );
        Renderer.Resize( ( int )size.X, ( int )size.Y );
        if( Skill != null ) Renderer.Render( Skill.Effects, Skill.Scene, Camera );
        else if( Others.Count > 0 && Runtime != null ) Renderer.Render( [Runtime, .. Others], Runtime.Scene, Camera );
        else Renderer.Render( Runtime, Camera );

        var imagePos = ImGui.GetCursorScreenPos();
        ImGui.Image( new ImTextureRef( null, new ImTextureID( Renderer.Output ) ), size );
        // An invisible button over the image owns the mouse, so dragging orbits the camera instead of moving the window.
        ImGui.SetCursorScreenPos( imagePos );
        ImGui.InvisibleButton( "##viewport", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle );
        HandleCameraInput( imagePos, size );
        var hovered = ImGui.IsItemHovered();
        var focused = ImGui.IsWindowFocused( ImGuiFocusedFlags.RootAndChildWindows );
        if( focused && !Tools.Busy && !ImGui.GetIO().WantTextInput ) HandleKeys();
        if( Skill != null && Physics.Path.Length > 0 ) Physics.Draw( Camera, imagePos, size, hovered, focused );
        if( Skill == null && Runtime != null ) Tools.Update( Runtime, imagePos, size, hovered, focused );
        (LastCorner, LastSize) = (imagePos, size);
        if( Above != null ) {
            var list = ImGui.GetWindowDrawList();
            list.PushClipRect( imagePos, imagePos + size, true );
            Above( list, hovered );
            list.PopClipRect();
        }

        if( CurrentFile == null && Skill == null ) {
            var text = "在特效编辑器中打开一个 .avfx 文件¦Open an .avfx file in the VFX editor";
            var textSize = Gui.CalcTextSize( text );
            ImGui.GetWindowDrawList().AddText( imagePos + ( size - textSize ) / 2, 0xFFBBBBBB, Gui.T( text ) );
        }

        if( ShowTransform ) Transform.Draw();
        DrawStatus();
        ImGui.End();
    }

    /// <summary>What the timeline and curve editors see of the preview.</summary>
    private sealed class Controls( PreviewWindow preview ) : IPlayback {
        public int Frame => preview.SeekTarget >= 0 ? preview.SeekTarget : ( int )( preview.Skill?.Time ?? preview.Runtime?.Time ?? 0 );
        public int Length => preview.Length;
        public bool Playing { get => preview.Playing; set => preview.Playing = value; }
        public bool Loop { get => preview.Loop; set => preview.Loop = value; }
        public void Seek( int frame ) { preview.SeekTarget = Math.Clamp( frame, 0, Length ); preview.Playing = false; }
        public float? AgeOf( AvfxNode node ) => preview.Skill != null || node?.File != preview.CurrentFile ? null : preview.Runtime?.AgeOf( node );
    }

    /// <summary>The whole of it: effects that never end are cut off, longer ones are not.</summary>
    private int Length => Skill != null ? ( int )Skill.Skill.Length : CurrentFile == null ? LoopLength
        : Math.Max( Runtime is { Endless: true } ? ( ( int )Runtime.Time / LoopLength + 1 ) * LoopLength : LoopLength, CurrentFile.Main.Timelines.Select( t => Playback.StartOf( t ) + t.Items.Select( i => i.EndTime.Value ).DefaultIfEmpty( 0 ).Max() + 30 ).DefaultIfEmpty( 0 ).Max() );

    private void DrawToolbar() {
        if( Gui.Tool( Playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, Playing ? "暂停¦Pause" : "播放¦Play" ) ) Playing = !Playing;
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.StepBackward, "重播¦Restart" ) ) { if( Skill != null ) Skill.Reset(); else Runtime?.Reset(); }
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.StepForward, "单帧¦Step" ) ) { Playing = false; if( Skill != null ) Skill.Step(); else Runtime?.Step(); }
        ImGui.SameLine();
        Gui.Toggle( FontAwesomeIcon.Redo, "循环¦Loop", ref Loop );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 90 * ImGuiHelpers.GlobalScale );
        if( Gui.BeginCombo( "##speed", $"{Speed:0.##}x" ) ) {
            foreach( var s in new[] { 0.1f, 0.25f, 0.5f, 1f, 2f } ) if( Gui.Selectable( $"{s:0.##}x", s == Speed ) ) Speed = s;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if( !Gui.Modern ) DrawSkillButton(); // then a second row of display options
        Gui.Toggle( FontAwesomeIcon.VolumeUp, "声音¦Sound", ref SoundOn );
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.Eye, "显示…¦Show…" ) ) Gui.OpenPopup( "##show" );
        if( ImGui.BeginPopup( "##show" ) ) {
            Gui.Checkbox( "网格¦Grid", ref Renderer.ShowGrid );
            Gui.Checkbox( "模型显示材质贴图¦Models with their textures", ref Renderer.ShowTextures );
            Gui.Checkbox( "地面¦Ground", ref Renderer.ShowGround );
            ImGui.SameLine();
            Gui.ColorEdit4( "##ground", ref Renderer.GroundColor, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar );
            ImGui.SameLine();
            Gui.ColorEdit4( "背景¦Background", ref Renderer.Background, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha );
            Gui.Checkbox( "同时播放所有打开的特效¦Play every open effect together", ref PlayAll );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "特效面板里打开的每个 .avfx 都一起播放，从同一帧开始¦Each .avfx open in the effect editor plays too, from the same frame" );
            Gui.Checkbox( "角色¦Actors", ref Renderer.ShowCharacters );
            Gui.Checkbox( "绑定点¦Bind points", ref Renderer.ShowBindPoints );
            Gui.Checkbox( "镜头震动和模糊¦Camera shake and blur", ref Renderer.ShowCamera );
            ImGui.EndPopup();
        }
        if( Skill == null && Runtime != null ) foreach( var trigger in Runtime.Triggers.Take( 4 ) ) {
            ImGui.SameLine();
            if( Gui.Button( $"触发 {trigger}¦Trigger {trigger}" ) ) { Runtime.Fire( trigger ); Playing = true; }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( trigger == 0 ? "游戏让特效结束时的触发：看它怎么收尾¦Pulled when the game stops the effect: shows how it ends" : "特效里定义的触发¦A trigger the effect defines" );
        }
        if( Physics.Path.Length == 0 && ( Skill?.Scene ?? Runtime?.Scene ) is { } scene ) {
            ImGui.SameLine();
            ImGui.SetNextItemWidth( 110 * ImGuiHelpers.GlobalScale );
            var distance = scene.TargetDistance;
            if( Gui.SliderFloat( "##target", ref distance, 1, 30, "目标 %.1fm¦target %.1fm" ) ) scene.TargetDistance = distance;
        }
        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.Home, "重置视角¦Reset view" ) ) Camera.Reset();
        ImGui.SameLine();
        Characters.DrawButton();

        ImGui.SameLine();
        if( Gui.Tool( FontAwesomeIcon.SlidersH, "校准¦Calibrate" ) ) Gui.OpenPopup( "##calibration" );
        if( ImGui.BeginPopup( "##calibration" ) ) {
            Gui.TextDisabled( "文件里没有写明的单位约定，对照游戏调整¦Conventions the files do not state; match them to the game" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            Gui.SliderFloat( "光带宽度系数¦ribbon width", ref PreviewCalibration.RibbonWidth, 0.01f, 2f, "%.3f" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            Gui.SliderFloat( "贴花圆环半径系数¦decal ring radius", ref PreviewCalibration.DecalRingRadius, 0.1f, 2f, "%.2f" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            Gui.SliderFloat( "平面尺寸系数¦plane size", ref PreviewCalibration.PlaneSize, 0.1f, 2f, "%.2f" );
            if( Gui.Button( "恢复默认¦Reset" ) ) { PreviewCalibration.Reset(); }
            ImGui.EndPopup();
        }

        if( Gui.Modern ) {
            ImGui.SameLine();
            DrawSkillButton();
        }

        var frame = ( int )( Skill?.Time ?? Runtime?.Time ?? 0 );
        ImGui.SetNextItemWidth( -1 );
        if( Gui.SliderInt( "##time", ref frame, 0, Length, "帧 %d¦frame %d" ) ) {
            SeekTarget = frame;
            Playing = false;
        }
    }

    private void DrawStatus() {
        if( Skill != null ) {
            Gui.TextDisabled( $"{SkillPath} · {Skill.Time:0}/{Skill.Skill.Length:0} ({Skill.Time / FramesPerSecond:0.00}s) · 特效 {Skill.Effects.Count} · 粒子 {Skill.Effects.Sum( e => e.Particles.Count )}¦{SkillPath} · {Skill.Time:0}/{Skill.Skill.Length:0} ({Skill.Time / FramesPerSecond:0.00}s) · effects {Skill.Effects.Count} · particles {Skill.Effects.Sum( e => e.Particles.Count )}" );
            if( Skill.Skill.Notes.Count > 0 ) {
                ImGui.SameLine();
                Gui.TextColored( new Vector4( 1, 0.75f, 0.4f, 1 ), $"{Skill.Skill.Notes.Count} 项提示¦{Skill.Skill.Notes.Count} notes" );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( string.Join( '|', Skill.Skill.Notes.Distinct() ).Replace( '|', ( char )10 ) );
            }
            return;
        }
        if( Runtime == null ) {
            Gui.TextDisabled( "无文件¦No file" );
            return;
        }
        Gui.TextDisabled( $"第 {Runtime.Time:0} 帧（{Runtime.Time / FramesPerSecond:0.00} 秒） · 发射器 {Runtime.Emitters.Count} · 粒子 {Runtime.Particles.Count}¦frame {Runtime.Time:0} ({Runtime.Time / FramesPerSecond:0.00}s) · emitters {Runtime.Emitters.Count} · particles {Runtime.Particles.Count}" );
        if( Runtime.Warning != null ) {
            ImGui.SameLine();
            Gui.TextColored( new Vector4( 1, 0.7f, 0.3f, 1 ), Runtime.Warning );
        }
        var held = Runtime.Held.Where( h => h.Key.ChildLimit.Value == h.Value ).Select( h => h.Key ).ToList();
        if( held.Count > 0 ) {
            ImGui.SameLine();
            Gui.TextColored( new Vector4( 1, 0.6f, 0.4f, 1 ), $"{held.Count} 个发射器达到子对象上限（点击调高）¦{held.Count} emitters at their child limit (click to raise)" );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "游戏里同时存在的粒子不会超过这个数，多的不会出现：¦In the game no more than this many are there at once:" + ( char )10 + string.Join( ( char )10, held.Select( e => $"{EffectSelection.NameOf( e )}  {e.ChildLimit.Value}" ) ) );
            if( ImGui.IsItemClicked() ) {
                VfxEditor.Standalone.Core.EffectRepair.RaiseLimits( CurrentFile );
                SeekTarget = ( int )Runtime.Time; // at once, not from the next time round
                Selection.Touch();
            }
        }
        if( Renderer.Missing.Count > 0 ) {
            ImGui.SameLine();
            Gui.TextColored( new Vector4( 1, 0.6f, 0.4f, 1 ), $"缺少 {Renderer.Missing.Count} 张贴图¦{Renderer.Missing.Count} textures missing" );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "找不到这些贴图，暂时显示为白色。在“贴图”里替换，或打开它们所在的工程：¦Not found, shown white. Replace them under Textures, or open the project they belong to:" + ( char )10 + string.Join( ( char )10, Renderer.Missing ) );
        }
        if( Renderer.Skipped.Count > 0 ) {
            ImGui.SameLine();
            Gui.TextColored( new Vector4( 1, 0.75f, 0.4f, 1 ), "未绘制：¦not drawn: " + string.Join( ", ", Renderer.Skipped.Select( x => $"{x.Key}×{x.Value}" ) ) );
        }
        ImGui.SameLine();
        Gui.TextDisabled( " · 近似预览，非游戏实际效果¦approximate preview" );
    }

    private void HandleCameraInput( Vector2 pos, Vector2 size ) {
        var io = ImGui.GetIO();
        if( ImGui.IsItemHovered() && io.MouseWheel != 0 ) Camera.Zoom( io.MouseWheel );
        if( !ImGui.IsItemActive() || Tools.Busy || Physics.Busy ) return;
        var middle = ImGui.IsMouseDragging( ImGuiMouseButton.Middle );
        if( middle && io.KeyCtrl ) Camera.Zoom( -io.MouseDelta.Y * 0.05f );
        else if( middle && io.KeyShift || ImGui.IsMouseDragging( ImGuiMouseButton.Right ) ) Camera.Pan( io.MouseDelta.X, io.MouseDelta.Y );
        else if( middle || ImGui.IsMouseDragging( ImGuiMouseButton.Left, 4 ) ) Camera.Orbit( io.MouseDelta.X, io.MouseDelta.Y );
    }

    private void HandleKeys() {
        static bool Key( ImGuiKey key, bool ctrl = false, bool shift = false ) => EffectSelection.Key( key, ctrl, shift );
        var last = Length;
        var now = ( int )( Skill?.Time ?? Runtime?.Time ?? 0 );
        void Seek( int frame ) { SeekTarget = Math.Clamp( frame, 0, last ); Playing = false; }
        if( Key( ImGuiKey.Space ) ) Playing = !Playing;
        else if( Key( ImGuiKey.LeftArrow ) ) Seek( now - 1 );
        else if( Key( ImGuiKey.RightArrow ) ) Seek( now + 1 );
        else if( Key( ImGuiKey.LeftArrow, shift: true ) ) Seek( 0 );
        else if( Key( ImGuiKey.RightArrow, shift: true ) ) Seek( last );
        else if( Key( ImGuiKey.Home ) ) Camera.Reset();
        else if( Key( ImGuiKey.N ) ) ToggleOutliner?.Invoke();
        else if( Key( ImGuiKey.Tab ) ) OpenGraph?.Invoke();
        // The numeric keypad's views, also on the number row: from the front, the side and above; Ctrl from the other way.
        foreach( var back in new[] { false, true } ) foreach( var (a, b, yaw, pitch) in new[] { (ImGuiKey.Keypad1, ImGuiKey.Key1, 0f, 0f), (ImGuiKey.Keypad3, ImGuiKey.Key3, MathF.PI / 2, 0f), (ImGuiKey.Keypad7, ImGuiKey.Key7, 0f, 1.5f) } )
            if( Key( a, ctrl: back ) || Key( b, ctrl: back ) ) (Camera.Yaw, Camera.Pitch) = back ? pitch > 0 ? (yaw, -pitch) : (yaw + MathF.PI, pitch) : (yaw, pitch);
    }

    // ===== Whole skills =====

    private SkillPlayer Skill;
    private string SkillPath = "";
    /// <summary>The skill being played, for the arrangement window.</summary>
    public SkillPlayer? PlayingSkill => Skill;
    public string PlayingSkillPath => SkillPath;
    private string SkillRace = "";
    private string SkillQuery = "";
    private string SkillError = "";
    private List<(string Path, string Label)> SkillChoices = [];

    /// <summary>Plays an action timeline (chara/action/….tmb): its animations and all its effects.</summary>
    public void PlaySkill( string path ) => Play( path, () => SkillTimeline.Load( path, CharacterSetup.Current.Race ) );

    /// <summary>Plays one animation of a .pap with its embedded timeline.</summary>
    public void PlayClip( byte[] pap, int clip, string name ) => Play( name, () => SkillTimeline.OfClip( pap, clip, CharacterSetup.Current.Race, name ) );

    private readonly PhysicsView Physics = new();
    private VfxEditor.PhybFormat.PhybFile SeenPhysics;

    /// <summary>Shows the open .phyb moving a character.</summary>
    public void PlayPhysics( string path ) {
        SkillError = "";
        try {
            var fresh = path != Physics.Path;
            var timeline = Physics.Start( path );
            Play( System.IO.Path.GetFileName( path ), () => timeline, true );
            Skill.Endless = true;
            Again = () => PlayPhysics( path );
            if( PhysicsView.Open() is { } open ) Physics.Show( Skill, open.File, Camera, fresh );
        }
        catch( Exception e ) { SkillError = e.Message; }
    }

    /// <summary>The physics file's parts, in the outliner's place.</summary>
    public bool PhysicsPanel() => Physics.Path.Length > 0 && Physics.Panel();

    private void CloseSkill() {
        Skill = null;
        Physics.Close();
        CharacterSetup.HoldWeapon( null );
    }

    private Action Again = () => { };

    private void Play( string path, Func<SkillTimeline> load, bool physics = false ) {
        try {
            if( !physics ) Physics.Close();
            Again = () => Play( path, load );
            var distance = ( Skill?.Scene ?? Runtime?.Scene )?.TargetDistance ?? 6;
            SkillRace = CharacterSetup.Current.Race;
            PhysicsSway.OpenFile = OpenPhysics;
            Skill = new SkillPlayer( load(), distance ) { OpenFile = OpenEffect, Heard = Hear };
            Sound.Refresh();
            SkillPath = path;
            SkillError = "";
            Playing = true;
            IsOpen = true;
            Accumulator = 0;
        }
        catch( Exception e ) { SkillError = e.Message; }
    }

    /// <summary>The physics file open in the editor for a path: the game's own, or a local file of the same name.</summary>
    private static VfxEditor.PhybFormat.PhybFile OpenPhysics( string path ) {
        foreach( var manager in Plugin.PhybManager.Managers ) foreach( var doc in manager.Documents ) {
            var source = doc.AutomationSummary()["source"]?.ToString();
            if( doc.File != null && source != null && System.IO.Path.GetFileName( source ).Equals( System.IO.Path.GetFileName( path ), StringComparison.OrdinalIgnoreCase ) ) return doc.File;
        }
        return null;
    }

    /// <summary>The editor's copy of an effect, so edits to it show the next time the skill reaches it.</summary>
    private static AvfxFile OpenEffect( string path ) {
        var file = global::VfxEditor.Standalone.Core.EffectMod.Resolve( path );
        foreach( var manager in Plugin.AvfxManager.Managers ) foreach( var doc in manager.Documents ) {
            var source = doc.AutomationSummary()["source"]?.ToString();
            if( doc.File != null && source != null && ( source.Equals( path, StringComparison.OrdinalIgnoreCase ) || source.Equals( file, StringComparison.OrdinalIgnoreCase ) ) ) return doc.File;
        }
        return null;
    }

    private void UpdateSkill( float deltaSeconds ) {
        if( SkillRace != CharacterSetup.Current.Race ) Again();
        if( SeekTarget >= 0 ) {
            Skill.Reset();
            while( Skill.Time < SeekTarget ) Skill.Step();
            SeekTarget = -1;
            Accumulator = 0;
        }
        else if( Playing ) {
            Accumulator += deltaSeconds * FramesPerSecond * Speed;
            var steps = Math.Min( ( int )Accumulator, 8 );
            Accumulator -= ( int )Accumulator;
            for( var i = 0; i < steps; i++ ) {
                if( Loop && Skill.Finished ) Skill.Reset();
                Skill.Step();
            }
            // Effects step 30 times a second; the body moves smoothly in between.
            Skill.Scene.Refresh();
            Skill.Pose( Math.Max( 0, Skill.Time - 1 + ( float )Accumulator ) );
        }
    }

    private void DrawSkillButton() {
        if( Physics.Path.Length == 0 && Gui.Button( Skill == null ? "技能…¦Skill…" : "切换技能…¦Change skill…" ) ) {
            SearchSkills();
            Gui.OpenPopup( "##skills" );
        }
        // An effect plays in its skill: with the character's animation and the skill's other effects
        if( Skill == null && Physics.Path.Length == 0 && ActivePath() is { } effect ) {
            var owners = SkillIndex.ForEffect( effect );
            if( owners.Count > 0 ) {
                ImGui.SameLine();
                if( owners.DistinctBy( s => s.Timeline ).Count() == 1 ) {
                    if( Gui.Button( $"在技能里播放：{owners[0].Name}¦Play in its skill: {owners[0].Name}" ) ) PlaySkill( owners[0].Timeline );
                }
                else {
                    if( Gui.Button( $"在技能里播放（{owners.Count}）…¦Play in a skill ({owners.Count})…" ) ) Gui.OpenPopup( "##owners" );
                    if( ImGui.BeginPopup( "##owners" ) ) {
                        foreach( var skill in owners.Take( 60 ) )
                            if( Gui.Selectable( $"{skill.Name}  {skill.Job}{( skill.Pvp ? " PvP" : "" )}##{skill.Id}" ) ) { PlaySkill( skill.Timeline ); ImGui.CloseCurrentPopup(); }
                        ImGui.EndPopup();
                    }
                }
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "角色做这个技能的动作，这个特效（含正在改的）和技能的其他特效一起播放¦The character performs the skill; this effect, as edited, plays with the others" );
            }
        }
        if( Skill != null ) {
            if( Physics.Path.Length == 0 ) ImGui.SameLine();
            if( Gui.Button( Physics.Path.Length > 0 ? "退出物理¦Close physics" : "退出技能¦Close skill" ) ) { CloseSkill(); return; }
            if( Physics.Path.Length == 0 && Skill.Skill.Motions.FirstOrDefault() is { } motion && Skill.Skill.PapOf( motion ) is { } pap ) {
                ImGui.SameLine();
                if( Gui.Button( "编辑动作¦Edit animation" ) ) EditMotion( pap, motion.Clip.Name );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( $"在动作编辑器里打开 {motion.Clip.Name}（{pap}）¦Open {motion.Clip.Name} ({pap}) in the animation editor" );
            }
            if( Gui.Modern ) ImGui.SameLine();
            if( Physics.Path.Length > 0 && Physics.Controls( Skill ) ) PlayPhysics( Physics.Path );
            if( Physics.Path.Length > 0 ) return;
            Gui.Checkbox( "摇摆¦Physics", ref PhysicsSway.Enabled );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "头发和衣物按物理文件摆动（近似）。打开角色的 .phyb 编辑，这里立即生效¦Hair and clothes sway by the .phyb files; one open in the editor is used live" );
            if( PhysicsSway.Enabled ) {
                ImGui.SameLine();
                ImGui.SetNextItemWidth( 140 * ImGuiHelpers.GlobalScale );
                var wind = MathF.Abs( PhysicsSway.Wind.Z );
                if( Gui.SliderFloat( "##wind", ref wind, 0, 20, "风 %.0f¦wind %.0f" ) ) PhysicsSway.Wind = new Vector3( 0, 0, -wind );
            }
        }
        if( Physics.Path.Length == 0 && PhysicsView.Open() is { } file ) {
            ImGui.SameLine();
            if( Gui.Button( "物理¦Physics" ) ) PlayPhysics( file.Path );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "在角色上预览打开的 .phyb¦Shows the open .phyb on a character" );
        }
        ImGui.SetNextWindowSize( new Vector2( 620, 460 ) * ImGuiHelpers.GlobalScale );
        if( !ImGui.BeginPopup( "##skills" ) ) return;
        Gui.TextDisabled( "播放整段技能：角色动作加全部特效¦Play a whole skill: the animation and every effect" );
        ImGui.SetNextItemWidth( -1 );
        if( Gui.InputTextWithHint( "##query", "搜索，或输入 chara/action/….tmb¦search, or type a path", ref SkillQuery, 256 ) ) SearchSkills();
        if( SkillError.Length > 0 ) Gui.TextColored( new Vector4( 1, 0.5f, 0.4f, 1 ), SkillError );
        ImGui.BeginChild( "##list" );
        foreach( var (path, label) in SkillChoices ) {
            if( !Gui.Selectable( label + "##" + path, path == SkillPath ) ) continue;
            PlaySkill( path );
            if( SkillError.Length == 0 ) ImGui.CloseCurrentPopup();
        }
        ImGui.EndChild();
        ImGui.EndPopup();
    }

    private void SearchSkills() {
        var words = SkillQuery.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
        bool Match( string text ) => words.All( w => text.Contains( w, StringComparison.OrdinalIgnoreCase ) );
        SkillChoices = [.. global::VfxEditor.Standalone.Core.EffectMod.Files( "tmb" ).Where( e => SkillTimeline.IsSkill( e.GamePath ) )
            .Select( e => (e.GamePath, $"{e.Option}   {e.GamePath[13..]}") ).Where( x => Match( x.Item2 ) )];
        if( words.Length > 0 ) SkillChoices.AddRange( global::VfxEditor.Standalone.Core.SkillCatalog.Search( SkillQuery ).Take( 100 ).Select( s => (s.Timeline, $"{s.Name}  {s.Job}{( s.Pvp ? " PvP" : "" )}##{s.Id}") ) );
        SkillChoices.AddRange( global::VfxEditor.Standalone.Core.PathIndex.Search( SkillQuery.Length > 0 ? SkillQuery : "chara/action", "tmb" ).Where( SkillTimeline.IsSkill ).Take( 300 ).Select( p => (p, p[13..]) ) );
        if( SkillTimeline.IsSkill( SkillQuery ) ) SkillChoices.Insert( 0, (SkillQuery.Trim(), SkillQuery) );
    }

    public void Dispose() { Sound.Dispose(); Renderer.Dispose(); }
}
