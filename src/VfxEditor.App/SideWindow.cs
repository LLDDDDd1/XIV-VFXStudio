using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// A second open effect beside the first: its picture (same view, same frame), its outline and its properties. Nodes are
/// dragged from one outline to the other, and either effect is changed as usual.
/// </summary>
internal sealed unsafe class SideWindow {
    public const string Title = "另一个特效¦Second effect###SideEffect";
    public bool IsOpen;

    private readonly PreviewWindow Preview;
    private readonly Action OpenGame, OpenFile;
    private readonly EffectSelection Selection = new() { Side = true };
    private readonly OutlinerWindow Outline;
    private readonly InspectorWindow Properties;
    private PreviewRenderer? Renderer;
    private AvfxRuntime? Runtime;
    private int SeenChanges = -1;
    private AvfxFile? Shown, Main, Waiting;
    private int Wanted = -1000;
    /// <summary>The effect being opened now is for this window.</summary>
    public void Expect() => Wanted = ImGui.GetFrameCount();
    private float Split = 0.5f;

    private static float S => ImGuiHelpers.GlobalScale;

    public SideWindow( PreviewWindow preview, Action openGame, Action openFile ) {
        (Preview, OpenGame, OpenFile) = (preview, openGame, openFile);
        Outline = new( Selection ) { Embedded = true };
        Properties = new( Selection );
        Selection.Other = () => IsOpen ? Preview.Selection : null;
        Preview.Selection.Other = () => IsOpen && Shown != null ? Selection : null;
    }

    private static List<AvfxFile> OpenEffects() => [.. ( Plugin.AvfxManager?.Managers ?? [] ).SelectMany( m => m.Documents ).Select( d => d.File ).Where( f => f != null )];

    /// <summary>Makes an open effect the one worked on in the main editor.</summary>
    private static void MakeMain( AvfxFile file ) {
        foreach( var manager in Plugin.AvfxManager!.Managers ) if( manager.Documents.FirstOrDefault( d => d.File == file ) is { } doc ) {
            manager.SelectDocument( doc );
            Plugin.AvfxManager.SetLastFocusedManager( manager );
            return;
        }
    }

    /// <summary>Never the same as the main one: when that changes to the effect here, the two trade places.</summary>
    private void Choose() {
        var open = OpenEffects();
        var main = Preview.Selection.File;
        if( main != Main ) {
            // One opened from here belongs here
            if( ImGui.GetFrameCount() - Wanted < 600 && main != null && Main != null && open.Contains( Main ) && main != Shown ) {
                (Wanted, Shown) = (-1000, main);
                (Waiting, main) = (Main, Main);
                MakeMain( Main );
            }
            else if( main == Shown ) Shown = Main;
            Main = main;
        }
        if( Waiting != null && Preview.Selection.File == Waiting ) Waiting = null;
        if( Shown == null || !open.Contains( Shown ) || Shown == Main ) Shown = open.LastOrDefault( f => f != Main );
        Selection.Follow( Shown );
    }

