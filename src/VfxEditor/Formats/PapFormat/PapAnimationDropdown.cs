using System.Collections.Generic;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.FileBrowser;
using VfxEditor.Interop.Havok;
using VfxEditor.Ui.Components;

namespace VfxEditor.PapFormat {
    public unsafe class PapAnimationDropdown : Dropdown<PapAnimation> {
        private readonly PapFile File;

        public PapAnimationDropdown( PapFile file, List<PapAnimation> items ) : base( "Animations", items ) {
            File = file;
        }

        public override string GetText( PapAnimation item, int idx ) => item.GetName();

        protected override void DrawControls() => DrawNewDeleteControls( OnNew, OnDelete );

        private void OnNew() {
            Standalone.Editor.PapMotionPanel.Add( File, Selected ); // standalone
        }

        private void OnDelete( PapAnimation item ) {
            Standalone.Editor.PapMotionPanel.Remove( item ); // standalone
        }

        protected override void DrawSelected() => Selected.Draw();
    }
}
