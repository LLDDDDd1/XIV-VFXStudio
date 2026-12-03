using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VfxEditor.TmbFormat;

namespace VfxEditor.Standalone.Core {
    /// <summary>The animations inside a .pap, by clip name, each with the timeline embedded for it (read-only).</summary>
    public sealed class PapClips {
        public sealed class Clip {
            public string Name;
            public bool IsFace;
            internal int Binding;
            internal byte[] TimelineData;
            internal PapClips Owner;

            private HavokAnimation animation;
            public HavokAnimation Animation => animation ??= new HavokAnimation( Owner.Bindings[Binding] );

            private TmbFile timeline;
            public TmbFile Timeline => timeline ??= new TmbFile( new BinaryReader( new MemoryStream( TimelineData ) ), false );
        }

        public string Source { get; }
        public readonly List<Clip> Clips = [];
        private readonly byte[] Data;
        private List<HavokTagFile.HkObject> bindings;
        private List<HavokTagFile.HkObject> Bindings => bindings ??= [.. HavokTagFile.Read( Data, BitConverter.ToInt32( Data, 18 ), BitConverter.ToInt32( Data, 22 ) - BitConverter.ToInt32( Data, 18 ) )
            .First( o => o.Type == "hkaAnimationContainer" ).List( "bindings" ).Cast<HavokTagFile.HkObject>()];

        public PapClips( byte[] data, string source ) {
            Data = data;
            Source = source;
            if( data.Length < 26 || BitConverter.ToUInt32( data, 0 ) != 0x20706170 ) throw new InvalidDataException( "Not a .pap / 不是动作文件" );
            int count = BitConverter.ToUInt16( data, 8 ), info = BitConverter.ToInt32( data, 14 ), at = BitConverter.ToInt32( data, 22 );
            for( var i = 0; i < count; i++ ) {
                var entry = info + i * 40;
                var size = BitConverter.ToInt32( data, at + 4 );
                Clips.Add( new Clip {
                    Name = Encoding.ASCII.GetString( data, entry, 32 ).Split( ( char )0 )[0],
                    Binding = BitConverter.ToInt16( data, entry + 34 ),
                    IsFace = data[entry + 36] != 0,
                    TimelineData = data[at..( at + size )],
                    Owner = this,
                } );
                at += size;
                at += ( 4 - ( at - BitConverter.ToInt32( data, 22 ) ) % 4 ) % 4; // aligned from the first timeline on; modded files start it anywhere
            }
        }
    }
}
