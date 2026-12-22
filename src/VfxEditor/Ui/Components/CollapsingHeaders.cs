using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Ui.Interfaces;
using VfxEditor.Utils;

namespace VfxEditor.Ui.Components {
    public class CollapsingHeaders<T> where T : class, IUiItem {
        private readonly List<T> Items;

        private readonly string Id;
        private readonly Func<T, int, string> GetTextAction;
        private readonly Func<T> NewAction;

        public CollapsingHeaders( string id, List<T> items, Func<T, int, string> getTextAction, Func<T> newAction ) {
            Id = id;
            Items = items;
            GetTextAction = getTextAction;
            NewAction = newAction;
        }

        public void Draw() {
            for( var idx = 0; idx < Items.Count; idx++ ) {
                var item = Items[idx];
                var text = GetTextAction == null ? $"{Id} {idx}" : GetTextAction.Invoke( item, idx );
                if( Standalone.Editor.Pages.New ) { // standalone: a card that opens, with its delete button on its right
                    using var card = ImRaii.PushId( idx );
                    var end = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
                    var open = ImGui.CollapsingHeader( UiText.Label( $"{text}###{idx}" ), Items.Count <= 3 ? ImGuiTreeNodeFlags.AllowOverlap | ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.AllowOverlap );
                    ImGui.SameLine();
                    ImGui.SetCursorPosX( end - ImGui.GetFrameHeight() - 4 );
                    var gone = UiUtils.TransparentButton( FontAwesomeIcon.Trash.ToIconString(), new System.Numerics.Vector4( 0.62f, 0.63f, 0.65f, 1 ) );
                    if( ImGui.IsItemHovered() ) Standalone.Gui.SetTooltip( "删除¦Delete" );
                    if( gone ) {
                        CommandManager.Add( new ListRemoveCommand<T>( Items, item ) );
                        break;
                    }
                    if( open ) {
                        using var inside = ImRaii.PushIndent( 8f );
                        item.Draw();
                        ImGui.Dummy( new System.Numerics.Vector2( 0, 4 ) );
                    }
                    continue;
                }
                if( ImGui.CollapsingHeader( UiText.Label( $"{text}###{idx}" ) ) ) {
                    using var _ = ImRaii.PushId( idx );
                    using var indent = ImRaii.PushIndent();

                    if( UiUtils.RemoveButton( "Delete", true ) ) { // REMOVE
                        CommandManager.Add( new ListRemoveCommand<T>( Items, item ) );
                        break;
                    }

                    item.Draw();
                }
            }

            if( ImGui.Button( UiText.Label( "+ New" ) ) ) { // NEW
                CommandManager.Add( new ListAddCommand<T>( Items, NewAction.Invoke() ) );
            }
        }
    }
}
