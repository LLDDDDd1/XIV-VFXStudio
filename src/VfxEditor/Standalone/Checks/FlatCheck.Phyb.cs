using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using VfxEditor.PhybFormat;
using VfxEditor.PhybFormat.Simulator;
using VfxEditor.PhybFormat.Simulator.Chain;
using VfxEditor.PhybFormat.Simulator.CollisionData;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;

namespace VfxEditor.Standalone.Checks {
    public static partial class FlatCheck {
        /// <summary>The game's physics files, by trying the names they can have.</summary>
        private static List<string> PhybPaths() {
            var paths = new List<string>();
            void Try( string path ) { if( Dalamud.GameFileExists( path ) ) paths.Add( path ); }
            foreach( var race in Enumerable.Range( 1, 18 ).SelectMany( r => new[] { $"c{r:00}01", $"c{r:00}04" } ) )
                foreach( var (folder, letter, last) in new[] { ("base", 'b', 3), ("hair", 'h', 400), ("face", 'f', 260), ("met", 'm', 1000), ("top", 't', 1000) } )
                    for( var i = 1; i <= last; i++ ) Try( $"chara/human/{race}/skeleton/{folder}/{letter}{i:0000}/phy_{race}{letter}{i:0000}.phyb" );
            foreach( var kind in new[] { "monster", "weapon", "demihuman" } )
                for( var i = 1; i < 10000; i++ ) Try( $"chara/{kind}/{kind[0]}{i:0000}/skeleton/base/b0001/phy_{kind[0]}{i:0000}b0001.phyb" );
            return paths;
        }

        /// <summary>Everything that is in a list somewhere in the file, found by looking through all fields and not by what the page knows.</summary>
        private static void PhybParts( object holder, HashSet<object> found, HashSet<object> own ) {
            foreach( var field in holder.GetType().GetFields( BindingFlags.Public | BindingFlags.Instance ) ) {
                if( field.GetValue( holder ) is not { } value || value is PhybFile || field.Name == "Simulator" ) continue;
                var type = value.GetType();
                if( value is IList list && type.IsGenericType && type.GetGenericArguments()[0].Namespace?.Contains( "PhybFormat" ) == true ) {
                    foreach( var part in list ) {
                        ( holder is PhybChain && part is PhybCollisionData ? own : found ).Add( part );
                        PhybParts( part, found, own );
                    }
                }
                else if( type.Namespace?.Contains( "PhybFormat" ) == true && type.IsClass ) PhybParts( value, found, own );
            }
        }

        /// <summary>What each link and each collision flag of a file stands for: the parts themselves, not their numbers.</summary>
        private static Dictionary<object, List<object>> PhybLinks( PhybFile file ) {
            var links = new Dictionary<object, List<object>>( ReferenceEqualityComparer.Instance );
            foreach( var s in file.Simulation.Simulators ) {
                void Link( object link, params (int Chain, int Node)[] ends ) => links[link] = [.. ends.SelectMany( e => s.Chains.ElementAtOrDefault( e.Chain ) is { } chain ? new object[] { chain, chain.Nodes.ElementAtOrDefault( e.Node ) } : [null, null] )];
                void Flags( object part, uint flags, List<PhybCollisionData> own ) => links[part] = [.. links.GetValueOrDefault( part ) ?? [], .. s.CollisionObjects.Concat( own ).Where( ( _, i ) => i < 32 && ( flags >> i & 1 ) != 0 )];
                foreach( var x in s.Connectors ) { Link( x, (x.ChainId1.Value, x.NodeId1.Value), (x.ChainId2.Value, x.NodeId2.Value) ); Flags( x, x.CollisionFlag.Value, s.CollisionConnections ); }
                foreach( var x in s.Springs ) Link( x, (x.ChainId1.Value, x.NodeId1.Value), (x.ChainId2.Value, x.NodeId2.Value) );
                foreach( var x in s.Attracts ) Link( x, (x.ChainId.Value, x.NodeId.Value) );
                foreach( var x in s.Pins ) Link( x, (x.ChainId.Value, x.NodeId.Value) );
                foreach( var x in s.PostAlignments ) Link( x, (x.ChainId.Value, x.NodeId.Value) );
                foreach( var chain in s.Chains ) foreach( var node in chain.Nodes ) Flags( node, node.CollisionFlag.Value, chain.Collisions );
            }
            return links;
        }

