using System;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using VfxEditor.Data.Copy;
using VfxEditor.Ui.Interfaces;
using VfxEditor.Utils;

namespace VfxEditor.AvfxFormat {
    public abstract class AvfxNodeSelect : IUiItem {
        public readonly AvfxFile File;
        public readonly AvfxNode Node;
        protected bool OnChangeLinked = false;

        public AvfxNodeSelect( AvfxNode node ) {
            Node = node;
            File = node.File;
        }

        // standalone: for the properties page
        public abstract AvfxBase Target { get; }
        public virtual AvfxNode Choice => null;
        public virtual IEnumerable<AvfxNode> Choices => [];
        public virtual void Choose( AvfxNode node ) { }

        public abstract void UpdateLiteral();

        public abstract void Initialize();

        public abstract void LinkOnIndexChange();

        public abstract void UnlinkOnIndexChange();

        public abstract void Draw();

        // For when something happens to the selector

        public abstract void Enable();

        public abstract void Disable();

        // For when something happens to the selected node

        public abstract List<int> GetSelectedIdx( AvfxNode node );

        public abstract void EnableNode( AvfxNode node, int idx );

        public abstract void DisableNode( AvfxNode node );

        public void UnlinkParentChild( AvfxNode node ) {
            if( node == null ) return;

            Node.ChildNodes.Remove( node );
            node.Parents.Remove( this );
            OutdatedGraph( node );
        }

        public void LinkParentChild( AvfxNode node ) {
            if( node == null ) return;

            if( !( Node == node ) ) {
                Node.ChildNodes.Add( node );
                node.Parents.Add( this );
                OutdatedGraph( node );
            }
        }

        private void OutdatedGraph( AvfxNode node ) {
            node.Graph?.NowOutdated();
            node.ChildNodes.ForEach( OutdatedGraph ); // children are also outdated
        }
    }

    public class AvfxNodeSelect<T> : AvfxNodeSelect where T : AvfxNode {
        public T Selected = null;
        public readonly AvfxInt Literal;
        public readonly NodeGroup<T> Group; // the group being selected from
        public readonly string Name;

        private bool Enabled = true;

        public AvfxNodeSelect( AvfxNode node, string name, NodeGroup<T> group, AvfxInt literal ) : base( node ) {
            Name = name;
            Group = group;
            Literal = literal;
            if( Group.ImportInProgress ) group.OnImportFinish += ImportFinished;
            else {
                LinkOnIndexChange();
                if( Group.IsInitialized ) Initialize(); // already good to go
                else Group.OnInit += Initialize;
            }
            node.Selectors.Add( this );
        }

        public override AvfxBase Target => Literal;
        public override AvfxNode Choice => Selected;
        public override IEnumerable<AvfxNode> Choices => Group.Items;
        public override void Choose( AvfxNode node ) => CommandManager.Add( new AvfxNodeSelectCommand<T>( this, ( T )node ) );

        public override void UpdateLiteral() => Literal.Value = Selected != null ? Selected.GetIdx() : Math.Min( Literal.Value, -1 ); // standalone: the game also writes -2. An item was removed from the group, for example

        public override void Initialize() {
            var value = Literal.Value;
            if( value >= 0 && value < Group.Items.Count ) {
                Selected = Group.Items[value];
                LinkParentChild( Selected );
            }
        }

        public void ImportFinished() {
            if( Literal.Value >= 0 ) Literal.Value += Group.PreImportSize;
            LinkOnIndexChange();
            Initialize();
        }

        public void Select( T item ) {
            if( item == null ) SelectNone();
            else SelectItem( item );
        }

        private void SelectNone() {
            if( Selected == null ) return;
            UnlinkParentChild( Selected );
            Selected = null;
            UpdateLiteral();
        }

        private void SelectItem( T item ) {
            if( Selected == item ) return;
            UnlinkParentChild( Selected );
            LinkParentChild( item );
            Selected = item;
            UpdateLiteral();
        }

        public override void LinkOnIndexChange() {
            if( OnChangeLinked ) return;
            OnChangeLinked = true;
            Group.OnChange += UpdateLiteral;
        }

        public override void UnlinkOnIndexChange() {
            if( !OnChangeLinked ) return;
            OnChangeLinked = false;
            Group.OnChange -= UpdateLiteral;
        }

        // For when something happens to the selector

        public override void Enable() {
            if( Enabled ) return;
            Enabled = true;
            LinkOnIndexChange();

            if( Selected != null ) LinkParentChild( Selected );
        }

        public override void Disable() {
            if( !Enabled ) return;
            Enabled = false;
            UnlinkOnIndexChange();
            if( Selected != null ) UnlinkParentChild( Selected );
        }

        // For when something happens to the selected node

        public override List<int> GetSelectedIdx( AvfxNode node ) => null; // not used for this one, since there is only every 1 selector

        public override void EnableNode( AvfxNode node, int _ ) {
            Selected = ( T )node;
            UpdateLiteral();
        }

        public override void DisableNode( AvfxNode node ) {
            Selected = null;
            UpdateLiteral();
        }

        public override void Draw() => Draw( UiUtils.GetOffsetInputSize( FontAwesomeIcon.Share ) );

        public void Draw( float inputWidth ) {
            using var _ = ImRaii.PushId( $"Node{Name}" );
            using var group = ImRaii.Group();

            // Unassigned
            Literal.AssignedCopyPaste( Name );
            if( Literal.DrawAssignButton( Name ) ) return;

            // Copy/Paste
            CopyManager.TrySetValue( this, Name, Literal.Value );
            if( CopyManager.TryGetValue<int>( this, Name, out var val ) ) {
                var newSelected = ( val == -1 || val >= Group.Items.Count ) ? null : Group.Items[val];
                CommandManager.Paste( new AvfxNodeSelectCommand<T>( this, newSelected ) );
            }

            // Draw
            ImGui.SetNextItemWidth( inputWidth );
            DrawCombo();

            Literal.DrawUnassignPopup( Name );

            // Draw go button
            using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
            ImGui.SameLine();
            using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                using var dimmed = ImRaii.PushStyle( ImGuiStyleVar.Alpha, 0.5f, Selected == null );
                if( ImGui.Button( UiText.Label( FontAwesomeIcon.Share.ToIconString() ) ) ) File.SelectItem( Selected );
            }

            UiUtils.Tooltip( "Navigate to selected node" );

            if( !Name.StartsWith( "##" ) ) {
                ImGui.SameLine();
                ImGui.Text( UiText.Text( Name ) );
            }
        }

        private void DrawCombo() {
            using var combo = ImRaii.Combo( UiText.Label( "##MainCombo" ), UiText.Text( GetText() ) );
            if( !combo ) return;

            if( ImGui.Selectable( UiText.Label( "[NONE]" ), Selected == null ) ) CommandManager.Add( new AvfxNodeSelectCommand<T>( this, null ) ); // "None" selector
            foreach( var item in Group.Items ) {
                using var id = ImRaii.PushId( item.GetIdx() ); // standalone: names can repeat
                var cycle = Node.IsChildOf( item );
                using var disabled = ImRaii.Disabled( cycle );

                if( ImGui.Selectable( UiText.Label( Group.Distinct( item ) ), Selected == item ) && !cycle ) CommandManager.Add( new AvfxNodeSelectCommand<T>( this, item ) );
                if( ImGui.IsItemHovered() ) item.ShowTooltip();
            }
        }

        public string GetText() => Selected == null ? "[NONE]" : Selected.GetText();
    }
}
