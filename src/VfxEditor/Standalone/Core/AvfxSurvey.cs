using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// What the game's own effects hold, block by block, to compare a made effect with. An effect can read and write back
    /// perfectly and still crash the game with a block or a value the game never uses where it is; those are what this
    /// finds. Works on the file's blocks (four letter name, size, contents), so it sees blocks the editor does not parse too.
    /// </summary>
    public sealed class AvfxSurvey {
        /// <summary>For each place ("Ptcl[Model]/TC1/TxN"): how many effects had it, how often it was seen, and its small values.</summary>
        public sealed class Place {
            public int Files { get; set; }
            public int Seen { get; set; }
            public int Within { get; set; } // how many of the parent blocks it is under had it
            public Dictionary<int, int> Values { get; set; } = [];
            public bool ManyValues { get; set; } // more than a list's worth: a number, not a choice
            public int Min { get; set; } = int.MaxValue;
            public int Max { get; set; } = int.MinValue;
            public int MinSize { get; set; } = int.MaxValue;
            public int MaxSize { get; set; }
        }

        /// <summary>How many times each place was a parent: the blocks of that place that held anything.</summary>
        public Dictionary<string, int> AsParent { get; set; } = [];

        public string Version { get; set; } = "";
        public int Files { get; set; }
        public Dictionary<string, Place> Places { get; set; } = [];

        // ===== The one made from this game install, kept beside the settings =====

        private static AvfxSurvey? game;
        private static System.Threading.Tasks.Task? building;

        private static string FilePath => Path.Combine( Dalamud.PluginInterface.ConfigDirectory.ToString(), "avfx-survey.json" );
        private static string GameVersion => $"1:{GameLocator.GameVersion( Dalamud.DataManager.GamePath )}";

        /// <summary>The survey of this game's effects, or null while it is still being made (about 20 seconds, once per game version).</summary>
        public static AvfxSurvey? Game { get { Start(); return game; } }

        public static void Start() {
            if( building != null || Dalamud.DataManager == null ) return;
            building = System.Threading.Tasks.Task.Run( () => {
                try { game = LoadOrMake(); }
                catch( Exception e ) { Dalamud.Error( $"avfx survey: {e.Message}" ); }
            } );
        }

        /// <summary>Waits for it (the command line).</summary>
        public static AvfxSurvey? WaitForGame() { Start(); building?.Wait(); return game; }

        private static AvfxSurvey LoadOrMake() {
            var version = GameVersion;
            try {
                if( File.Exists( FilePath ) && Load( FilePath ) is { } saved && saved.Version == version ) return saved;
            }
            catch( JsonException ) { }
            var survey = new AvfxSurvey { Version = version };
            foreach( var path in File.ReadAllLines( VfxEditor.Select.SelectDataUtils.CommonVfxPath ).Select( x => x.Trim() ).Where( x => x.EndsWith( ".avfx" ) ) ) {
                try { if( Dalamud.DataManager.GetFile( path )?.Data is { } data ) survey.Add( data ); }
                catch { }
            }
            try { survey.Save( FilePath ); }
            catch( IOException ) { }
            return survey;
        }
        private const int MostValues = 48;

        // ===== Reading blocks =====

        public sealed record Block( string Name, int Offset, int Size, List<Block>? Children, byte[] Data, int Start );

        private static bool NameChar( byte b ) => b is >= ( byte )'0' and <= ( byte )'9' or >= ( byte )'A' and <= ( byte )'Z' or >= ( byte )'a' and <= ( byte )'z';

        private static string? NameAt( byte[] data, int at ) {
            // Stored backwards and padded with zeros: "TxN" is 'N','x','T',0
            var chars = new List<char>();
            var ended = false;
            for( var i = 3; i >= 0; i-- ) {
                var b = data[at + i];
                if( b == 0 ) { if( chars.Count > 0 ) ended = true; continue; }
                if( ended || !NameChar( b ) ) return null;
                chars.Add( ( char )b );
            }
            return chars.Count == 0 ? null : new string( [.. chars] );
        }

        /// <summary>The blocks between start and end, if the bytes there are blocks and nothing else.</summary>
        private static List<Block>? ReadBlocks( byte[] data, int start, int end, int depth ) {
            var list = new List<Block>();
            var at = start;
            while( at < end ) {
                if( end - at < 8 ) return at == end ? list : null;
                var name = NameAt( data, at );
                if( name == null ) return null;
                var size = BitConverter.ToInt32( data, at + 4 );
                if( size < 0 || at + 8 + size > end ) return null;
                var contents = at + 8;
                var children = depth < 12 && size >= 8 ? ReadBlocks( data, contents, contents + size, depth + 1 ) : null;
                list.Add( new( name, at, size, children, data, contents ) );
                at = contents + size;
                at += ( 4 - size % 4 ) % 4; // padded to four bytes
                if( at > end ) at = end;
            }
            return list;
        }

        public static Block? Root( byte[] data ) {
            if( data.Length < 8 || NameAt( data, 0 ) != "AVFX" ) return null;
            var size = Math.Min( BitConverter.ToInt32( data, 4 ), data.Length - 8 );
            return new( "AVFX", 0, size, ReadBlocks( data, 8, 8 + size, 1 ) ?? [], data, 8 );
        }

        private static int? Small( Block b ) => b.Children == null && b.Size is >= 1 and <= 4
            ? b.Size switch { 1 => b.Data[b.Start], 2 => BitConverter.ToInt16( b.Data, b.Start ), _ => BitConverter.ToInt32( b.Data, b.Start ) }
            : null;

        /// <summary>The kind a node is, which decides what it may hold: a particle's type, an emitter's, a binder's, an effector's.</summary>
        private static readonly Dictionary<string, string> KindBlock = new() { ["Ptcl"] = "PrVT", ["Emit"] = "EVT", ["Bind"] = "BnVr", ["Efct"] = "EfVT" };

        private static string Label( Block b ) {
            if( b.Children != null && KindBlock.TryGetValue( b.Name, out var kind ) && b.Children.FirstOrDefault( c => c.Name == kind ) is { } k && Small( k ) is { } v ) return $"{b.Name}[{v}]";
            return b.Name;
        }

        /// <summary>Every place in an effect with its block and the block it is in: "AVFX/Ptcl[4]/TC1/TxN".</summary>
        public static IEnumerable<(string Place, string Parent, Block Block, Block Up)> Walk( Block root ) {
            var stack = new Stack<(string, Block)>();
            stack.Push( ("AVFX", root) );
            while( stack.Count > 0 ) {
                var (path, block) = stack.Pop();
                if( block.Children == null ) continue;
                foreach( var child in block.Children ) {
                    var place = $"{path}/{Label( child )}";
                    yield return (place, path, child, block);
                    // Curves: the keys are data, not more places
                    if( child.Name != "Keys" ) stack.Push( (place, child) );
                }
            }
        }

        // ===== The game's effects =====

        public void Add( byte[] data ) {
            if( Root( data ) is not { } root ) return;
            Files++;
            var inFile = new HashSet<string>();
            var walked = Walk( root ).ToList();
            foreach( var (place, _, block, _) in walked ) {
                if( !Places.TryGetValue( place, out var p ) ) Places[place] = p = new();
                p.Seen++;
                if( inFile.Add( place ) ) p.Files++;
                p.MinSize = Math.Min( p.MinSize, block.Size );
                p.MaxSize = Math.Max( p.MaxSize, block.Size );
                if( Small( block ) is { } value ) {
                    (p.Min, p.Max) = (Math.Min( p.Min, value ), Math.Max( p.Max, value ));
                    if( !p.ManyValues ) {
                        p.Values[value] = p.Values.GetValueOrDefault( value ) + 1;
                        if( p.Values.Count > MostValues ) { p.ManyValues = true; p.Values.Clear(); }
                    }
                }
            }
            // For each parent block: which places were under it
            foreach( var group in walked.GroupBy( w => w.Up ) ) {
                AsParent[group.First().Parent] = AsParent.GetValueOrDefault( group.First().Parent ) + 1;
                foreach( var place in group.Select( g => g.Place ).Distinct() ) Places[place].Within++;
            }
        }

        public void Save( string path ) => File.WriteAllText( path, JsonSerializer.Serialize( this ) );
        public static AvfxSurvey Load( string path ) => JsonSerializer.Deserialize<AvfxSurvey>( File.ReadAllText( path ) ) ?? new();

        // ===== A made effect =====

        public sealed record Finding( string Place, string Message );

        /// <summary>A choice among a few values, as opposed to a number.</summary>
        private static bool Choice( Place p ) => !p.ManyValues && p.Values.Count is > 0 and <= 16 && p.Seen >= 30;

        /// <summary>What in this effect the game's effects never have where it is.</summary>
        public List<Finding> Compare( byte[] data ) {
            var found = new List<Finding>();
            if( Root( data ) is not { } root ) { found.Add( new( "AVFX", "不是 AVFX 文件 / not an effect" ) ); return found; }
            var walked = Walk( root ).ToList();
            foreach( var group in walked.GroupBy( w => w.Place ) ) {
                var place = group.Key;
                // A curve's keys are its own business: any number of them is fine
                if( group.First().Block.Name is "KeyC" or "Keys" ) continue;
                if( !Places.TryGetValue( place, out var p ) ) {
                    // Only the topmost unknown place: what is under it is unknown too
                    var parent = group.First().Parent;
                    if( parent == "AVFX" || Places.ContainsKey( parent ) ) found.Add( new( place, "游戏自带的特效里从没有这个块 / no game effect has this block here" ) );
                    continue;
                }
                var values = group.Select( g => Small( g.Block ) ).OfType<int>().Distinct().ToList();
                if( values.Count > 0 && p.Min <= p.Max ) {
                    if( Choice( p ) && values.FirstOrDefault( v => !p.Values.ContainsKey( v ) ) is var unseen && values.Contains( unseen ) && !p.Values.ContainsKey( unseen ) )
                        found.Add( new( place, $"值 {unseen} 游戏里从没用过（用过：{string.Join( ", ", p.Values.Keys.Order() )}）/ value never used by the game" ) );
                    else if( !Choice( p ) && values.Max() > p.Max && p.Seen >= 30 )
                        found.Add( new( place, $"{values.Max()}，超过游戏里最大的 {p.Max} / more than the game ever uses" ) );
                }
                var sizes = group.Where( g => g.Block.Children == null ).Select( g => g.Block.Size ).ToList();
                if( sizes.Count > 0 && p.MaxSize <= 64 && sizes.Any( z => z < p.MinSize || z > p.MaxSize ) )
                    found.Add( new( place, $"大小 {sizes.First( z => z < p.MinSize || z > p.MaxSize )} 字节，游戏里是 {p.MinSize}–{p.MaxSize} / size not seen in the game" ) );
            }
            // Blocks the game always has under a parent this effect has
            var under = walked.GroupBy( w => w.Up ).Select( g => (g.First().Parent, Places: g.Select( x => x.Place ).ToHashSet()) ).ToList();
            var missing = new HashSet<string>();
            foreach( var (parent, places) in under ) {
                if( !AsParent.TryGetValue( parent, out var times ) || times < 20 ) continue;
                foreach( var (place, p) in Places )
                    if( p.Within == times && !places.Contains( place ) && place.LastIndexOf( '/' ) == parent.Length && place.StartsWith( parent ) ) missing.Add( place );
            }
            foreach( var place in missing ) found.Add( new( place, $"缺少：游戏里每次都有这个块（{AsParent[place[..place.LastIndexOf( '/' )]]} 次）/ missing: the game always has it" ) );
            return found;
        }
    }
}
