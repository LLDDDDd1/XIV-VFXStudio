using Dalamud.Bindings.ImGui;
using HelixToolkit.Maths;
using System.IO;

namespace VfxEditor.Parsing.Int {
    public class ParsedShort3 : ParsedInt4 {
        public ParsedShort3( string name, Int4 value ) : base( name, value ) { }

        public ParsedShort3( string name ) : base( name ) { }

        public override void Read( BinaryReader reader ) => Read( reader, 0 );

        public override void Read( BinaryReader reader, int _ ) {
            Value.X = reader.ReadInt16();
            Value.Y = reader.ReadInt16();
            Value.Z = reader.ReadInt16();
        }

        public override void Write( BinaryWriter writer ) {
            writer.Write( ( short )Value.X );
            writer.Write( ( short )Value.Y );
            writer.Write( ( short )Value.Z );
        }

        protected override void DrawBody() {
            var value = Standalone.Editor.Pages.New ? [Value.X, Value.Y, Value.Z] : Value.ToArray(); // standalone: only those that are saved
            if( ImGui.InputInt( UiText.Label( Name ), value ) ) {
                Update( new Int4( value[0], value[1], value[2], Value.W ) );
            }
        }
    }
}
