using FlatSharp;
using System;
using System.IO;
using VfxEditor.Flatbuffer;
using VfxEditor.Formats.PhybFormat.Extended.Ephb;
using VfxEditor.PhybFormat;
using VfxEditor.Utils.PackStruct;

namespace VfxEditor.Formats.PhybFormat.Extended {
    public class PhybExtended {
        public readonly PhybEphbData Table;

        public PhybExtended() { }

        public PhybExtended( Pack extendedData ) : this() {
            Original = extendedData.Data.ToArray();
            try {
                Table = new( EphbData.Serializer.Parse( Original, FlatBufferDeserializationOption.GreedyMutable ) );
                Read = Export().ToArray();
            }
            catch( Exception e ) {
                Table = null; // a few of the game's files hold more than the schema knows; they are kept as they are
                Dalamud.Error( e, "Could not read the extended physics" );
            }
        }

        private readonly byte[] Original, Read; // standalone: written back as it was unless it was changed

        public Span<byte> GetEphbData() => Table == null ? Original : Export() is var now && Original != null && now.SequenceEqual( Read ) ? Original : now;

        private Span<byte> Export() {
            var table = Table.Export();

            var size = EphbData.Serializer.GetMaxSize( table );
            var data = new byte[size];
            EphbData.Serializer.WithSettings( s => s.DisableSharedStrings() );
            var bytes = EphbData.Serializer.Write( data, table );
            return data.AsSpan( 0, bytes );
        }

        public void Write( BinaryWriter writer, int padding = 0 ) {
            Pack.Write( writer, PhybFile.ExtendedType, 1, GetEphbData(), padding );
        }

        public void Draw() => Table?.Draw();
    }
}
