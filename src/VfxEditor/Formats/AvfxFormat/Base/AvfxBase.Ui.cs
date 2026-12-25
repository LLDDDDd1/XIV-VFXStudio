using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using System.Collections.Generic;
using VfxEditor.Ui.Interfaces;
using VfxEditor.Localization;

namespace VfxEditor.AvfxFormat {
    public partial class AvfxBase {
        // ===== standalone: for the grouped settings =====

        /// <summary>The field's name in English (the key for grouping), or null.</summary>
        public virtual string DisplayName => null;
        /// <summary>Whether the field still has the value it was made with.</summary>
        public virtual bool AtDefault => true;
        /// <summary>A command putting the field back to that value (already done), or null when it is there.</summary>
        public virtual ICommand ResetCommand() => null;
        /// <summary>The value of a plain field, or null for anything else (<see cref="HeldType"/> tells them apart).</summary>
        public virtual object Held => null;
        public virtual System.Type HeldType => null;
        /// <summary>Gives a plain field a value, writing it into the file if it was not there. Adds its undo steps itself.</summary>
        public virtual void Hold( object value ) { }

        private static bool UnassignPopup( string name ) {
            if( ImGui.IsItemClicked( ImGuiMouseButton.Right ) ) ImGui.OpenPopup( UiText.Label( $"Unassign/{name}" ) );

            using var popup = ImRaii.Popup( UiText.Label( $"Unassign/{name}" ) );
            if( popup ) {
                if( ImGui.Selectable( UiText.Label( $"— {name.TrimStart( '#' )}" ) ) ) {
                    ImGui.CloseCurrentPopup();
                    return true;
                }
            }

            return false;
        }

        public static void DrawNamedItems<T>( List<T> items ) where T : INamedUiItem {
            SplitUnassigned( items, out var assigned, out var unassigned );

            if( unassigned.Count > 0 ) {
                using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
                ImGui.SetCursorPosY( ImGui.GetCursorPosY() + 2 );
                for( var idx = 0; idx < unassigned.Count; idx++ ) {
                    if( idx > 0 ) ImGui.SameLine();
                    unassigned[idx].Draw();
                }
                ImGui.SetCursorPosY( ImGui.GetCursorPosY() + 2 );
            }

            using var tabBar = ImRaii.TabBar( "Tabs" );
            if( !tabBar ) return;

            foreach( var item in assigned ) {
                using var tabBarItem = ImRaii.TabItem( UiText.Label( $"{item.GetText()}" ) );
                if( tabBarItem ) item.Draw();
            }
        }

        public static void DrawItems<T>( List<T> items ) where T : IUiItem {
            SplitUnassigned( items, out var assigned, out var unassigned );

            assigned.ForEach( DrawNamed );
            unassigned.ForEach( DrawNamed );
        }

        /// <summary>standalone: draws a field and, in the Chinese interface, gives its original English name on hover (what guides and the game files call it).</summary>
        private static void DrawNamed<T>( T item ) where T : IUiItem {
            item.Draw();
            if( item is AvfxBool { Value: null } unset && Standalone.Gui.Modern && unset.IsAssigned() && ImGui.IsItemHovered() && !ImGui.IsAnyItemActive() ) {
                // Added to what the box itself says
                if( Standalone.Editor.EffectFields.UsualTip( unset ) is { } usual ) Standalone.Gui.SetTooltip( usual );
                return;
            }
            if( !Standalone.Gui.Modern || Standalone.Gui.Language != Standalone.Language.Chinese || Standalone.Gui.Original ) return;
            if( item is not AvfxBase field || field.DisplayName is not { Length: > 0 } name || name.StartsWith( "##" ) ) return;
            var english = name.Split( "##" )[0];
            if( ImGui.IsItemHovered() && !ImGui.IsAnyItemActive() && UiText.Text( english ) != english ) ImGui.SetTooltip( $"英文原名：{english}" );
            if( field.IsAssigned() && UnitOf( field, english ) is { } unit ) {
                ImGui.SameLine( 0, 6 );
                ImGui.TextDisabled( unit );
            }
        }

        private static readonly HashSet<string> Frames = ["Life", "Loop Start", "Loop End", "Generate Delay", "Start Time", "End Time", "Start Frame", "Time"];
        private static readonly HashSet<string> Metres = ["Fade Start Distance", "Fade End Distance", "Soft Particle Fade Range"];

        /// <summary>standalone: the unit of a number field, where it is certain: frames (with the seconds beside them in the seconds view), metres, angles.</summary>
        private static string UnitOf( AvfxBase field, string english ) {
            if( field is AvfxRadians ) return Plugin.Configuration.UseDegreesForAngles ? "°" : "弧度";
            if( field is AvfxInt frames && Frames.Contains( english ) ) return Standalone.Playback.Seconds ? $"帧 = {frames.Value / Standalone.Playback.PerSecond:0.00} 秒" : "帧";
            if( field is AvfxFloat && Metres.Contains( english ) ) return "米";
            return null;
        }

        public static void SplitUnassigned<T>( List<T> items, out List<T> assigned, out List<T> unassigned ) {
            assigned = [];
            unassigned = [];
            foreach( var item in items ) {
                if( item is AvfxOptional optionalItem && !optionalItem.IsAssigned() ) unassigned.Add( item );
                else assigned.Add( item );
            }
        }
    }
}
