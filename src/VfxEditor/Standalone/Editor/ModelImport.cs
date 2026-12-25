using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.AvfxFormat;
using VfxEditor.AvfxFormat.Model;
using VfxEditor.Utils.Gltf;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor;

/// <summary>
/// Puts a .glb in an effect's model. The game counts texture coordinates from the picture's centre and other programs from
/// its corner, so it asks which the file has, with the likely answer chosen. A model that this program exported has the game's.
/// </summary>
public static class ModelImport {
    /// <summary>The material of the models this program exports; Blender keeps the name.</summary>
    public const string GameUvMark = "game_uv";

    /// <param name="Ordinary">Its texture coordinates start at the corner, as in Blender.</param>
    /// <param name="Sure">The file says so itself.</param>
    public sealed record Found( int Vertexes, int Triangles, bool Ordinary, bool Sure, string Problem );

    /// <summary>What a file holds, and which texture coordinates it seems to have.</summary>
    public static Found Look( string path ) {
        static Found Bad( string text ) => new( 0, 0, true, false, text );
        SharpGLTF.Schema2.ModelRoot root;
        try { root = SharpGLTF.Schema2.ModelRoot.Load( path ); }
        catch( Exception e ) { return Bad( $"读不了这个文件：{e.Message}¦Could not read the file: {e.Message}" ); }
        var primitives = root.LogicalMeshes.SelectMany( m => m.Primitives ).ToList();
        if( primitives.Count == 0 ) return Bad( "文件里没有网格¦There is no mesh in it" );
        foreach( var (need, zh, en) in new[] { ("NORMAL", "法线", "normals"), ("TANGENT", "切线", "tangents"), ("TEXCOORD_0", "UV", "UVs") } )
            if( primitives.Any( p => !p.VertexAccessors.ContainsKey( need ) ) ) return Bad( $"模型里没有{zh}。在 Blender 导出时，打开“数据 › 网格”，勾上“UV”“法向”“切向”再导出¦The model has no {en}. Export it from Blender again with UVs, Normals and Tangents ticked under Data › Mesh" );
        int vertexes = primitives.Sum( p => p.VertexAccessors["POSITION"].Count ), triangles = primitives.Sum( p => p.GetTriangleIndices().Count() );
        if( vertexes > ushort.MaxValue || triangles > 21845 ) return Bad( $"模型太大：{vertexes} 个顶点、{triangles} 个面，最多 65535 和 21845¦Too large: {vertexes} vertices and {triangles} triangles; the most is 65535 and 21845" );
        var marked = primitives.Any( p => p.Material?.Name?.StartsWith( GameUvMark, StringComparison.Ordinal ) == true );
        var uvs = primitives.SelectMany( p => p.VertexAccessors["TEXCOORD_0"].AsVector2Array() ).ToList();
        // Round a centre at 0 it reaches below zero, and not far past a half
        var centred = uvs.Count > 0 && uvs.Min( v => MathF.Min( v.X, v.Y ) ) < -0.01f && uvs.Max( v => MathF.Max( v.X, v.Y ) ) <= 0.51f;
        return new( vertexes, triangles, !marked && !centred, marked, "" );
    }

    /// <summary>Puts it in, as one step to undo. For use where the effect's commands are current.</summary>
    public static void Put( AvfxModel model, string path, bool ordinary ) {
        if( !GltfModel.ImportModel( path, out var vertexes, out var indexes ) ) throw new InvalidDataException( "模型是空的 / empty mesh" );
        if( ordinary ) GltfModel.CentreUvs( vertexes );
        CommandManager.Add( new AvfxModelImportCommand( model, indexes, vertexes ) );
    }

    // ===== The question =====

    private static (AvfxModel Model, string Path, Found Found)? Asked;
    private static bool Ordinary, Opening;
    private static string Failed = "";

    public static void Ask( AvfxModel model, string path ) {
        Asked = (model, path, Look( path ));
        (Ordinary, Opening, Failed) = (Asked.Value.Found.Ordinary, true, "");
    }

