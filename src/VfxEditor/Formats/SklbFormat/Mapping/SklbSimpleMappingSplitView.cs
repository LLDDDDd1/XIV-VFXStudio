using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using VfxEditor.Ui.Components.SplitViews;

namespace VfxEditor.SklbFormat.Mapping {
    public unsafe class SklbSimpleMappingSplitView : CommandSplitView<SklbSimpleMapping> {
        private readonly SklbMapping Mapping;

        public SklbSimpleMappingSplitView( SklbMapping mapping, List<SklbSimpleMapping> items ) : base( "Mapping", items, false, null, () => new( mapping ) ) {
            Mapping = mapping;
        }

        public override string GetText( SklbSimpleMapping item, int idx ) => $"{item.BoneA.GetText( Mapping.MappedSkeleton )} → {item.BoneB.GetText( Mapping.Bones.Bones )}"; // standalone

        protected override bool DrawLeftItem( SklbSimpleMapping item, int idx ) {
            using var _ = ImRaii.PushId( idx );

            if( ImGui.Selectable( UiText.Label( item.BoneA.GetText( Mapping.MappedSkeleton ) ), item == Selected, ImGuiSelectableFlags.SpanAllColumns ) ) {
                Selected = item;
            }

            ImGui.SameLine();
            using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                ImGui.Text( UiText.Text( FontAwesomeIcon.CaretRight.ToIconString() ) );
            }

            ImGui.SameLine();
            ImGui.Text( UiText.Text( item.BoneB.GetText( Mapping.Bones.Bones ) ) );

            return false;
        }
    }
}
