using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using VfxEditor.Formats.SkpFormat;
using VfxEditor.Formats.SkpFormat.LookAt;
using VfxEditor.SklbFormat.Layers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>A skeleton's settings (.skp): every part that is switched on, in one list.</summary>
    public static class SkpPage {
        private const string Layers = "动画层¦Animation layers", Params = "注视的参数¦Look at: parameters", Groups = "注视的骨骼组¦Look at: groups of bones";
        private static readonly ConditionalWeakTable<SkpFile, FlatList> Lists = [];
        private static FlatList List( SkpFile file ) => Lists.GetValue( file, _ => new( "skp" ) );

        public static List<FlatRow> Rows( SkpFile file ) {
            var rows = new List<FlatRow>();
            if( file.HasAnimation ) {
                var layers = file.Animation.Layers;
                rows.Add( new() { Item = Layers, Name = Layers, About = $"{layers.Count}" } );
                for( var i = 0; i < layers.Count; i++ ) rows.Add( new FlatRow {
                    Depth = 1, Name = $"层 {i}¦Layer {i}", About = $"ID {layers[i].Id.Value} · {layers[i].Bones.Count} 根骨骼¦ID {layers[i].Id.Value} · {layers[i].Bones.Count} bones", Kind = "层¦Layer", Draw = layers[i].Draw,
                }.In( layers, i ) );
            }
            if( file.HasLookAt ) {
                var (all, groups) = (file.LookAt.Params, file.LookAt.Groups);
                rows.Add( new() { Item = Params, Name = Params, About = $"{all.Count}" } );
                for( var i = 0; i < all.Count; i++ ) {
                    var number = all[i].Index.Value;
                    var bones = groups.SelectMany( g => g.Elements ).Count( e => e.ParameterIndex.Value == number );
                    rows.Add( new FlatRow {
                        Depth = 1, Name = $"参数 {number}¦Parameters {number}", About = $"{bones} 根骨骼在用¦used by {bones} bones", Kind = "参数¦Parameters", Draw = all[i].Draw,
                    }.In( all, i ) );
                }
                rows.Add( new() { Item = Groups, Name = Groups, About = $"{groups.Count}" } );
                for( var i = 0; i < groups.Count; i++ ) {
                    var group = groups[i];
                    rows.Add( new FlatRow {
                        Depth = 1, Name = group.Id.Value.Length > 0 ? group.Id.Value : $"组 {i}¦Group {i}", About = $"{group.Elements.Count} 根骨骼¦{group.Elements.Count} bones", Kind = "组¦Group", Draw = () => group.Id.Draw(),
                    }.In( groups, i ) );
                    for( var n = 0; n < group.Elements.Count; n++ ) {
                        var bone = group.Elements[n];
                        rows.Add( new FlatRow {
                            Depth = 2, Name = bone.BoneName.Value.Length > 0 ? bone.BoneName.Value : $"骨骼 {n}¦Bone {n}", About = $"参数 {bone.ParameterIndex.Value}¦parameters {bone.ParameterIndex.Value}", Words = bone.ParentBoneName.Value, Kind = "骨骼¦Bone", Draw = bone.Draw,
                        }.In( group.Elements, n ) );
                    }
                }
            }
            if( file.HasSlope ) rows.Add( new() { Item = file.Slope, Name = "斜坡¦Slope", Kind = "斜坡¦Slope", Draw = file.Slope.Draw } );
            return rows;
        }

        public static void Draw( SkpFile file ) {
            if( !file.HasAnimation && !file.HasLookAt && !file.HasSlope ) { Gui.TextDisabled( "上面勾选的部分会列在这里¦The parts ticked above are listed here" ); return; }
            var list = List( file );
            var add = new List<(string, Action)>();
            if( file.HasAnimation ) add.Add( ("动画层¦Animation layer", () => list.Choose( ListRows.Add( file.Animation.Layers, new SklbLayer( null ) ) )) );
            if( file.HasLookAt ) {
                add.Add( ("注视参数¦Look at parameters", () => list.Choose( ListRows.Add( file.LookAt.Params, new SkpLookAtParam() ) )) );
                add.Add( ("骨骼组¦Group of bones", () => list.Choose( ListRows.Add( file.LookAt.Groups, new SkpLookAtGroup() ) )) );
                var bone = list.Chosen as SkpLookAtGroupElement;
                var into = list.Chosen as SkpLookAtGroup ?? ( bone == null ? null : file.LookAt.Groups.Find( g => g.Elements.Contains( bone ) ) );
                if( into != null ) add.Add( ("骨骼，加到选中的组¦Bone, in the chosen group", () => list.Choose( ListRows.Add( into.Elements, new SkpLookAtGroupElement(), bone == null ? -1 : into.Elements.IndexOf( bone ) + 1 ) )) );
            }
            list.Draw( file, () => Rows( file ), [.. add] );
        }
    }
}
