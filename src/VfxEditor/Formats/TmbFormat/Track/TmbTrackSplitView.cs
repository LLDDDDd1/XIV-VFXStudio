using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using VfxEditor.TmbFormat;
using VfxEditor.TmbFormat.Actor;
using VfxEditor.TmbFormat.Entries;
using VfxEditor.Ui.Components.SplitViews;
using VfxEditor.Utils;

namespace VfxEditor.Formats.TmbFormat.Track {
    public class TmbTrackSplitView : ItemSplitView<Tmtr> {
        public readonly Tmac Actor;

        public TmbTrackSplitView( Tmac actor ) : base( "Tracks", actor.Tracks ) {
            Actor = actor;
        }

        protected override void DrawControls() {
            using var font = ImRaii.PushFont( UiBuilder.IconFont );

            if( ImGui.Button( UiText.Label( FontAwesomeIcon.Plus.ToIconString() ) ) ) Actor.AddTrack();

            ImGui.SameLine();
            if( ImGui.Button( UiText.Label( FontAwesomeIcon.Upload.ToIconString() ) ) ) Actor.ImportTrackDialog(); // standalone

            using var disabled = ImRaii.Disabled( Selected == null );

            ImGui.SameLine();
            if( ImGui.Button( UiText.Label( FontAwesomeIcon.Save.ToIconString() ) ) ) Selected.SaveDialog(); // standalone

            ImGui.SameLine();
            if( UiUtils.RemoveButton( FontAwesomeIcon.Trash.ToIconString() ) ) {
                Actor.DeleteTrack( Selected );
                Selected = null;
            }
        }

        public override string GetText( Tmtr item, int idx ) => $"Track {idx}"; // standalone

        protected override bool DrawLeftItem( Tmtr item, int idx ) {
            using var _ = ImRaii.PushId( idx );

            var isColored = TmbEntry.DoColor( item.MaxDanger, out var col );
            using var color = ImRaii.PushColor( ImGuiCol.Text, col, isColored );

            if( ImGui.Selectable( UiText.Label( $"Track {idx}" ), item == Selected ) ) {
                Selected = item;
            }

            if( ImGui.BeginDragDropTarget() ) {
                Actor.File.StopDragging( item );
                ImGui.EndDragDropTarget();
            }
            return false;
        }

        protected override void DrawSelected() {
            using var _ = ImRaii.PushId( Items.IndexOf( Selected ) );
            Selected.Draw();
        }
    }
}
