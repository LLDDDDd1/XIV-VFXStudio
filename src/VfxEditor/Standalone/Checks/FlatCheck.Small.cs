using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.FileManager;
using VfxEditor.Formats.KdbFormat;
using VfxEditor.Formats.KdbFormat.Nodes;
using VfxEditor.Formats.KdbFormat.Nodes.Types.Effector;
using VfxEditor.Formats.KdbFormat.Nodes.Types.Source;
using VfxEditor.Formats.KdbFormat.Nodes.Types.TargetConstraint;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Formats.MdlFormat.Box;
using VfxEditor.Formats.MdlFormat.Mesh;
using VfxEditor.Formats.MdlFormat.Mesh.TerrainShadow;
using VfxEditor.Formats.MtrlFormat;
using VfxEditor.Formats.MtrlFormat.Shader;
using VfxEditor.Formats.SkpFormat;
using VfxEditor.Formats.SkpFormat.LookAt;
using VfxEditor.Formats.SkpFormat.Slope;
using VfxEditor.ScdFormat;
using VfxEditor.SklbFormat;
using VfxEditor.SklbFormat.Layers;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using VfxEditor.Ui.NodeGraphViewer.Commands;
using VfxEditor.Utils;

namespace VfxEditor.Standalone.Checks {
    public static partial class FlatCheck {
        /// <summary>.scd .mtrl .mdl .sklb .skp .kdb</summary>
        private static int Small( Action<string> wrong ) {
            var parts = 0;
            var tally = new SortedDictionary<string, (int Files, int Rows, int Done, int Skipped)>();
            var dice = new Random( 7 );
            foreach( var path in SmallFiles() ) {
                FileManagerFile file = null;
                var kind = path[( path.LastIndexOf( '.' ) + 1 )..];
                var (files, rowsSeen, done, skipped) = tally.GetValueOrDefault( kind );
                try {
                    var data = FormatRegistry.ReadBytes( path, out _ );
                    file = FormatRegistry.Parse( data, path, verify: true );
                    var before = file.ToBytes();
                    // Only what the parser reads back the same can be compared after a save
                    if( file.Verified == VerifiedStatus.ERROR || !SavedAgain( before, path ).AsSpan().SequenceEqual( before ) ) {
                        tally[kind] = (files, rowsSeen, done, skipped + 1);
                        continue;
                    }
                    var rows = RowsOf( file );
                    if( rows != null ) {
                        var shown = rows.Where( r => r.Draw != null ).ToList();
                        foreach( var twice in rows.GroupBy( r => r.Item ).Where( g => g.Count() > 1 ) ) wrong( $"{path}: {twice.First().Name} has {twice.Count()} rows" );
                        foreach( var row in rows.Where( r => r.Name.Length == 0 ) ) wrong( $"{path}: a {row.Kind} without a name" );
                        var there = shown.Select( r => r.Item ).ToHashSet( ReferenceEqualityComparer.Instance );
                        var inFile = PartsOf( file );
                        foreach( var missing in inFile.Where( p => !there.Contains( p ) ).Take( 3 ) ) wrong( $"{path}: a {missing.GetType().Name} has no row" );
                        foreach( var extra in there.Where( p => p is not Formats.MdlFormat.Lod.MdlExtraLod && !inFile.Contains( p ) ).Take( 3 ) ) wrong( $"{path}: the row of a {extra.GetType().Name} that is not in the file" );
                        parts += shown.Count;
                        rowsSeen += shown.Count;
                    }

                    CommandManager.Push( file.Command );
                    try {
                        foreach( var (what, act) in ActionsOf( file, rows ?? [], dice ) ) {
                            var steps = file.Command.Changes;
                            act();
                            if( file.Command.Changes != steps + 1 ) { wrong( $"{path}: {what} is {file.Command.Changes - steps} steps" ); continue; }
                            var after = file.ToBytes();
                            if( RowsOf( file ) is { } now ) {
                                var there = now.Where( r => r.Draw != null ).Select( r => r.Item ).ToHashSet( ReferenceEqualityComparer.Instance );
                                if( PartsOf( file ).Any( p => !there.Contains( p ) ) ) wrong( $"{path}: after {what} a part has no row" );
                            }
                            CommandManager.Undo();
                            if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) { wrong( $"{path}: undo of {what} does not give the file back" ); break; }
                            CommandManager.Redo();
                            if( !file.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{path}: redo of {what} is another change" );
                            if( !SavedAgain( after, path ).AsSpan().SequenceEqual( after ) ) wrong( $"{path}: after {what}, saved and read again it is another" );
                            CommandManager.Undo();
                            done++;
                        }
                    }
                    finally { CommandManager.Pop(); }
                    tally[kind] = (files + 1, rowsSeen, done, skipped);
                }
                catch( Exception problem ) { wrong( $"{path}: {problem.GetType().Name} {problem.Message} {string.Join( " < ", ( problem.StackTrace ?? "" ).Split( '\n' ).Where( l => l.Contains( "VfxEditor" ) ).Take( 3 ).Select( l => l.Trim().Split( ' ' )[1].Split( '(' )[0] ) )}" ); }
                finally { file?.Dispose(); }
            }
            foreach( var (kind, (files, seen, done, skipped)) in tally ) Console.WriteLine( $"  .{kind}: {files} files, {seen} rows, {done} changes done, undone and saved; {skipped} files the parser does not give back" );
            foreach( var kind in new[] { "scd", "mtrl", "mdl", "sklb", "skp", "kdb" } ) if( tally.GetValueOrDefault( kind ).Done == 0 ) wrong( $"no .{kind} was changed" );
            if( tally.GetValueOrDefault( "kdb" ).Skipped > 0 ) wrong( ".kdb files are not given back as they were" );
            KdbNumbers( wrong );
            return parts;
        }

