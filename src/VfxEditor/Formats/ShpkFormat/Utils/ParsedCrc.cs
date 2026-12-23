using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Lumina.Misc;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Parsing;
using VfxEditor.Utils;

namespace VfxEditor.Formats.ShpkFormat.Utils {
    public class ParsedCrc : ParsedUInt {
        private bool ManualEntry = false;
        private string ManualValue = "";

        public ParsedCrc( string name ) : base( name, 4 ) { }

        public ParsedCrc( string name, uint value ) : base( name, value, 4 ) { }

        private static string Find = ""; // standalone: only one list is open at a time

        public static string Shown( uint value, Dictionary<uint, string> names ) => names.TryGetValue( value, out var name ) ? name : $"0x{value:X8}";

        /// <summary>
        /// standalone: one list to choose from: the values in use first, then the other known names once something is typed. What is
        /// typed is itself a value: 0x and a number, or a name that is turned into its checksum.
        /// </summary>
        public void DrawPicked( Dictionary<uint, string> names, IReadOnlyCollection<uint> used = null, bool named = true ) {
            using var _ = ImRaii.PushId( Name );
            using var row = Standalone.Editor.Pages.Row( Name );
            CopyPaste();
            if( ImGui.BeginCombo( "##value", Shown( Value, names ), ImGuiComboFlags.HeightLarge ) ) {
                if( ImGui.IsWindowAppearing() ) {
                    Find = "";
                    ImGui.SetKeyboardFocusHere();
                }
                ImGui.SetNextItemWidth( MathF.Max( ImGui.GetContentRegionAvail().X, 260 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale ) );
                var enter = Standalone.Gui.InputTextWithHint( "##find", "搜索，或输入名称 / 0x 数值后回车¦Search, or type a name / 0x number and Enter", ref Find, 255, ImGuiInputTextFlags.EnterReturnsTrue );
                var words = Find.Trim();
                uint? chosen = enter && words.Length > 0 ? Sum( words, names ) : null;
                void Line( uint value ) {
                    var text = Shown( value, names );
                    if( words.Length > 0 && !$"{text} 0x{value:X8}".Contains( words, StringComparison.OrdinalIgnoreCase ) ) return;
                    if( ImGui.Selectable( $"{text}##{value}", value == Value ) ) chosen = value;
                    if( ImGui.IsItemHovered() ) ImGui.SetTooltip( $"0x{value:X8}" );
                }
                if( used != null ) foreach( var value in used ) Line( value );
                if( used == null || words.Length > 0 ) foreach( var value in names.Keys ) if( used == null || !used.Contains( value ) ) Line( value );
                if( chosen is { } to ) {
                    if( to != Value ) Update( to );
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndCombo();
            }
            else if( ImGui.IsItemHovered() ) ImGui.SetTooltip( $"{Shown( Value, names )}\n0x{Value:X8}" );
            if( named && UiText.Text( Name ) is { Length: > 0 } label && !Name.StartsWith( "##" ) ) {
                ImGui.SameLine();
                ImGui.TextUnformatted( label );
            }
        }

        private static uint Sum( string words, Dictionary<uint, string> names ) {
            if( words.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) && uint.TryParse( words[2..], System.Globalization.NumberStyles.HexNumber, null, out var number ) ) return number;
            foreach( var (value, name) in names ) if( name.Equals( words, StringComparison.OrdinalIgnoreCase ) ) return value;
            return Crc32.Get( words, 0xFFFFFFFFu );
        }

        public void Draw( Dictionary<uint, string> crcMap ) {
            CopyPaste();

            using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, new Vector2( ImGui.GetStyle().ItemInnerSpacing.X, ImGui.GetStyle().ItemSpacing.Y ) );
            using var _ = ImRaii.PushId( Name );

            if( !ManualEntry ) {
                var iconSize = UiUtils.GetPaddedIconSize( FontAwesomeIcon.PencilAlt );
                var inputSize = UiUtils.GetOffsetInputSize( iconSize );

                var text = crcMap.TryGetValue( Value, out var id ) ? id : $"0x{Value:X4}";
                ImGui.SetNextItemWidth( inputSize );
                using( var combo = ImRaii.Combo( UiText.Label( $"##{Name}" ), UiText.Text( text ) ) ) {
                    if( combo ) {
                        var idx = 0;
                        foreach( var entry in crcMap ) {
                            using var __ = ImRaii.PushId( idx );
                            if( ImGui.Selectable( UiText.Label( entry.Value ), entry.Key == Value ) ) CommandManager.Add( new ParsedSimpleCommand<uint>( this, entry.Key ) );
                            idx++;
                        }
                    }
                }

                ImGui.SameLine();
                using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                    if( ImGui.Button( UiText.Label( FontAwesomeIcon.PencilAlt.ToIconString() ) ) ) {
                        ManualEntry = true;
                        ManualValue = "";
                    }
                }

                UiUtils.Tooltip( "Manually enter a string value to be converted to Crc32" );

                if( !Name.StartsWith( "##" ) ) {
                    ImGui.SameLine();
                    ImGui.Text( UiText.Text( Name ) );
                }
            }
            else {
                var checkSize = UiUtils.GetPaddedIconSize( FontAwesomeIcon.Check );
                var cancelSize = UiUtils.GetPaddedIconSize( FontAwesomeIcon.Times );
                var inputSize = UiUtils.GetOffsetInputSize( checkSize + cancelSize );

                ImGui.SetNextItemWidth( inputSize );
                ImGui.InputTextWithHint( UiText.Label( $"##{Name}" ), "String to be converted", ref ManualValue, 255 );

                ImGui.SameLine();
                using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                    if( ImGui.Button( UiText.Label( FontAwesomeIcon.Check.ToIconString() ) ) ) {
                        Value = Crc32.Get( ManualValue, 0xFFFFFFFFu );
                        ManualEntry = false;
                    }

                    ImGui.SameLine();
                    if( UiUtils.RemoveButton( FontAwesomeIcon.Times.ToIconString() ) ) ManualEntry = false;
                }

                if( !Name.StartsWith( "##" ) ) {
                    ImGui.SameLine();
                    ImGui.Text( UiText.Text( Name ) );
                }
            }
        }
    }
}
