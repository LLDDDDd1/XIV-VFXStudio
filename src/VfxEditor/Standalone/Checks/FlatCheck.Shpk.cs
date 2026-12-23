using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.ShcdFormat;
using VfxEditor.Formats.ShpkFormat;
using VfxEditor.Formats.ShpkFormat.Materials;
using VfxEditor.Formats.ShpkFormat.Nodes;
using VfxEditor.Formats.ShpkFormat.Shaders;
using VfxEditor.Parsing;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;

namespace VfxEditor.Standalone.Checks {
    public static partial class FlatCheck {
        private static int Shpk( Action<string> wrong ) {
            var (parts, files, skipped, steps, dice) = (0, 0, 0, 0, new Random( 7 ));
            var (slowest, slowFile, words, slowAgain) = (0.0, "", 0.0, 0.0);
            foreach( var path in List( "common_shpk" ) ) {
                var data = FormatRegistry.ReadBytes( path, out _ );
                var file = ( ShpkFile )FormatRegistry.Parse( data, path, verify: false );
                var before = file.ToBytes();
                if( !before.AsSpan().SequenceEqual( data ) ) { skipped++; continue; }
                files++;

                // Each part has one row, under the heading of its list
                var rows = ShpkPage.Rows( file );
                var time = double.MaxValue;
                for( var i = 0; i < 3; i++ ) {
                    var watch = Stopwatch.StartNew();
                    ShpkPage.Rows( file );
                    time = Math.Min( time, watch.Elapsed.TotalMilliseconds );
                }
                var remake = ShpkPage.Again( file );
                remake();
                var timeAgain = double.MaxValue;
                for( var i = 0; i < 3; i++ ) {
                    var watch = Stopwatch.StartNew();
                    remake();
                    timeAgain = Math.Min( timeAgain, watch.Elapsed.TotalMilliseconds );
                }
                slowAgain = Math.Max( slowAgain, timeAgain );
                if( path.EndsWith( "/character.shpk" ) ) Console.WriteLine( $"character.shpk: {rows.Count} rows, {time:0.0} ms the first time, {timeAgain:0.0} ms after a change" );
                if( time > slowest ) (slowest, slowFile) = (time, $"{path}, {rows.Count} rows");
                var lists = Lists( file );
                var wanted = lists.SelectMany( l => l.Items ).ToHashSet( ReferenceEqualityComparer.Instance );
                var headings = lists.Select( l => l.List ).Append( file.Aliases ).ToHashSet( ReferenceEqualityComparer.Instance );
                object under = null;
                foreach( var row in rows ) {
                    if( headings.Contains( row.Item ) ) { under = row.Item; continue; }
                    if( !wanted.Remove( row.Item ) ) wrong( $"{path}: a row too many, {row.Name}" );
                    if( row.Item is not ShpkNodeAliasSubCluster && !lists.Exists( l => l.List == under && l.Items.Contains( row.Item ) ) ) wrong( $"{path}: {row.Name} is not under its heading" );
                    if( row.Draw == null ) wrong( $"{path}: {row.Name} has no settings" );
                }
                foreach( var missing in wanted.Take( 3 ) ) wrong( $"{path}: no row for a {missing.GetType().Name}" );
                if( file.Aliases.Count > 0 && rows.Find( r => r.Item == file.Aliases )?.About != $"{file.Aliases.Count}" ) wrong( $"{path}: the aliases are not shown" );
                parts += rows.Count + file.Aliases.Count;

                // Found by selector, and by the values of its keys; the values shown are what the file has for them
                var clock = Stopwatch.StartNew();
                foreach( var row in rows ) row.WordsLater?.Invoke();
                words = Math.Max( words, clock.Elapsed.TotalMilliseconds );
                foreach( var row in rows.Where( r => r.Item is ShpkNode ).Take( 50 ) ) {
                    var node = ( ShpkNode )row.Item;
                    if( row.Name != $"0x{node.Selector.Value:X8}" || node.KeyValues.Any( v => !row.WordsLater().Contains( $"0x{v:X8}" ) ) ) wrong( $"{path}: {row.Name} is not found by its selector and keys" );
                }
                if( file.Aliases.Count > 0 ) {
                    var alias = file.Aliases[dice.Next( file.Aliases.Count )];
                    var (byText, byNode) = (ShpkPage.Find( file.Aliases, $"0x{alias.Selector.Value:X8}" ), ShpkPage.Find( file.Aliases, $"#{alias.NodeIdx.Value}" ));
                    if( !byText.Exists( i => file.Aliases[i] == alias ) || !byNode.Exists( i => file.Aliases[i] == alias ) || byNode.Exists( i => file.Aliases[i].NodeIdx.Value != alias.NodeIdx.Value ) ) wrong( $"{path}: an alias is not found" );
                }

                if( file.Nodes.Count( n => file.SelectorOf( n ) != n.Selector.Value ) is > 0 and var other ) wrong( $"{path}: {other} selectors are not made as thought" );

                // Everything that can be done to one of each kind, each one step
                var todo = new List<(string Name, Action Do)>();
                foreach( var (text, act) in ShpkPage.Adds( file ) ) todo.Add( ($"add {text}", act) );
                foreach( var kind in rows.Where( r => r.Delete != null ).GroupBy( r => r.Kind ) ) {
                    var row = kind.ElementAt( dice.Next( kind.Count() ) );
                    todo.Add( ($"delete {row.Name}", row.Delete) );
                }
                if( rows.Find( r => r.Duplicate != null ) is { } twice ) todo.Add( ("duplicate a node", twice.Duplicate) );
                if( file.Nodes.Count > 0 ) {
                    var node = file.Nodes[^1];
                    var key = file.KeyGroups.Select( g => g.Values( node ) ).First( v => v.Count > 0 );
                    todo.Add( ("a key's value", () => key[0].Id.Update( 0x12345678 )) );
                    todo.Add( ("a node made to fit", () => {
                        key.RemoveAt( key.Count - 1 );
                        var lost = file.Fits( node );
                        var fit = file.Fit( node );
                        if( lost || !file.Fits( node ) ) wrong( $"{path}: a node without all values was not seen or not mended" );
                        CommandManager.Add( new CompoundCommand( [new ParsedSimpleCommand<uint>( key[^1].Id, 5 )] ) );
                    }) );
                }
                if( file.MaterialParameters.Count > 0 ) {
                    var p = file.MaterialParameters.Find( m => m.Default?.Any( v => v != 0 ) == true ) ?? file.MaterialParameters[0]; // one whose numbers would be missed
                    todo.Add( ("another size", () => p.Size.Update( p.Size.Value == MaterialParameterSize.Vector4 ? MaterialParameterSize.Float : MaterialParameterSize.Vector4 )) );
                }
                if( file.PixelShaders.Count > 0 ) {
                    var temp = Path.Combine( Path.GetTempPath(), $"flat-{Environment.ProcessId}.dxbc" );
                    todo.Add( ("another program", () => {
                        File.WriteAllBytes( temp, file.VertexShaders[0].Program );
                        try { file.PixelShaders[0].ReplaceWith( temp, CommandManager.Current ); }
                        finally { File.Delete( temp ); }
                    }) );
                }
                if( files == 1 && file.PixelShaders.Count > 0 ) { // from source once: the compiler is a program of its own
                    var temp = Path.Combine( Path.GetTempPath(), $"flat-{Environment.ProcessId}.hlsl" );
                    todo.Add( ("a program from source", () => {
                        File.WriteAllText( temp, "float4 main( float4 at : SV_Position ) : SV_Target { return at * 0.123; }" );
                        try { if( !file.PixelShaders[0].ReplaceWith( temp, CommandManager.Current ) ) wrong( $"{path}: HLSL was not compiled" ); }
                        finally { File.Delete( temp ); }
                    }) );
                }
                // The mending above takes a value away by hand, so it goes last and alone
                var mend = todo.Find( t => t.Name == "a node made to fit" );
                todo.Remove( mend );
                CommandManager.Push( file.Command );
                try {
                    foreach( var (name, act) in todo ) {
                        if( before.Length > 300_000 ) break; // these only all at once, below
                        act();
                        var after = file.ToBytes();
                        if( after.AsSpan().SequenceEqual( before ) ) wrong( $"{path}: {name}: nothing changed" );
                        Again( name, after );
                        CommandManager.Undo();
                        if( file.Command.CanUndo ) wrong( $"{path}: {name}: more than one step" );
                        if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) wrong( $"{path}: {name}: undone, the file is another" );
                        CommandManager.Redo();
                        if( !file.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{path}: {name}: done again, the file is another" );
                        CommandManager.Undo();
                    }
                    foreach( var (_, act) in todo ) act();
                    steps += todo.Count;
                    var all = file.ToBytes();
                    Again( "everything", all );
                    foreach( var _ in todo ) CommandManager.Undo();
                    if( file.Command.CanUndo || !file.ToBytes().AsSpan().SequenceEqual( before ) ) wrong( $"{path}: all undone, the file is another" );
                    foreach( var _ in todo ) CommandManager.Redo();
                    if( !file.ToBytes().AsSpan().SequenceEqual( all ) ) wrong( $"{path}: all done again, the file is another" );
                    foreach( var _ in todo ) CommandManager.Undo();
                    mend.Do?.Invoke();
                    Again( "a node made to fit", file.ToBytes() );
                }
                finally { CommandManager.Pop(); }

                void Again( string what, byte[] bytes ) {
                    try {
                        var again = ( ShpkFile )FormatRegistry.Parse( bytes, path, verify: false );
                        if( !again.ToBytes().AsSpan().SequenceEqual( bytes ) ) wrong( $"{path}: {what}: saved and read again it is another" );
                        if( ShpkPage.Rows( again ).Count != ShpkPage.Rows( file ).Count ) wrong( $"{path}: {what}: other rows after saving" );
                    }
                    catch( Exception e ) { wrong( $"{path}: {what}: cannot be read again, {e.Message}" ); }
                }
            }

            // Single shaders have no list; the changes of their page
            var singles = 0;
            foreach( var path in List( "common_shcd" ) ) {
                var data = FormatRegistry.ReadBytes( path, out _ );
                var file = ( ShcdFile )FormatRegistry.Parse( data, path, verify: false );
                if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) { skipped++; continue; }
                singles++;
                CommandManager.Push( file.Command );
                CommandManager.Add( new ListAddCommand<ShpkParameterInfo>( file.Shader.Constants, new( file.Shader.Type, "g_Test", 0, 3, 1 ) ) );
                var after = file.ToBytes();
                if( !FormatRegistry.Parse( after, path, verify: false ).ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{path}: saved and read again it is another" );
                CommandManager.Undo();
                CommandManager.Pop();
                if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) wrong( $"{path}: undone, the file is another" );
            }
            if( files == 0 || singles == 0 ) wrong( "no file was looked at" );
            Console.WriteLine( $"shpk: {files} packages, {singles} single shaders, {skipped} skipped (not written back the same by the parser), {steps} changes; rows at most {slowest:0.0} ms ({slowFile}), after a change {slowAgain:0.0} ms, search words at most {words:0.0} ms" );
            return parts;

            static IEnumerable<string> List( string name ) => File.ReadAllLines( Path.Combine( AppContext.BaseDirectory, "Files", name ) ).Select( l => l.Trim() ).Where( l => l.Length > 0 && Dalamud.GameFileExists( l ) );
        }

        private static List<(object List, HashSet<object> Items)> Lists( ShpkFile f ) {
            var all = new List<(object, HashSet<object>)>();
            void Of<T>( List<T> list, IEnumerable<object> inside = null ) where T : class => all.Add( (list, list.Cast<object>().Concat( inside ?? [] ).ToHashSet( ReferenceEqualityComparer.Instance )) );
            foreach( var shaders in new[] { f.VertexShaders, f.PixelShaders, f.HullShaders, f.DomainShaders, f.GeometryShaders } ) Of( shaders );
            Of( f.MaterialParameters );
            foreach( var used in new[] { f.Constants, f.Samplers, f.Textures, f.Resources } ) Of( used );
            foreach( var (keys, _) in f.KeyGroups ) Of( keys );
            Of( f.Nodes );
            Of( f.NodeAliasClusters, f.NodeAliasClusters.SelectMany( c => c.SubClusters ) );
            return all;
        }
    }
}
