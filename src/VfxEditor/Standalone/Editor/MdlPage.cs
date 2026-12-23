using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Formats.MdlFormat.Box;
using VfxEditor.Formats.MdlFormat.Mesh;
using VfxEditor.Formats.MdlFormat.Mesh.Base;
using VfxEditor.Formats.MdlFormat.Mesh.TerrainShadow;
using VfxEditor.Localization;

namespace VfxEditor.Standalone.Editor {
    /// <summary>What a model has besides its usual meshes (<see cref="MeshPage"/>): the meshes for water, shadows, glass and so on, and the boxes around it.</summary>
    public static class MdlPage {
        private const string Bones = "骨骼的包围盒¦Boxes of the bones", Unknown = "用途未知¦Unknown use";
        private static readonly ConditionalWeakTable<MdlFile, FlatList> Meshes = [], Boxes = [];

        // ===== The other meshes =====

        private static IEnumerable<(string Name, IReadOnlyList<MdlMeshData> Meshes)> Others( MdlFile file, int level ) {
            if( level < file.UsedLods.Count ) foreach( var kind in file.UsedLods[level].Others ) if( kind.Meshes.Count > 0 ) yield return kind;
            if( file.HasExtraLods && level < file.ExtraLods.Count ) foreach( var kind in file.ExtraLods[level].Others ) if( kind.Meshes.Count > 0 ) yield return kind;
        }

        public static bool HasOthers( MdlFile file ) => file.HasExtraLods || file.UsedLods.Any( l => l.Others.Any( o => o.Meshes.Count > 0 ) );

        public static List<FlatRow> OtherRows( MdlFile file ) {
            var rows = new List<FlatRow>();
            for( var i = 0; i < Math.Max( file.UsedLods.Count, file.HasExtraLods ? file.ExtraLods.Count : 0 ); i++ ) {
                var extra = file.HasExtraLods && i < file.ExtraLods.Count ? file.ExtraLods[i] : null;
                var kinds = Others( file, i ).ToList();
                if( kinds.Count == 0 && extra == null ) continue;
                rows.Add( new() { Item = i, Name = $"细节层级 {i}¦Level of detail {i}", About = $"{kinds.Sum( k => k.Meshes.Count )}" } );
                foreach( var (name, meshes) in kinds ) for( var n = 0; n < meshes.Count; n++ ) {
                    var mesh = meshes[n];
                    rows.Add( new() { Item = mesh, Depth = 1, Name = $"{UiText.Text( name )} {n}", Kind = UiText.Text( name ), Words = name, About = MeshPage.Short( ( mesh as MdlMesh )?.MaterialName ), Draw = () => DrawMesh( mesh ) } );
                    if( mesh is MdlMesh one ) for( var s = 0; s < one.Pieces.Count; s++ ) {
                        var piece = one.Pieces[s];
                        rows.Add( new() { Item = piece, Depth = 2, Name = $"子网格 {n}.{s}¦Submesh {n}.{s}", About = string.Join( ", ", piece.Attributes.Select( a => a.Value ) ), Draw = () => DrawPiece( piece ) } );
                    }
                    if( mesh is MdlTerrainShadowMesh shadow ) for( var s = 0; s < shadow.Pieces.Count; s++ ) {
                        var piece = shadow.Pieces[s];
                        rows.Add( new() { Item = piece, Depth = 2, Name = $"子网格 {n}.{s}¦Submesh {n}.{s}", Draw = () => { piece.DrawSettings(); piece.DrawView(); } } );
                    }
                }
                if( extra != null ) rows.Add( new() { Item = extra, Depth = 1, Name = "未知参数¦Unknown parameters", Kind = "未知¦Unknown", Draw = extra.DrawParameters } );
            }
            return rows;
        }

        private static void DrawMesh( MdlMeshData mesh ) {
            var points = mesh is MdlMesh usual ? usual.Vertices : ( mesh as MdlTerrainShadowMesh )?.Vertices;
            Gui.TextDisabled( $"{mesh.GetIndexCount() / 3} 个三角形，{points} 个顶点¦{mesh.GetIndexCount() / 3} triangles, {points} vertices" );
            if( mesh is MdlMesh one ) {
                one.DrawSettings();
                var shapes = one.ShapeNames.ToList();
                if( shapes.Count > 0 ) Gui.TextWrapped( $"形状键：{string.Join( "、", shapes )}¦Shapes: {string.Join( ", ", shapes )}" );
            }
            mesh.DrawView();
        }

        private static void DrawPiece( MdlSubMesh piece ) {
            Gui.TextDisabled( $"{piece.GetIndexCount() / 3} 个三角形¦{piece.GetIndexCount() / 3} triangles" );
            if( Gui.CollapsingHeader( $"部件属性（{piece.Attributes.Count}）¦Attributes ({piece.Attributes.Count})###attributes", ImGuiTreeNodeFlags.DefaultOpen ) ) { ImGui.PushID( "attributes" ); piece.AttributeView.Draw(); ImGui.PopID(); }
            if( Gui.CollapsingHeader( $"用到的骨骼（{piece.Bones.Count}）¦Bones used ({piece.Bones.Count})###bones" ) ) { ImGui.PushID( "bones" ); piece.BoneView.Draw(); ImGui.PopID(); }
            piece.DrawView();
        }

        public static void DrawOthers( MdlFile file ) => Meshes.GetValue( file, _ => new( "others" ) ).Draw( file, () => OtherRows( file ) );

        // ===== The boxes =====

        public static List<FlatRow> BoxRows( MdlFile file ) {
            var (model, water, fog, unknown) = file.Boxes;
            var rows = new List<FlatRow>();
            void Whole( MdlBoundingBox box, string name ) => rows.Add( new() { Item = box, Name = name, Kind = "整体¦Whole", Draw = box.Draw } );
            Whole( model, "整个模型¦Whole model" );
            Whole( water, "水面¦Water" );
            Whole( fog, "垂直雾¦Vertical fog" );
            rows.Add( new() { Item = Bones, Name = Bones, About = $"{file.BoneBoxes.Count}" } );
            for( var i = 0; i < file.BoneBoxes.Count; i++ ) {
                var name = file.BoneBoxes[i].Name.Value;
                rows.Add( new FlatRow { Depth = 1, Name = string.IsNullOrEmpty( name ) ? $"包围盒 {i}¦Box {i}" : name, Kind = "骨骼¦Bone", Draw = file.BoneBoxes[i].Draw }.In( file.BoneBoxes, i, false ) );
            }
            rows.Add( new() { Item = Unknown, Name = Unknown, About = $"{file.UnknownBoxes.Count + 1}" } );
            rows.Add( new() { Item = unknown, Depth = 1, Name = "包围盒¦Box", Kind = "未知¦Unknown", Draw = unknown.Draw } );
            for( var i = 0; i < file.UnknownBoxes.Count; i++ ) rows.Add( new FlatRow { Depth = 1, Name = $"包围盒 {i}¦Box {i}", Kind = "未知¦Unknown", Draw = file.UnknownBoxes[i].Draw }.In( file.UnknownBoxes, i, false ) );
            return rows;
        }

        public static void DrawBoxes( MdlFile file ) {
            var list = Boxes.GetValue( file, _ => new( "boxes" ) );
            list.Draw( file, () => BoxRows( file ),
                ("骨骼的包围盒¦Box of a bone", () => list.Choose( ListRows.Add( file.BoneBoxes, new MdlBoneBoundingBox() ) )),
                ("用途未知的包围盒¦Box of unknown use", () => list.Choose( ListRows.Add( file.UnknownBoxes, new MdlBoundingBox() ) )) );
        }
    }
}
