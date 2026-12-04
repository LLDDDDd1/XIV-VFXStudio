using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VfxEditor.Standalone.Preview;
using VfxEditor.TmbFormat.Entries;
using HkObject = VfxEditor.Standalone.Core.HavokTagFile.HkObject;

namespace VfxEditor.Standalone.Core {
    /// <summary>Changes the animations inside a .pap. Unchanged files are written back byte for byte.</summary>
    public sealed class PapEdit {
        private readonly byte[] Data;
        private readonly HavokTagFile Havok;
        private readonly HkObject Container;
        private readonly List<HkObject> Bindings;
        private readonly List<byte[]> Infos = []; // a name, type, binding and face flag per clip
        private readonly int Info, HavokAt, Footer;
        public readonly List<PapClips.Clip> Clips;
        private bool Changed;

        public PapEdit( byte[] data, string source = "" ) {
            Data = ( byte[] )data.Clone();
            Clips = new PapClips( data, source ).Clips;
            (Info, HavokAt, Footer) = (BitConverter.ToInt32( data, 14 ), BitConverter.ToInt32( data, 18 ), BitConverter.ToInt32( data, 22 ));
            if( Footer - HavokAt < 16 ) throw new InvalidDataException( "这个动作文件没有骨骼动画 / no animation data" );
            Havok = HavokTagFile.Open( data[HavokAt..Footer] );
            Container = Havok.All.First( o => o.Type == "hkaAnimationContainer" );
            Bindings = [.. Container.List( "bindings" ).Cast<HkObject>()];
            for( var i = 0; i < Clips.Count; i++ ) Infos.Add( Data[( Info + i * 40 )..( Info + i * 40 + 40 )] );
        }

        /// <summary>Whose animations these are: c0101 for a race, m0001 for a monster.</summary>
        public string Code => Creature.CodeOf( Data );

        /// <summary>The race the file says it was made for (101 = c0101).</summary>
        public int ModelId {
            get => BitConverter.ToUInt16( Data, 10 );
            set => BitConverter.TryWriteBytes( Data.AsSpan( 10 ), ( ushort )value );
        }

        public int IndexOf( string clip ) => Clips.FindIndex( c => c.Name == clip ) is var i and >= 0 ? i : throw new ArgumentException( $"没有动作 {clip}，有 / no such clip, there are: {string.Join( ", ", Clips.Select( c => c.Name ) )}" );

        public HavokAnimation Animation( int clip ) => new( Bindings[Clips[clip].Binding] );

        /// <summary>Replaces a clip's movement: one pose per frame at 30 per second, one transform per bone it animates.</summary>
        public void SetAnimation( int clip, BoneTransform[][] frames ) {
            var old = ( int )MathF.Round( Animation( clip ).Duration * 30 );
            HavokAnimationWriter.Write( Bindings[Clips[clip].Binding], frames );
            Changed = true;
            // The clip's own timeline runs as long as the movement.
            var length = Math.Max( 1, frames.Length - 1 );
            if( length == old ) return;
            var timeline = Clips[clip].Timeline;
            if( SkillTimeline.Value<int>( timeline.HeaderTmdh, "Length" ) == old ) SkillTimeline.SetValue( timeline.HeaderTmdh, "Length", length );
            foreach( var entry in timeline.AllEntries.Where( e => e is C009 or C010 && SkillTimeline.Value<int>( e, "Duration" ) == old ) ) SkillTimeline.SetValue( entry, "Duration", length );
            Clips[clip].TimelineData = timeline.ToBytes();
        }

        public void Rename( int clip, string name ) {
            if( name.Length is 0 or > 31 || name.Any( c => c is < '!' or > '~' ) ) throw new ArgumentException( "动作名要在 31 个英文字符以内 / up to 31 ASCII characters" );
            var at = Infos[clip].AsSpan( 0, 32 );
            at.Clear();
            Encoding.ASCII.GetBytes( name, at );
            if( Info + clip * 40 + 40 <= HavokAt ) Infos[clip].CopyTo( Data, Info + clip * 40 ); // unchanged files are Data as it is
            Clips[clip].Name = name;
        }

