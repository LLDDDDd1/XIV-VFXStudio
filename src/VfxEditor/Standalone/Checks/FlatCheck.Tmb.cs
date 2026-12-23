using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using VfxEditor.PapFormat;
using VfxEditor.Parsing;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using VfxEditor.TmbFormat;
using VfxEditor.TmbFormat.Entries;
using VfxEditor.TmbFormat.Tmfcs;
using VfxEditor.TmbFormat.Utils;

namespace VfxEditor.Standalone.Checks {
    public static partial class FlatCheck {
        /// <summary>Every timeline of the list (.tmb), then a spread of animation files with the timelines in them.</summary>
        private static int Tmb( Action<string> wrong ) {
            var (parts, skipped, files, steps) = (0, 0, 0, 0);
            var dice = new Random( 7 );
            static string List( string name ) => Path.Combine( AppContext.BaseDirectory, "Files", name );
            foreach( var path in File.ReadAllLines( List( "common_tmb" ) ) ) {
                if( !Dalamud.GameFileExists( path ) ) continue;
                var data = FormatRegistry.ReadBytes( path, out _ );
                var file = ( TmbFile )FormatRegistry.Parse( data, path, verify: false );
                if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) { skipped++; continue; }
                files++;
                parts += TimelineRows( path, file, TmbPage.Rows( file ), wrong );
                steps += TimelineSteps( path, file, file, () => TmbPage.Rows( file ), b => FormatRegistry.Parse( b, path, verify: false ), dice, wrong );
            }
            Console.WriteLine( $"  .tmb: {files} files, {skipped} skipped, {parts} parts, {steps} changes undone" );

            var (papParts, papSteps, papFiles, papSkipped, most) = (0, 0, 0, 0, 0);
            string[] always = ["chara/human/c0101/animation/a0001/bt_common/resident/idle.pap", "chara/human/c0101/animation/a0001/bt_common/resident/action.pap", "chara/human/c0101/animation/f0002/resident/face.pap", "chara/monster/m0001/animation/a0001/bt_common/resident/monster.pap"];
            foreach( var path in always.Concat( File.ReadAllLines( List( "common_pap" ) ).Where( ( _, i ) => i % 40 == 0 ) ).Distinct() ) {
                if( !Dalamud.GameFileExists( path ) ) continue;
                var data = FormatRegistry.ReadBytes( path, out _ );
                var file = ( PapFile )FormatRegistry.Parse( data, path, verify: false );
                if( !file.ToBytes().AsSpan().SequenceEqual( data ) ) { papSkipped++; continue; } // the movement is kept as it was read, so this is about the rest
                papFiles++;
                var rows = PapPage.Rows( file );
                most = Math.Max( most, rows.Count );
                if( rows.Count( r => r.Item == file ) != 1 ) wrong( $"{path}: no row for the file" );
                foreach( var item in file.Animations ) {
                    var at = rows.FindIndex( r => r.Item == item );
                    if( at < 0 || rows.Count( r => r.Item == item ) != 1 ) { wrong( $"{path}: {item.GetName()} has not one row" ); continue; }
                    papParts += 1 + TimelineRows( $"{path} {item.GetName()}", item.Tmb, [.. rows.Skip( at + 1 ).TakeWhile( r => r.Depth > 0 )], wrong );
                }
                PapFile Again( byte[] b ) => ( PapFile )FormatRegistry.Parse( b, path, verify: false );
                var one = file.Animations[dice.Next( file.Animations.Count )];
                papSteps += TimelineSteps( path, file, one.Tmb, () => PapPage.Rows( file ), Again, dice, wrong );
                if( file.Havok.Length < 16 ) continue;
                FlatRow Row( PapAnimation item ) => PapPage.Rows( file ).Find( r => r.Item == item );
                var (count, name) = (file.Animations.Count, one.GetName());
                papSteps += Step( $"{path}: copy {name}", file, Row( one ).Duplicate, Again, wrong, () => file.Animations.Count == count + 1 && PapPage.Rows( file ).Count( r => r.Item is PapAnimation ) == count + 1 );
                if( count > 1 ) papSteps += Step( $"{path}: delete {name}", file, Row( one ).Delete, Again, wrong, () => file.Animations.Count == count - 1 && Row( one ) == null );
            }
            Console.WriteLine( $"  .pap: {papFiles} files, {papSkipped} skipped, {papParts} parts, {papSteps} changes undone, at most {most} rows" );
            return parts + papParts;
        }

