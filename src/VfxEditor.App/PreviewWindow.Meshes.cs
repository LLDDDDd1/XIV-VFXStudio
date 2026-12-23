using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>Over the picture of a model on its own: its meshes to show and hide, and which of the mod's models a material is seen on.</summary>
internal sealed unsafe partial class PreviewWindow {
    private readonly Dictionary<string, MeshView> MaterialViews = new( StringComparer.OrdinalIgnoreCase );
    private List<PackLayer.Model> WornModels = []; // the mod's models with the material being edited
    private string WornChosen = "", MaterialShown = "";
    private bool MeshesOpen = true, OverMeshes;
    private Vector2 MeshPress;

    private static string SourceOf( System.Text.Json.Nodes.JsonObject summary ) => summary["replace"]?.ToString() is { Length: > 0 } replace ? replace : summary["source"]?.ToString() ?? "";

    /// <summary>The model a material of the mod being packed is shown on: the mod's own, or null when it has none with it.</summary>
    private PackLayer.Model? PackModelFor( string material ) {
        WornModels = PackLayer.Active ? PackLayer.Using( material ) : [];
        return WornModels.Find( m => m.Local + m.Option == WornChosen ) ?? WornModels.FirstOrDefault();
    }

    /// <summary>Live contents of an open .mtrl for a path: the one in front, else the one opened for just this file.</summary>
    private static byte[]? OpenMaterialBytes( string path ) {
        if( Plugin.MtrlManager == null || string.IsNullOrEmpty( path ) ) return null;
        static string Norm( string? p ) => ( p ?? "" ).Replace( '\\', '/' ).TrimStart( '/' );
        var norm = Norm( path );
        var name = System.IO.Path.GetFileName( norm );
        var packed = PackLayer.Resolve( norm );
        var front = Gui.ShownEditor?.Group == ( object? )Plugin.MtrlManager;
        (int Rank, Formats.MtrlFormat.MtrlFile? File) best = (0, null);
        foreach( var manager in Plugin.MtrlManager.Managers ) foreach( var doc in manager.Documents ) {
            if( doc?.File == null ) continue;
            var sum = doc.AutomationSummary();
            var (rep, src) = (Norm( sum["replace"]?.ToString() ), Norm( sum["source"]?.ToString() ));
            var exact = rep.Equals( norm, StringComparison.OrdinalIgnoreCase ) || src.Equals( norm, StringComparison.OrdinalIgnoreCase );
            if( !exact && !( name.Length > 0 && ( System.IO.Path.GetFileName( rep ).Equals( name, StringComparison.OrdinalIgnoreCase ) || System.IO.Path.GetFileName( src ).Equals( name, StringComparison.OrdinalIgnoreCase ) ) ) ) continue;
            var active = front && doc == manager.ActiveDocument;
            // Two options of a mod may have different files for one path: only the copy of the one shown counts
            if( !active && packed != null && src.Contains( "/pack/open/" ) && !System.IO.Path.GetFileName( packed ).StartsWith( System.IO.Path.GetFileName( System.IO.Path.GetDirectoryName( src ) ?? "" ), StringComparison.OrdinalIgnoreCase ) ) continue;
            var rank = ( active ? 4 : 0 ) + ( exact ? 2 : 1 );
            if( rank > best.Rank ) best = (rank, doc.File);
        }
        try { return best.File?.ToBytes(); }
        catch { return null; }
    }

