using Dalamud.Interface;
using HelixToolkit.Maths;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Parsing;
using VfxEditor.UldFormat;
using VfxEditor.UldFormat.Component;
using VfxEditor.UldFormat.Component.Node;
using VfxEditor.UldFormat.PartList;
using VfxEditor.UldFormat.Texture;
using VfxEditor.UldFormat.Timeline;
using VfxEditor.UldFormat.Timeline.Frames;
using VfxEditor.UldFormat.Widget;
using VfxEditor.Utils;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A game interface's layout without tabs: textures, part lists with their parts, components and widgets with their nodes
    /// one under another as they are on the screen, and timelines with their animations.
    /// </summary>
    public static unsafe class UldPage {
        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Dim = new( 0.6f, 0.61f, 0.64f, 1 );
        private static readonly ConditionalWeakTable<UldFile, FlatList> Lists = [];

        public static FlatList ListOf( UldFile file ) => Lists.GetValue( file, _ => new( "uld" ) );

        // Kinds, for the headings and the filters
        private const string TextureKind = "贴图¦Texture", PartListKind = "部件列表¦Part list", PartKind = "部件¦Part", ComponentKind = "组件¦Component", NodeKind = "节点¦Node",
            TimelineKind = "时间轴¦Timeline", AnimationKind = "动画¦Animation", LabelKind = "标签¦Label", WidgetKind = "控件¦Widget", FileKind = "文件¦File";

        // ===== Names =====

        private static string Named( UldWorkspaceItem item, string chinese, string english ) => item.Renamed.Length > 0 ? item.Renamed : $"{chinese} {item.Id.Value}¦{english} {item.Id.Value}";
        private static string TypeName<T>( T type ) where T : struct, Enum => !Enum.IsDefined( type ) ? $"{Gui.T( "类型¦Type" )} {Convert.ToInt32( type )}" : Gui.Choice( type ) ?? type.ToString().Replace( '_', ' ' );

        private static string NameOf( UldTexture texture ) => Named( texture, "贴图", "Texture" );
        private static string NameOf( UldPartList list ) => Named( list, "部件列表", "Part list" );
        private static string NameOf( UldComponent component ) => Named( component, TypeName( component.Type.Value ), TypeName( component.Type.Value ) );
        private static string NameOf( UldTimeline timeline ) => Named( timeline, "时间轴", "Timeline" );
        private static string NameOf( UldWidget widget ) => Named( widget, "控件", "Widget" );
        private static string NameOf( UldNode node, UldComponent used ) {
            var type = !node.IsComponentNode ? TypeName( node.Type.Value ) : used != null ? TypeName( used.Type.Value ) : Gui.T( ComponentKind );
            return Named( node, type, type );
        }

        /// <summary>What a group changes; for one of labels the usage says nothing.</summary>
        private static string NameOf( UldKeyGroup group ) => group.Type.Value == KeyGroupType.Label ? TypeName( group.Type.Value ) : TypeName( group.Usage.Value );

        private static string FileOf( UldTexture texture ) => texture == null ? "" : texture.IconId.Value > 0 ? $"{Gui.T( "图标¦Icon" )} {texture.IconId.Value}" : Path.GetFileName( texture.Path.Value.TrimEnd( '\0' ) );

        // ===== The rows =====

        private static FlatRow Heading( UldFile file, string kind, int count ) => new() { Item = (file, kind), Name = kind, About = $"{count}", StartsClosed = count > 40 };

        public static List<FlatRow> Rows( UldFile file ) {
            var rows = new List<FlatRow>();
            var list = ListOf( file );

            rows.Add( Heading( file, TextureKind, file.Textures.Count ) );
            var textures = new Dictionary<int, UldTexture>();
            foreach( var (item, i) in file.Textures.WithIndex() ) {
                textures.TryAdd( ( int )item.Id.Value, item );
                rows.Add( new() {
                    Item = item, Depth = 1, Kind = TextureKind, Name = NameOf( item ), About = FileOf( item ), Words = $"{item.GetDefaultText()} {item.Path.Value}", Draw = item.Draw,
                    Delete = () => Remove( file.Textures, item ), Duplicate = () => Copy( file, item ), List = file.Textures, Index = i, Move = ( from, to ) => Move( file.Textures, from, to )
                } );
            }

            rows.Add( Heading( file, PartListKind, file.Parts.Count ) );
            foreach( var (item, i) in file.Parts.WithIndex() ) {
                rows.Add( new() {
                    Item = item, Depth = 1, Kind = PartListKind, Name = NameOf( item ), About = Gui.T( $"{item.Parts.Count} 个部件¦{item.Parts.Count} parts" ), Words = item.GetDefaultText(), StartsClosed = true,
                    Draw = () => DrawPartList( file, item ), Delete = () => Remove( file.Parts, item ), Duplicate = () => Copy( file, item ), List = file.Parts, Index = i, Move = ( from, to ) => Move( file.Parts, from, to )
                } );
                // Nodes ask for a part by its place in the list, so these are not dragged and a copy goes to the end
                foreach( var (part, place) in item.Parts.WithIndex() ) rows.Add( new() {
                    Item = part, Depth = 2, Kind = PartKind, Name = $"部件 {place}¦Part {place}", About = $"{part.Size.Value.X}×{part.Size.Value.Y}  {FileOf( textures.GetValueOrDefault( part.TextureId.Value ) )}",
                    Draw = part.Draw, Delete = () => Remove( item.Parts, part ), Duplicate = () => Copy( file, item, part )
                } );
            }

            var components = new Dictionary<int, UldComponent>();
            foreach( var item in file.Components ) components.TryAdd( ( int )item.Id.Value, item );
            rows.Add( Heading( file, ComponentKind, file.Components.Count ) );
            foreach( var item in file.Components ) {
                rows.Add( new() {
                    Item = item, Depth = 1, Kind = ComponentKind, Name = NameOf( item ), About = Gui.T( $"{item.Nodes.Count} 个节点¦{item.Nodes.Count} nodes" ), Words = $"{item.GetDefaultText()} {item.Type.Value} {Gui.T( ComponentKind )} {item.Id.Value}", StartsClosed = true,
                    Draw = () => DrawComponent( item ), Delete = () => Remove( file.Components, item ), Duplicate = () => Copy( file, item )
                } );
                AddNodes( rows, file, list, item, item.Nodes, components );
            }

            rows.Add( Heading( file, TimelineKind, file.Timelines.Count ) );
            foreach( var item in file.Timelines ) {
                rows.Add( new() {
                    Item = item, Depth = 1, Kind = TimelineKind, Name = NameOf( item ), About = Gui.T( $"{item.Frames1.Count} 段动画，{item.Frames2.Count} 组标签¦{item.Frames1.Count} animations, {item.Frames2.Count} labels" ),
                    Words = item.GetDefaultText(), StartsClosed = true, Draw = () => DrawTimeline( file, item ), Delete = () => Remove( file.Timelines, item ), Duplicate = () => Copy( file, item )
                } );
                foreach( var (frames, kind, words) in new[] { (item.Frames1, AnimationKind, "Frames 1"), (item.Frames2, LabelKind, "Frames 2") } ) foreach( var (frame, i) in frames.WithIndex() ) rows.Add( new() {
                    Item = frame, Depth = 2, Kind = kind, Name = $"{Gui.T( kind )} {i}", About = $"{frame.StartFrame.Value}–{frame.EndFrame.Value}  {string.Join( " ", frame.KeyGroups.Select( NameOf ).Distinct() )}", Words = words,
                    Draw = () => DrawFrame( frame ), Delete = () => Remove( frames, frame ), Duplicate = () => Insert( file, frames, frame, Again( frame.Write, r => new UldFrame( r ) ) ),
                    List = frames, Index = i, Move = ( from, to ) => Move( frames, from, to )
                } );
            }

            rows.Add( Heading( file, WidgetKind, file.Widgets.Count ) );
            foreach( var item in file.Widgets ) {
                rows.Add( new() {
                    Item = item, Depth = 1, Kind = WidgetKind, Name = NameOf( item ), About = Gui.T( $"{item.Nodes.Count} 个节点¦{item.Nodes.Count} nodes" ), Words = item.GetDefaultText(),
                    Draw = () => DrawWidget( item ), Delete = () => Remove( file.Widgets, item ), Duplicate = () => Copy( file, item )
                } );
                AddNodes( rows, file, list, item, item.Nodes, components );
            }

            rows.Add( new() { Item = file, Kind = FileKind, Name = FileKind, About = Gui.T( "没弄清的值¦values nobody knows" ), Draw = () => DrawFile( file ) } );
            return rows;
        }

        // ===== Nodes, one in another =====
        // In every file of the game the nodes in a node are its "child" and what follows through "next sibling", the last of the
        // list first. A list that is so is kept so when nodes are added, moved or taken out; "previous sibling" is often wrong there.

        private static void AddNodes( List<FlatRow> rows, UldFile file, FlatList list, UldWorkspaceItem owner, List<UldNode> nodes, Dictionary<int, UldComponent> components ) {
            var first = new Dictionary<int, UldNode>();
            foreach( var node in nodes ) first.TryAdd( ( int )node.Id.Value, node );
            var inside = new Dictionary<UldNode, List<UldNode>>();
            var tops = new List<UldNode>();
            foreach( var node in nodes ) {
                if( node.ParentId.Value != 0 && first.TryGetValue( node.ParentId.Value, out var parent ) && parent != node ) {
                    if( !inside.TryGetValue( parent, out var kids ) ) inside[parent] = kids = [];
                    kids.Add( node );
                }
                else tops.Add( node );
            }
            var places = new Dictionary<UldNode, int>();
            foreach( var (node, i) in nodes.WithIndex() ) places.TryAdd( node, i );
            var done = new HashSet<UldNode>();
            var linked = new HashSet<UldNode>();

            void Add( UldNode top, bool loose ) {
                var open = new Stack<(UldNode Node, UldNode Parent, int Depth)>();
                open.Push( (top, null, 2) );
                while( open.TryPop( out var at ) ) {
                    var (node, parent, depth) = at;
                    if( !done.Add( node ) ) continue;
                    var kids = inside.GetValueOrDefault( node );
                    var next = node.ChildNodeId.Value;
                    for( var steps = 0; next != 0 && steps < nodes.Count && first.TryGetValue( next, out var kid ) && kid.ParentId.Value == node.Id.Value; steps++, next = kid.NextSiblingId.Value ) linked.Add( kid );
                    var wrong = loose || parent == null && ( node.ParentId.Value != 0 || node != tops[0] ) || parent != null && !linked.Contains( node );
                    var used = node.IsComponentNode ? components.GetValueOrDefault( node.ComponentTypeId.Value ) : null;
                    var about = $"{node.Size.Value.X}×{node.Size.Value.Y}";
                    if( node.IsComponentNode ) about += $"  {( used == null ? $"{Gui.T( "没有组件¦no component" )} {node.ComponentTypeId.Value}" : Gui.T( NameOf( used ) ) )}";
                    var count = kids?.Count ?? 0;
                    rows.Add( new() {
                        Item = node, Depth = depth, Kind = NodeKind, Name = NameOf( node, used ), About = wrong ? $"{Gui.T( "没接上¦not linked" )}  {about}" : about, Words = $"{node.GetDefaultText()} {Gui.T( NodeKind )} {node.Id.Value} {( used == null ? "" : used.GetText() )}", Color = wrong || node.IsComponentNode && used == null ? Gui.AeAmber : null,
                        Draw = () => DrawNode( file, node, nodes, wrong ), Delete = () => Delete( nodes, [node] ), Duplicate = tops.Count > 0 && node == tops[0] ? null : () => Copy( file, owner, nodes, node ), // everything is in the first
                        Menu = count == 0 ? null : () => { if( Gui.MenuItem( "连同里面的节点一起删除¦Delete with the nodes in it" ) ) list.Later( () => Delete( nodes, Within( nodes, node ) ) ); },
                        List = ( object )parent ?? nodes, Index = places[node], Move = ( from, to ) => MoveNode( nodes, from, to )
                    } );
                    for( var i = count - 1; i >= 0; i-- ) open.Push( (kids[i], node, depth + 1) );
                }
            }
            foreach( var top in tops ) Add( top, false );
            // Those left are in one another in a circle
            foreach( var node in nodes ) if( !done.Contains( node ) ) Add( node, true );
        }

        /// <summary>A node and all that are in it.</summary>
        public static List<UldNode> Within( List<UldNode> nodes, UldNode node ) {
            var found = new List<UldNode> { node };
            for( var i = 0; i < found.Count; i++ ) found.AddRange( nodes.Where( n => n.ParentId.Value == found[i].Id.Value && !found.Contains( n ) ) );
            return found;
        }

        private static List<UldNode> In( List<UldNode> nodes, UldNode parent ) => [.. nodes.Where( n => n.ParentId.Value == parent.Id.Value ).Reverse()];

        /// <summary>The nodes in a node as they follow each other, or null when the links are not as the game's.</summary>
        private static List<UldNode> Chain( List<UldNode> nodes, UldNode parent ) {
            if( parent == null || nodes.Select( n => n.Id.Value ).Distinct().Count() != nodes.Count ) return null;
            var kids = In( nodes, parent );
            var at = parent.ChildNodeId.Value;
            foreach( var kid in kids ) {
                if( at != kid.Id.Value ) return null;
                at = kid.NextSiblingId.Value;
            }
            return at == 0 ? kids : null;
        }

        private static void Set( List<ICommand> steps, ParsedInt value, int to ) { if( value.Value != to ) steps.Add( new ParsedSimpleCommand<int>( value, to ) ); }

        private static void Relink( List<ICommand> steps, List<UldNode> nodes, UldNode parent, List<UldNode> before ) {
            var kids = In( nodes, parent );
            Set( steps, parent.ChildNodeId, kids.Count == 0 ? 0 : ( int )kids[0].Id.Value );
            for( var i = 0; i < kids.Count; i++ ) {
                Set( steps, kids[i].NextSiblingId, i + 1 < kids.Count ? ( int )kids[i + 1].Id.Value : 0 );
                var was = before.IndexOf( kids[i] );
                var (ahead, wasAhead) = (i > 0 ? kids[i - 1] : null, was > 0 ? before[was - 1] : null);
                if( was < 0 || ahead != wasAhead ) Set( steps, kids[i].PrevSiblingId, ahead == null ? 0 : ( int )ahead.Id.Value );
            }
        }

        /// <summary>Changes the list, and the links between the nodes of <paramref name="parents"/> with it, as one step.</summary>
        private static void Change( List<UldNode> nodes, IEnumerable<UldNode> parents, Func<IEnumerable<ICommand>> change ) {
            var chains = parents.Where( p => p != null ).Distinct().Select( p => (Parent: p, Chain: Chain( nodes, p )) ).Where( p => p.Chain != null ).ToList();
            var steps = change().ToList();
            foreach( var (parent, chain) in chains ) if( nodes.Contains( parent ) ) Relink( steps, nodes, parent, chain );
            CommandManager.Add( new CompoundCommand( steps ) );
        }

        private static UldNode ParentOf( List<UldNode> nodes, UldNode node ) => node.ParentId.Value == 0 ? null : nodes.Find( n => n != node && n.Id.Value == node.ParentId.Value );

        public static void MoveNode( List<UldNode> nodes, int from, int to ) => Change( nodes, [ParentOf( nodes, nodes[from] )], () => [new ListMoveCommand<UldNode>( nodes, nodes[from], nodes[to] )] );

        public static void Delete( List<UldNode> nodes, List<UldNode> gone ) => Change( nodes, gone.Select( n => ParentOf( nodes, n ) ), () => gone.Select( n => ( ICommand )new ListRemoveCommand<UldNode>( nodes, n ) ).ToList() );

        private static void Copy( UldFile file, UldWorkspaceItem owner, List<UldNode> nodes, UldNode node ) {
            var view = ViewOf( owner );
            var made = Again( node.Write, r => { var n = new UldNode( file, r, file.Components, owner, view ); n.InitData( r ); return n; } );
            made.Id.Value = UldWorkspaceItem.GetNextId( nodes );
            // What is in the one copied stays there
            (made.ChildNodeId.Value, made.NextSiblingId.Value, made.PrevSiblingId.Value) = (0, 0, 0);
            Change( nodes, [ParentOf( nodes, node )], () => [new ListAddCommand<UldNode>( nodes, made, nodes.IndexOf( node ) + 1 )] );
            ListOf( file ).Choose( made );
        }

        /// <summary>A new node, in the chosen one when that is a container, else beside it.</summary>
        private static void AddNode( UldFile file, UldWorkspaceItem owner, UldNode beside ) {
            var view = ViewOf( owner );
            var made = view.Make();
            if( !Enum.IsDefined( made.Type.Value ) ) made.Type.Value = NodeType.Container;
            var parent = beside is { IsComponentNode: false, Type.Value: NodeType.Container } ? beside : beside != null && ParentOf( view.Items, beside ) is { } above ? above : view.Items.Find( n => n.ParentId.Value == 0 );
            if( parent != null ) made.ParentId.Value = ( int )parent.Id.Value;
            Change( view.Items, [parent], () => [new ListAddCommand<UldNode>( view.Items, made )] );
            ListOf( file ).Choose( made );
        }

        /// <summary>Takes a node out of where it was linked and links it, with the others there, to its parent.</summary>
        public static void Link( List<UldNode> nodes, UldNode node ) {
            if( ParentOf( nodes, node ) is not { } parent ) return;
            var (id, steps) = (( int )node.Id.Value, new List<ICommand>());
            foreach( var other in nodes.Where( n => n != node && n.ParentId.Value != node.ParentId.Value ) ) {
                if( other.ChildNodeId.Value == id && other != parent ) Set( steps, other.ChildNodeId, node.NextSiblingId.Value );
                if( other.NextSiblingId.Value == id ) Set( steps, other.NextSiblingId, node.NextSiblingId.Value );
                if( other.PrevSiblingId.Value == id ) Set( steps, other.PrevSiblingId, node.PrevSiblingId.Value );
            }
            Relink( steps, nodes, parent, [] );
            if( steps.Count > 0 ) CommandManager.Add( new CompoundCommand( steps ) );
        }

        private static Ui.Components.SplitViews.CommandSplitView<UldNode> ViewOf( UldWorkspaceItem owner ) => owner is UldComponent c ? c.NodeSplitView : ( ( UldWidget )owner ).NodeSplitView;

        // ===== Adding, copying, moving, deleting =====

        private static void Remove<T>( List<T> items, T item ) where T : class => CommandManager.Add( new ListRemoveCommand<T>( items, item ) );
        private static void Move<T>( List<T> items, int from, int to ) where T : class => CommandManager.Add( new ListMoveCommand<T>( items, items[from], items[to] ) );

        private static void Append<T>( UldFile file, List<T> items, T item ) where T : class {
            CommandManager.Add( new ListAddCommand<T>( items, item ) );
            ListOf( file ).Choose( item );
        }

        private static void Insert<T>( UldFile file, List<T> items, T after, T item ) where T : class {
            CommandManager.Add( new ListAddCommand<T>( items, item, items.IndexOf( after ) + 1 ) );
            ListOf( file ).Choose( item );
        }

        /// <summary>The same once more: written, and read again.</summary>
        private static T Again<T>( Action<BinaryWriter> write, Func<BinaryReader, T> read ) {
            using var stream = new MemoryStream();
            write( new BinaryWriter( stream ) );
            stream.Position = 0;
            return read( new BinaryReader( stream ) );
        }

        private static void InsertNumbered<T>( UldFile file, List<T> items, T after, T made ) where T : UldWorkspaceItem {
            made.Id.Value = UldWorkspaceItem.GetNextId( items );
            Insert( file, items, after, made );
        }

        private static void Copy( UldFile file, UldTexture item ) => InsertNumbered( file, file.Textures, item, Again( w => item.Write( w, file.TextureVersion ), r => new UldTexture( r, file.TextureVersion ) ) );
        private static void Copy( UldFile file, UldPartList item ) => InsertNumbered( file, file.Parts, item, Again( item.Write, r => new UldPartList( file, r ) ) );
        private static void Copy( UldFile file, UldPartList list, UldPartItem item ) => Append( file, list.Parts, Again( item.Write, r => new UldPartItem( file, r ) ) );
        private static void Copy( UldFile file, UldTimeline item ) => InsertNumbered( file, file.Timelines, item, Again( item.Write, r => new UldTimeline( r ) ) );
        private static void Copy( UldFile file, UldComponent item ) => InsertNumbered( file, file.Components, item, Again( item.Write, r => { var made = new UldComponent( file, r, file.Components ); made.Nodes.ForEach( n => n.InitData( r ) ); return made; } ) );
        private static void Copy( UldFile file, UldWidget item ) => InsertNumbered( file, file.Widgets, item, Again( item.Write, r => { var made = new UldWidget( file, r, file.Components ); made.Nodes.ForEach( n => n.InitData( r ) ); return made; } ) );

        /// <summary>What can be added now: into the chosen part, or the one it is in, for what goes into another.</summary>
        public static (string Text, Action Do)[] Adding( UldFile file ) {
            var chosen = ListOf( file ).Chosen;
            var add = new List<(string, Action)>();
            string Into( string kind, string name ) => $"{Gui.T( kind )} → {Gui.T( name )}";
            if( chosen is UldPartList or UldPartItem && ( chosen as UldPartList ?? file.Parts.Find( p => p.Parts.Contains( chosen ) ) ) is { } parts ) add.Add( (Into( PartKind, NameOf( parts ) ), () => Append( file, parts.Parts, new UldPartItem( file ) )) );
            var node = chosen as UldNode;
            UldWorkspaceItem owner = chosen as UldComponent ?? chosen as UldWidget ?? ( UldWorkspaceItem )( node == null ? null : file.Components.Find( c => c.Nodes.Contains( node ) ) ) ?? ( node == null ? null : file.Widgets.Find( w => w.Nodes.Contains( node ) ) );
            if( owner != null ) add.Add( (Into( NodeKind, owner is UldComponent c ? NameOf( c ) : NameOf( ( UldWidget )owner ) ), () => AddNode( file, owner, node )) );
            var timeline = chosen as UldTimeline ?? ( chosen is UldFrame frame ? file.Timelines.Find( t => t.Frames1.Contains( frame ) || t.Frames2.Contains( frame ) ) : null );
            if( timeline != null ) {
                add.Add( (Into( AnimationKind, NameOf( timeline ) ), () => Append( file, timeline.Frames1, timeline.FramesView1.Make() )) );
                add.Add( (Into( LabelKind, NameOf( timeline ) ), () => Append( file, timeline.Frames2, timeline.FramesView2.Make() )) );
            }
            add.Add( (TextureKind, () => Append( file, file.Textures, file.TextureSplitView.Make() )) );
            add.Add( (PartListKind, () => Append( file, file.Parts, file.PartsSplitView.Make() )) );
            add.Add( (ComponentKind, () => Append( file, file.Components, file.ComponentDropdown.Make() )) );
            add.Add( (TimelineKind, () => Append( file, file.Timelines, file.TimelineDropdown.Make() )) );
            add.Add( (WidgetKind, () => Append( file, file.Widgets, file.WidgetDropdown.Make() )) );
            return [.. add];
        }

        // ===== The page =====

        public static void Draw( UldFile file ) {
            var list = ListOf( file );
            list.Draw( file, () => Rows( file ), Adding( file ) );
            // The button beside a reference has picked its target in the old page's list
            void Jump<T>( T target ) where T : class { if( UiUtils.ForceOpenTabs.Remove( typeof( T ) ) && target != null ) list.Choose( target ); }
            Jump( file.TextureSplitView.Chosen );
            Jump( file.PartsSplitView.Chosen );
            Jump( file.TimelineDropdown.Chosen );
            Jump( ( list.Chosen as UldNode )?.NodeView.Chosen );
        }

        private static string NameOf( ParsedBase value ) => value switch {
            ParsedSimpleBase<int> v => v.Name, ParsedSimpleBase<uint> v => v.Name, ParsedSimpleBase<float> v => v.Name, ParsedSimpleBase<sbyte> v => v.Name, ParsedSimpleBase<bool> v => v.Name,
            ParsedSimpleBase<Vector2> v => v.Name, ParsedSimpleBase<Vector3> v => v.Name, ParsedSimpleBase<Int4> v => v.Name, _ => ""
        };

        /// <summary>The values, those nobody knows the meaning of last and closed.</summary>
        public static void DrawValues( IEnumerable<ParsedBase> values ) {
            var unknown = new List<ParsedBase>();
            foreach( var value in values ) if( NameOf( value ).StartsWith( "Unknown", StringComparison.Ordinal ) ) unknown.Add( value ); else value.Draw();
            if( unknown.Count > 0 && Gui.CollapsingHeader( $"没弄清的值（{unknown.Count}）¦Values nobody knows ({unknown.Count})###unknown" ) ) unknown.ForEach( v => v.Draw() );
        }

        private static void DrawData( UldGenericData data ) {
            if( data == null ) return;
            Gui.SeparatorText( "这一类型的设置¦Settings of this type" );
            ImGui.PushID( "data" );
            data.Draw();
            ImGui.PopID();
        }

        private static void DrawFile( UldFile file ) {
            if( !Gui.CollapsingHeader( "没弄清的值¦Values nobody knows###unknown" ) ) return;
            foreach( var ((kind, header), i) in new[] { (TextureKind, file.Headers[0]), (PartListKind, file.Headers[1]), (ComponentKind, file.Headers[2]), (TimelineKind, file.Headers[3]), (WidgetKind, file.Headers[4]) }.WithIndex() ) {
                ImGui.PushID( i );
                Gui.TextDisabled( kind );
                header.Draw();
                ImGui.Dummy( Vector2.Zero ); // the header ends with a moved cursor
                ImGui.PopID();
            }
        }

        private static void DrawPartList( UldFile file, UldPartList list ) {
            list.DrawRename();
            list.Id.Draw();
            Gui.SeparatorText( PartKind );
            var (side, gap) = (72 * S, 6 * S);
            var draw = ImGui.GetWindowDrawList();
            for( var i = 0; i < list.Parts.Count; i++ ) {
                var part = list.Parts[i];
                if( i > 0 && ImGui.GetItemRectMax().X + gap + side <= ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - ImGui.GetStyle().ScrollbarSize ) ImGui.SameLine( 0, gap );
                ImGui.PushID( i );
                var at = ImGui.GetCursorScreenPos();
                if( ImGui.InvisibleButton( "part", new Vector2( side, side + ImGui.GetTextLineHeight() ) ) ) ListOf( file ).Choose( part );
                var over = ImGui.IsItemHovered();
                draw.AddRectFilled( at, at + new Vector2( side ), ImGui.GetColorU32( over ? Gui.AeInputBg : Gui.AeCardBg ), 4 * S );
                var size = new Vector2( part.Size.Value.X, part.Size.Value.Y );
                if( ImGui.IsItemVisible() && size.X > 0 && size.Y > 0 && part.GetTexture( out var mult )?.Picture is { Wrap: not null } picture ) {
                    var shown = size * MathF.Min( 2 * S, ( side - 8 * S ) / MathF.Max( size.X, size.Y ) );
                    var corner = at + ( new Vector2( side ) - shown ) / 2;
                    var whole = new Vector2( picture.Width, picture.Height );
                    var from = new Vector2( part.Offset.Value.X, part.Offset.Value.Y ) * mult;
                    draw.AddImage( new ImTextureRef( null, picture.Wrap.Handle ), corner, corner + shown, from / whole, ( from + size * mult ) / whole );
                }
                draw.AddText( at + new Vector2( ( side - ImGui.CalcTextSize( $"{i}" ).X ) / 2, side ), ImGui.GetColorU32( over ? Vector4.One : Dim ), $"{i}" );
                ImGui.PopID();
            }
            if( Gui.Button( "+ 部件¦+ Part" ) ) Append( file, list.Parts, new UldPartItem( file ) );
        }

        private static void DrawComponent( UldComponent item ) {
            item.DrawRename();
            item.Id.Draw();
            item.Type.Draw();
            Gui.TextDisabled( $"有 {item.NumNodesReferencing} 个节点用它¦{item.NumNodesReferencing} nodes use it" );
            Gui.SeparatorText( "参数¦Parameters" );
            item.IgnoreInput.Draw();
            item.DragArrow.Draw();
            item.DropArrow.Draw();
            DrawData( item.Data );
        }

        private static void DrawWidget( UldWidget item ) {
            item.DrawRename();
            item.Id.Draw();
            Gui.SeparatorText( "参数¦Parameters" );
            item.AlignmentType.Draw();
            item.X.Draw();
            item.Y.Draw();
        }

        private static void DrawNode( UldFile file, UldNode node, List<UldNode> nodes, bool wrong ) {
            node.DrawRename();
            node.Id.Draw();
            if( Gui.Checkbox( "显示一个组件¦Shows a component", ref node.IsComponentNode ) ) CommandManager.Add( new UldNodeDataCommand( node, true ) );
            if( node.IsComponentNode ) DrawUsed( file, node );
            else node.Type.Draw();

            if( wrong ) {
                ImGui.PushStyleColor( ImGuiCol.Text, Gui.AeAmber );
                var parent = ParentOf( nodes, node );
                Gui.TextWrapped( parent != null ? "它没有接在上级节点的子节点里，游戏里可能不显示。¦It is not linked among the nodes of its parent, and may not show in the game." : "它的上级节点不在，或者还没有选。在下面的“上下级”里选一个。¦Its parent is missing or not chosen. Choose one under \"Links\" below." );
                ImGui.PopStyleColor();
                if( parent != null && Gui.Button( "接到上级节点¦Link to the parent" ) ) Link( nodes, node );
            }

            Gui.SeparatorText( "参数¦Parameters" );
            foreach( var value in new ParsedBase[] { node.Position, node.Size, node.Rotation, node.Scale, node.Origin, node.Flags, node.Alpha, node.MultiplyColor, node.AddColor, node.Priority, node.ClipCount, node.TabIndex, node.TimelineId } ) value.Draw();
            DrawData( node.Data );
            Gui.SeparatorText( "上下级¦Links" );
            node.ParentId.Draw();
            node.ChildNodeId.Draw();
            node.NextSiblingId.Draw();
            node.PrevSiblingId.Draw();
            ImGui.Spacing();
            ImGui.PushID( "node" );
            DrawValues( [node.Unk1, node.Unk2, node.Unk3, node.Unk4, node.Unk7] );
            ImGui.PopID();
        }

        /// <summary>The component a node shows: chosen by name, or by a number that is not in the file.</summary>
        private static void DrawUsed( UldFile file, UldNode node ) {
            var used = file.Components.Find( c => c.Id.Value == node.ComponentTypeId.Value );
            ImGui.PushID( "used" );
            using( Pages.Row( "Component" ) ) {
                var button = ImGui.GetFrameHeight() + 6 * S;
                ImGui.SetNextItemWidth( Pages.WidthLess( button ) );
                if( ImGui.BeginCombo( "##component", used == null ? $"[NONE]: {node.ComponentTypeId.Value}" : Gui.T( NameOf( used ) ), ImGuiComboFlags.HeightLarge ) ) {
                    foreach( var (item, i) in file.Components.WithIndex() ) if( ImGui.Selectable( $"{Gui.T( NameOf( item ) )}###{i}", item == used ) && item != used ) Use( node, used, item );
                    ImGui.EndCombo();
                }
                ImGui.SameLine( 0, 4 * S );
                ImGui.BeginDisabled( used == null );
                if( ImGui.Button( FontAwesomeIcon.Share.ToIconString() + "##go" ) ) ListOf( file ).Choose( used );
                ImGui.EndDisabled();
            }
            using( Pages.Row( Gui.T( "组件编号¦Component number" ) ) ) {
                var text = Gui.T( "按组件重建设置¦Rebuild settings" );
                ImGui.SetNextItemWidth( MathF.Max( 60 * S, Pages.WidthLess( ImGui.CalcTextSize( text ).X + 20 * S ) ) );
                node.ComponentTypeId.Draw();
                ImGui.SameLine( 0, 4 * S );
                if( ImGui.Button( $"{text}###rebuild" ) ) CommandManager.Add( new UldNodeDataCommand( node ) );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "改了编号或组件的类型以后用：换成那种组件的设置，从零开始¦After changing the number or the component's type: starts over with the settings of that kind of component" );
            }
            ImGui.PopID();
        }

        /// <summary>Settings are kept when the other component is of the same type.</summary>
        public static void Use( UldNode node, UldComponent was, UldComponent now ) {
            var steps = new List<ICommand> { new ParsedSimpleCommand<int>( node.ComponentTypeId, ( int )now.Id.Value ) };
            if( was?.Type.Value != now.Type.Value || node.Data == null ) steps.Add( new UldNodeDataCommand( node ) );
            CommandManager.Add( new CompoundCommand( steps ) );
        }

        // ===== Timelines =====

        private static void DrawTimeline( UldFile file, UldTimeline item ) {
            item.DrawRename();
            item.Id.Draw();
            foreach( var (frames, kind, view) in new[] { (item.Frames1, AnimationKind, item.FramesView1), (item.Frames2, LabelKind, item.FramesView2) } ) {
                ImGui.PushID( kind );
                Gui.SeparatorText( kind );
                foreach( var (frame, i) in frames.WithIndex() ) {
                    var text = $"{Gui.T( kind )} {i}   {frame.StartFrame.Value}–{frame.EndFrame.Value}   {string.Join( " ", frame.KeyGroups.Select( NameOf ).Distinct() )}";
                    if( ImGui.Selectable( $"{text}###{i}" ) ) ListOf( file ).Choose( frame );
                }
                if( Gui.Button( "+ 添加¦+ Add" ) ) Append( file, frames, view.Make() );
                ImGui.PopID();
            }
        }

        private static void DrawFrame( UldFrame frame ) {
            frame.StartFrame.Draw();
            frame.EndFrame.Draw();
            ImGui.Spacing();
            for( var i = 0; i < frame.KeyGroups.Count; i++ ) {
                var group = frame.KeyGroups[i];
                ImGui.PushID( i );
                var (height, gap) = (ImGui.GetFrameHeight(), 2 * S);
                var end = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
                var open = ImGui.CollapsingHeader( $"{NameOf( group )}  ({group.Keyframes.Count})###group", ImGuiTreeNodeFlags.AllowOverlap | ImGuiTreeNodeFlags.DefaultOpen );
                ICommand change = null;
                bool Small( FontAwesomeIcon icon, int fromRight, string tip, bool enabled ) {
                    ImGui.SameLine();
                    ImGui.SetCursorPosX( end - fromRight * ( height + gap ) );
                    ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
                    ImGui.BeginDisabled( !enabled );
                    var hit = ImGui.Button( $"{icon.ToIconString()}##{icon}", new Vector2( height ) );
                    ImGui.EndDisabled();
                    ImGui.PopStyleColor();
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( tip );
                    return hit;
                }
                if( Small( FontAwesomeIcon.ArrowUp, 3, "上移¦Move up", i > 0 ) ) change = new ListMoveCommand<UldKeyGroup>( frame.KeyGroups, group, frame.KeyGroups[i - 1] );
                if( Small( FontAwesomeIcon.ArrowDown, 2, "下移¦Move down", i + 1 < frame.KeyGroups.Count ) ) change ??= new ListMoveCommand<UldKeyGroup>( frame.KeyGroups, group, frame.KeyGroups[i + 1] );
                if( Small( FontAwesomeIcon.Trash, 1, "删除¦Delete", true ) ) change ??= new ListRemoveCommand<UldKeyGroup>( frame.KeyGroups, group );
                if( change != null ) CommandManager.Add( change );
                else if( open ) {
                    group.Usage.Draw();
                    group.Type.Draw();
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( "换类型会清空这一组的关键帧¦Changing the type clears the keyframes of this group" );
                    DrawKeys( group );
                    ImGui.Dummy( new Vector2( 0, 4 * S ) );
                }
                ImGui.PopID();
            }
            if( Gui.Button( "+ 关键帧组¦+ Key group" ) ) CommandManager.Add( new ListAddCommand<UldKeyGroup>( frame.KeyGroups, frame.KeyGroupView.Make() ) );
        }

        private static float WidthOf( ParsedBase value ) => value switch {
            ParsedSimpleBase<Int4> => 108, ParsedSimpleBase<Vector3> => 180, ParsedSimpleBase<Vector2> => 124, ParsedSimpleBase<float> => 68, ParsedSimpleBase<sbyte> => 100, _ => 60
        };

        /// <summary>One line for each keyframe.</summary>
        private static void DrawKeys( UldKeyGroup group ) {
            if( group.Keyframes.Count > 0 ) {
                var values = group.Keyframes[0].Data.Where( v => v is not ParsedReserve ).ToList();
                var columns = new List<(string Name, float Width)> { ("Time", 52) };
                columns.AddRange( values.Select( v => (NameOf( v ), WidthOf( v )) ) );
                columns.AddRange( [("Interpolation", 44), ("Acceleration", 66), ("Deceleration", 66), ("Unknown", 44)] );
                var trash = ImGui.GetFrameHeight();
                var padding = new Vector2( 3, 1 ) * S;
                var need = columns.Sum( c => c.Width * S + padding.X * 2 + 1 ) + trash + padding.X * 2 + 1;
                var narrow = need > ImGui.GetContentRegionAvail().X;
                var height = ( group.Keyframes.Count + 1 ) * ( ImGui.GetFrameHeight() + padding.Y * 2 + 1 ) + ImGui.GetStyle().ScrollbarSize + 2 * S;
                ImGui.PushStyleVar( ImGuiStyleVar.CellPadding, padding );
                if( ImGui.BeginTable( "keys", columns.Count + 1, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings | ( narrow ? ImGuiTableFlags.ScrollX : ImGuiTableFlags.NoHostExtendX ), new Vector2( 0, narrow ? height : 0 ) ) ) {
                    ImGui.TableSetupColumn( "##delete", ImGuiTableColumnFlags.WidthFixed, trash );
                    foreach( var (name, width) in columns ) ImGui.TableSetupColumn( UiText.Label( name ), ImGuiTableColumnFlags.WidthFixed, width * S );
                    if( narrow ) ImGui.TableSetupScrollFreeze( 2, 0 );
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    foreach( var (name, width) in columns ) {
                        ImGui.TableNextColumn();
                        var text = UiText.Text( name );
                        ImGui.TextDisabled( Pages.Fit( text, width * S ) );
                        if( ImGui.IsItemHovered() ) ImGui.SetTooltip( text );
                    }
                    UldKeyframe gone = null;
                    foreach( var (key, i) in group.Keyframes.WithIndex() ) {
                        ImGui.TableNextRow();
                        ImGui.PushID( i );
                        ImGui.TableNextColumn();
                        ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
                        ImGui.PushStyleColor( ImGuiCol.Text, Dim );
                        if( ImGui.Button( FontAwesomeIcon.Trash.ToIconString() + "##delete", new Vector2( trash ) ) ) gone = key;
                        ImGui.PopStyleColor( 2 );
                        if( ImGui.IsItemHovered() ) Gui.SetTooltip( "删除这个关键帧¦Delete this keyframe" );
                        foreach( var value in key.Data.Where( v => v is not ParsedReserve ).Prepend( key.Time ).Concat( [key.Interpolation, key.Acceleration, key.Deceleration, key.Unk1] ) ) {
                            ImGui.TableNextColumn();
                            using( Pages.Cell( NameOf( value ) ) ) value.Draw();
                        }
                        ImGui.PopID();
                    }
                    ImGui.EndTable();
                    if( gone != null ) CommandManager.Add( new ListRemoveCommand<UldKeyframe>( group.Keyframes, gone ) );
                }
                ImGui.PopStyleVar();
            }
            if( Gui.SmallButton( "+ 关键帧¦+ Keyframe" ) ) CommandManager.Add( new ListAddCommand<UldKeyframe>( group.Keyframes, new UldKeyframe( group.Type.Value ) ) );
        }
    }
}
