using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using VfxEditor.Formats.KdbFormat.Nodes.Types.Effector;
using VfxEditor.Formats.KdbFormat.Nodes.Types.Source;
using VfxEditor.Formats.KdbFormat.Nodes.Types.Target;
using VfxEditor.Formats.KdbFormat.Nodes.Types.TargetConstraint;
using VfxEditor.Ui.NodeGraphViewer;

namespace VfxEditor.Formats.KdbFormat.Nodes {
    public class KdbNodeGraphViewer : NodeGraphViewer<KdbNode, KdbSlot> {
        public KdbNodeGraphViewer() { }

        protected override void DrawUtilsBar() {
            using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                if( ImGui.Button( UiText.Label( FontAwesomeIcon.Plus.ToIconString() ) ) ) {
                    ImGui.OpenPopup( UiText.Label( "NewPopup" ) );
                }
            }

            using( var popup = ImRaii.Popup( UiText.Label( "NewPopup" ) ) ) {
                if( popup ) {
                    if( ImGui.Selectable( UiText.Label( "EffectorExpr" ) ) ) AddToCanvas( new KdbNodeEffectorExpr(), true );
                    if( ImGui.Selectable( UiText.Label( "EffectorEZParamLink" ) ) ) AddToCanvas( new KdbNodeEffectorEZParamLink(), true );
                    if( ImGui.Selectable( UiText.Label( "EffectorEZParamLinkLinear" ) ) ) AddToCanvas( new KdbNodeEffectorEZParamLinkLinear(), true );
                    if( ImGui.Selectable( UiText.Label( "SourceRotate" ) ) ) AddToCanvas( new KdbNodeSourceRotate(), true );
                    if( ImGui.Selectable( UiText.Label( "SourceTranslate" ) ) ) AddToCanvas( new KdbNodeSourceTranslate(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetBendSTRoll" ) ) ) AddToCanvas( new KdbNodeTargetBendSTRoll(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetBendRoll" ) ) ) AddToCanvas( new KdbNodeTargetBendRoll(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetTranslate" ) ) ) AddToCanvas( new KdbNodeTargetTranslate(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetScale" ) ) ) AddToCanvas( new KdbNodeTargetScale(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetRotate" ) ) ) AddToCanvas( new KdbNodeTargetRotate(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetPosConstraint" ) ) ) AddToCanvas( new KdbNodeTargetPosConstraint(), true );
                    if( ImGui.Selectable( UiText.Label( "TargetOrientationConstraint" ) ) ) AddToCanvas( new KdbNodeTargetOrientationConstraint(), true );
                }
            }

            ImGui.SameLine();
            // ===================
            base.DrawUtilsBar();
        }
    }
}