        /// <summary>An expression asks for its inputs by number: cutting one leaves the others theirs, and what is joined next takes the free one.</summary>
        private static void KdbNumbers( Action<string> wrong ) {
            const string path = "chara/human/c0101/skeleton/face/f0002/kdi_c0101f0002.kdb";
            var data = FormatRegistry.ReadBytes( path, out _ );
            var kdb = ( KdbFile )FormatRegistry.Parse( data, path, verify: false );
            CommandManager.Push( kdb.Command );
            try {
                var slot = kdb.Nodes.SelectMany( n => n.Inputs ).First( s => s.GetConnections().Select( s.NumberOf ).Max() >= s.GetConnections().Count );
                string Now() => string.Join( ",", slot.GetConnections().Select( s => slot.NumberOf( s ) ) );
                var start = Now();
                var cut = slot.GetConnections()[1];
                CommandManager.Add( new NodeSlotCommand( slot, cut, false ) );
                var rest = Now();
                if( rest != string.Join( ",", start.Split( ',' ).Where( ( _, i ) => i != 1 ) ) ) wrong( $"cutting an input of {start} leaves {rest}" );
                var other = kdb.Nodes.SelectMany( n => n.Outputs ).First( s => s != cut && !slot.GetConnections().Contains( s ) && s.Node != slot.Node );
                CommandManager.Add( new NodeSlotCommand( slot, other, true ) );
                if( slot.NumberOf( other ) != 1 ) wrong( $"another input in its place is number {slot.NumberOf( other )}, not 1" );
                CommandManager.Undo(); CommandManager.Undo();
                if( Now() != start || !kdb.ToBytes().AsSpan().SequenceEqual( data ) ) wrong( $"undone the inputs are {Now()}, not {start}" );
                CommandManager.Redo(); CommandManager.Redo();
                if( slot.NumberOf( other ) != 1 ) wrong( "done again it has another number" );
            }
            finally { CommandManager.Pop(); kdb.Dispose(); }
        }

        private static byte[] SavedAgain( byte[] data, string path ) {
            var again = FormatRegistry.Parse( data, path, verify: false );
            try { return again.ToBytes(); }
            finally { again.Dispose(); }
        }

