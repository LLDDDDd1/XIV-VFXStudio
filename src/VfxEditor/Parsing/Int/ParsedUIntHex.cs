using Dalamud.Bindings.ImGui;

namespace VfxEditor.Parsing.Int {
    public class ParsedUIntHex : ParsedUInt {
        public ParsedUIntHex( string name ) : base( name ) { }

        public ParsedUIntHex( string name, uint value ) : base( name, value ) { }

        protected override void DrawBody() {
            var value = $"{Value:X8}";
            if( ImGui.InputText( UiText.Label( Name ), ref value, 256, ImGuiInputTextFlags.CharsHexadecimal )) {
                if( uint.TryParse( value, System.Globalization.NumberStyles.HexNumber, null, out var number ) && number != Value ) Update( number ); // standalone: an emptied field threw
            }
        }
    }
}