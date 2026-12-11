using System.Numerics;
using Hexa.NET.ImGui;

namespace VfxEditor.App;

/// <summary>
/// Self-test: plays mouse and key input. "60 move 900,500; 61 down 0; 70 up 0; 75 key G; 80 key Shift+D" — the number is the frame.
/// </summary>
internal sealed class InputScript {
    private readonly List<(int Frame, string Action, string Value)> Steps = [];
    private Vector2 Mouse = new( 5, 5 );
    /// <summary>"90 drop C:/x.wav": a file dropped on the window, as from Explorer.</summary>
    public static Action<string> Drop = _ => { };

    public InputScript( string text ) {
        foreach( var step in text.Split( ';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries ) ) {
            var parts = step.Split( ' ', 3 );
            var frame = int.Parse( parts[0] );
            if( parts[1] == "click" ) { Steps.Add( (frame, "down", parts[2]) ); Steps.Add( (frame + 2, "up", parts[2]) ); }
            else if( parts[1] == "key" ) { Steps.Add( (frame, "press", parts[2]) ); Steps.Add( (frame + 2, "release", parts[2]) ); }
            else Steps.Add( (frame, parts[1], parts[2]) );
        }
    }

    public void Play( int frame ) {
        var io = ImGui.GetIO();
        io.ClearEventsQueue(); // whatever the real mouse did
        io.AddFocusEvent( true );
        foreach( var (_, action, value) in Steps.Where( s => s.Frame == frame ) ) {
            switch( action ) {
                case "move": Mouse = new( float.Parse( value.Split( ',' )[0] ), float.Parse( value.Split( ',' )[1] ) ); break;
                case "text": foreach( var c in value ) io.AddInputCharacter( c ); break;
                case "drop": Drop( value ); break;
                case "wheel": io.AddMouseWheelEvent( 0, float.Parse( value ) ); break;
                case "down" or "up": io.AddMouseButtonEvent( int.Parse( value ), action == "down" ); break;
                default:
                    foreach( var name in value.Split( '+' ) )
                        io.AddKeyEvent( name switch { "Ctrl" => ImGuiKey.ModCtrl, "Shift" => ImGuiKey.ModShift, "Alt" => ImGuiKey.ModAlt, _ => Enum.Parse<ImGuiKey>( char.IsDigit( name[0] ) ? "Key" + name : name ) }, action == "press" );
                    break;
            }
        }
        io.AddMousePosEvent( Mouse.X, Mouse.Y );
    }
}