        /// <summary>Adds a copy of a clip, with its own movement and timeline.</summary>
        public int Duplicate( int clip, string name ) {
            if( Clips.Any( c => c.Name == name ) ) throw new ArgumentException( $"已有动作 {name} / already exists" );
            var old = Clips[clip];
            var binding = Havok.Duplicate( Bindings[old.Binding] );
            binding.Set( "animation", Havok.Duplicate( Bindings[old.Binding].Get<HkObject>( "animation" ) ) );
            Bindings.Add( binding );
            var info = ( byte[] )Infos[clip].Clone();
            BitConverter.TryWriteBytes( info.AsSpan( 34 ), ( short )( Bindings.Count - 1 ) );
            Infos.Add( info );
            Clips.Add( new PapClips.Clip { IsFace = old.IsFace, Binding = Bindings.Count - 1, TimelineData = old.TimelineData, Owner = old.Owner } );
            Relist();
            Rename( Clips.Count - 1, name );
            return Clips.Count - 1;
        }

        public void Remove( int clip ) {
            if( Clips.Count == 1 ) throw new ArgumentException( "至少要留一个动作 / one animation has to stay" );
            var binding = Clips[clip].Binding;
            Clips.RemoveAt( clip );
            Infos.RemoveAt( clip );
            if( Clips.All( c => c.Binding != binding ) ) {
                var animation = Bindings[binding].Get<HkObject>( "animation" );
                Havok.Remove( Bindings[binding] );
                Bindings.RemoveAt( binding );
                if( Bindings.All( b => b.Get<HkObject>( "animation" ) != animation ) ) Havok.Remove( animation );
                for( var i = 0; i < Clips.Count; i++ ) {
                    if( Clips[i].Binding > binding ) Clips[i].Binding--;
                    BitConverter.TryWriteBytes( Infos[i].AsSpan( 34 ), ( short )Clips[i].Binding );
                }
            }
            Relist();
        }

        private void Relist() {
            Container.Set( "bindings", new HavokTagFile.HkList( Bindings, ( Container.List( "bindings" ) as HavokTagFile.HkList )?.Encoding ?? 4 ) );
            Container.Set( "animations", new HavokTagFile.HkList( Bindings.Select( b => b.Get<HkObject>( "animation" ) ).Distinct(), ( Container.List( "animations" ) as HavokTagFile.HkList )?.Encoding ?? 4 ) );
            Changed = true;
        }

        /// <summary>The changed animation data alone.</summary>
        public byte[] HavokBytes => Changed ? Havok.ToBytes() : Data[HavokAt..Footer];

        public byte[] ToBytes() {
            if( !Changed ) return ( byte[] )Data.Clone();
            using var stream = new MemoryStream();
            stream.Write( Data.AsSpan( 0, Info ) );
            foreach( var info in Infos ) stream.Write( info );
            var havok = ( int )stream.Length;
            stream.Write( Havok.ToBytes() );
            // The timelines keep their alignment.
            while( stream.Length % 16 != Footer % 16 ) stream.WriteByte( 0 );
            var footer = ( int )stream.Length;
            for( var i = 0; i < Clips.Count; i++ ) {
                stream.Write( Clips[i].TimelineData );
                if( i < Clips.Count - 1 ) while( ( stream.Length - footer ) % 4 != 0 ) stream.WriteByte( 0 );
            }
            var result = stream.ToArray();
            BitConverter.TryWriteBytes( result.AsSpan( 8 ), ( ushort )Clips.Count );
            BitConverter.TryWriteBytes( result.AsSpan( 18 ), havok );
            BitConverter.TryWriteBytes( result.AsSpan( 22 ), footer );
            return result;
        }
    }
}