        private static IEnumerable<string> SmallFiles() {
            var paths = new List<string> { "music/ffxiv/bgm_system_title.scd", "sound/system/SE_UI.scd", "sound/battle/wep/2katana_02.scd", "sound/battle/mon/13250.scd", "sound/battle/mon/3388.scd",
                "sound/strm/gaya_fate_01.scd", "sound/strm/gaya_lestarea_01.scd", "sound/strm/gaya_village_01.scd", "chara/accessory/a0008/model/c0101a0008_ear.mdl",
                // With the meshes of the extra levels
                "bg/ffxiv/fst_f1/twn/common/bgparts/f1t1_ia1_win_ls.mdl", "bg/ex2/01_gyr_g3/fld/g3f1/bgparts/g3f1_a0_lsf01.mdl", "bg/ex3/01_nvt_n4/fld/n4f1/bgparts/n4f1_w1_stc02.mdl" };
            paths.AddRange( Enumerable.Range( 1, 14000 ).Select( i => $"sound/battle/mon/{i}.scd" ).Where( Dalamud.GameFileExists ).Where( ( _, i ) => i % 40 == 0 ) );
            foreach( var race in new[] { "0101", "0201", "0401", "0701", "0801", "1101", "1301", "1401", "1501", "1801" } ) {
                foreach( var kind in new[] { "skl_c{0}b0001.sklb", "skl_c{0}b0001.skp", "kdi_c{0}b0001.kdb" } ) paths.Add( $"chara/human/c{race}/skeleton/base/b0001/" + string.Format( kind, race ) );
                paths.Add( $"chara/human/c{race}/skeleton/face/f0002/kdi_c{race}f0002.kdb" );
                foreach( var top in new[] { 188, 778, 6188 } ) paths.Add( $"chara/human/c{race}/skeleton/top/t{top:D4}/kdi_c{race}t{top:D4}.kdb" );
            }
            for( var m = 1; m <= 40; m++ ) {
                paths.Add( $"chara/monster/m{m:D4}/skeleton/base/b0001/skl_m{m:D4}b0001.skp" );
                if( m % 4 == 1 ) paths.Add( $"chara/monster/m{m:D4}/skeleton/base/b0001/skl_m{m:D4}b0001.sklb" );
                if( m % 5 == 1 ) paths.Add( $"chara/monster/m{m:D4}/obj/body/b0001/model/m{m:D4}b0001.mdl" );
                paths.Add( $"chara/equipment/e{m:D4}/material/v0001/mt_c0101e{m:D4}_top_a.mtrl" );
            }
            // Places have the models with water, shadows and more levels of detail
            foreach( var place in new[] { "ffxiv/sea_s1/twn/s1t1", "ffxiv/fst_f1/fld/f1f1", "ffxiv/wil_w1/fld/w1f1", "ex1/01_roc_r2/fld/r2f1" } ) {
                try {
                    var text = Encoding.ASCII.GetString( FormatRegistry.ReadBytes( $"bg/{place}/level/bg.lgb", out _ ) );
                    var found = Regex.Matches( text, @"bg[a-z]*/[a-z0-9_/]+\.mdl" ).Select( m => m.Value ).Distinct().ToList();
                    paths.AddRange( found.Where( ( _, i ) => i % Math.Max( 1, found.Count / 12 ) == 0 ) );
                }
                catch( System.IO.FileNotFoundException ) { }
                paths.Add( $"bg/{place}/bgplate/0001.mdl" );
            }
            return paths.Distinct().Where( Dalamud.GameFileExists );
        }

        private static List<FlatRow> RowsOf( FileManagerFile file ) => file switch {
            ScdFile scd => ScdPage.Rows( scd ),
            SkpFile skp => SkpPage.Rows( skp ),
            MdlFile mdl => [.. MdlPage.BoxRows( mdl ), .. MdlPage.OtherRows( mdl )],
            _ => null
        };

