using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using VfxEditor.Ui.Components.SplitViews;

namespace VfxEditor.Formats.MtrlFormat.Data.Color {
    public class MtrlColorRowSplitView<T> : UiSplitView<T> where T : MtrlColorRowBase {
        public MtrlColorRowSplitView( List<T> rows ) : base( "Row", rows, false ) { }

        public override string GetText( T item, int idx ) => $"#{idx}"; // standalone

        // standalone: the list by itself
        public T GetSelected() {
            if( Selected == null || !Items.Contains( Selected ) ) Selected = Items.Count > 0 ? Items[0] : null;
            return Selected;
        }

        public void DrawRows() => DrawLeftColumn();

        protected override void DrawLeftColumn() {
            if( Selected != null && !Items.Contains( Selected ) ) Selected = null;
            if( Selected == null && Items.Count > 0 ) Selected = Items[0];
            for( var idx = 0; idx < Items.Count; idx++ ) {
                using var _ = ImRaii.PushId( idx );
                if( Items[idx].DrawLeftItem( idx, Selected == Items[idx] ) ) Selected = Items[idx];
            }
        }
    }
}
