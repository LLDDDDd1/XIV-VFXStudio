using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Preview;
using static VfxEditor.AvfxFormat.Enums;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Every node of the effect in one list: select many, then change them together.</summary>
internal sealed unsafe class OutlinerWindow( EffectSelection selection ) {
    private static readonly (string Label, Func<AvfxNode, bool> Is)[] Kinds = [
        ("粒子 Particles", n => n is AvfxParticle), ("发射器 Emitters", n => n is AvfxEmitter), ("时间线 Timelines", n => n is AvfxTimeline), ("效果器 Effectors", n => n is AvfxEffector),
        ("绑定点 Binders", n => n is AvfxBinder), ("贴图 Textures", n => n is AvfxTexture), ("模型 Models", n => n is AvfxModel)];

    public bool IsOpen;
    private string Query = "", NewName = "";
    private AvfxNode? Renaming;
    private bool FocusRename;

    private float Hue, Saturation = 1, Brightness = 1, Alpha = 1, Size = 1, Speed = 1;
    private int Delay;
    private Vector3 Tint = Vector3.One;

    public void Draw() {
        if( !IsOpen ) return;
        ImGui.SetNextWindowSize( new Vector2( 420, 720 ) * ImGuiHelpers.GlobalScale, ImGuiCond.FirstUseEver );
        if( ImGui.Begin( "节点大纲 Outliner###Outliner", ref IsOpen ) ) {
            if( selection.File is { } file ) DrawBody( file );
            else ImGui.TextDisabled( "先打开一个 .avfx 特效 / Open an .avfx file first" );
        }
        ImGui.End();
    }

    private static string Detail( AvfxNode node ) => node switch {
        AvfxParticle p => $"{AvfxRuntime.KindOf( p )} · {p.DrawModeType.Value}",
        AvfxTexture t => System.IO.Path.GetFileName( t.Path.Value?.TrimEnd( ( char )0 ) ?? "" ),
        AvfxModel m => $"{m.Indexes.Indexes.Count} 面 tris",
        _ => "",
    };

    private void DrawBody( AvfxFile file ) {
        ImGui.SetNextItemWidth( -1 );
        ImGui.InputTextWithHint( "##query", "筛选 Filter", ref Query, 64 );
        bool Shown( AvfxNode n ) => Query.Length == 0 || $"{n.GetText()} {Detail( n )}".Contains( Query, StringComparison.OrdinalIgnoreCase );
        var all = EffectBatch.All( file ).ToList();
        var open = new List<AvfxNode>();

        var panel = selection.Nodes.Count > 0 ? ImGui.GetFrameHeightWithSpacing() * 8.5f : ImGui.GetTextLineHeightWithSpacing() * 2;
        ImGui.BeginChild( "##nodes", new Vector2( 0, -panel ), ImGuiChildFlags.Borders );
        var rows = Kinds.SelectMany( k => all.Where( n => k.Is( n ) && Shown( n ) ) ).ToList();
        var flags = ImGuiMultiSelectFlags.ClearOnEscape | ImGuiMultiSelectFlags.BoxSelect1D | ImGuiMultiSelectFlags.ClearOnClickVoid;
        Apply( ImGui.BeginMultiSelect( flags, selection.Nodes.Count, rows.Count ), rows );
        foreach( var (label, kind) in Kinds ) {
            var group = rows.Where( kind ).ToList();
            if( group.Count == 0 ) continue;
            ImGui.SetNextItemOpen( kind( all.FirstOrDefault( n => n is AvfxParticle ) ?? group[0] ) || group[0] is AvfxEmitter or AvfxTimeline, ImGuiCond.FirstUseEver );
            if( !ImGui.CollapsingHeader( $"{label}  {group.Count}###{label}" ) ) continue;
            foreach( var node in group ) {
                DrawRow( file, node, rows.IndexOf( node ) );
                open.Add( node );
            }
        }
        Apply( ImGui.EndMultiSelect(), rows );
        ImGui.EndChild();

        if( ImGui.IsWindowFocused( ImGuiFocusedFlags.RootAndChildWindows ) && Renaming == null ) {
            selection.HandleKeys( () => open, out _ );
            if( EffectSelection.Key( ImGuiKey.F2 ) && selection.Active is { } active && !ImGui.GetIO().WantTextInput ) {
                (Renaming, NewName, FocusRename) = (active, active.GetRenamed() ?? "", true);
            }
        }
        DrawPanel( file );
    }

    private void Apply( ImGuiMultiSelectIOPtr io, List<AvfxNode> rows ) {
        for( var i = 0; i < io.Requests.Size; i++ ) {
            var request = io.Requests.Data[i];
            if( request.Type == ImGuiSelectionRequestType.SetAll ) {
                if( request.Selected != 0 ) selection.Set( rows );
                else selection.Nodes.RemoveAll( rows.Contains );
            }
            else if( request.Type == ImGuiSelectionRequestType.SetRange ) {
                for( var row = Math.Min( request.RangeFirstItem, request.RangeLastItem ); row <= Math.Max( request.RangeFirstItem, request.RangeLastItem ) && row < rows.Count; row++ ) {
                    selection.Nodes.Remove( rows[( int )row] );
                    if( request.Selected != 0 ) selection.Nodes.Add( rows[( int )row] );
                }
            }
        }
    }

