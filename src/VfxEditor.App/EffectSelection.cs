using System.Text.RegularExpressions;
using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>The nodes selected in the effect being edited, shared by the outliner and the preview, with the keys both answer to.</summary>
internal sealed class EffectSelection {
    /// <summary>A node's name in the chosen language; names the user gave stay as they are.</summary>
    public static string NameOf( AvfxNode node ) {
        var text = node.GetText();
        if( !Gui.Chinese || !string.IsNullOrEmpty( node.Renamed ) ) return text;
        var kind = Regex.Match( text, @" \((\w+)\)$" );
        return global::VfxEditor.Localization.UiText.Text( kind.Success ? text[..kind.Index] : text ) + ( kind.Success ? " " + Kinds.GetValueOrDefault( kind.Groups[1].Value, kind.Groups[1].Value ) : "" );
    }

    private static readonly Dictionary<string, string> Kinds = new() {
        ["Quad"] = "平面", ["Decal"] = "贴花", ["DecalRing"] = "贴花圆环", ["Powder"] = "火花", ["Windmill"] = "风车", ["Line"] = "线条", ["Laser"] = "激光", ["Polyline"] = "光带", ["Disc"] = "圆盘",
        ["LightModel"] = "发光模型", ["Model"] = "模型", ["ModelSkin"] = "皮肤", ["Dissolve"] = "溶解", ["Parameter"] = "贴片", ["Polygon"] = "多边形",
        ["Point"] = "点", ["Cone"] = "圆锥", ["ConeModel"] = "锥面", ["SphereModel"] = "球面", ["CylinderModel"] = "圆柱面",
    };

    public static string BlendOf( AvfxParticle particle ) => Gui.Choice( particle.DrawModeType.Value ) ?? $"{particle.DrawModeType.Value}";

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
        if( Pressed( ImGuiKey.Z, ctrl: true ) ) Say( File.Command.TryUndo() ? "撤销¦Undo" : "没有可撤销的¦Nothing to undo" );
        else if( Pressed( ImGuiKey.Z, ctrl: true, shift: true ) || Pressed( ImGuiKey.Y, ctrl: true ) ) Say( File.Command.TryRedo() ? "重做¦Redo" : "没有可重做的¦Nothing to redo" );
        else if( Pressed( ImGuiKey.A ) ) Set( all() );
        else if( Pressed( ImGuiKey.A, alt: true ) ) Nodes.Clear();
        else if( Pressed( ImGuiKey.I, ctrl: true ) ) Set( all().Except( Nodes ) );
        else if( Pressed( ImGuiKey.H, alt: true ) ) Say( new EffectBatch( File, all() ).Show( true ) ? "全部显示¦All shown" : "没有隐藏的¦Nothing hidden" );
        else if( Nodes.Count == 0 ) return false;
        else if( Pressed( ImGuiKey.X ) || Pressed( ImGuiKey.Delete ) ) Delete();
        else if( Pressed( ImGuiKey.D, shift: true ) ) duplicated = Duplicate();
        else if( Pressed( ImGuiKey.H ) ) ToggleShown();
        else if( Pressed( ImGuiKey.H, shift: true ) ) Isolate();
        else return false;
        Touch();
        return true;
    }

    public void ToggleShown() => Batch.Show( Nodes.All( n => EffectBatch.Visible( File!, n ) == false ) );

    public void Isolate() {
        new EffectBatch( File!, Siblings().Except( Nodes ) ).Show( false );
        Touch();
    }

    private IEnumerable<AvfxNode> Siblings() => EffectBatch.All( File! ).Where( n => Nodes.Any( s => s.GetType() == n.GetType() ) );

    public void Delete() {
        var count = Nodes.Count;
        if( Batch.Delete() ) Say( $"已删除 {count} 个，Ctrl+Z 撤销¦Deleted {count}, Ctrl+Z to undo" );
        Nodes.Clear();
    }

    public bool Duplicate() {
        var copies = Batch.Duplicate();
        if( copies.Count == 0 ) return false;
        Set( copies );
        Say( $"已复制 {copies.Count} 个¦Duplicated {copies.Count}" );
        return true;
    }
}