    public void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 700, 760 ) * S, ImGuiCond.FirstUseEver );
        if( Gui.Begin( Title, ref IsOpen, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse ) ) {
            Choose();
            DrawHeader();
            if( Shown is { } file ) DrawEffect( file );
            else DrawNone();
        }
        ImGui.End();
    }

    private void DrawNone() {
        ImGui.Spacing();
        Modern.Hint( FontAwesomeIcon.Columns, "再打开一个特效，就会显示在这里。两边都能编辑，粒子、发射器等可以在两边的大纲之间拖动复制，贴图和模型会一起带过去。¦Open another effect to see it here. Both can be edited; drag particles, emitters and the rest from one outline to the other, and their textures and models come along.", Modern.Blue );
        ImGui.Spacing();
        if( Modern.Primary( FontAwesomeIcon.FolderOpen, "游戏里的特效…¦A game effect…", Modern.Blue ) ) OpenGame();
        Modern.Flow( "本地 .avfx…¦A local .avfx…", true );
        if( Modern.Secondary( FontAwesomeIcon.File, "本地 .avfx…¦A local .avfx…" ) ) OpenFile();
    }

    private void DrawHeader() {
        if( Shown == null ) return;
        var open = OpenEffects().Where( f => f != Main ).ToList();
        var swap = Modern.Width( "对调¦Swap", true );
        ImGui.SetNextItemWidth( MathF.Max( 90 * S, ImGui.GetContentRegionAvail().X - swap - ImGui.GetStyle().ItemSpacing.X ) );
        ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, new Vector2( 10, 6 ) * S ); // as high as the button beside it
        var opened = ImGui.BeginCombo( "##effect", $"{FontAwesomeIcon.Magic.ToIconString()}  {NodeClipboard.NameOf( Shown )}" );
        ImGui.PopStyleVar();
        if( opened ) {
            for( var i = 0; i < open.Count; i++ ) if( ImGui.Selectable( $"{NodeClipboard.NameOf( open[i] )}##{i}", open[i] == Shown ) ) Shown = open[i];
            ImGui.Separator();
            if( Gui.Selectable( "打开游戏里的特效…¦Open a game effect…" ) ) OpenGame();
            if( Gui.Selectable( "打开本地 .avfx…¦Open a local .avfx…" ) ) OpenFile();
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if( Modern.Secondary( FontAwesomeIcon.ExchangeAlt, "对调¦Swap" ) && Main != null ) MakeMain( Shown );
        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "和左边的主特效对调位置（时间轴、节点图跟着主特效走）¦Trades places with the main effect (the timeline and node graph follow the main one)" );
    }

    private void DrawEffect( AvfxFile file ) {
        ImGui.PushID( System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode( file ) );
        var room = ImGui.GetContentRegionAvail();
        var gap = 6 * S;
        var top = MathF.Floor( Math.Clamp( room.Y * Split, 120 * S, MathF.Max( 120 * S, room.Y - 140 * S ) ) );
        var wide = room.X > 900 * S;
        // Narrow: picture and outline above, properties below. Wide: the properties have the right side.
        if( wide ) {
            var left = MathF.Floor( room.X * 0.55f );
            ImGui.BeginGroup();
            DrawView( new Vector2( left, top ) );
            Bar( left, gap, room.Y );
            Outline.DrawIn( file, new Vector2( left, 0 ) );
            ImGui.EndGroup();
            ImGui.SameLine( 0, gap );
            DrawProperties( file, new Vector2( 0, 0 ) );
        }
        else {
            var left = MathF.Floor( ( room.X - gap ) * 0.52f );
            DrawView( new Vector2( left, top ) );
            ImGui.SameLine( 0, gap );
            Outline.DrawIn( file, new Vector2( 0, top ) );
            Bar( room.X, gap, room.Y );
            DrawProperties( file, new Vector2( 0, 0 ) );
        }
        ImGui.PopID();
        Undo( file );
    }

    /// <summary>Between the picture and what is below it: drag to share the height.</summary>
    private void Bar( float width, float high, float all ) {
        var spacing = ImGui.GetStyle().ItemSpacing;
        ImGui.SetCursorPosY( ImGui.GetCursorPosY() - spacing.Y );
        ImGui.InvisibleButton( "##share", new Vector2( width, high ) );
        var on = ImGui.IsItemHovered() || ImGui.IsItemActive();
        if( on ) ImGui.SetMouseCursor( ImGuiMouseCursor.ResizeNs );
        if( ImGui.IsItemActive() ) Split = Math.Clamp( Split + ImGui.GetIO().MouseDelta.Y / MathF.Max( 1, all ), 0.15f, 0.85f );
        var (a, b) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.GetWindowDrawList().AddRectFilled( new Vector2( a.X, ( a.Y + b.Y ) / 2 - 1 ), new Vector2( b.X, ( a.Y + b.Y ) / 2 + 1 ), on ? 0xFFE0A050 : 0x30FFFFFF );
        ImGui.SetCursorPosY( ImGui.GetCursorPosY() - spacing.Y );
    }

    private void DrawProperties( AvfxFile file, Vector2 size ) {
        if( ImGui.BeginChild( "##properties", size ) ) {
            var copying = Plugin.AvfxManager?.Managers.FirstOrDefault( m => m.Documents.Any( d => d.File == file ) );
            CommandManager.Push( file.Command );
            global::VfxEditor.Data.Copy.CopyManager.Push( copying?.Copy );
            try { using( VfxEditor.Standalone.Editor.Pages.Page( "SideEffect" ) ) Properties.Draw( file ); }
            finally { global::VfxEditor.Data.Copy.CopyManager.Pop(); CommandManager.Pop(); }
        }
        ImGui.EndChild();
    }

    /// <summary>Ctrl+Z anywhere in this window is for this effect.</summary>
    private void Undo( AvfxFile file ) {
        var io = ImGui.GetIO();
        if( io.WantTextInput || !ImGui.IsWindowFocused( ImGuiFocusedFlags.RootAndChildWindows ) || Playback.LastUndoFrame == ImGui.GetFrameCount() ) return;
        var redo = EffectSelection.Key( ImGuiKey.Y, ctrl: true ) || EffectSelection.Key( ImGuiKey.Z, ctrl: true, shift: true );
        if( !redo && !EffectSelection.Key( ImGuiKey.Z, ctrl: true ) ) return;
        Playback.LastUndoFrame = ImGui.GetFrameCount();
        if( redo ? file.Command.TryRedo() : file.Command.TryUndo() ) Toasts.Show( ( redo ? "已重做¦Redone" : "已撤销¦Undone" ).Replace( "¦", $"（{NodeClipboard.NameOf( file )}）¦" ) );
        Selection.Touch();
    }

    // ===== The picture =====

    /// <summary>At the frame the main preview is at.</summary>
    private void Advance( AvfxFile file ) {
        if( Runtime?.File != file ) { Runtime = new( file ); SeenChanges = file.Command.Changes; }
        var now = Preview.EffectFrame ?? Playback.Host?.Frame ?? 0;
        // A change shows at once in a paused picture; a playing one shows it by itself
        var changed = SeenChanges != file.Command.Changes && Playback.Host?.Playing != true;
        SeenChanges = file.Command.Changes;
        if( changed || Runtime.Time > now ) Runtime.Reset();
        for( var guard = 0; ( int )Runtime.Time < now && guard < 3000; guard++ ) Runtime.Step();
    }

    private Vector2 Pressed;

    private void DrawView( Vector2 size ) {
        size = Vector2.Max( size, new Vector2( 16 ) );
        Renderer ??= new( Plugin.DirectXManager.Device );
        var main = Preview.RendererForCapture;
        (Renderer.ShowGrid, Renderer.ShowGround, Renderer.ShowCharacters, Renderer.ShowTextures, Renderer.Background, Renderer.GroundColor, Renderer.GroundHeight, Renderer.GroundOccludes)
            = (main.ShowGrid, main.ShowGround, main.ShowCharacters, main.ShowTextures, main.Background, main.GroundColor, main.GroundHeight, main.GroundOccludes);
        Renderer.ShowCamera = false;
        Advance( Shown! );
        var outlined = new Dictionary<AvfxNode, bool>( ReferenceEqualityComparer.Instance );
        PreviewWindow.OutlineOf( Selection, outlined );
        Renderer.Outline.Clear();
        foreach( var node in outlined.Keys ) Renderer.Outline.Add( node );
        Renderer.Resize( ( int )size.X, ( int )size.Y );
        Renderer.Render( Runtime, Preview.ViewCamera );

        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton( "##picture", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle );
        var draw = ImGui.GetWindowDrawList();
        draw.AddImageRounded( new ImTextureRef( null, new ImTextureID( Renderer.Output ) ), at, at + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 4 * S );
        Preview.DrawOutlines( Renderer, at, size, outlined );
        var io = ImGui.GetIO();
        var camera = Preview.ViewCamera;
        if( ImGui.IsItemHovered() && io.MouseWheel != 0 ) camera.Zoom( io.MouseWheel );
        if( ImGui.IsItemActivated() ) Pressed = io.MousePos;
        if( ImGui.IsItemActive() ) {
            if( ImGui.IsMouseDragging( ImGuiMouseButton.Right ) || ImGui.IsMouseDragging( ImGuiMouseButton.Middle ) && io.KeyShift ) camera.Pan( io.MouseDelta.X, io.MouseDelta.Y );
            else if( ImGui.IsMouseDragging( ImGuiMouseButton.Middle ) || ImGui.IsMouseDragging( ImGuiMouseButton.Left, 4 ) ) camera.Orbit( io.MouseDelta.X, io.MouseDelta.Y );
        }
        if( ImGui.IsItemDeactivated() && ImGui.IsMouseReleased( ImGuiMouseButton.Left ) && Vector2.Distance( Pressed, io.MousePos ) < 4 )
            Selection.Click( Renderer.Pick( Runtime, camera, ( io.MousePos - at ) / size ).FirstOrDefault( n => !Selection.Locked.Contains( n ) ), io.KeyShift || io.KeyCtrl );
        if( Selection.Note is { Length: > 0 } note ) {
            var words = Gui.CalcTextSize( note );
            draw.AddRectFilled( at + new Vector2( 6 ) * S, at + new Vector2( 6 ) * S + words + new Vector2( 12, 8 ) * S, 0xB0202020, 4 * S );
            draw.AddText( at + new Vector2( 12, 10 ) * S, 0xFFFFFFFF, Gui.T( note ) );
        }
    }
}
