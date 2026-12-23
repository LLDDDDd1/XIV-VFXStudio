using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.Formats.MtrlFormat.Data.Color;

namespace VfxEditor.Formats.MtrlFormat.Data.Table {
    public enum ColorTableSize : int {
        Legacy = 16 * 32,
        Extended = 32 * 64
    }

    public enum DyeTableSize : int {
        Legacy = 16 * 2,
        Extended = 32 * 4
    }

    public abstract class MtrlTableBase {
        public readonly MtrlFile File;

        public MtrlTableBase( MtrlFile file ) {
            File = file;
        }

        public abstract void Write( BinaryWriter writer );

        public abstract void Draw();

        // ===== standalone: the material page puts these where there is room =====

        public abstract int Count { get; }
        public abstract MtrlColorRowBase Picked { get; }
        public abstract int PickedIndex { get; }
        public abstract void DrawRows();
        /// <summary>Which places' dyes the rows follow: 1 the first, 2 the second, 3 both, 0 none.</summary>
        public abstract int DyeChannels { get; }
        public abstract void DrawDyeCombo();
    }

    public abstract class MtrlTableBase<T> : MtrlTableBase where T : MtrlColorRowBase {
        public readonly List<T> Rows = [];
        public readonly MtrlColorRowSplitView<T> RowView;

        protected MtrlTableBase( MtrlFile file ) : base( file ) {
            for( var i = 0; i < GetRowCount(); i++ ) Rows.Add( GetNew() );
            RowView = new( Rows );
        }

        public MtrlTableBase( MtrlFile file, BinaryReader reader, long dataEnd ) : this( file ) {
            foreach( var row in Rows ) row.Read( reader );

            // Read dye rows
            if( !file.DyeTableEnabled || ( int )( dataEnd - reader.BaseStream.Position ) < ( int )GetDyeTableSize() ) return;
            foreach( var row in Rows ) row.ReadDye( reader );
        }

        public override void Write( BinaryWriter writer ) {
            if( File.ColorTableEnabled ) foreach( var row in Rows ) row.Write( writer );
            if( File.DyeTableEnabled ) foreach( var row in Rows ) row.WriteDye( writer );
        }

        public override int Count => Rows.Count;
        public override MtrlColorRowBase Picked => RowView.GetSelected();
        public override int PickedIndex => Rows.IndexOf( RowView.GetSelected() );
        public override void DrawRows() => RowView.DrawRows();

        public override void Draw() {
            DrawDyeCombo();
            ImGui.Separator();
            RowView.Draw();
        }

        protected abstract int GetRowCount();

        protected abstract T GetNew();

        protected abstract DyeTableSize GetDyeTableSize();

        // standalone: the dyes are the same for every material, see DyePreview
        public override int DyeChannels => Rows.Where( r => r.DyeChannel is 0 or 1 ).Aggregate( 0, ( all, r ) => all | 1 << r.DyeChannel );
        public override void DrawDyeCombo() => Standalone.Preview.DyePreview.Combos( DyeChannels, Standalone.Editor.Pages.New ? ImGui.GetContentRegionAvail().X : 420f, !Standalone.Editor.Pages.New );
    }
}
