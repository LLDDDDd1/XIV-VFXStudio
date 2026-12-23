using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Parsing;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Nodes on their way from one effect to another: a small effect of its own with the chosen nodes, all they use, and
    /// what starts them (the emitters above them, the timeline entries). Pasted, they are played as they were; textures,
    /// models and binders the other effect already has are shared. As text it goes through the system's clipboard, to
    /// another window of the program too.
    /// </summary>
    public sealed class NodeClip {
        private const string Mark = "XIV-VFXStudio nodes 1\n";
        private const int MostFiles = 48 << 20, MostBytes = 256 << 20;

        /// <summary>The effect they come from, to show.</summary>
        public string From { get; private set; } = "";
        /// <summary>How many nodes were chosen.</summary>
        public int Count => Roots.Count;
        private List<(int Kind, int Index)> Roots = [];
        private List<string> Names = [];
        private byte[] Effect = [];
        /// <summary>Textures that are not the game's own.</summary>
        private List<(string Path, byte[] Data)> Files = [];

        // ===== Kinds, in the order they are written =====

        private const int Schedulers = 7;

        private static List<List<AvfxNode>> Lists( AvfxFile file ) => [
            [.. file.Main.Models], [.. file.Main.Textures], [.. file.Main.Binders], [.. file.Main.Effectors], [.. file.Main.Particles], [.. file.Main.Emitters], [.. file.Main.Timelines], [.. file.Main.Schedulers],
        ];

        private static int KindOf( AvfxNode node ) => node switch {
            AvfxModel => 0, AvfxTexture => 1, AvfxBinder => 2, AvfxEffector => 3, AvfxParticle => 4, AvfxEmitter => 5, AvfxTimeline => 6, _ => Schedulers,
        };

        private static HashSet<AvfxNode> Closure( IEnumerable<AvfxNode> nodes ) {
            var found = new HashSet<AvfxNode>();
            var next = new Stack<AvfxNode>( nodes );
            while( next.TryPop( out var node ) ) if( node != null && found.Add( node ) ) foreach( var child in node.ChildNodes ) next.Push( child );
            return found;
        }

        // ===== What starts a node =====

        private static bool Plays( AvfxTimelineItem item, AvfxNode node ) => item.EmitterSelect.Selected == node || item.EffectorSelect.Selected == node;

        /// <summary>The emitters above a node and the timeline that plays the topmost, along the first way there is; null when nothing plays it.</summary>
        private static (List<AvfxEmitter> Emitters, AvfxNode Top, AvfxTimeline Timeline)? Above( AvfxFile file, AvfxNode node, HashSet<AvfxNode> seen = null ) {
            if( !( seen ??= [] ).Add( node ) ) return null;
            if( file.Main.Timelines.FirstOrDefault( t => t.Items.Any( i => Plays( i, node ) ) ) is { } timeline ) return ([], node, timeline);
            foreach( var emitter in file.Main.Emitters.Where( e => e.Particles.Any( i => i.ParticleSelect.Selected == node ) || e.Emitters.Any( i => i.EmitterSelect.Selected == node ) ) )
                if( Above( file, emitter, seen ) is { } way ) return ([emitter, .. way.Emitters], way.Top, way.Timeline);
            return null;
        }

        // ===== Taking =====

        /// <summary>The nodes with all they need. The effect itself is not touched.</summary>
        public static NodeClip Take( AvfxFile source, IEnumerable<AvfxNode> nodes, string from = "" ) {
            // A scheduler cannot be added to an effect: what it starts is meant
            var chosen = nodes.SelectMany( n => n is AvfxScheduler s ? s.Items.Select( i => ( AvfxNode )i.TimelineSelect.Selected ) : [n] ).Where( n => n != null ).Distinct().ToList();
            // What another chosen node brings along is no root of its own
            var roots = chosen.Where( n => !chosen.Any( o => o != n && o is not AvfxTimeline == n is not AvfxTimeline && Closure( [o] ).Contains( n ) && !Closure( [n] ).Contains( o ) ) && !( n is not AvfxTimeline && chosen.Any( o => o is AvfxTimeline && Closure( [o] ).Contains( n ) ) ) ).ToList();
            if( roots.Count == 0 ) return null;

            using var copyData = new MemoryStream( source.ToBytes() );
            using var copyReader = new BinaryReader( copyData );
            var copy = new AvfxFile( copyReader, false );
            try {
                var (there, here) = (Lists( source ), Lists( copy ));
                for( var kind = 0; kind < there.Count; kind++ ) foreach( var (node, same) in there[kind].Zip( here[kind] ) ) same.Renamed = node.Renamed;
                var wanted = roots.Select( n => here[KindOf( n )][there[KindOf( n )].IndexOf( n )] ).ToList();

                // Only what leads to them stays in the emitters and timelines above
                var inside = Closure( wanted );
                var above = new HashSet<AvfxNode>();
                foreach( var node in wanted.Where( n => n is AvfxParticle or AvfxEmitter or AvfxEffector ) ) if( Above( copy, node ) is { } way ) { above.UnionWith( way.Emitters ); above.Add( way.Timeline ); }
                bool Stays( AvfxNode node ) => node != null && ( inside.Contains( node ) || above.Contains( node ) );
                foreach( var emitter in copy.Main.Emitters.Where( e => above.Contains( e ) && !inside.Contains( e ) ) ) {
                    Trim( emitter.Particles, i => Stays( i.ParticleSelect.Selected ), i => [i.ParticleSelect] );
                    Trim( emitter.Emitters, i => Stays( i.EmitterSelect.Selected ), i => [i.EmitterSelect] );
                }
                foreach( var timeline in copy.Main.Timelines.Where( t => above.Contains( t ) && !inside.Contains( t ) ) ) {
                    Trim( timeline.Items, i => Stays( i.EmitterSelect.Selected ) || Stays( i.EffectorSelect.Selected ), i => [i.BinderSelect, i.EmitterSelect, i.EffectorSelect] );
                    foreach( var item in timeline.Items ) if( !Stays( item.EmitterSelect.Selected ) ) item.EmitterSelect.Select( null );
                }
                var kept = Closure( wanted.Concat( above ) );
                foreach( var scheduler in copy.Main.Schedulers ) {
                    Trim( scheduler.Items, i => i.TimelineSelect.Selected is { } t && kept.Contains( t ), i => [i.TimelineSelect] );
                    Trim( scheduler.Triggers, _ => false, i => [i.TimelineSelect] );
                }
                Keep( copy.NodeGroupSet.Models, kept );
                Keep( copy.NodeGroupSet.Textures, kept );
                Keep( copy.NodeGroupSet.Binders, kept );
                Keep( copy.NodeGroupSet.Effectors, kept );
                Keep( copy.NodeGroupSet.Particles, kept );
                Keep( copy.NodeGroupSet.Emitters, kept );
                Keep( copy.NodeGroupSet.Timelines, kept );

                var clip = new NodeClip { From = from, Effect = copy.ToBytes(), Roots = [.. wanted.Select( n => (KindOf( n ), n.GetIdx()) )], Names = [.. Lists( copy ).SelectMany( l => l ).Select( n => n.Renamed ?? "" )] };
                var size = 0;
                foreach( var path in copy.Main.Textures.Select( t => t.PathTrimmed ).Where( p => p.Length > 0 ).Distinct( StringComparer.OrdinalIgnoreCase ) ) {
                    if( LocalOf( path ) is not { } local ) continue;
                    var data = File.ReadAllBytes( local );
                    if( ( size += data.Length ) > MostFiles ) break;
                    clip.Files.Add( (path, data) );
                }
                return clip;
            }
            finally { copy.Dispose(); }
        }

        private static void Trim<T>( List<T> items, Func<T, bool> stays, Func<T, AvfxNodeSelect[]> selects ) {
            foreach( var item in items.Where( i => !stays( i ) ).ToList() ) {
                foreach( var select in selects( item ) ) select?.Disable();
                items.Remove( item );
            }
        }

        private static void Keep<T>( NodeGroup<T> group, HashSet<AvfxNode> kept ) where T : AvfxNode {
            group.Items.RemoveAll( n => !kept.Contains( n ) );
            group.UpdateIdx();
            group.TriggerOnChange();
        }

        /// <summary>The file on disk a texture is replaced with, when it is.</summary>
        private static string LocalOf( string path ) {
            if( Plugin.TextureManager?.GetReplacePath( path, out var local ) == true && File.Exists( local ) ) return local;
            return Plugin.PenumbraIpc?.PenumbraFileExists( path, out var other ) == true && Path.IsPathRooted( other ) && File.Exists( other ) ? other : null;
        }

        // ===== As text =====

        public string ToText() {
            using var stream = new MemoryStream();
            using( var zip = new BrotliStream( stream, CompressionLevel.Fastest, true ) )
            using( var writer = new BinaryWriter( zip, Encoding.UTF8 ) ) {
                writer.Write( From );
                writer.Write( Roots.Count );
                foreach( var (kind, index) in Roots ) { writer.Write( kind ); writer.Write( index ); }
                writer.Write( Names.Count );
                foreach( var name in Names ) writer.Write( name );
                writer.Write( Effect.Length );
                writer.Write( Effect );
                writer.Write( Files.Count );
                foreach( var (path, data) in Files ) { writer.Write( path ); writer.Write( data.Length ); writer.Write( data ); }
            }
            return Mark + Convert.ToBase64String( stream.GetBuffer(), 0, ( int )stream.Length );
        }

        public static bool IsClip( string text ) => text?.StartsWith( Mark.TrimEnd(), StringComparison.Ordinal ) == true;

        /// <summary>Null when the text is something else, or damaged.</summary>
        public static NodeClip FromText( string text ) {
            if( !IsClip( text ) ) return null;
            try {
                using var packed = new MemoryStream( Convert.FromBase64String( text[Mark.TrimEnd().Length..].Trim() ) );
                using var zip = new BrotliStream( packed, CompressionMode.Decompress );
                using var reader = new BinaryReader( zip, Encoding.UTF8 );
                var left = MostBytes;
                int Number( int most ) => reader.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException();
                byte[] Bytes() {
                    var size = Number( left );
                    left -= size;
                    var data = reader.ReadBytes( size );
                    return data.Length == size ? data : throw new InvalidDataException();
                }
                var clip = new NodeClip { From = reader.ReadString() };
                for( var n = Number( 10000 ); n > 0; n-- ) clip.Roots.Add( (Number( Schedulers - 1 ), Number( 10000 )) );
                for( var n = Number( 100000 ); n > 0; n-- ) clip.Names.Add( reader.ReadString() );
                clip.Effect = Bytes();
                for( var n = Number( 10000 ); n > 0; n-- ) clip.Files.Add( (reader.ReadString(), Bytes()) );
                return clip.Roots.Count > 0 ? clip : null;
            }
            catch( Exception e ) when( e is IOException or FormatException or InvalidDataException or ArgumentException ) { return null; }
        }

        // ===== Pasting =====

        /// <param name="Nodes">The chosen nodes, where they are now.</param>
        /// <param name="Brought">New textures, models and binders.</param>
        /// <param name="Shared">Those that were there already.</param>
        /// <param name="Renamed">Textures given another path, as another picture had theirs.</param>
        /// <param name="Loose">Chosen nodes nothing plays.</param>
        public sealed record Pasted( List<AvfxNode> Nodes, List<AvfxNode> Added, int Brought, int Shared, int Renamed, int Loose );

        /// <summary>Puts the nodes into an effect, as one undo step.</summary>
        /// <param name="onto">Goes under this node; beside it, when it is one of the same kind. Without it, they are played as in the effect they come from.</param>
        public Pasted Paste( AvfxFile target, AvfxNode onto = null ) {
            using var data = new MemoryStream( Effect );
            using var reader = new BinaryReader( data );
            var clip = new AvfxFile( reader, false );
            try {
                Pasted made = null;
                foreach( var (node, name) in Lists( clip ).SelectMany( l => l ).Zip( Names ) ) node.Renamed = name;
                target.Command.ExecuteAutomation( () => made = Paste( target, clip, onto ) );
                return made;
            }
            finally { clip.Dispose(); }
        }

        private Pasted Paste( AvfxFile target, AvfxFile clip, AvfxNode onto ) {
            void Do( ICommand command ) => target.Command.AddAndExecute( command );
            var (from, there) = (Lists( clip ), Lists( target ));
            var roots = Roots.Select( r => r.Kind < Schedulers && r.Index < from[r.Kind].Count ? from[r.Kind][r.Index] : throw new InvalidDataException( "复制的内容不完整¦What was copied is incomplete" ) ).ToList();

            // Where each goes: under the node it is pasted on, or as it was played
            var parents = new Dictionary<AvfxNode, AvfxNode>();
            var ways = new Dictionary<AvfxNode, (List<AvfxEmitter> Emitters, AvfxNode Top, AvfxTimeline Timeline)>();
            var timeline = target.Main.Schedulers.SelectMany( s => s.Items ).Select( i => i.TimelineSelect.Selected ).FirstOrDefault( t => t != null ) ?? target.Main.Timelines.FirstOrDefault();
            foreach( var root in roots ) {
                if( ParentFor( target, onto, root ) is { } parent ) parents[root] = parent;
                else if( root is AvfxTimeline ) { if( target.Main.Schedulers.FirstOrDefault() is { } scheduler ) parents[root] = scheduler; }
                else if( root is AvfxParticle or AvfxEmitter or AvfxEffector && Above( clip, root ) is { } way ) ways[root] = way;
            }

            // What comes along, and what is there already
            var timelines = timeline == null ? ways.Values.Select( w => w.Timeline ).Distinct().ToList() : [];
            var items = timeline == null ? [] : ways.Values.GroupBy( w => (w.Top, w.Timeline) ).SelectMany( g => g.Key.Timeline.Items.Where( i => Plays( i, g.Key.Top ) ) ).Distinct().ToList();
            var bring = Closure( roots.Concat( ways.Values.SelectMany( w => w.Emitters ) ).Concat( timelines ).Concat( items.SelectMany( i => new AvfxNode[] { i.BinderSelect.Selected, i.EmitterSelect.Selected, i.EffectorSelect.Selected } ) ) );
            var renamed = BringFiles( bring.OfType<AvfxTexture>() );
            var same = new Dictionary<AvfxNode, AvfxNode>();
            var known = new Dictionary<(int, string), AvfxNode>();
            foreach( var kind in new[] { 0, 1, 2 } ) foreach( var node in there[kind] ) known.TryAdd( (kind, Same( node )), node );
            foreach( var node in bring.Where( n => KindOf( n ) <= 2 ) ) if( known.TryGetValue( (KindOf( node ), Same( node )), out var have ) ) same[node] = have;

            // Their numbers in the effect they go into
            var added = from.Take( Schedulers ).Select( ( list, kind ) => list.Where( n => bring.Contains( n ) && !same.ContainsKey( n ) ).ToList() ).ToList();
            for( var kind = 0; kind < Schedulers; kind++ ) for( var i = 0; i < added[kind].Count; i++ ) added[kind][i].SetIdx( there[kind].Count + i );
            foreach( var (node, have) in same ) node.SetIdx( have.GetIdx() );
            if( Math.Max( there[0].Count + added[0].Count, there[1].Count + added[1].Count ) > 255 ) throw new InvalidOperationException( "贴图或模型超过 255 个，特效里放不下¦An effect cannot hold more than 255 textures or models" );
            foreach( var node in from.SelectMany( l => l ) ) foreach( var select in node.Selectors ) select.UpdateLiteral();

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter( stream );
            var all = added.SelectMany( l => l ).ToList();
            foreach( var node in all ) node.Write( writer );
            if( all.Count > 0 ) {
                stream.Position = 0;
                target.Import( new BinaryReader( stream ), ( int )stream.Length, false, [.. all.Select( n => n.Renamed ?? "" )] );
            }
            var now = Lists( target );
            AvfxNode Of( AvfxNode node ) => same.TryGetValue( node, out var have ) ? have : now[KindOf( node )][node.GetIdx()];

            // Played again
            foreach( var item in items ) {
                var entry = AvfxTimelineItem.FromBytes( timeline, item.ToBytes(), true );
                if( entry.ClipIdx.IsAssigned() ) entry.ClipIdx.Value = -1; // a clip of the other timeline
                Do( EffectBatch.AddItem( timeline, entry ) );
            }
            foreach( var made in timelines ) Start( Of( made ), made );
            foreach( var (root, parent) in parents ) {
                var node = Of( root );
                if( root is AvfxTimeline ) { Start( node, root, parent as AvfxScheduler ); continue; }
                if( parent is AvfxEmitter emitter && root is AvfxParticle or AvfxEmitter && ItemOf( clip, root ) is { } was ) {
                    using var bytes = new MemoryStream();
                    was.Write( new BinaryWriter( bytes ) );
                    bytes.Position = 0;
                    var particles = root is AvfxParticle;
                    var item = new AvfxEmitterItem( particles, emitter, true, ( int )bytes.Length, new BinaryReader( bytes ) );
                    if( particles ) item.ParticleSelect.Initialize(); else item.EmitterSelect.Initialize();
                    var split = particles ? emitter.ParticleSplit : emitter.EmitterSplit;
                    Do( new ListAddCommand<AvfxEmitterItem>( particles ? emitter.Particles : emitter.Emitters, item, ( i, add ) => { if( add ) split.Enable( i ); else split.Disable( i ); split.UpdateIdx(); } ) );
                    continue;
                }
                var slots = new EffectLinks( target ).Slots( parent ).Where( s => s.Accepts( node ) ).ToList();
                if( slots.Any( s => s.Links.Any( l => l.To == node ) ) ) continue;
                ( slots.FirstOrDefault( s => s.Links.Count == 0 ) ?? slots.First() ).Connect( node );
            }
            void Start( AvfxNode made, AvfxNode was, AvfxScheduler scheduler = null ) {
                if( ( scheduler ?? target.Main.Schedulers.FirstOrDefault() ) is not { } starts ) return;
                new EffectLinks( target ).Slots( starts ).First( s => s.Accepts( made ) ).Connect( made );
                if( clip.Main.Schedulers.SelectMany( s => s.Items ).FirstOrDefault( i => i.TimelineSelect.Selected == was ) is not { } item ) return;
                Do( new ParsedSimpleCommand<int>( starts.Items[^1].StartTime.Parsed, item.StartTime.Value ) );
                Do( new ParsedSimpleCommand<bool?>( starts.Items[^1].Enabled.Parsed, item.Enabled.Value ) );
            }

            return new( [.. roots.Select( Of ).Distinct()], [.. all.Select( Of )], added.Take( 3 ).Sum( l => l.Count ), same.Count, renamed,
                roots.Count( r => r is AvfxParticle or AvfxEmitter or AvfxEffector or AvfxTimeline && !parents.ContainsKey( r ) && !ways.ContainsKey( r ) ) );
        }

        /// <summary>The node something pasted on another goes under; null when it goes nowhere near it.</summary>
        private static AvfxNode ParentFor( AvfxFile target, AvfxNode onto, AvfxNode root ) {
            if( onto == null ) return null;
            var links = new EffectLinks( target );
            if( links.Slots( onto ).Any( s => s.Accepts( root ) ) && !( onto is AvfxEmitter && root is AvfxEmitter ) ) return onto;
            if( onto.GetType() != root.GetType() || KindOf( root ) <= 2 ) return null;
            // Beside one of its own kind: under whatever has that one
            return EffectBatch.All( target ).FirstOrDefault( n => links.Slots( n ).Any( s => s.Accepts( root ) && s.Links.Any( l => l.To == onto ) ) );
        }

        private static AvfxEmitterItem ItemOf( AvfxFile clip, AvfxNode root ) => clip.Main.Emitters.SelectMany( e => e.Particles.Concat( e.Emitters ) )
            .FirstOrDefault( i => root is AvfxParticle ? i.ParticleSelect?.Selected == root : i.EmitterSelect?.Selected == root );

        /// <summary>What makes two textures, models or binders the same one.</summary>
        private static string Same( AvfxNode node ) {
            if( node is AvfxTexture texture ) return texture.PathTrimmed.ToLowerInvariant();
            using var stream = new MemoryStream();
            node.Write( new BinaryWriter( stream ) );
            return Convert.ToHexString( System.Security.Cryptography.SHA256.HashData( stream.ToArray() ) );
        }

        /// <summary>
        /// Textures of the other project's own: added to this one. When this one has another picture at that path (its own, or
        /// the game's), the new one gets a path of its own instead of changing it.
        /// </summary>
        private int BringFiles( IEnumerable<AvfxTexture> textures ) {
            var renamed = 0;
            foreach( var group in textures.GroupBy( t => t.PathTrimmed, StringComparer.OrdinalIgnoreCase ) ) {
                if( Plugin.TextureManager == null || Files.Find( f => f.Path.Equals( group.Key, StringComparison.OrdinalIgnoreCase ) ) is not { Data: { } data } ) continue;
                bool Has( string path ) => LocalOf( path ) is { } local && File.ReadAllBytes( local ).AsSpan().SequenceEqual( data );
                bool Free( string path ) => LocalOf( path ) == null && !Dalamud.GameFileExists( path );
                var path = group.Key;
                var dot = path.LastIndexOf( '.' );
                if( dot < 0 || path[dot..].ToLowerInvariant() is not (".atex" or ".tex") ) continue;
                for( var i = 2; !Has( path ) && !Free( path ); i++ ) path = $"{group.Key[..dot]}_{i}{group.Key[dot..]}";
                if( !Has( path ) ) {
                    var temp = Path.Combine( Path.GetTempPath(), $"vfxstudio-{Guid.NewGuid():N}{path[path.LastIndexOf( '.' )..]}" );
                    try {
                        File.WriteAllBytes( temp, data );
                        Plugin.TextureManager.ReplaceTexture( temp, path );
                    }
                    finally { File.Delete( temp ); }
                }
                if( path == group.Key ) continue;
                renamed++;
                foreach( var texture in group ) texture.Path.Value = texture.Path.Value.Replace( texture.PathTrimmed, path );
            }
            return renamed;
        }

        /// <summary>"3 particles, 1 emitter": the chosen nodes, to show.</summary>
        public string Summary() => string.Join( "¦", new[] { 0, 1 }.Select( language => string.Join( language == 0 ? "、" : ", ", Roots.GroupBy( r => r.Kind ).OrderByDescending( g => g.Key ).Select( g => {
            var (zh, en) = g.Key switch { 0 => ("个模型", "model"), 1 => ("张贴图", "texture"), 2 => ("个绑定点", "binder"), 3 => ("个效果器", "effector"), 4 => ("个粒子", "particle"), 5 => ("个发射器", "emitter"), _ => ("条时间轴", "timeline") };
            return language == 0 ? $"{g.Count()} {zh}" : $"{g.Count()} {en}{( g.Count() == 1 ? "" : "s" )}";
        } ) ) ) );
    }
}
