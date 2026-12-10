using Dalamud.Bindings.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Formats.PbdFormat;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// Words for the body deformer (.pbd): which race each entry is, what an entry does, and what each bone of it changes.
    /// A race wearing gear made for the race above it in the tree has that gear bent by these bone transforms.
    /// </summary>
    public static class PbdNames {
        private static readonly Dictionary<int, string> Races = new() {
            [1] = "中原之民¦Midlander", [3] = "高地之民¦Highlander", [5] = "精灵族¦Elezen", [7] = "猫魅族¦Miqo'te", [9] = "鲁加族¦Roegadyn",
            [11] = "拉拉菲尔族¦Lalafell", [13] = "敖龙族¦Au Ra", [15] = "硌狮族¦Hrothgar", [17] = "维埃拉族¦Viera",
        };

        /// <summary>"201 Midlander ♀": the skeleton id with the race it stands for.</summary>
        public static string Label( int id ) => $"{id}  {Gui.T( Name( id ) )}";

        public static string Name( int id ) {
            var (body, kind) = (id / 100, id % 100);
            if( body is 91 or 92 ) return "儿童¦Child";
            var male = body % 2 == 1;
            if( !Races.TryGetValue( male ? body : body - 1, out var race ) ) return "其他¦Other";
            var sex = male ? "男¦male" : "女¦female";
            var (cn, en) = Split( race );
            var (cs, es) = Split( sex );
            var npc = kind == 4 ? (" NPC", " NPC") : ("", "");
            return $"{cn}·{cs}{npc.Item1}¦{en} {es}{npc.Item2}";
        }

        private static (string, string) Split( string text ) => text.Split( '¦' ) is [var a, var b] ? (a, b) : (text, text);

        /// <summary>Above an entry's settings: who it is for, in plain words.</summary>
        public static void Explain( PbdConnection connection ) {
            if( connection == null ) return;
            var id = connection.Item.SkeletonId.Value;
            var text = connection.Parent is { } parent
                ? $"{Gui.T( Name( id ) )}穿{Gui.T( Name( parent.Item.SkeletonId.Value ) )}的装备时，装备按下面每根骨骼的变换变形。¦{Gui.T( Name( id ) )} wearing gear made for {Gui.T( Name( parent.Item.SkeletonId.Value ) )}: the gear bends by each bone's change below."
                : $"{Gui.T( Name( id ) )}是这棵树的起点：其他体型从它变形而来。¦{Gui.T( Name( id ) )} is where the tree starts: the others are bent from it.";
            Gui.TextWrapped( text );
            var bones = connection.Item.Bones;
            if( bones.Count > 0 ) Gui.TextDisabled( $"{bones.Count} 根骨骼，其中 {bones.Count( Changes )} 根有变化；没变化的灰显¦{bones.Count} bones, {bones.Count( Changes )} changed; the rest are dimmed" );
            ImGui.Separator();
        }

        public static bool Changes( PbdBone bone ) => Summary( bone ).Length > 0;

        /// <summary>A bone's line in the list: its name and what it changes.</summary>
        public static string Line( PbdBone bone ) => Summary( bone ) is { Length: > 0 } what ? $"{bone.Name.Value}   {what}" : bone.Name.Value;

        private static string Summary( PbdBone bone ) {
            var parts = new List<string>();
            var move = bone.Translate.Value;
            if( move.Length() > 0.0005f ) parts.Add( $"{Gui.T( "移¦move" )} {move.X:0.###},{move.Y:0.###},{move.Z:0.###}" );
            var scale = bone.Scale.Value;
            if( Vector3.Distance( scale, Vector3.One ) > 0.0005f )
                parts.Add( MathF.Abs( scale.X - scale.Y ) < 0.0005f && MathF.Abs( scale.Y - scale.Z ) < 0.0005f ? $"{Gui.T( "缩放¦scale" )} {scale.X:0.###}" : $"{Gui.T( "缩放¦scale" )} {scale.X:0.###},{scale.Y:0.###},{scale.Z:0.###}" );
            var turn = bone.Rotation.Quaternion;
            var angle = 2 * MathF.Acos( Math.Clamp( MathF.Abs( turn.W ), 0, 1 ) ) * 180 / MathF.PI;
            if( angle > 0.05f ) parts.Add( $"{Gui.T( "转¦turn" )} {angle:0.#}°" );
            return string.Join( "  ", parts );
        }
    }
}

namespace VfxEditor.Standalone.Editor {
    /// <summary>A deformer's bones: each with what it changes; those that change nothing are dimmed.</summary>
    public sealed class PbdBoneView( List<PbdBone> bones ) : VfxEditor.Ui.Components.SplitViews.CommandSplitView<PbdBone>( "Bone", bones, false, ( bone, _ ) => PbdNames.Line( bone ), () => new() ) {
        protected override bool DrawLeftItem( PbdBone bone, int idx ) {
            var still = !PbdNames.Changes( bone );
            if( still ) ImGui.PushStyleColor( ImGuiCol.Text, ImGui.GetStyle().Colors[( int )ImGuiCol.TextDisabled] );
            try { return base.DrawLeftItem( bone, idx ); }
            finally { if( still ) ImGui.PopStyleColor(); }
        }
    }
}
