using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using System;
using VfxEditor.Data.Command;
using VfxEditor.Data.Copy;
using VfxEditor.FileManager;
using VfxEditor.Utils.Stacks;

namespace VfxEditor {
    public class CommandManager {
        public static CommandManager? Current => Stack.Count == 0 ? null : Stack.Peek();
        private static readonly Stack<CommandManager> Stack = new();

        public static void Push( CommandManager current ) {
            Stack.Push( current );
        }

        public static void Pop() {
            var item = Stack.Pop();
            if( item != null && CopyManager.IsPasting ) {
                item.AddAndExecute( new CompoundCommand( item.PasteCommands ) ); // Commit the changes
                item.PasteCommands.Clear();
            }
        }

        public static void Add( ICommand command ) => Current?.AddAndExecute( command );

        public static void Draw() {
            if( Current == null ) {
                using var disabled = ImRaii.Disabled();
                ImGui.MenuItem( UiText.Label( "Undo" ) );
                ImGui.MenuItem( UiText.Label( "Redo" ) );
                return;
            }

            Current.DrawMenu();
        }

        public static void Undo() => Current?.UndoInternal();

        public static void Redo() => Current?.RedoInternal();

        public static void Paste( ICommand command ) {
            if( Current == null ) return;
            if( !CopyManager.IsPasting ) return;
            Current.PasteCommands.Add( command );
        }

        // ======================

        private readonly UndoRedoStack<ICommand> Commands = new( 200 );

        private readonly FileManagerFile File;

        private readonly List<ICommand> PasteCommands = [];
        private List<ICommand> AutomationCommands;

        public CommandManager( FileManagerFile file ) {
            File = file;
        }

        public void AddAndExecute( ICommand command ) {
            if( AutomationCommands != null ) {
                AutomationCommands.Add( command );
                return;
            }
            if( Gesture != null && Commands.Last is GestureCommand last && last.Gesture == Gesture ) last.Add( command );
            else Commands.Add( Gesture == null ? command : new GestureCommand( Gesture, command ) );
            Changes++;
            AllChanges++;
            File.OnChange();
            Edited.SetEdited();
        }

        /// <summary>standalone: while set, edits made with the same object undo together, so dragging a value is one step and not one a frame.</summary>
        public object Gesture { get; set; }

        private sealed class GestureCommand( object gesture, ICommand first ) : ICommand {
            public readonly object Gesture = gesture;
            private readonly List<ICommand> Steps = [first];
            public void Add( ICommand step ) => Steps.Add( step );
            public void Redo() => Steps.ForEach( s => s.Redo() );
            public void Undo() { for( var i = Steps.Count - 1; i >= 0; i-- ) Steps[i].Undo(); }
        }

        public bool CanUndo => Commands.CanUndo;

        /// <summary>standalone: counts every edit, undo and redo, so a note's undo button knows its step is still the last one.</summary>
        public int Changes { get; private set; }

        /// <summary>standalone: every edit, undo and redo in any file, so the game can be kept up to date.</summary>
        public static int AllChanges { get; set; }

        public bool CanRedo => Commands.CanRedo;

        // Parsed.Update overrides create and execute their own commands. Capture them as one undo entry.
        public void ExecuteAutomation( Action edit ) {
            if( AutomationCommands != null ) throw new InvalidOperationException( "Nested edit / 不支持嵌套修改" );
            var captured = new List<ICommand>();
            AutomationCommands = captured;
            Stack.Push( this );
            try {
                edit();
            }
            catch {
                for( var i = captured.Count - 1; i >= 0; i-- ) captured[i].Undo();
                throw;
            }
            finally {
                Stack.Pop();
                AutomationCommands = null;
            }
            if( captured.Count > 0 ) AddAndExecute( new CompoundCommand( captured ) );
        }

        public bool TryUndo() {
            if( !CanUndo ) return false;
            UndoInternal();
            Edited.SetEdited();
            return true;
        }

        public bool TryRedo() {
            if( !CanRedo ) return false;
            RedoInternal();
            Edited.SetEdited();
            return true;
        }

        protected void UndoInternal() {
            if( !Commands.Undo( out var item ) ) return;
            Changes++;
            AllChanges++;
            item.Undo();
            File.OnChange();
        }

        protected void RedoInternal() {
            if( !Commands.Redo( out var item ) ) return;
            Changes++;
            AllChanges++;
            item.Redo();
            File.OnChange();
        }

        protected unsafe void DrawMenu() {
            using( var dimUndo = ImRaii.PushColor( ImGuiCol.Text, *ImGui.GetStyleColorVec4( ImGuiCol.TextDisabled ), !CanUndo ) ) {
                if( ImGui.MenuItem( UiText.Label( "Undo" ) ) ) UndoInternal();
            }

            using var dimRedo = ImRaii.PushColor( ImGuiCol.Text, *ImGui.GetStyleColorVec4( ImGuiCol.TextDisabled ), !CanRedo );
            if( ImGui.MenuItem( UiText.Label( "Redo" ) ) ) RedoInternal();
        }

        public void Dispose() => Commands.Clear();
    }
}