    private void DrawRow( AvfxFile file, AvfxNode node, int index ) {
        ImGui.PushID( index );
        var visible = EffectBatch.Visible( file, node );
        var box = visible == true;
        ImGui.BeginDisabled( visible == null );
        if( ImGui.Checkbox( "##visible", ref box ) ) { new EffectBatch( file, selection.Has( node ) ? selection.Nodes : [node] ).Show( box ); selection.Touch(); }
        ImGui.EndDisabled();
        if( ImGui.IsItemHovered() ) ImGui.SetTooltip( "显示 / 隐藏（H） Show or hide" );
        ImGui.SameLine();
        if( Renaming == node ) {
            ImGui.SetNextItemWidth( -1 );
            if( FocusRename ) ImGui.SetKeyboardFocusHere();
            var done = ImGui.InputText( "##rename", ref NewName, 64, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll );
            if( done ) node.SetRenamed( NewName.Trim() );
            if( done || !FocusRename && !ImGui.IsItemActive() ) Renaming = null;
            FocusRename = false;
        }
        else {
            ImGui.SetNextItemSelectionUserData( index );
            ImGui.Selectable( node.GetText(), selection.Has( node ), ImGuiSelectableFlags.AllowDoubleClick );
            if( ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left ) ) file.SelectItem( node ); // opens it in the editor
            if( Detail( node ) is { Length: > 0 } detail ) {
                ImGui.SameLine();
                ImGui.TextDisabled( detail );
            }
        }
        ImGui.PopID();
    }

    private void DrawPanel( AvfxFile file ) {
        if( selection.Nodes.Count == 0 ) {
            ImGui.TextDisabled( selection.Note.Length > 0 ? selection.Note : "Ctrl / Shift 点选、拖动框选，A 全选；双击打开编辑" );
            ImGui.TextDisabled( "Click with Ctrl or Shift, or drag a box; double-click to edit" );
            return;
        }
        ImGui.TextUnformatted( $"已选 {selection.Nodes.Count} 个 selected" );
        ImGui.SameLine();
        if( ImGui.SmallButton( "复制 Duplicate" ) ) selection.Duplicate();
        ImGui.SameLine();
        if( ImGui.SmallButton( "删除 Delete" ) ) { selection.Delete(); return; }
        if( selection.Note.Length > 0 ) { ImGui.SameLine(); ImGui.TextDisabled( selection.Note ); }

        var third = ( ImGui.GetContentRegionAvail().X - 110 * ImGuiHelpers.GlobalScale ) / 2;
        void Pair( string idA, ref float a, float minA, float maxA, string formatA, string idB, ref float b, float minB, float maxB, string formatB, Action apply ) {
            ImGui.SetNextItemWidth( third );
            ImGui.SliderFloat( idA, ref a, minA, maxA, formatA );
            ImGui.SameLine();
            ImGui.SetNextItemWidth( third );
            ImGui.SliderFloat( idB, ref b, minB, maxB, formatB );
            ImGui.SameLine();
            if( ImGui.Button( $"应用##{idA}" ) ) apply();
        }
        Pair( "##hue", ref Hue, -180, 180, "色相 hue %.0f", "##sat", ref Saturation, 0, 2, "饱和 sat %.2f", () => { selection.Batch.Recolor( Hue, Saturation, 1, 1 ); (Hue, Saturation) = (0, 1); } );
        Pair( "##bri", ref Brightness, 0, 4, "亮度 bright %.2f", "##alpha", ref Alpha, 0, 2, "透明 alpha %.2f", () => { selection.Batch.Recolor( 0, 1, Brightness, Alpha ); (Brightness, Alpha) = (1, 1); } );
        Pair( "##size", ref Size, 0.1f, 5, "大小 size ×%.2f", "##speed", ref Speed, 0.1f, 5, "速度 speed ×%.2f", () => {
            if( Size != 1 ) selection.Movable.Scale( new Vector3( Size ) );
            if( Speed != 1 ) selection.Batch.Speed( Speed );
            (Size, Speed) = (1, 1);
        } );
        ImGui.SetNextItemWidth( third );
        ImGui.InputInt( "##delay", ref Delay );
        ImGui.SameLine();
        if( ImGui.Button( "推迟（帧） Delay frames" ) ) { selection.Batch.Delay( Delay ); Delay = 0; }
        ImGui.ColorEdit3( "##tint", ref Tint, ImGuiColorEditFlags.NoInputs );
        ImGui.SameLine();
        if( ImGui.Button( "统一颜色 Tint" ) ) selection.Batch.Tint( Tint );
        ImGui.SameLine();
        ImGui.SetNextItemWidth( third );
        if( ImGui.BeginCombo( "##blend", "混合 Blend" ) ) {
            foreach( var mode in Enum.GetValues<DrawMode>() ) if( ImGui.Selectable( mode.ToString() ) ) selection.Batch.Blend( mode );
            ImGui.EndCombo();
        }
    }
}
