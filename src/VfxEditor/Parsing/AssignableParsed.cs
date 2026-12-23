using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using VfxEditor;
using VfxEditor.Parsing;
using VfxEditor.Ui.Interfaces;
using VfxEditor.Utils;

namespace VFXEditor.Parsing {
    public class AssignableParsed<T> : IUiItem {
        private readonly ParsedSimpleBase<T> Parsed;
        public bool Assigned { get; private set; } = false;

        public T Value {
            get => Parsed.Value;
            set {
                Assigned = true;
                Parsed.Value = value;
            }
        }

        public AssignableParsed( ParsedSimpleBase<T> parsed ) {
            Parsed = parsed;
        }

        private sealed class Switch : ICommand {
            private readonly AssignableParsed<T> Item;
            private readonly bool On;
            public Switch( AssignableParsed<T> item, bool on ) { (Item, On) = (item, on); Redo(); }
            public void Redo() => Item.Assigned = On;
            public void Undo() => Item.Assigned = !On;
        }

        public void Draw() {
            var inputSize = UiUtils.GetOffsetInputSize( ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X );

            using var _ = ImRaii.PushId( Parsed.Name );
            var assigned = Assigned;
            if( ImGui.Checkbox( UiText.Label( "##Assigned" ), ref assigned ) ) CommandManager.Add( new Switch( this, assigned ) ); // standalone: can be undone
            using var disabled = ImRaii.Disabled( !Assigned );
            ImGui.SameLine();
            ImGui.SetNextItemWidth( inputSize );
            Parsed.Draw();
        }
    }
}
