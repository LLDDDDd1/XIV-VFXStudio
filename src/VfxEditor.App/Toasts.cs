using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Data.Command;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.App;

/// <summary>
/// Notes in the bottom right corner, above the status bar: newest at the bottom, each fading after a while, closable,
/// and with an undo button when the note is about an edit that is still the last one.
/// </summary>
internal static class Toasts {
    private sealed class Note {
        public required string Text;
        public double Shown;
        public bool Error;
        public CommandManager? Commands;
        public int Changes;
        public int Count = 1;
        public (string Name, Action Do)? Offer;
    }

    private const double Lasts = 6, Fades = 1.5;
    private static readonly List<Note> Notes = [];

    public static void Show( string text, bool error = false ) => Add( new Note { Text = text, Error = error } );

    /// <summary>A note about the edit just made in this command manager, with its undo.</summary>
    public static void Edited( string text, CommandManager commands ) => Add( new Note { Text = text, Commands = commands, Changes = commands.Changes } );

    /// <summary>A note with one thing to do about it.</summary>
    public static void Offering( string text, string button, Action action, bool error = false ) => Add( new Note { Text = text, Offer = (button, action), Error = error } );

    private static void Add( Note note ) {
        note.Shown = ImGui.GetTime();
        // The same note again just counts up
        if( Notes.Count > 0 && Notes[^1].Text == note.Text && note.Commands == null ) { Notes[^1].Shown = note.Shown; Notes[^1].Count++; Notes[^1].Offer = note.Offer; return; }
        Notes.Add( note );
        if( Notes.Count > 5 ) Notes.RemoveAt( 0 );
    }

    public static unsafe void Draw( float statusBar ) {
        if( Notes.Count == 0 ) return;
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();
        var now = ImGui.GetTime();
        var mouse = ImGui.GetIO().MousePos;
        var width = 380 * scale;
        var bottom = viewport.WorkPos.Y + viewport.WorkSize.Y - statusBar - 10 * scale;
        var right = viewport.WorkPos.X + viewport.WorkSize.X - 12 * scale;
        for( var i = Notes.Count - 1; i >= 0; i-- ) {
            var note = Notes[i];
            var text = Gui.T( note.Text ) + ( note.Count > 1 ? $"  ×{note.Count}" : "" );
            var undo = note.Commands != null && note.Commands.Changes == note.Changes && note.Commands.CanUndo;
            var textSize = ImGui.CalcTextSize( text, wrapWidth: width - 70 * scale );
            var height = textSize.Y + 18 * scale + ( undo || note.Offer != null ? ImGui.GetFrameHeight() + 4 * scale : 0 );
            var corner = new Vector2( right - width, bottom - height );
            var hovered = mouse.X >= corner.X && mouse.X <= right && mouse.Y >= corner.Y && mouse.Y <= bottom;
            if( hovered ) note.Shown = now; // stays while the mouse is on it
            var age = now - note.Shown;
            if( age > Lasts + Fades ) { Notes.RemoveAt( i ); continue; }
            var alpha = ( float )Math.Clamp( 1 - ( age - Lasts ) / Fades, 0, 1 );

            ImGui.SetNextWindowPos( corner );
            ImGui.SetNextWindowSize( new Vector2( width, height ) );
            ImGui.SetNextWindowBgAlpha( 0.94f * alpha );
            ImGui.PushStyleVar( ImGuiStyleVar.Alpha, alpha );
            ImGui.PushStyleVar( ImGuiStyleVar.WindowRounding, 6 * scale );
            ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 12, 9 ) * scale );
            ImGui.PushStyleColor( ImGuiCol.WindowBg, 0xFF2A2A2E );
            ImGui.PushStyleColor( ImGuiCol.Border, note.Error ? 0xFF5050D8 : 0xFF505058 );
            ImGui.Begin( $"##toast{note.GetHashCode()}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing
                | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoBringToFrontOnFocus );
            ImGuiP.BringWindowToDisplayFront( ImGuiP.GetCurrentWindow() ); // above the docked panels, whichever has focus
            // A stripe on the left: blue for news, red for problems
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled( corner, corner + new Vector2( 4 * scale, height ), note.Error ? 0xFF5050D8u : 0xFFD8A040u, 6 * scale, ImDrawFlags.RoundCornersLeft );
            ImGui.PushTextWrapPos( width - 50 * scale );
            ImGui.TextUnformatted( text );
            ImGui.PopTextWrapPos();
            if( undo && ImGui.Button( Gui.T( "撤销¦Undo" ) + "##undo" ) ) {
                note.Commands!.TryUndo();
                Notes.RemoveAt( i );
            }
            if( note.Offer is { } offer && ImGui.Button( Gui.T( offer.Name ) + "##offer" ) ) {
                Notes.RemoveAt( i );
                offer.Do();
            }
            ImGui.SetCursorPos( new Vector2( width - 28 * scale, 6 * scale ) );
            ImGui.PushStyleColor( ImGuiCol.Button, 0 );
            if( ImGui.SmallButton( "×##close" ) && i < Notes.Count && Notes[i] == note ) Notes.RemoveAt( i );
            ImGui.PopStyleColor();
            ImGui.End();
            ImGui.PopStyleColor( 2 );
            ImGui.PopStyleVar( 3 );
            bottom = corner.Y - 8 * scale;
        }
    }
}