        /// <summary>Every part the file has, found by looking through all of its fields and not by the lists the page uses.</summary>
        private static HashSet<object> PartsOf( FileManagerFile file ) {
            var found = new HashSet<object>( ReferenceEqualityComparer.Instance );
            var met = new HashSet<object>( ReferenceEqualityComparer.Instance );
            var usual = file is MdlFile mdl ? mdl.UsedLods.SelectMany( l => l.AllMeshes ).ToHashSet<object>( ReferenceEqualityComparer.Instance ) : null; // on the page of the meshes
            void Look( object item ) {
                if( item == null || item is string || item is Delegate || item is CommandManager || item.GetType().IsPrimitive || item is Array { Length: > 0 } a && a.GetType().GetElementType().IsPrimitive || !met.Add( item ) || usual?.Contains( item ) == true ) return;
                if( item is ScdSoundEntry or ScdTrackEntry or ScdTrackItem or ScdAttributeEntry or SklbLayer or SkpLookAtParam or SkpLookAtGroup or SkpLookAtGroupElement or SkpSlope or MdlBoundingBox or MdlTerrainShadowMesh or MdlTerrainShadowSubmesh or MdlMesh or MdlSubMesh ) found.Add( item );
                if( item is IEnumerable all ) { foreach( var one in all ) Look( one ); return; }
                for( var type = item.GetType(); type != null && type.Namespace?.StartsWith( "Vfx", StringComparison.OrdinalIgnoreCase ) == true; type = type.BaseType ) {
                    if( type.Namespace.Contains( ".Ui" ) || type.Namespace.Contains( "Parsing" ) || type.Namespace.Contains( "DirectX" ) || type.Namespace.Contains( "Music" ) ) break;
                    foreach( var field in type.GetFields( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly ) )
                        if( !field.FieldType.IsPointer && !field.FieldType.IsPrimitive ) Look( field.GetValue( item ) );
                }
            }
            Look( file );
            // Parts that are switched off are not written
            if( file is SkpFile skp ) found.RemoveWhere( p => p is SklbLayer ? !skp.HasAnimation : p is SkpSlope ? !skp.HasSlope : !skp.HasLookAt );
            return found;
        }

        private static List<T> Hidden<T>( object of, string name ) {
            for( var type = of.GetType(); type != null; type = type.BaseType )
                if( type.GetField( name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly ) is { } field ) return ( List<T> )field.GetValue( of );
            throw new MissingFieldException( name );
        }

        private static IEnumerable<(string, Action)> AddAndDelete<T>( string name, List<T> list, Func<T> made ) where T : class {
            yield return ($"adding a {name}", () => ListRows.Add( list, made() ));
            if( list.Count > 0 ) yield return ($"deleting a {name}", () => CommandManager.Add( new ListRemoveCommand<T>( list, list[0] ) ));
        }