        private static int Phyb( Action<string> wrong ) {
            var (parts, skipped, tried, extended) = (0, 0, 0, 0);
            var done = new SortedDictionary<string, int>();
            var dice = new Random( 5 );
            var paths = PhybPaths();
            for( var p = 0; p < paths.Count; p++ ) {
                var (path, name) = (paths[p], System.IO.Path.GetFileName( paths[p] ));
                var data = FormatRegistry.ReadBytes( path, out _ );
                PhybFile Read( byte[] bytes ) => ( PhybFile )FormatRegistry.Parse( bytes, path, verify: false );
                var file = Read( data );
                if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) { skipped++; continue; }

                // Each part has one row
                void Rows( PhybFile of, string when ) {
                    var rows = PhybPage.Rows( of );
                    var (found, own) = (new HashSet<object>( ReferenceEqualityComparer.Instance ), new HashSet<object>( ReferenceEqualityComparer.Instance ));
                    PhybParts( of, found, own );
                    var shown = rows.Select( r => r.Item ).ToHashSet( ReferenceEqualityComparer.Instance );
                    if( shown.Count != rows.Count ) wrong( $"{name} {when}: {rows.Count - shown.Count} parts have two rows" );
                    if( found.Count( f => !shown.Contains( f ) ) is > 0 and var missing ) wrong( $"{name} {when}: {missing} of {found.Count} parts have no row ({found.First( f => !shown.Contains( f ) ).GetType().Name})" );
                    if( own.Any( shown.Contains ) ) wrong( $"{name} {when}: a chain's own collision object has a row" );
                    if( shown.Count( r => r is not string && r is not PhybFile && r != of.Skeleton && r != of.Extended ) != found.Count ) wrong( $"{name} {when}: rows for what is not in the file" );
                    if( !shown.Contains( of ) || !shown.Contains( of.Skeleton ) || of.Extended != null && !shown.Contains( of.Extended ) ) wrong( $"{name} {when}: no row for the version, the 3D view or the extended data" );
                    if( when == "opened" ) parts += found.Count;
                }
                Rows( file, "opened" );

                // What the rows and the menu do, each undone and done again
                var rare = file.Collision.Ellipsoids.Count + file.Collision.NormalPlanes.Count + file.Simulation.Simulators.Sum( s => s.Springs.Count + s.CollisionConnections.Count + s.Pins.Count + s.Chains.Sum( c => c.Collisions.Count ) ) > 0;
                if( p % 25 != 0 && !( rare && p % 5 == 0 ) && file.Simulation.Simulators.Sum( s => s.CollisionConnections.Count ) == 0 ) continue;
                tried++;
                if( file.Extended?.Table != null ) extended++;
                void Act( string what, Action act, bool mayBeSame = false ) {
                    done[what] = done.GetValueOrDefault( what ) + 1;
                    var links = PhybLinks( file );
                    act();
                    var after = file.ToBytes();
                    if( !mayBeSame && after.AsSpan().SequenceEqual( data ) ) wrong( $"{name}: {what} did nothing" );
                    var now = PhybLinks( file );
                    foreach( var (part, to) in links ) {
                        if( !now.TryGetValue( part, out var goes ) ) continue; // deleted
                        // An object that is gone is no longer touched; all else is the same
                        var still = to.Where( t => t is not PhybCollisionData d || file.Simulation.Simulators.Exists( s => s.CollisionObjects.Contains( d ) || s.CollisionConnections.Contains( d ) || s.Chains.Exists( c => c.Collisions.Contains( d ) ) ) ).ToHashSet();
                        if( !still.SetEquals( goes ) ) { wrong( $"{name}: {what}: a {part.GetType().Name} stands for something else now" ); break; }
                    }
                    var again = Read( after );
                    if( ( ( file.Collision.IsEmpty ? 0u : 1u ) | ( file.Simulation.Simulators.Count > 0 ? 2u : 0u ) ) is var holds && file.DataType.Value != holds && ( holds != 0 || file.Extended == null ) ) wrong( $"{name}: {what}: the head does not say what is in the file" );
                    if( PhybPage.Rows( again ).Count != PhybPage.Rows( file ).Count ) wrong( $"{name}: {what}: {PhybPage.Rows( file ).Count} rows, {PhybPage.Rows( again ).Count} after saving and reading" );
                    if( !again.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{name}: {what}: not the same after saving and reading" );
                    Rows( file, what );
                    Rows( again, what + ", read again" );
                    file.Command.TryUndo();
                    if( file.Command.CanUndo ) { wrong( $"{name}: {what} takes more than one undo" ); while( file.Command.TryUndo() ) { } }
                    if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) { wrong( $"{name}: {what}: undo does not bring the file back" ); file = Read( data ); return; }
                    file.Command.TryRedo();
                    if( !file.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{name}: {what}: redo is not the same" );
                    file.Command.TryUndo();
                }
                foreach( var type in PhybPage.Rows( file ).Where( r => r.Delete != null ).Select( r => r.Item.GetType() ).Distinct().ToList() ) {
                    FlatRow Any() => PhybPage.Rows( file ).Where( r => r.Item.GetType() == type ).ToList() is var all ? all[dice.Next( all.Count )] : null;
                    Act( $"delete {type.Name}", () => Any().Delete() );
                    Act( $"duplicate {type.Name}", () => Any().Duplicate() );
                    var place = dice.Next();
                    if( PhybPage.Rows( file ).Where( r => r.Item.GetType() == type ).GroupBy( r => r.List ).FirstOrDefault( g => g.Count() > 1 )?.ToList() is not { } like ) continue;
                    var (from, to) = (place % like.Count, ( place / 100 + 1 ) % like.Count);
                    Act( $"move {type.Name}", () => PhybPage.Rows( file ).First( r => r.List == like[0].List && r.Index == from ).Move( from, to ), true );
                }
                if( file.Extended?.Table?.Alpha.SelectMany( a => a.Beta ).SelectMany( b => b.Gamma ).FirstOrDefault( g => g.Delta.IsAssigned ) is { } gamma ) Act( "switch off Delta", () => file.Command.ExecuteAutomation( () => {
                    gamma.Delta.IsAssigned = false; // as its checkbox does
                    CommandManager.Add( new VfxEditor.Ui.Assignable.AssignableCommand<VfxEditor.Formats.PhybFormat.Extended.Ephb.PhybEphbDelta>( gamma.Delta ) );
                } ) );
                foreach( var chosen in new[] { typeof( PhybNode ), typeof( VfxEditor.Formats.PhybFormat.Extended.Ephb.PhybEphbGamma ), typeof( PhybFile ) } ) {
                    object Chosen() => PhybPage.Rows( file ).LastOrDefault( r => r.Item.GetType() == chosen )?.Item;
                    if( Chosen() == null ) continue;
                    for( var i = 0; i < PhybPage.Adds( file, Chosen() ).Count; i++ ) {
                        var text = PhybPage.Adds( file, Chosen() )[i].Text;
                        if( !text.Contains( "file" ) ) Act( "add " + System.Text.RegularExpressions.Regex.Replace( text[( text.IndexOf( '¦' ) + 1 )..], @" \(.*", "" ), () => PhybPage.Adds( file, Chosen() )[i].Do() );
                    }
                }
            }
            Console.WriteLine( $"phyb: {paths.Count} files, {skipped} skipped (not written back the same), edits in {tried} files, {extended} of them with extended data: {string.Join( ", ", done.Select( d => $"{d.Key} {d.Value}" ) )}" );
            return parts;
        }
    }
}
