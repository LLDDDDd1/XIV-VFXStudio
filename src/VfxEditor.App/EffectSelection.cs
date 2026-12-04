using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>The nodes selected in the effect being edited, shared by the outliner and the preview, with the keys both answer to.</summary>
internal sealed class EffectSelection {
    public AvfxFile? File { get; private set; }
    public readonly List<AvfxNode> Nodes = [];
    /// <summary>The last one chosen: what single-node actions work on.</summary>
    public AvfxNode? Active => Nodes.Count > 0 ? Nodes[^1] : null;
    public string Message { get; private set; } = "";
    private double MessageUntil;

    /// <summary>Counts changes made here, so a paused preview knows to catch up.</summary>
    public int Version { get; private set; }
    public void Touch() => Version++;

    public EffectBatch Batch { get { Touch(); return new( File!, Nodes ); } }
    /// <summary>The selection without what moves along with a selected emitter anyway.</summary>
    public EffectBatch Movable {
        get {
            Touch();
            var carried = new HashSet<AvfxNode>();
            foreach( var emitter in Nodes.OfType<AvfxEmitter>() )
                carried.UnionWith( emitter.Particles.Select( i => ( AvfxNode )i.ParticleSelect.Selected ).Concat( emitter.Emitters.Select( i => ( AvfxNode )i.EmitterSelect.Selected ) ).Where( n => n != null && n != emitter ) );
            return new( File!, Nodes.Where( n => !carried.Contains( n ) ) );
        }
    }

    public bool Has( AvfxNode node ) => Nodes.Contains( node );
    public string Note => ImGui.GetTime() < MessageUntil ? Message : "";

    public void Say( string message ) {
        Message = message;
        MessageUntil = ImGui.GetTime() + 4;
    }

    /// <summary>Follows the file being edited and forgets nodes that are gone.</summary>
    public void Follow( AvfxFile? file ) {
        if( file != File ) Nodes.Clear();
        File = file;
        if( file == null || Nodes.Count == 0 ) return;
        var there = EffectBatch.All( file ).ToHashSet();
        Nodes.RemoveAll( n => !there.Contains( n ) );
    }

    public void Set( IEnumerable<AvfxNode> nodes ) {
        var next = nodes.ToList();
        Nodes.Clear();
        Nodes.AddRange( next );
    }

    /// <summary>A click: alone, or with Shift / Ctrl adding and removing.</summary>
    public void Click( AvfxNode? node, bool extend ) {
        if( !extend ) Nodes.Clear();
        if( node == null ) return;
        if( !Nodes.Remove( node ) || !extend ) Nodes.Add( node );
    }

    private static bool Pressed( ImGuiKey key, bool ctrl = false, bool shift = false, bool alt = false ) {
        var io = ImGui.GetIO();
        return io.KeyCtrl == ctrl && io.KeyShift == shift && io.KeyAlt == alt && ImGui.IsKeyPressed( key, false );
    }

    public static bool Key( ImGuiKey key, bool ctrl = false, bool shift = false, bool alt = false ) => Pressed( key, ctrl, shift, alt );

    /// <summary>Blender's keys for selecting, copying, hiding and deleting. True when one was used.</summary>
    /// <param name="all">What "all" means where the keys were pressed.</param>
    public bool HandleKeys( Func<IEnumerable<AvfxNode>> all, out bool duplicated ) {
        duplicated = false;
        if( File == null || ImGui.GetIO().WantTextInput ) return false;
        if( Pressed( ImGuiKey.Z, ctrl: true ) ) Say( File.Command.TryUndo() ? "撤销 Undo" : "没有可撤销的 Nothing to undo" );
        else if( Pressed( ImGuiKey.Z, ctrl: true, shift: true ) || Pressed( ImGuiKey.Y, ctrl: true ) ) Say( File.Command.TryRedo() ? "重做 Redo" : "没有可重做的 Nothing to redo" );
        else if( Pressed( ImGuiKey.A ) ) Set( all() );
        else if( Pressed( ImGuiKey.A, alt: true ) ) Nodes.Clear();
        else if( Pressed( ImGuiKey.I, ctrl: true ) ) Set( all().Except( Nodes ) );
        else if( Pressed( ImGuiKey.H, alt: true ) ) Say( new EffectBatch( File, all() ).Show( true ) ? "全部显示 All shown" : "没有隐藏的 Nothing hidden" );
        else if( Nodes.Count == 0 ) return false;
        else if( Pressed( ImGuiKey.X ) || Pressed( ImGuiKey.Delete ) ) Delete();
        else if( Pressed( ImGuiKey.D, shift: true ) ) duplicated = Duplicate();
        else if( Pressed( ImGuiKey.H ) ) Batch.Show( Nodes.All( n => EffectBatch.Visible( File, n ) == false ) );
        else if( Pressed( ImGuiKey.H, shift: true ) ) new EffectBatch( File, Siblings().Except( Nodes ) ).Show( false );
        else return false;
        Touch();
        return true;
    }

    private IEnumerable<AvfxNode> Siblings() => EffectBatch.All( File! ).Where( n => Nodes.Any( s => s.GetType() == n.GetType() ) );

    public void Delete() {
        var count = Nodes.Count;
        if( Batch.Delete() ) Say( $"已删除 {count} 个，Ctrl+Z 撤销 / Deleted" );
        Nodes.Clear();
    }

    public bool Duplicate() {
        var copies = Batch.Duplicate();
        if( copies.Count == 0 ) return false;
        Set( copies );
        Say( $"已复制 {copies.Count} 个 / Duplicated" );
        return true;
    }
}
