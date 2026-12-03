using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Reader for Havok binary tag files (versions 3-5), as embedded in .sklb and .pap. Objects come back as
    /// dictionaries (member name → value; "__type__" holds the class name). Values: long (integers), byte, float,
    /// float[] (vectors / matrices), string, byte[] (compressed animation data), List&lt;object&gt; (arrays) and
    /// nested objects. References are resolved.
    /// Format reference: dlunch/FFXIVTools and Physis src/havok (MIT, Copyright 2020 Inseok Lee), via the offline
    /// glamour previewer's havok_probe.py.
    /// </summary>
    public sealed class HavokTagFile {
        public sealed class HkObject : Dictionary<string, object> {
            public string Type => ( string )this["__type__"];
            public T Get<T>( string name ) => TryGetValue( name, out var v ) && v is T t ? t : default;
            public List<object> List( string name ) => Get<List<object>>( name ) ?? [];
        }

        private sealed record Reference( long Index );
        private sealed record Member( string Name, long Kind, long TupleSize, string ClassName );
        private sealed record TypeEntry( string Name, List<Member> Members );

        private readonly byte[] Data;
        private int Position;
        private readonly List<string> Strings = ["string", ""];
        private readonly List<TypeEntry> Types = [new( "object", [] )];
        private readonly List<HkObject> Remembered = [[]];
        private readonly List<HkObject> Objects = [];

        private HavokTagFile( byte[] data ) => Data = data;

        public static List<HkObject> Read( byte[] data ) => new HavokTagFile( data ).ReadAll();

        public static List<HkObject> Read( byte[] data, int offset, int length = -1 ) =>
            Read( data.AsSpan( offset, length < 0 ? data.Length - offset : length ).ToArray() );

        private ReadOnlySpan<byte> Take( int count ) {
            if( count < 0 || count > 10_000_000 || Position + count > Data.Length ) throw new InvalidDataException( "Invalid or truncated Havok read" );
            var result = Data.AsSpan( Position, count );
            Position += count;
            return result;
        }

        private long Integer() {
            int b = Take( 1 )[0];
            long result = ( b & 127 ) >> 1;
            var negative = ( b & 1 ) != 0;
            var shift = 6;
            while( ( b & 128 ) != 0 ) {
                if( shift > 34 ) throw new InvalidDataException( "Oversized Havok integer" );
                b = Take( 1 )[0];
                result |= ( long )( b & 127 ) << shift;
                shift += 7;
            }
            return negative ? -result : result;
        }

        private int Count() {
            var result = Integer();
            if( result is < 0 or > 1_000_000 ) throw new InvalidDataException( "Invalid Havok count" );
            return ( int )result;
        }

        private string String() {
            var length = Integer();
            if( length < 0 ) return Strings[( int )-length];
            var result = Encoding.UTF8.GetString( Take( ( int )length ) );
            Strings.Add( result );
            return result;
        }

        private bool[] Bits( int count ) {
            var data = Take( ( count + 7 ) / 8 );
            var result = new bool[count];
            for( var i = 0; i < count; i++ ) result[i] = ( data[i / 8] & ( 1 << ( i % 8 ) ) ) != 0;
            return result;
        }

        private TypeEntry ObjectType() {
            var name = String();
            Integer(); // type version
            var parent = ( int )Integer();
            var count = Count();
            var members = new List<Member>( Types[parent].Members );
            for( var i = 0; i < count; i++ ) {
                var memberName = String();
                var kind = Integer();
                var tupleSize = ( kind & 32 ) != 0 ? Integer() : 0;
                var className = ( kind & 15 ) is 8 or 9 ? String() : null;
                members.Add( new Member( memberName, kind, tupleSize, className ) );
            }
            return new TypeEntry( name, members );
        }

        private static object Default( long kind ) {
            if( ( kind & 16 ) != 0 ) return new List<object>();
            return kind switch {
                10 => "",
                8 => new Reference( 0 ),
                4 or 5 or 6 or 7 => new float[4 * ( kind - 3 )],
                _ => 0L,
            };
        }

        private TypeEntry FindType( string name ) => Types.FirstOrDefault( t => t.Name == name ) ?? throw new InvalidDataException( $"Missing Havok type {name}" );

        private HkObject NewObject( TypeEntry entry ) {
            var result = new HkObject { ["__type__"] = entry.Name };
            foreach( var m in entry.Members ) result[m.Name] = Default( m.Kind );
            Objects.Add( result );
            return result;
        }

        private List<object> Array( Member member, int count ) {
            if( ( member.Kind & 32 ) != 0 ) throw new NotSupportedException( "Havok tuple arrays are not supported" );
            var baseKind = member.Kind & 15;
            if( baseKind == 9 ) {
                var entry = FindType( member.ClassName );
                var present = Bits( entry.Members.Count );
                var objects = Enumerable.Range( 0, count ).Select( _ => NewObject( entry ) ).ToList();
                for( var i = 0; i < entry.Members.Count; i++ ) {
                    if( !present[i] ) continue;
                    var values = Array( entry.Members[i], count );
                    for( var j = 0; j < count; j++ ) objects[j][entry.Members[i].Name] = values[j];
                }
                return objects.Cast<object>().ToList();
            }
            if( baseKind == 2 ) Integer(); // v3 integer array encoding descriptor
            var scalar = member with { Kind = baseKind };
            var result = new List<object>( count );
            for( var i = 0; i < count; i++ ) result.Add( Value( scalar ) );
            return result;
        }

        private object Value( Member member ) {
            var kind = member.Kind;
            if( member.Name == "data" && kind == 17 ) {
                // Compressed animation payloads: one byte per element.
                var count = Integer();
                if( count < 0 || count > Data.Length - Position ) throw new InvalidDataException( "Havok byte payload exceeds input bounds" );
                return Take( ( int )count ).ToArray();
            }
            if( ( kind & 16 ) != 0 ) return Array( member, Count() );
            if( ( kind & 32 ) != 0 ) throw new NotSupportedException( "Havok tuples are not supported" );
            switch( kind ) {
                case 1: return Take( 1 )[0];
                case 2: return Integer();
                case 3: return BitConverter.ToSingle( Take( 4 ) );
                case 4 or 5 or 6 or 7: {
                    var n = ( int )( kind - 3 ) * 4;
                    var span = Take( 4 * n );
                    var values = new float[n];
                    for( var i = 0; i < n; i++ ) values[i] = BitConverter.ToSingle( span[( i * 4 )..] );
                    return values;
                }
                case 8: return new Reference( Integer() );
                case 9: return Object( FindType( member.ClassName ) );
                case 10: return String();
            }
            throw new NotSupportedException( $"Havok value kind {kind}" );
        }

        private HkObject Object( TypeEntry entry = null ) {
            entry ??= Types[( int )Integer()];
            var present = Bits( entry.Members.Count );
            var result = NewObject( entry );
            for( var i = 0; i < entry.Members.Count; i++ ) if( present[i] ) result[entry.Members[i].Name] = Value( entry.Members[i] );
            return result;
        }

        private static readonly byte[] Signature = Convert.FromHexString( "1e0db0cacefa11d0" );

        private List<HkObject> ReadAll() {
            if( !Take( 8 ).SequenceEqual( Signature ) ) throw new NotSupportedException( "Not a Havok tag file (packfile skeletons are not supported) / 不是 Havok 标签文件" );
            for( var guard = 0; ; guard++ ) {
                if( guard > 100_000 ) throw new InvalidDataException( "Havok tag loop limit" );
                var tag = Integer();
                if( tag == 1 ) {
                    var version = Integer();
                    if( version is < 3 or > 5 ) throw new NotSupportedException( $"Havok tag-file version {version}" );
                    if( version >= 4 ) String();  // SDK version
                    if( version >= 5 ) Take( 6 ); // predicate header
                }
                else if( tag == 2 ) Types.Add( ObjectType() );
                else if( tag == 4 ) Remembered.Add( Object() );
                else if( tag == 7 ) break;
                else throw new NotSupportedException( $"Havok tag {tag} at {Position}" );
            }
            foreach( var obj in Objects ) {
                foreach( var key in obj.Keys.ToList() ) obj[key] = Resolve( obj[key] );
            }
            return Objects;
        }

        private object Resolve( object value ) => value switch {
            Reference r => r.Index >= 0 && r.Index < Remembered.Count ? Remembered[( int )r.Index ] : throw new InvalidDataException( "Invalid Havok object reference" ),
            List<object> list => list.Select( Resolve ).ToList(),
            _ => value,
        };
    }
}