    private void DrawMeshes( Vector2 corner, Vector2 size, bool hovered ) {
        OverMeshes = false;
        if( ModelShown?.View is not { Pieces.Count: > 0 } view ) return;
        MeshView.Shown = view;
        PickMesh( view, corner, size, hovered );
        var s = ImGuiHelpers.GlobalScale;
        var width = MathF.Min( 330 * s, size.X - 20 * s );
        if( width < 150 * s || size.Y < 140 * s ) return;
        var style = ImGui.GetStyle();
        var row = ImGui.GetFrameHeight();
        var rows = MeshPage.Lines( view ) * MeshPage.LineHeight;
        var fixedHeight = 16 * s + row + ( MeshesOpen ? ( row + style.ItemSpacing.Y ) * ( 1 + ( WornModels.Count > 1 ? 1 : 0 ) + ( view.Dyes != 0 ? 1 : 0 ) ) + style.ItemSpacing.Y : 0 );
        var listHeight = MeshesOpen ? MathF.Min( rows, MathF.Max( 60 * s, size.Y * 0.62f - fixedHeight ) ) : 0;
        var after = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos( corner + new Vector2( 10, 10 ) * s );
        ImGui.PushStyleColor( ImGuiCol.ChildBg, new Vector4( 0.085f, 0.088f, 0.095f, 0.86f ) );
        ImGui.PushStyleColor( ImGuiCol.Border, new Vector4( 1, 1, 1, 0.12f ) );
        ImGui.PushStyleVar( ImGuiStyleVar.ChildRounding, 7 * s );
        ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 8, 8 ) * s );
        var open = ImGui.BeginChild( "##meshlist", new Vector2( MeshesOpen ? width : MathF.Min( width, 170 * s ), fixedHeight + listHeight ), ImGuiChildFlags.Borders | ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse );
        ImGui.PopStyleVar( 2 );
        ImGui.PopStyleColor( 2 );
        if( open ) {
            var seen = view.Pieces.Count( p => !view.Hidden.Contains( p.Id ) );
            ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
            ImGui.PushStyleVar( ImGuiStyleVar.ButtonTextAlign, new Vector2( 0, 0.5f ) );
            if( ImGui.Button( $"{( MeshesOpen ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight ).ToIconString()}  {Gui.T( $"网格  显示 {seen} / {view.Pieces.Count}¦Meshes  {seen} of {view.Pieces.Count} shown" )}###fold", new Vector2( -1, 0 ) ) ) MeshesOpen = !MeshesOpen;
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
            if( MeshesOpen ) {
                if( WornModels.Count > 1 ) {
                    var now = WornModels.Find( m => m.GamePath == view.Path && m.Local + m.Option == WornChosen ) ?? WornModels[0];
                    ImGui.SetNextItemWidth( -1 );
                    if( ImGui.BeginCombo( "##model", now.Label ) ) {
                        foreach( var m in WornModels ) if( ImGui.Selectable( $"{m.Label}##{m.Local}{m.Option}", m == now ) ) (WornChosen, PackLayer.Worn) = (m.Local + m.Option, m.Option);
                        ImGui.EndCombo();
                    }
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( "模组里有几个模型用到这个材质，选一个来看¦Several models of the mod use this material; choose one to see it on" );
                }
                if( view.Dyes != 0 ) DyePreview.Combos( view.Dyes, ImGui.GetContentRegionAvail().X, true );
                MeshPage.Buttons( view, MaterialShown );
                if( ImGui.BeginChild( "##rows", new Vector2( 0, 0 ) ) ) MeshPage.List( view, MaterialShown );
                ImGui.EndChild();
            }
        }
        OverMeshes = ImGui.IsWindowHovered( ImGuiHoveredFlags.ChildWindows );
        ImGui.EndChild();
        ImGui.SetCursorScreenPos( after );
    }

    /// <summary>A click on the model chooses the piece there, a double click shows only that one; beside the model it shows all.</summary>
    private void PickMesh( MeshView view, Vector2 corner, Vector2 size, bool hovered ) {
        var mouse = ImGui.GetMousePos();
        if( hovered && ImGui.IsMouseClicked( ImGuiMouseButton.Left ) ) MeshPress = mouse;
        var twice = hovered && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left );
        if( !hovered || !twice && ( !ImGui.IsMouseReleased( ImGuiMouseButton.Left ) || Vector2.Distance( mouse, MeshPress ) > 4 ) ) return;
        var (from, direction) = Camera.Ray( new( ( mouse.X - corner.X ) / size.X * 2 - 1, 1 - ( mouse.Y - corner.Y ) / size.Y * 2 ), Camera.View * Camera.Projection( size.X / size.Y ) );
        var model = ModelShown!.Model;
        var (near, hit) = (float.MaxValue, ( MeshView.Id? )null);
        foreach( var (start, count, _, _) in model.Parts ) {
            if( !model.Pieces.TryGetValue( start, out var id ) || view.Hidden.Contains( id ) ) continue;
            for( var i = start; i + 2 < start + count; i += 3 ) {
                var (a, b, c) = (model.Triangles[i].Position, model.Triangles[i + 1].Position, model.Triangles[i + 2].Position);
                var (e1, e2) = (b - a, c - a);
                var p = Vector3.Cross( direction, e2 );
                var det = Vector3.Dot( e1, p );
                if( MathF.Abs( det ) < 1e-12f ) continue;
                var t = from - a;
                var u = Vector3.Dot( t, p ) / det;
                if( u < 0 || u > 1 ) continue;
                var q = Vector3.Cross( t, e1 );
                var v = Vector3.Dot( direction, q ) / det;
                if( v < 0 || u + v > 1 ) continue;
                var far = Vector3.Dot( e2, q ) / det;
                if( far > 0 && far < near ) (near, hit) = (far, id);
            }
        }
        if( hit is not { } found ) { if( twice ) view.All(); return; }
        view.Chosen = found;
        (view.Pointed, view.PointedAt) = (found, ImGui.GetFrameCount() + 14); // lights up for a moment
        if( twice ) view.Only( found );
    }
}
