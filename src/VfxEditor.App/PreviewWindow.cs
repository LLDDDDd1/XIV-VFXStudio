using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.FileManager;
using VfxEditor.Standalone.Preview;
using Device = SharpDX.Direct3D11.Device;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Live preview of the AVFX file open in the active VFX editor. The runtime reads the parsed file directly,
/// so parameter edits show up on the next frame without reloading.
/// </summary>
internal sealed unsafe class PreviewWindow : IDisposable {
    public const string Title = "实时预览 / Live Preview###LivePreview";

    private readonly PreviewRenderer Renderer;
    private readonly OrbitCamera Camera = new();
    private AvfxRuntime Runtime;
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
    private readonly ViewportTools Tools;
    private int SeenVersion;
    public Action ToggleOutliner, OpenGraph;

    public PreviewWindow( Device device, nint hwnd ) {
        Renderer = new PreviewRenderer( device );
        Characters = new CharacterPanel( hwnd );
        Tools = new ViewportTools( Selection, Camera );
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
            else Skill = null;
        }
    }

    private static AvfxFile ActiveFile() {
        var group = Plugin.AvfxManager;
        if( group == null ) return null;
        var manager = group.LastFocusedManager;
        if( manager?.ActiveFile != null ) return manager.ActiveFile;
        return group.Managers.Select( m => m.ActiveFile ).FirstOrDefault( f => f != null );
    }

    /// <summary>Advances the simulation by real time and renders the frame (called once per UI frame).</summary>
    public void Update( float deltaSeconds ) {
        Selection.Follow( ActiveFile() );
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
        if( Runtime == null ) return;
        // Edits made with the tools show in a paused preview too.
        if( SeenVersion != Selection.Version && !Playing && SeekTarget < 0 ) SeekTarget = ( int )Runtime.Time;
        SeenVersion = Selection.Version;

        if( SeekTarget >= 0 ) {
            Runtime.Reset();
            for( var i = 0; i < SeekTarget; i++ ) Runtime.Step();
            SeekTarget = -1;
            Accumulator = 0;
        }
        else if( Playing ) {
            Accumulator += deltaSeconds * FramesPerSecond * Speed;
            var steps = Math.Min( ( int )Accumulator, 8 );
            Accumulator -= ( int )Accumulator;
            for( var i = 0; i < steps; i++ ) {
                Runtime.Step();
                if( Loop && ( Runtime.Finished || Runtime.Time >= LoopLength ) ) { Runtime.Reset(); Sound.Stop(); }
            }
        }
    }

    public void Draw() {
        if( !IsOpen ) return;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize( new Vector2( 640, 560 ) * scale, ImGuiCond.FirstUseEver );
        if( !ImGui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse ) ) {
            ImGui.End();
            return;
        }

        DrawToolbar();

        var avail = ImGui.GetContentRegionAvail();
        var statusHeight = ImGui.GetFrameHeightWithSpacing();
        var size = new Vector2( MathF.Max( 16, avail.X ), MathF.Max( 16, avail.Y - statusHeight ) );
        Renderer.Resize( ( int )size.X, ( int )size.Y );
        if( Skill != null ) Renderer.Render( Skill.Effects, Skill.Scene, Camera );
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
        if( Skill == null && Runtime != null ) Tools.Update( Runtime, imagePos, size, hovered, focused );

        if( CurrentFile == null && Skill == null ) {
            var text = "在特效编辑器中打开一个 .avfx 文件 / Open an .avfx file in the VFX editor";
            var textSize = ImGui.CalcTextSize( text );
            ImGui.GetWindowDrawList().AddText( imagePos + ( size - textSize ) / 2, 0xFFBBBBBB, text );
        }

        DrawStatus();
        ImGui.End();
    }

    private void DrawToolbar() {
        if( ImGui.Button( Playing ? "暂停 Pause" : "播放 Play" ) ) Playing = !Playing;
        ImGui.SameLine();
        if( ImGui.Button( "重播 Restart" ) ) { if( Skill != null ) Skill.Reset(); else Runtime?.Reset(); }
        ImGui.SameLine();
        if( ImGui.Button( "单帧 Step" ) ) { Playing = false; if( Skill != null ) Skill.Step(); else Runtime?.Step(); }
        ImGui.SameLine();
        ImGui.Checkbox( "循环 Loop", ref Loop );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( 90 * ImGuiHelpers.GlobalScale );
        if( ImGui.BeginCombo( "##speed", $"{Speed:0.##}x" ) ) {
            foreach( var s in new[] { 0.1f, 0.25f, 0.5f, 1f, 2f } ) if( ImGui.Selectable( $"{s:0.##}x", s == Speed ) ) Speed = s;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        DrawSkillButton();
        // Second row: scene display options.
        ImGui.Checkbox( "声音 Sound", ref SoundOn );
        ImGui.SameLine();
        if( ImGui.Button( "显示 Show…" ) ) ImGui.OpenPopup( "##show" );
        if( ImGui.BeginPopup( "##show" ) ) {
            ImGui.Checkbox( "网格 Grid", ref Renderer.ShowGrid );
            ImGui.Checkbox( "角色 Actors", ref Renderer.ShowCharacters );
            ImGui.Checkbox( "绑定点 Bind points", ref Renderer.ShowBindPoints );
            ImGui.Checkbox( "镜头震动和模糊 Camera shake and blur", ref Renderer.ShowCamera );
            ImGui.EndPopup();
        }
        if( Skill == null && Runtime != null ) foreach( var trigger in Runtime.Triggers.Take( 4 ) ) {
            ImGui.SameLine();
            if( ImGui.Button( $"触发 {trigger}" ) ) { Runtime.Fire( trigger ); Playing = true; }
            if( ImGui.IsItemHovered() ) ImGui.SetTooltip( trigger == 0 ? "游戏让特效结束时的触发：看它怎么收尾\nPulled when the game stops the effect: shows how it ends" : "特效里定义的触发 A trigger the effect defines" );
        }
        if( ( Skill?.Scene ?? Runtime?.Scene ) is { } scene ) {
            ImGui.SameLine();
            ImGui.SetNextItemWidth( 110 * ImGuiHelpers.GlobalScale );
            var distance = scene.TargetDistance;
            if( ImGui.SliderFloat( "##target", ref distance, 1, 30, "目标 target %.1fm" ) ) scene.TargetDistance = distance;
        }
        ImGui.SameLine();
        if( ImGui.Button( "重置视角 Reset view" ) ) Camera.Reset();
        ImGui.SameLine();
        Characters.DrawButton();

        ImGui.SameLine();
        if( ImGui.Button( "校准 Calibrate" ) ) ImGui.OpenPopup( "##calibration" );
        if( ImGui.BeginPopup( "##calibration" ) ) {
            ImGui.TextDisabled( "文件里没有写明的单位约定，对照游戏调整 / Conventions the files do not state; match them to the game" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            ImGui.SliderFloat( "光带宽度系数 ribbon width", ref PreviewCalibration.RibbonWidth, 0.01f, 2f, "%.3f" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            ImGui.SliderFloat( "贴花圆环半径系数 decal ring radius", ref PreviewCalibration.DecalRingRadius, 0.1f, 2f, "%.2f" );
            ImGui.SetNextItemWidth( 220 * ImGuiHelpers.GlobalScale );
            ImGui.SliderFloat( "平面尺寸系数 plane size", ref PreviewCalibration.PlaneSize, 0.1f, 2f, "%.2f" );
            if( ImGui.Button( "恢复默认 Reset" ) ) { PreviewCalibration.Reset(); }
            ImGui.EndPopup();
        }

        var frame = ( int )( Skill?.Time ?? Runtime?.Time ?? 0 );
        ImGui.SetNextItemWidth( -1 );
        if( ImGui.SliderInt( "##time", ref frame, 0, Skill == null ? LoopLength : ( int )Skill.Skill.Length, "帧 frame %d" ) ) {
            SeekTarget = frame;
            Playing = false;
        }
    }

    private void DrawStatus() {
        if( Skill != null ) {
            ImGui.TextDisabled( $"技能 {SkillPath} · 帧 {Skill.Time:0}/{Skill.Skill.Length:0} ({Skill.Time / FramesPerSecond:0.00}s) · 特效 effects {Skill.Effects.Count} · 粒子 particles {Skill.Effects.Sum( e => e.Particles.Count )}" );
            if( Skill.Skill.Notes.Count > 0 ) {
                ImGui.SameLine();
                ImGui.TextColored( new Vector4( 1, 0.75f, 0.4f, 1 ), $"{Skill.Skill.Notes.Count} 项提示 notes" );
                if( ImGui.IsItemHovered() ) ImGui.SetTooltip( string.Join( '|', Skill.Skill.Notes.Distinct() ).Replace( '|', ( char )10 ) );
            }
            return;
        }
        if( Runtime == null ) {
            ImGui.TextDisabled( "无文件 / No file" );
            return;
        }
        ImGui.TextDisabled( $"帧 {Runtime.Time:0} ({Runtime.Time / FramesPerSecond:0.00}s) · 发射器 emitters {Runtime.Emitters.Count} · 粒子 particles {Runtime.Particles.Count} (drawn {Renderer.DrawnParticles})" );
        if( Runtime.Warning != null ) {
            ImGui.SameLine();
            ImGui.TextColored( new Vector4( 1, 0.7f, 0.3f, 1 ), Runtime.Warning );
        }
        if( Renderer.Skipped.Count > 0 ) {
            ImGui.SameLine();
            ImGui.TextColored( new Vector4( 1, 0.75f, 0.4f, 1 ), "未绘制 not drawn: " + string.Join( ", ", Renderer.Skipped.Select( x => $"{x.Key}×{x.Value}" ) ) );
        }
        ImGui.SameLine();
        ImGui.TextDisabled( " · 近似预览，非游戏实际效果 / approximate preview" );
    }

    private void HandleCameraInput( Vector2 pos, Vector2 size ) {
        var io = ImGui.GetIO();
        if( ImGui.IsItemHovered() && io.MouseWheel != 0 ) Camera.Zoom( io.MouseWheel );
        if( !ImGui.IsItemActive() || Tools.Busy ) return;
        var middle = ImGui.IsMouseDragging( ImGuiMouseButton.Middle );
        if( middle && io.KeyCtrl ) Camera.Zoom( -io.MouseDelta.Y * 0.05f );
        else if( middle && io.KeyShift || ImGui.IsMouseDragging( ImGuiMouseButton.Right ) ) Camera.Pan( io.MouseDelta.X, io.MouseDelta.Y );
        else if( middle || ImGui.IsMouseDragging( ImGuiMouseButton.Left, 4 ) ) Camera.Orbit( io.MouseDelta.X, io.MouseDelta.Y );
    }

    private void HandleKeys() {
        static bool Key( ImGuiKey key, bool ctrl = false, bool shift = false ) => EffectSelection.Key( key, ctrl, shift );
        var last = Skill == null ? LoopLength : ( int )Skill.Skill.Length;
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
    private string SkillRace = "";
    private string SkillQuery = "";
    private string SkillError = "";
    private List<(string Path, string Label)> SkillChoices = [];

    /// <summary>Plays an action timeline (chara/action/….tmb): its animations and all its effects.</summary>
    public void PlaySkill( string path ) => Play( path, () => SkillTimeline.Load( path, CharacterSetup.Current.Race ) );

    /// <summary>Plays one animation of a .pap with its embedded timeline.</summary>
    public void PlayClip( byte[] pap, int clip, string name ) => Play( name, () => SkillTimeline.OfClip( pap, clip, CharacterSetup.Current.Race, name ) );

    private Action Again = () => { };

    private void Play( string path, Func<SkillTimeline> load ) {
        try {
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
        if( ImGui.Button( Skill == null ? "技能 Skill…" : "切换技能 Change skill…" ) ) {
            SearchSkills();
            ImGui.OpenPopup( "##skills" );
        }
        if( Skill != null ) {
            ImGui.SameLine();
            if( ImGui.Button( "退出技能 Close skill" ) ) {
                Skill = null;
                CharacterSetup.HoldWeapon( null );
            }
            ImGui.Checkbox( "摇摆 Physics", ref PhysicsSway.Enabled );
            if( ImGui.IsItemHovered() ) ImGui.SetTooltip( "头发和衣物按物理文件摆动（近似）。打开角色的 .phyb 编辑，这里立即生效\nHair and clothes sway by the .phyb files; one open in the editor is used live" );
            if( PhysicsSway.Enabled ) {
                ImGui.SameLine();
                ImGui.SetNextItemWidth( 140 * ImGuiHelpers.GlobalScale );
                var wind = MathF.Abs( PhysicsSway.Wind.Z );
                if( ImGui.SliderFloat( "##wind", ref wind, 0, 20, "风 wind %.0f" ) ) PhysicsSway.Wind = new Vector3( 0, 0, -wind );
            }
        }
        ImGui.SetNextWindowSize( new Vector2( 620, 460 ) * ImGuiHelpers.GlobalScale );
        if( !ImGui.BeginPopup( "##skills" ) ) return;
        ImGui.TextDisabled( "播放整段技能：角色动作加全部特效 / Play a whole skill: the animation and every effect" );
        ImGui.SetNextItemWidth( -1 );
        if( ImGui.InputTextWithHint( "##query", "搜索，或输入 chara/action/….tmb / search, or type a path", ref SkillQuery, 256 ) ) SearchSkills();
        if( SkillError.Length > 0 ) ImGui.TextColored( new Vector4( 1, 0.5f, 0.4f, 1 ), SkillError );
        ImGui.BeginChild( "##list" );
        foreach( var (path, label) in SkillChoices ) {
            if( !ImGui.Selectable( label + "##" + path, path == SkillPath ) ) continue;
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
