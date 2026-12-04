using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Reader and writer for Havok binary tag files (versions 3-5), as embedded in .sklb and .pap. Objects come back as
    /// dictionaries (member name → value; "__type__" holds the class name). Values: long (integers), byte, float,
    /// float[] (vectors / matrices), string, byte[] (compressed animation data), List&lt;object&gt; (arrays) and
    /// nested objects. References are resolved. Files that are read and written unchanged come out byte for byte the same.
    /// Format reference: dlunch/FFXIVTools and Physis src/havok (MIT, Copyright 2020 Inseok Lee), via the offline
    /// glamour previewer's havok_probe.py.
    /// </summary>
    public sealed class HavokTagFile {
        public sealed class HkObject : Dictionary<string, object> {
            public string Type => ( string )this["__type__"];
            public T Get<T>( string name ) => TryGetValue( name, out var v ) && v is T t ? t : default;
            public List<object> List( string name ) => Get<List<object>>( name ) ?? [];

            internal TypeEntry Entry;
            public bool[] Present { get; internal set; }

            /// <summary>Changes a member that will be written.</summary>
            public void Set( string name, object value ) {
                var index = Entry.Members.FindIndex( m => m.Name == name );
                if( index < 0 ) throw new ArgumentException( $"{Type} has no member {name}" );
                this[name] = value;
                Present[index] = true;
            }

            public HkObject Copy() {
                var copy = new HkObject { Entry = Entry, Present = [.. Present] };
                foreach( var (key, value) in this ) copy[key] = value is List<object> list ? new HkList( list, ( list as HkList )?.Encoding ?? 4 ) : value;
                return copy;
            }
        }

        /// <summary>An array, with how its integers are stored.</summary>
        public sealed class HkList( IEnumerable<object> items, long encoding = 4 ) : List<object>( items ) {
            public readonly long Encoding = encoding;
        }

        private sealed record Reference( long Index );
        internal sealed record Member( string Name, long Kind, long TupleSize, string ClassName );
        internal sealed record TypeEntry( string Name, List<Member> Members, long Version = 0, int Parent = 0, int Own = 0 );

        private readonly byte[] Data;
        private int Position;
        private readonly List<string> Strings = ["string", ""];
        private readonly List<TypeEntry> Types = [new( "object", [] )];
        private readonly List<HkObject> Remembered = [[]];
        private readonly List<HkObject> Objects = [];
        private readonly List<object> Order = []; // types and top-level objects as they come in the file
        private long Version;
        private string Sdk;
        private byte[] Predicate = [];

        /// <summary>Every object in the file.</summary>
        public IReadOnlyList<HkObject> All => Objects;

        private HavokTagFile( byte[] data ) => Data = data;

        /// <summary>Adds a copy of a top-level object, next to it.</summary>
        public HkObject Duplicate( HkObject original ) {
            var copy = original.Copy();
            var at = Order.FindIndex( o => ReferenceEquals( o, original ) );
            if( at < 0 ) throw new ArgumentException( "not a top-level object" );
            Order.Insert( at + 1, copy );
            Objects.Add( copy );
            return copy;
        }

        public void Remove( HkObject item ) {
            Order.RemoveAll( o => ReferenceEquals( o, item ) );
            Objects.RemoveAll( o => ReferenceEquals( o, item ) );
        }

        public static List<HkObject> Read( byte[] data ) => new HavokTagFile( data ).ReadAll();

        public static HavokTagFile Open( byte[] data ) {
            var file = new HavokTagFile( data );
            file.ReadAll();
            return file;
        }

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
            var version = Integer();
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
            return new TypeEntry( name, members, version, parent, count );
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
            var result = new HkObject { ["__type__"] = entry.Name, Entry = entry, Present = new bool[entry.Members.Count] };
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
                foreach( var o in objects ) present.CopyTo( o.Present, 0 );
                for( var i = 0; i < entry.Members.Count; i++ ) {
                    if( !present[i] ) continue;
                    var values = Array( entry.Members[i], count );
                    for( var j = 0; j < count; j++ ) objects[j][entry.Members[i].Name] = values[j];
                }
                return new HkList( objects );
            }
            var encoding = baseKind == 2 ? Integer() : 4; // bytes per integer
            var scalar = member with { Kind = baseKind };
            var result = new HkList( [], encoding );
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
            present.CopyTo( result.Present, 0 );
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
                    Version = Integer();
                    if( Version is < 3 or > 5 ) throw new NotSupportedException( $"Havok tag-file version {Version}" );
                    if( Version >= 4 ) Sdk = String();
                    if( Version >= 5 ) Predicate = Take( 6 ).ToArray();
                }
                else if( tag == 2 ) {
                    Types.Add( ObjectType() );
                    Order.Add( Types[^1] );
                }
                else if( tag == 4 ) {
                    Remembered.Add( Object() );
                    Order.Add( Remembered[^1] );
                }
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
            HkList list => new HkList( list.Select( Resolve ), list.Encoding ),
            List<object> list => list.Select( Resolve ).ToList(),
            _ => value,
        };

        // ===== Writing =====

        private MemoryStream Output;
        private Dictionary<string, int> Written;
        private Dictionary<HkObject, int> Indexes;

        public byte[] ToBytes() {
            Output = new MemoryStream();
            Written = new() { ["string"] = 0, [""] = 1 };
            Indexes = new( ReferenceEqualityComparer.Instance ) { [Remembered[0]] = 0 };
            var top = Order.OfType<HkObject>().ToList();
            for( var i = 0; i < top.Count; i++ ) Indexes[top[i]] = i + 1;
            Output.Write( Signature );
            WriteInteger( 1 );
            WriteInteger( Version );
            if( Version >= 4 ) WriteString( Sdk );
            Output.Write( Predicate );
            foreach( var item in Order ) {
                if( item is TypeEntry type ) WriteType( type );
                else {
                    WriteInteger( 4 );
                    WriteInteger( Types.IndexOf( ( ( HkObject )item ).Entry ) );
                    WriteObject( ( HkObject )item );
                }
            }
            WriteInteger( 7 );
            return Output.ToArray();
        }

        private void WriteInteger( long value ) {
            var rest = Math.Abs( value );
            var first = ( rest & 63 ) << 1 | ( value < 0 ? 1L : 0 );
            rest >>= 6;
            Output.WriteByte( ( byte )( first | ( rest > 0 ? 128L : 0 ) ) );
            while( rest > 0 ) {
                var part = rest & 127;
                rest >>= 7;
                Output.WriteByte( ( byte )( part | ( rest > 0 ? 128L : 0 ) ) );
            }
        }

        private void WriteString( string value ) {
            if( Written.TryGetValue( value ?? "", out var index ) && index > 0 ) { WriteInteger( -index ); return; }
            var bytes = Encoding.UTF8.GetBytes( value );
            WriteInteger( bytes.Length );
            Output.Write( bytes );
            Written[value] = Written.Count;
        }

        private void WriteBits( bool[] bits ) {
            var data = new byte[( bits.Length + 7 ) / 8];
            for( var i = 0; i < bits.Length; i++ ) if( bits[i] ) data[i / 8] |= ( byte )( 1 << ( i % 8 ) );
            Output.Write( data );
        }

        private void WriteType( TypeEntry type ) {
            WriteInteger( 2 );
            WriteString( type.Name );
            WriteInteger( type.Version );
            WriteInteger( type.Parent );
            WriteInteger( type.Own );
            foreach( var member in type.Members.Skip( type.Members.Count - type.Own ) ) {
                WriteString( member.Name );
                WriteInteger( member.Kind );
                if( ( member.Kind & 32 ) != 0 ) WriteInteger( member.TupleSize );
                if( ( member.Kind & 15 ) is 8 or 9 ) WriteString( member.ClassName );
            }
        }

        private void WriteObject( HkObject value ) {
            WriteBits( value.Present );
            for( var i = 0; i < value.Present.Length; i++ ) if( value.Present[i] ) WriteValue( value.Entry.Members[i], value[value.Entry.Members[i].Name] );
        }

        private void WriteArray( Member member, List<object> values, long encoding ) {
            var kind = member.Kind & 15;
            if( kind == 9 ) {
                var entry = FindType( member.ClassName );
                var objects = values.Cast<HkObject>().ToList();
                // Arrays of structures are stored member by member.
                var present = objects.Count > 0 ? [.. Enumerable.Range( 0, entry.Members.Count ).Select( i => objects.Any( o => o.Present[i] ) )] : new bool[entry.Members.Count];
                WriteBits( present );
                for( var i = 0; i < present.Length; i++ ) {
                    if( !present[i] ) continue;
                    var column = objects.Select( o => o[entry.Members[i].Name] ).ToList();
                    WriteArray( entry.Members[i], column, 4 );
                }
                return;
            }
            if( kind == 2 ) WriteInteger( encoding );
            foreach( var value in values ) WriteValue( member with { Kind = kind }, value );
        }

        private void WriteValue( Member member, object value ) {
            var kind = member.Kind;
            if( member.Name == "data" && kind == 17 ) {
                var bytes = ( byte[] )value;
                WriteInteger( bytes.Length );
                Output.Write( bytes );
                return;
            }
            if( ( kind & 16 ) != 0 ) {
                var list = ( List<object> )value;
                WriteInteger( list.Count );
                WriteArray( member, list, ( list as HkList )?.Encoding ?? 4 );
                return;
            }
            switch( kind ) {
                case 1: Output.WriteByte( Convert.ToByte( value ) ); break;
                case 2: WriteInteger( Convert.ToInt64( value ) ); break;
                case 3: Output.Write( BitConverter.GetBytes( Convert.ToSingle( value ) ) ); break;
                case 4 or 5 or 6 or 7: foreach( var f in ( float[] )value ) Output.Write( BitConverter.GetBytes( f ) ); break;
                case 8: WriteInteger( Indexes.TryGetValue( ( HkObject )value, out var index ) ? index : throw new InvalidDataException( "Reference to an object outside the file" ) ); break;
                case 9: WriteObject( ( HkObject )value ); break;
                case 10: WriteString( ( string )value ); break;
                default: throw new NotSupportedException( $"Havok value kind {kind}" );
            }
        }
    }
}
