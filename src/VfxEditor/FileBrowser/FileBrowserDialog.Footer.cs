using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using VfxEditor.Utils;

namespace VfxEditor.FileBrowser {
    public partial class FileBrowserDialog {
        private bool DrawFooter() {
            ImGui.SetCursorPosY( ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y );
            ImGui.Separator();

            // Room for the two buttons as wide as their text is (Chinese labels are wider than the English ones), and the filter
            var style0 = ImGui.GetStyle();
            var buttons = ImGui.CalcTextSize( UiText.Label( "OK" ).Split( "##" )[0] ).X + ImGui.CalcTextSize( UiText.Label( "Cancel" ).Split( "##" )[0] ).X
                + style0.FramePadding.X * 4 + style0.ItemSpacing.X + style0.ItemInnerSpacing.X + 8;
            ImGui.SetNextItemWidth( ImGui.GetContentRegionAvail().X - buttons - ( Filters.Filters.Count == 0 ? 0 : 200 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale + style0.ItemSpacing.X ) );
            using( var disabled = ImRaii.Disabled( SelectOnly ) ) {
                ImGui.InputText( UiText.Label( "##FileName" ), ref FileNameInput, 255, SelectOnly ? ImGuiInputTextFlags.ReadOnly : ImGuiInputTextFlags.None );
            }

            Filters.Draw();

            var res = false;

            using( var disabled = ImRaii.Disabled( string.IsNullOrEmpty( FileNameInput ) || ( SelectOnly && Selected == null ) ) ) {
                ImGui.SameLine();
                if( ImGui.Button( UiText.Label( "OK" ) ) ) {
                    IsOk = true;
                    res = true;
                }
            }

            using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
            ImGui.SameLine();
            if( UiUtils.RemoveButton( "Cancel" ) ) {
                IsOk = false;
                res = true;
            }

            if( WantsToQuit && IsOk ) return true;

            return res;
        }
    }
}