        /// <summary>One row for each part, under what it is in, and every value of an entry among its settings.</summary>
        private static int TimelineRows( string what, TmbFile file, List<FlatRow> rows, Action<string> wrong ) {
            var parts = file.Actors.Concat<object>( file.AllTracks ).Concat( file.AllEntries ).ToList();
            var count = rows.GroupBy( r => r.Item ).ToDictionary( g => g.Key, g => g.Count() );
            foreach( var part in parts ) if( count.GetValueOrDefault( part ) != 1 ) wrong( $"{what}: {count.GetValueOrDefault( part )} rows for {part.GetType().Name} {( ( TmbItemWithId )part ).Id}" );
            foreach( var row in rows ) if( row.Item is not TmbPage.Part && !parts.Contains( row.Item ) || row.Draw == null || count[row.Item] != 1 ) wrong( $"{what}: a row for nothing: {row.Name}" );
            if( count.GetValueOrDefault( new TmbPage.Part( file, "settings" ) ) != 1 ) wrong( $"{what}: no row for the settings" );
            for( var i = 0; i < rows.Count; i++ ) {
                object above = null;
                for( var j = i - 1; j >= 0 && above == null; j-- ) if( rows[j].Depth < rows[i].Depth ) above = rows[j].Item;
                if( rows[i].Item is Tmfc ) continue;
                if( rows[i].Item is TmbEntry entry ) {
                    if( above is not Tmtr track || !track.Entries.Contains( entry ) ) wrong( $"{what}: {entry.Magic} is not under its track" );
                    var values = new List<object>();
                    for( var type = entry.GetType(); type != typeof( TmbEntry ); type = type.BaseType ) values.AddRange( type.GetFields( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly ).Select( f => f.GetValue( entry ) ).OfType<ParsedBase>() );
                    var shown = entry.Settings.ToList();
                    if( shown.Count != shown.Distinct().Count() || shown.Except( values ).Any() || values.Except( shown ).Count() is var gone && gone != ( entry is C094 && shown.Count == 5 ? 5 : 0 ) ) wrong( $"{what}: {entry.Magic} shows {shown.Count} of {values.Count} values" );
                }
                else if( rows[i].Item is Tmtr track && file.Actors.Find( a => a.Tracks.Contains( track ) ) is { } actor && above != actor ) wrong( $"{what}: a track is not under its actor" );
            }
            return parts.Count;
        }