    /// <summary>Drawn with the model it is for.</summary>
    public static void Draw( AvfxModel model ) {
        if( Asked is not { } ask || ask.Model != model ) return;
        var s = ImGuiHelpers.GlobalScale;
        var id = Gui.T( "导入模型¦Import a model" ) + "###modelimport";
        if( Opening ) { ImGui.OpenPopup( id ); Opening = false; }
        var view = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos( view.WorkPos + view.WorkSize / 2, ImGuiCond.Appearing, new Vector2( 0.5f ) );
        ImGui.SetNextWindowSize( new Vector2( 460 * s, 0 ) );
        var open = true;
        if( !ImGui.BeginPopupModal( id, ref open, ImGuiWindowFlags.NoResize ) ) { if( !open ) Asked = null; return; }
        ImGui.TextUnformatted( Path.GetFileName( ask.Path ) );
        if( ask.Found.Problem.Length > 0 || Failed.Length > 0 ) {
            ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.95f, 0.65f, 0.30f, 1 ) );
            Gui.TextWrapped( ask.Found.Problem.Length > 0 ? ask.Found.Problem : Failed );
            ImGui.PopStyleColor();
        }
        else {
            Gui.TextDisabled( $"{ask.Found.Vertexes} 个顶点，{ask.Found.Triangles} 个面¦{ask.Found.Vertexes} vertices, {ask.Found.Triangles} triangles" );
            ImGui.Dummy( new Vector2( 0, 4 * s ) );
            Gui.TextUnformatted( "这个模型的 UV 是哪一种？¦Which texture coordinates does it have?" );
            Choice( "普通 UV¦Ordinary", "在 Blender 等软件里做的模型。导入时会换算成游戏的写法¦Made in Blender or the like. They are turned into the game's", true );
            Choice( "游戏 UV¦The game's", "从本软件导出的模型，或已经自己移过半格的模型。原样导入¦Exported from this program, or moved by half already. They stay as they are", false );
            ImGui.Dummy( new Vector2( 0, 2 * s ) );
            Gui.TextDisabled( ask.Found.Sure ? "这个文件是本软件导出的，已选“游戏 UV”¦This program exported the file, so the game's is chosen" : "已按文件内容选好。导入后贴图错开半格，就撤销后换另一种¦Chosen from what is in the file. If the picture is off by half, undo and choose the other" );
        }
        ImGui.Dummy( new Vector2( 0, 6 * s ) );
        var size = new Vector2( 100 * s, 0 );
        ImGui.SetCursorPosX( ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - size.X * 2 - ImGui.GetStyle().ItemSpacing.X );
        var done = !open;
        if( ImGui.Button( Gui.T( "取消¦Cancel" ) + "##cancel", size ) || ImGui.IsKeyPressed( ImGuiKey.Escape ) ) done = true;
        ImGui.SameLine();
        ImGui.BeginDisabled( ask.Found.Problem.Length > 0 || Failed.Length > 0 );
        ImGui.PushStyleColor( ImGuiCol.Button, Gui.Accent );
        if( ImGui.Button( Gui.T( "导入¦Import" ) + "##import", size ) ) {
            try { Put( model, ask.Path, Ordinary ); done = true; }
            catch( Exception e ) { Dalamud.Error( e, "Could not import data" ); Failed = $"没能导入：{e.Message}¦Could not import it: {e.Message}"; }
        }
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
        if( done ) { ImGui.CloseCurrentPopup(); Asked = null; }
        ImGui.EndPopup();

        void Choice( string name, string about, bool ordinary ) {
            if( ImGui.RadioButton( Gui.T( name ) + $"##{ordinary}", Ordinary == ordinary ) ) Ordinary = ordinary;
            ImGui.Indent( 26 * s );
            ImGui.PushStyleColor( ImGuiCol.Text, new Vector4( 0.60f, 0.60f, 0.62f, 1 ) );
            Gui.TextWrapped( about );
            ImGui.PopStyleColor();
            ImGui.Unindent( 26 * s );
        }
    }
}