        private static List<(string What, Action Act)> ActionsOf( FileManagerFile file, List<FlatRow> rows, Random dice ) {
            var all = new List<(string, Action)>();
            FlatRow Any( Func<FlatRow, bool> which ) { var some = rows.Where( which ).ToList(); return some.Count == 0 ? null : some[dice.Next( some.Count )]; }
            foreach( var kind in rows.Select( r => r.Kind ).Where( k => k.Length > 0 ).Distinct() ) {
                if( Any( r => r.Kind == kind && r.Delete != null ) is { } gone ) all.Add( ($"deleting {gone.Name}", gone.Delete) );
                if( Any( r => r.Kind == kind && r.Duplicate != null ) is { } twice ) all.Add( ($"duplicating {twice.Name}", twice.Duplicate) );
                if( Any( r => r.Kind == kind && r.Move != null ) is { } moved && Any( r => r != moved && ReferenceEquals( r.List, moved.List ) ) is { } onto ) all.Add( ($"moving {moved.Name} to {onto.Name}", () => moved.Move( moved.Index, onto.Index )) );
            }
            switch( file ) {
                case ScdFile scd:
                    all.Add( ("adding a sound", () => ScdPage.AddSound( scd )) );
                    all.Add( ("adding a track", () => ScdPage.AddTrack( scd )) );
                    if( scd.Tracks.Count > 0 ) {
                        var track = scd.Tracks[dice.Next( scd.Tracks.Count )];
                        all.Add( ("adding a command", () => ScdPage.AddCommand( track, null )) );
                        all.Add( ("adding a command after the end", () => ScdPage.AddCommand( track, track.Items[^1] )) );
                    }
                    if( scd.Sounds.Count > 0 ) all.AddRange( AddAndDelete( "played track", scd.Sounds[0].Tracks.Entries, () => new() ) );
                    break;
                case SkpFile skp:
                    if( skp.HasAnimation ) all.Add( ("adding a layer", () => ListRows.Add( skp.Animation.Layers, new SklbLayer( null ) )) );
                    if( skp.HasLookAt ) {
                        all.Add( ("adding parameters", () => ListRows.Add( skp.LookAt.Params, new SkpLookAtParam() )) );
                        all.Add( ("adding a group", () => ListRows.Add( skp.LookAt.Groups, new SkpLookAtGroup() )) );
                        if( skp.LookAt.Groups.Count > 0 ) all.Add( ("adding a bone", () => ListRows.Add( skp.LookAt.Groups[0].Elements, new SkpLookAtGroupElement() )) );
                    }
                    if( skp.HasSlope ) all.AddRange( AddAndDelete( "slope point", Hidden<SkpSlopePoint>( skp.Slope, "Points" ), () => new() ) );
                    break;
                case MdlFile mdl:
                    all.Add( ("adding a bone's box", () => ListRows.Add( mdl.BoneBoxes, new MdlBoneBoundingBox() )) );
                    all.Add( ("adding a box", () => ListRows.Add( mdl.UnknownBoxes, new MdlBoundingBox() )) );
                    break;
                case MtrlFile mtrl:
                    all.AddRange( AddAndDelete( "shader key", Hidden<MtrlKey>( mtrl, "Keys" ), () => new() ) );
                    all.AddRange( AddAndDelete( "sampler", Hidden<MtrlSampler>( mtrl, "Samplers" ), () => new( mtrl ) ) );
                    break;
                case SklbFile sklb:
                    var layers = Hidden<SklbLayers>( sklb );
                    all.AddRange( AddAndDelete( "layer", layers.Layers, () => new( sklb ) ) );
                    if( layers.Layers.Count > 0 ) all.AddRange( AddAndDelete( "layer's bone", layers.Layers[0].Bones, () => new( sklb ) ) );
                    break;
                case KdbFile kdb:
                    foreach( var kind in kdb.Nodes.GroupBy( n => n.Type ).ToList() ) { var node = kind.ElementAt( dice.Next( kind.Count() ) ); all.Add( ($"deleting a {kind.Key}", () => kdb.NodeGraph.Canvas.RemoveNode( node )) ); }
                    all.Add( ("adding a node", () => kdb.NodeGraph.AddToCanvas( new KdbNodeEffectorEZParamLinkLinear(), true )) );
                    if( kdb.Nodes.SelectMany( n => n.Inputs ).Where( s => s.GetConnections().Count > 0 ).OrderByDescending( s => s.GetConnections().Count ).FirstOrDefault() is { } joined ) {
                        // The node whose going takes most from another: that has to be there again after undo
                        var from = ( KdbNode )joined.GetConnections()[0].Node;
                        all.Add( ($"deleting a node of {joined.GetConnections().Count} joined to one input", () => kdb.NodeGraph.Canvas.RemoveNode( from )) );
                        all.Add( ("cutting a connection", () => CommandManager.Add( new NodeSlotCommand( joined, joined.GetConnections()[0], false ) )) );
                    }
                    if( kdb.Nodes.OfType<KdbNodeSource>().FirstOrDefault() is { } source ) all.AddRange( AddAndDelete( "source bone", source.Bones, () => new() ) );
                    if( kdb.Nodes.OfType<KdbNodeTargetConstraint>().FirstOrDefault() is { } target ) all.AddRange( AddAndDelete( "constraint bone", target.Bones, () => new() ) );
                    break;
            }
            return all;
        }

        private static T Hidden<T>( object of ) where T : class => ( T )of.GetType().GetFields( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic ).First( f => f.FieldType == typeof( T ) ).GetValue( of );
    }
}
