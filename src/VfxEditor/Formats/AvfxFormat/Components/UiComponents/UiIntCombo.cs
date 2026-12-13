using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using VfxEditor.Data.Copy;
using VfxEditor.Parsing;
using VfxEditor.Ui.Interfaces;

namespace VfxEditor.AvfxFormat {
    public class UiIntCombo : IUiItem {
        public readonly string Name;
        public readonly AvfxInt Literal;

        private readonly Dictionary<int, string> Mapping;
        private string DisplayText => Mapping.TryGetValue( Literal.Value, out var displayText ) ? displayText : "[UNKNOWN]";

        public UiIntCombo( string name, AvfxInt literal, Dictionary<int, string> mapping ) {
            Name = name;
            Literal = literal;
            Mapping = mapping;
        }

        public void Draw() {
            // Unassigned
            Literal.AssignedCopyPaste( Name );
            if( Literal.DrawAssignButton( Name ) ) return;

            // Copy/Paste
            CopyManager.TrySetValue( this, Name, Literal.Value );
            if( CopyManager.TryGetValue<int>( this, Name, out var val ) ) {
                CommandManager.Paste( new ParsedSimpleCommand<int>( Literal.Parsed, val ) );
            }

            var value = Literal.Value;
            var scale = global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var inputWidth = System.MathF.Round( 72f * scale );
            var comboWidth = System.MathF.Max( 80f * scale, ImGui.GetContentRegionAvail().X * 0.65f - inputWidth - spacing );
            ImGui.SetNextItemWidth( inputWidth );
            if( ImGui.InputInt( UiText.Label( "##MainInput" ), ref value, 0, 0 ) ) CommandManager.Add( new ParsedSimpleCommand<int>( Literal.Parsed, value ) );

            ImGui.SameLine();
            ImGui.SetNextItemWidth( comboWidth );

            DrawCombo( value );

            Literal.DrawUnassignPopup( Name );
        }

        private void DrawCombo( int value ) {
            using var combo = ImRaii.Combo( UiText.Label( Name ), UiText.Text( DisplayText ) );
            if( !combo ) return;

            var idx = 0;
            foreach( var entry in Mapping ) {
                using var _ = ImRaii.PushId( idx );
                var isSelected = entry.Key == value;
                if( ImGui.Selectable( UiText.Label( $"{entry.Value}" ), isSelected ) ) {
                    CommandManager.Add( new ParsedSimpleCommand<int>( Literal.Parsed, entry.Key ) );
                }

                if( isSelected ) ImGui.SetItemDefaultFocus();
                idx++;
            }
        }
    }
}
