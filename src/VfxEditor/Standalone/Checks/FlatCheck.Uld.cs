using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using VfxEditor.UldFormat;
using VfxEditor.UldFormat.Component;
using VfxEditor.UldFormat.Component.Node;
using VfxEditor.UldFormat.PartList;
using VfxEditor.UldFormat.Texture;
using VfxEditor.UldFormat.Timeline;
using VfxEditor.UldFormat.Timeline.Frames;
using VfxEditor.UldFormat.Widget;

namespace VfxEditor.Standalone.Checks {
    public static partial class FlatCheck {
        private static int Uld( Action<string> wrong ) {
            var (parts, files, skipped, absent, acts) = (0, 0, 0, 0, 0);
            var dice = new Random( 7 );
            var done = new SortedDictionary<string, int>();
            foreach( var (path, number) in File.ReadAllLines( Path.Combine( AppContext.BaseDirectory, "Files", "common_uld" ) ).Select( ( p, i ) => (p.Trim(), i) ) ) {
                if( path.Length == 0 ) continue;
                if( !Dalamud.GameFileExists( path ) ) { absent++; continue; }
                UldFile file;
                byte[] before;
                UldFile Read( byte[] data ) => ( UldFile )FormatRegistry.Parse( data, path, verify: false );
                try {
                    before = FormatRegistry.ReadBytes( path, out _ );
                    file = Read( before );
                    if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) { skipped++; continue; }
                }
                catch( Exception ) { skipped++; continue; }
                files++;
                parts += Whole( file, path, true );
                if( number % 6 != 0 && !path.EndsWith( "actionmenu.uld", StringComparison.OrdinalIgnoreCase ) ) continue;

                // One of each kind, each thing that can be done with it
                var list = UldPage.ListOf( file );
                void Try( string what, Action act, Func<UldFile, string> look = null, bool again = true ) {
                    acts++;
                    done[what] = done.GetValueOrDefault( what ) + 1;
                    CommandManager.Push( file.Command );
                    try {
                        act();
                        var after = file.ToBytes();
                        if( after.AsSpan().SequenceEqual( before ) ) wrong( $"{path}: {what} changed nothing" );
                        if( look?.Invoke( file ) is { } text ) wrong( $"{path}: {what}: {text}" );
                        Whole( file, $"{path} after {what}", false );
                        if( again && !Read( after ).ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{path}: {what}: saved and read again it is another" );
                        CommandManager.Undo();
                        if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) wrong( $"{path}: {what}: undo did not give the same file back" );
                        if( file.Command.CanUndo ) wrong( $"{path}: {what} is more than one step" );
                        CommandManager.Redo();
                        if( !file.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{path}: {what}: redo gave another file" );
                        CommandManager.Undo();
                    }
                    finally {
                        CommandManager.Pop();
                        file.Command.Dispose();
                    }
                }
                string Loose( UldFile f ) => UldPage.Rows( f ).Find( r => r.Item is UldNode && NotLinked( r ) ) is { } row ? $"{row.Name} is not linked any more" : null;
                foreach( var kind in UldPage.Rows( file ).Where( r => r.Delete != null ).GroupBy( r => r.Kind ) ) {
                    var of = kind.ToList();
                    var row = of[dice.Next( of.Count )];
                    var name = kind.Key.Split( '¦' )[1];
                    // A node taken out leaves those in it without a parent, which the page says
                    var leaves = row.Item is not UldNode inner || UldPage.Rows( file ).Count( r => r.Item is UldNode n && n.ParentId.Value == inner.Id.Value ) == 0;
                    // Settings of nodes that show a component which is gone cannot be read back
                    Try( $"delete {name}", row.Delete, leaves ? Loose : null, row.Item is not UldComponent { NumNodesReferencing: > 0 } );
                    var copied = row.Item;
                    if( row.Duplicate != null ) Try( $"duplicate {name}", row.Duplicate, f => Loose( f ) ?? ( Same( f, copied, list.Chosen ) ? null : "the copy is not the same" ) );
                    if( of.Where( r => r.Move != null && of.Exists( o => o != r && ReferenceEquals( o.List, r.List ) ) ).ToList() is { Count: > 0 } movable ) {
                        var moved = movable[dice.Next( movable.Count )];
                        var others = of.Where( o => o != moved && ReferenceEquals( o.List, moved.List ) ).ToList();
                        var to = others[dice.Next( others.Count )];
                        Try( $"move {name}", () => moved.Move( moved.Index, to.Index ), f => Loose( f ) ?? ( UldPage.Rows( f ).Find( r => Equals( r.Item, moved.Item ) ).Index == to.Index ? null : "it is in another place" ) );
                    }
                    list.Choose( row.Item );
                    for( var i = 0; i < UldPage.Adding( file ).Length; i++ ) {
                        list.Choose( row.Item );
                        var (text, add) = UldPage.Adding( file )[i];
                        var into = text.Contains( '→' ) || text.Contains( "->" );
                        if( !into && !text.StartsWith( kind.Key ) ) continue;
                        Try( into ? $"add {i} into {name}" : $"add {name}", add, f => Loose( f ) ?? ( UldPage.Rows( f ).Exists( r => Equals( r.Item, list.Chosen ) ) && !Equals( list.Chosen, row.Item ) ? null : "the new one is not chosen" ) );
                    }
                }

                // A node with others in it: all of them gone; moved into another by hand, then linked there; another component shown
                foreach( var nodes in file.Components.Select( c => c.Nodes ).Concat( file.Widgets.Select( w => w.Nodes ) ).Where( n => n.Count > 4 ).OrderBy( _ => dice.Next() ).Take( 2 ) ) {
                    var holder = nodes.Skip( 1 ).FirstOrDefault( n => nodes.Exists( k => k.ParentId.Value == n.Id.Value ) );
                    if( holder == null ) continue;
                    var gone = UldPage.Within( nodes, holder );
                    Try( "delete with what is in it", () => UldPage.Delete( nodes, gone ), f => Loose( f ) ?? ( gone.Exists( nodes.Contains ) ? "some are left" : null ) );
                    var other = nodes.Skip( 1 ).FirstOrDefault( n => !gone.Contains( n ) && n.ParentId.Value != holder.Id.Value );
                    if( other == null || UldPage.Within( nodes, other ).Contains( holder ) ) continue;
                    var was = other.ParentId.Value;
                    other.ParentId.Value = ( int )holder.Id.Value;
                    var bent = before;
                    before = file.ToBytes();
                    if( Loose( file ) == null ) wrong( $"{path}: a node with another parent is not marked" );
                    Try( "link", () => UldPage.Link( nodes, other ), Loose );
                    other.ParentId.Value = was;
                    before = bent;
                }
                if( file.Components.Count > 1 && file.Widgets.SelectMany( w => w.Nodes ).FirstOrDefault( n => n.IsComponentNode ) is { } shows ) {
                    var used = file.Components.Find( c => c.Id.Value == shows.ComponentTypeId.Value );
                    Try( "show another component", () => UldPage.Use( shows, used, file.Components.Find( c => c != used ) ) );
                }

                // Broken links: no node may be lost, whatever they are
                var all = file.Components.SelectMany( c => c.Nodes ).Concat( file.Widgets.SelectMany( w => w.Nodes ) ).ToList();
                for( var round = 0; round < 3; round++ ) {
                    foreach( var node in all ) if( dice.Next( 3 ) == 0 ) {
                        (node.ParentId.Value, node.ChildNodeId.Value, node.NextSiblingId.Value) = (( int )all[dice.Next( all.Count )].Id.Value, ( int )all[dice.Next( all.Count )].Id.Value, ( int )all[dice.Next( all.Count )].Id.Value);
                        if( dice.Next( 6 ) == 0 ) node.ParentId.Value = ( int )node.Id.Value;
                        if( dice.Next( 6 ) == 0 ) node.Id.Value = all[dice.Next( all.Count )].Id.Value;
                    }
                    Whole( file, $"{path} with broken links", false );
                }
            }
            Console.WriteLine( $"  {files} files, {skipped} skipped (not written back the same), {absent} not in the game; {acts} changes: {string.Join( ", ", done.Select( d => $"{d.Key} {d.Value}" ) )}" );
            if( files < 900 || acts < 1000 ) wrong( $"only {files} files and {acts} changes were looked at" );
            return parts;

            bool NotLinked( FlatRow row ) => row.Color != null && row.About.StartsWith( Gui.T( "没接上¦not linked" ) );

            bool Same( UldFile file, object a, object b ) {
                byte[] Bytes( object item ) {
                    using var stream = new MemoryStream();
                    var writer = new BinaryWriter( stream );
                    var id = 4;
                    switch( item ) {
                        case UldTexture t: t.Write( writer, file.TextureVersion ); break;
                        case UldPartList l: l.Write( writer ); break;
                        case UldPartItem p: p.Write( writer ); id = 0; break;
                        case UldComponent c: c.Write( writer ); break;
                        case UldTimeline t: t.Write( writer ); break;
                        case UldFrame f: f.Write( writer ); id = 0; break;
                        case UldWidget w: w.Write( writer ); break;
                        case UldNode n: n.Write( writer ); id = 20; break; // its number and links are its own
                    }
                    return stream.ToArray()[id..];
                }
                return a != b && a.GetType() == b?.GetType() && Bytes( a ) is { Length: > 0 } left && left.AsSpan().SequenceEqual( Bytes( b ) );
            }

            // Every part one row, in the part it belongs to
            int Whole( UldFile file, string what, bool sound ) {
                var rows = UldPage.Rows( file );
                var shown = new Dictionary<object, (FlatRow Row, object In)>();
                var above = new List<FlatRow>();
                foreach( var row in rows ) {
                    if( row.Depth > above.Count ) { wrong( $"{what}: {row.Name} is a step too deep" ); return 0; }
                    above.RemoveRange( row.Depth, above.Count - row.Depth );
                    if( !shown.TryAdd( row.Item, (row, above.Count == 0 ? null : above[^1].Item) ) ) wrong( $"{what}: {row.Name} is there twice" );
                    above.Add( row );
                }
                var count = 0;
                void Has( object item, object inside ) {
                    count++;
                    if( !shown.TryGetValue( item, out var at ) ) wrong( $"{what}: a {item.GetType().Name} is missing" );
                    else if( inside != null && !ReferenceEquals( at.In, inside ) ) wrong( $"{what}: {at.Row.Name} is in another part" );
                    else if( at.Row.Draw == null ) wrong( $"{what}: {at.Row.Name} has no settings" );
                }
                void Nodes( UldWorkspaceItem owner, List<UldNode> nodes ) {
                    foreach( var node in nodes ) Has( node, !sound ? null : node.ParentId.Value == 0 ? owner : nodes.Find( n => n.Id.Value == node.ParentId.Value ) );
                    if( sound && nodes.Exists( n => shown.TryGetValue( n, out var at ) && NotLinked( at.Row ) ) ) wrong( $"{what}: a node of the game's is marked as not linked" );
                }
                Has( file, null );
                foreach( var item in file.Textures ) Has( item, null );
                foreach( var item in file.Parts ) { Has( item, null ); item.Parts.ForEach( p => Has( p, item ) ); }
                foreach( var item in file.Components ) { Has( item, null ); Nodes( item, item.Nodes ); }
                foreach( var item in file.Timelines ) { Has( item, null ); item.Frames1.ForEach( f => Has( f, item ) ); item.Frames2.ForEach( f => Has( f, item ) ); }
                foreach( var item in file.Widgets ) { Has( item, null ); Nodes( item, item.Nodes ); }
                if( rows.Count( r => r.Draw != null ) != count ) wrong( $"{what}: {rows.Count( r => r.Draw != null )} rows for {count} parts" );
                return count;
            }
        }
    }
}
