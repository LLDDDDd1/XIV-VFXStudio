using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using System;
using System.Collections.Generic;
using VfxEditor.Utils;

namespace VfxEditor.Ui.Components.SplitViews {
    public abstract class ItemSplitView<T> : SplitView<T> where T : class {
        public ItemSplitView( string id, List<T> items ) : base( id, items ) { }

        protected virtual void DrawControls() { }

        protected override void Settle() { // standalone
            if( Selected != null && !Items.Contains( Selected ) ) Selected = null;
            if( VfxEditor.Standalone.Reveal.Active && VfxEditor.Standalone.Reveal.Target is T shown && Items.Contains( shown ) ) Selected = shown; // standalone: picked in the preview
            if( Selected == null && Items.Count > 0 && VfxEditor.Standalone.Gui.Modern ) Selected = Items[0]; // standalone: shown at once, not after another click
        }

        protected override void DrawLeftColumn() {
            Settle();
            for( var idx = 0; idx < Items.Count; idx++ ) {
                if( VfxEditor.Standalone.Editor.Pages.Hides( GetText( Items[idx], idx ) ) ) continue; // standalone
                if( DrawLeftItem( Items[idx], idx ) ) break; // break if list modified
            }
        }

        protected abstract bool DrawLeftItem( T item, int idx );

        protected override void DrawRightColumn() {
            if( Selected == null ) ImGui.TextDisabled( UiText.Text( "Select an item..." ) );
            else DrawSelected();
        }

        protected abstract void DrawSelected();

        protected override void DrawPreLeft() {
            using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
            DrawControls();
        }

        // ===========

        protected void DrawNewDeleteControls( Action onNew, Action<T> onDelete ) {
            using var font = ImRaii.PushFont( UiBuilder.IconFont );

            if( ImGui.Button( UiText.Label( FontAwesomeIcon.Plus.ToIconString() ) ) ) onNew();

            using var disabled = ImRaii.Disabled( Selected == null );

            ImGui.SameLine();
            if( UiUtils.RemoveButton( FontAwesomeIcon.Trash.ToIconString() ) ) {
                onDelete( Selected );
                Selected = null;
            }
        }
    }
}
