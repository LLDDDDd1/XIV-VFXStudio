using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using VfxEditor.Ui.Interfaces;

namespace VfxEditor.AvfxFormat {
    public class UiDisplayList : AvfxItem {
        public readonly string Name;
        private readonly List<IUiItem> Display;

        public UiDisplayList( string name ) : this( name, [] ) { }

        public UiDisplayList( string name, List<IUiItem> list ) : base( "" ) {
            Name = name;
            Display = list;
            SetAssigned( true );
        }

        public void Add( IUiItem item ) => Display.Add( item );

        public void AddRange( List<IUiItem> items ) => Display.AddRange( items );

        public override void Draw() {
            using var _ = ImRaii.PushId( Name );
            using var child = ImRaii.Child( "Child" );
            // standalone: in the file's own order. Sorting into groups by words in the names put things that go together apart
            // (Use Screen Copy and Previous Frame Copy, one under Other and one under Timing), so the order is the original's.
            if( Standalone.Gui.Modern && Display.Count >= 6 && GroupedLists ) DrawGrouped( Display );
            else DrawItems( Display );
        }

        // ===== standalone: settings in groups, as After Effects' effect controls =====

        /// <summary>Settings sorted into groups by their names; off, as the groups misled more than they helped.</summary>
        public static bool GroupedLists = false;

        private static readonly (string Label, bool Open)[] Groups = [
            ("变换¦Transform", true), ("外观¦Look", true), ("时间与发射¦Timing and emission", true), ("其他¦Other", true), ("高级（未知用途）¦Advanced (purpose unknown)", false),
        ];

        private static bool Has( string name, params string[] words ) => words.Any( w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) );

        /// <summary>Which group a setting goes in, by its English name.</summary>
        public static int GroupOf( IUiItem item ) {
            var name = ( item as AvfxBase )?.DisplayName;
            if( string.IsNullOrEmpty( name ) ) return 3;
            if( Has( name, "unknown", "unk ", "padding", "reserved" ) || name.StartsWith( "Unk", StringComparison.OrdinalIgnoreCase ) ) return 4;
            if( Has( name, "fresnel", "color", "colour", "blend", "draw", "clip", "fade", "soft", "depth", "light", "shader", "texture", "uv", "dissolve", "culling", "fog", "shadow", "alpha", "ambient", "environment" ) ) return 1;
            if( Has( name, "life", "time", "loop", "delay", "count", "create", "speed", "velocity", "gravity", "air", "random", "interval", "frame", "generate", "injection", "spawn", "update", "probability" ) ) return 2;
            if( Has( name, "position", "rotation", "scale", "coord", "direction", "offset", "billboard", "axis", "angle", "local", "world", "pivot", "binder" ) ) return 0;
            if( Has( name, "priority", "layer", "order", "sort", "render", "type", "mode" ) ) return 1;
            return 3;
        }

        private static void DrawGrouped( List<IUiItem> items ) {
            var groups = items.GroupBy( GroupOf ).OrderBy( g => g.Key ).ToList();
            if( groups.Count <= 1 ) { DrawItems( items ); return; }
            foreach( var group in groups ) {
                var (label, open) = Groups[group.Key];
                var list = group.ToList();
                using var id = ImRaii.PushId( group.Key );
                var fields = list.OfType<AvfxBase>().Where( f => f.DisplayName != null ).ToList();
                var changed = fields.Count( f => !f.AtDefault );
                var shown = ImGui.CollapsingHeader( $"{Standalone.Gui.T( label )}  ({list.Count}){( changed > 0 ? $"  · {changed} {Standalone.Gui.T( "处不是默认值¦not at default" )}" : "" )}###group",
                    ImGuiTreeNodeFlags.AllowOverlap | ( open ? ImGuiTreeNodeFlags.DefaultOpen : 0 ) );
                if( changed > 0 ) {
                    // Reset, at the right end of the header
                    var text = Standalone.Gui.T( "重置¦Reset" );
                    ImGui.SameLine( ImGui.GetContentRegionMax().X - ImGui.CalcTextSize( text ).X - ImGui.GetStyle().FramePadding.X * 2 );
                    if( ImGui.SmallButton( $"{text}###reset" ) ) {
                        var commands = fields.Select( f => f.ResetCommand() ).Where( c => c != null ).ToList();
                        if( commands.Count > 0 ) CommandManager.Add( new CompoundCommand( commands ) );
                    }
                    if( ImGui.IsItemHovered() ) Standalone.Gui.SetTooltip( "把这一组的数值恢复成默认值（可以撤销）¦Puts this group's values back to their defaults (can be undone)" );
                }
                if( !shown ) continue;
                ImGui.Indent( 6 );
                DrawItems( list );
                ImGui.Unindent( 6 );
                ImGui.Spacing();
            }
        }

        public override string GetDefaultText() => Name;

        public override void ReadContents( BinaryReader reader, int size ) => throw new NotImplementedException();

        public override void WriteContents( BinaryWriter writer ) => throw new NotImplementedException();

        protected override IEnumerable<AvfxBase> GetChildren() {
            yield break;
        }
    }
}