        /// <summary>One change of each kind, taken back each time.</summary>
        private static int TimelineSteps( string path, FileManager.FileManagerFile whole, TmbFile file, Func<List<FlatRow>> rows, Func<byte[], FileManager.FileManagerFile> read, Random dice, Action<string> wrong ) {
            T Any<T>( IEnumerable<T> from ) where T : class => from.ToList() is { Count: > 0 } all ? all[dice.Next( all.Count )] : null;
            FlatRow Row( object item ) => rows().Find( r => Equals( r.Item, item ) );
            var missing = false;
            TimelineRows( path, file, [.. rows().Where( r => r.Item is TmbItem item && item.File == file || r.Item is TmbPage.Part part && part.File == file )], _ => missing = true );
            if( missing ) return 0; // said already
            var steps = 0;
            void Try( string what, Action act, Func<bool> done, bool alike = false ) {
                var curves = file.AllEntries.Where( e => e.CurveId != null ).Select( e => (Entry: e, Curve: file.Tmfcs.Find( c => c.Id == e.CurveId.Value )) ).Where( e => e.Curve != null ).ToList();
                steps += Step( $"{path}: {what}", whole, act, read, wrong, () => {
                    TimelineRows( $"{path}: after {what}", file, [.. rows().Where( r => r.Item is TmbItem item && item.File == file || r.Item is TmbPage.Part part && part.File == file )], wrong );
                    foreach( var (entry, curve) in curves ) if( file.AllEntries.Contains( entry ) && entry.CurveId.Value != ( file.Tmfcs.Contains( curve ) ? curve.Id : 0 ) ) wrong( $"{path}: after {what} {entry.Magic} points to another curve" );
                    return done();
                }, alike );
            }
            static byte[] Bytes( TmbEntry entry ) { var bytes = entry.ToBytes(); bytes[8] = bytes[9] = 0; return bytes; } // without its id

            var tracks = file.Actors.SelectMany( a => a.Tracks ).ToList();
            if( Any( file.AllTracks.SelectMany( t => t.Entries ) ) is { } one ) {
                var from = file.AllTracks.Find( t => t.Entries.Contains( one ) );
                var count = from.Entries.Count;
                Try( $"delete {one.Magic}", Row( one ).Delete, () => Row( one ) == null && from.Entries.Count == count - 1 );
                Try( $"copy {one.Magic}", Row( one ).Duplicate, () => from.Entries.Count == count + 1 && Bytes( from.Entries[^1] ).AsSpan().SequenceEqual( Bytes( one ) ) );
                var type = TmbUtils.ItemTypes.ElementAt( dice.Next( TmbUtils.ItemTypes.Count ) ).Value.Type;
                var place = from.Entries.IndexOf( one );
                Try( $"{one.Magic} to {type.Name}", () => from.ChangeType( one, type ), () => from.Entries[place].GetType() == type && from.Entries[place].Time.Value == one.Time.Value && !file.AllEntries.Contains( one ) );
                Try( $"new {type.Name}", () => from.AddEntry( type ), () => from.Entries[^1].GetType() == type );
                if( Any( tracks.Where( t => t != from ) ) is { } other ) {
                    Try( $"{one.Magic} onto another track", Row( other ).Take( one ), () => !from.Entries.Contains( one ) && other.Entries[^1] == one );
                    if( Any( other.Entries ) is { } beside ) Try( $"{one.Magic} beside {beside.Magic}", Row( beside ).Take( one ), () => other.Entries.IndexOf( one ) == other.Entries.IndexOf( beside ) + 1 );
                }
            }
            if( Any( file.AllTracks.Where( t => t.Entries.Count > 1 ) ) is { } longer ) {
                var (a, b) = (dice.Next( longer.Entries.Count ), dice.Next( longer.Entries.Count - 1 ));
                if( b >= a ) b++;
                var moved = longer.Entries[a];
                Try( $"move {moved.Magic} {a} to {b}", () => Row( moved ).Move( a, b ), () => longer.Entries[b] == moved && file.AllEntries.Where( longer.Entries.Contains ).SequenceEqual( longer.Entries ) );
            }
            if( Any( tracks ) is { } track ) {
                var actor = file.Actors.Find( a => a.Tracks.Contains( track ) );
                var count = actor.Tracks.Count;
                Try( "delete a track", Row( track ).Delete, () => Row( track ) == null && !track.Entries.Any( file.AllEntries.Contains ) );
                Try( "copy a track", Row( track ).Duplicate, () => actor.Tracks.Count == count + 1 && actor.Tracks[^1].Condition == track.Condition && actor.Tracks[^1].Entries.Select( e => Convert.ToHexString( Bytes( e ) ) ).SequenceEqual( track.Entries.Select( e => Convert.ToHexString( Bytes( e ) ) ) ) );
                if( count > 1 ) {
                    var (a, b) = (actor.Tracks.IndexOf( track ), ( actor.Tracks.IndexOf( track ) + 1 + dice.Next( count - 1 ) ) % count);
                    Try( $"move track {a} to {b}", () => Row( track ).Move( a, b ), () => actor.Tracks[b] == track, alike: track.Entries.Count == 0 ); // empty tracks are all the same
                }
                if( Any( file.Actors.Where( a => a != actor ) ) is { } away ) Try( "a track to another actor", Row( away ).Take( track ), () => away.Tracks[^1] == track && actor.Tracks.Count == count - 1 );
            }
            if( Any( file.Actors ) is { } gone ) {
                Try( "delete an actor", Row( gone ).Delete, () => Row( gone ) == null && !file.AllTracks.Any( gone.Tracks.Contains ) );
                Try( "new track", gone.AddTrack, () => Row( gone.Tracks[^1] ) != null );
            }
            Try( "new actor", file.ActorsDropdown.OnNew, () => Row( file.Actors[^1] ) != null );
            Try( "new F-curve", file.TmfcDropdown.OnNew, () => Row( file.Tmfcs[^1] ) != null );
            if( Any( file.Tmfcs ) is { } curve ) Try( "delete an F-curve", () => file.TmfcDropdown.Delete( curve ), () => Row( curve ) == null );
            if( file.AllEntries.OfType<C094>().FirstOrDefault() is { } fade ) {
                var extra = fade.Settings.OfType<ParsedBool>().First( s => s.Name == "Extra Data" );
                Try( "the extra data of an entry", () => extra.Update( !extra.Value ), () => true );
            }
            return steps;
        }

        /// <summary>A change is one step; undo gives the bytes back, redo the change, and saved and read again it is the same.</summary>
        private static int Step( string what, FileManager.FileManagerFile file, Action act, Func<byte[], FileManager.FileManagerFile> read, Action<string> wrong, Func<bool> done, bool alike = false ) {
            CommandManager.Push( file.Command );
            try {
                var (before, changes) = (file.ToBytes(), file.Command.Changes);
                act();
                if( file.Command.Changes != changes + 1 ) { wrong( $"{what}: {file.Command.Changes - changes} steps instead of one" ); return 1; }
                if( !done() ) wrong( $"{what}: not what was asked for" );
                var after = file.ToBytes();
                if( !alike && after.AsSpan().SequenceEqual( before ) ) wrong( $"{what}: nothing changed" );
                if( !read( after ).ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{what}: saved and read again it is another" );
                CommandManager.Undo();
                if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) wrong( $"{what}: undo does not give the file back" );
                CommandManager.Redo();
                if( !file.ToBytes().AsSpan().SequenceEqual( after ) ) wrong( $"{what}: redo gives something else" );
                CommandManager.Undo();
                if( !file.ToBytes().AsSpan().SequenceEqual( before ) ) wrong( $"{what}: the second undo does not give the file back" );
            }
            catch( Exception e ) { wrong( $"{what}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split( '\n' ).FirstOrDefault( l => l.Contains( ".cs:" ) )?.Trim()}" ); }
            finally { CommandManager.Pop(); }
            return 1;
        }
    }
}
