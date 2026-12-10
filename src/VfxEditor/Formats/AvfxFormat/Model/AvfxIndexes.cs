using System.Collections.Generic;
using System.IO;

namespace VfxEditor.AvfxFormat {
    public class AvfxIndexes : AvfxBase {
        public readonly List<AvfxIndex> Indexes = [];

        public AvfxIndexes() : base( "VIdx" ) { }

        public override void ReadContents( BinaryReader reader, int size ) {
            for( var i = 0; i < size / 6; i++ ) Indexes.Add( new AvfxIndex( reader ) );
        }

        public override void WriteContents( BinaryWriter writer ) {
            foreach( var index in Indexes ) index.Write( writer );
        }

        protected override IEnumerable<AvfxBase> GetChildren() {
            yield break;
        }
    }

    public class AvfxIndex {
        public int I1;
        public int I2;
        public int I3;

        public AvfxIndex( int i1, int i2, int i3 ) {
            I1 = i1;
            I2 = i2;
            I3 = i3;
        }

        public AvfxIndex( BinaryReader reader ) { // standalone: unsigned, for models over 32767 vertices
            I1 = reader.ReadUInt16();
            I2 = reader.ReadUInt16();
            I3 = reader.ReadUInt16();
        }

        public void Write( BinaryWriter writer ) {
            writer.Write( ( ushort )I1 );
            writer.Write( ( ushort )I2 );
            writer.Write( ( ushort )I3 );
        }
    }
}
