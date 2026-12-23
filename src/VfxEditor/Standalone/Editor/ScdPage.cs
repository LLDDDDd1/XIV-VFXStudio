using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using VfxEditor.ScdFormat;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// How a sound file is played: its sounds, their tracks with every command, and the attributes, in one list. The
    /// recordings have a page of their own (<see cref="ScdQuick"/>).
    /// </summary>
    public static class ScdPage {
        private const string Sounds = "声音¦Sounds", Tracks = "轨道¦Tracks", Attributes = "属性¦Attributes";
        private static readonly ConditionalWeakTable<ScdFile, FlatList> Lists = [];

        private static bool IsEnd( ScdTrackItem item ) => item.Type.Value is TrackCmd.End or TrackCmd.MidiEnd or TrackCmd.EndForLoop;
        private static string NameOf( Enum value ) => Gui.Choice( value ) ?? value.ToString().Replace( '_', ' ' );
        private static string Some( IEnumerable<int> numbers ) {
            var all = numbers.Distinct().Order().ToList();
            return string.Join( ", ", all.Take( 6 ) ) + ( all.Count > 6 ? "…" : "" );
        }

        public static List<FlatRow> Rows( ScdFile file ) {
            var rows = new List<FlatRow> { new() { Item = Sounds, Name = Sounds, About = $"{file.Sounds.Count}" } };
            var users = new Dictionary<int, List<int>>(); // which sounds play a track
            for( var i = 0; i < file.Sounds.Count; i++ ) {
                var sound = file.Sounds[i];
                foreach( var track in sound.Played ) {
                    if( !users.TryGetValue( track.TrackIdx.Value, out var by ) ) users[track.TrackIdx.Value] = by = [];
                    by.Add( i );
                }
                var recordings = Some( sound.Played.Select( t => t.AudioIdx.Value ) );
                rows.Add( new FlatRow {
                    Depth = 1, Name = $"声音 {i}¦Sound {i}", Kind = "声音¦Sound", Words = $"{sound.Type.Value}", Draw = sound.Draw,
                    About = recordings.Length == 0 ? NameOf( sound.Type.Value ) : $"{NameOf( sound.Type.Value )} · 录音 {recordings}¦{NameOf( sound.Type.Value )} · audio {recordings}",
                    // Others find a sound by its number, so the copy goes last
                    Duplicate = () => Choose( file, ListRows.Add( file.Sounds, Copy( sound ) ) ),
                }.In( file.Sounds, i ) );
            }

            rows.Add( new() { Item = Tracks, Name = Tracks, About = $"{file.Tracks.Count}" } );
            for( var i = 0; i < file.Tracks.Count; i++ ) {
                var track = file.Tracks[i];
                var by = users.TryGetValue( i, out var sounds ) ? Some( sounds ) : "";
                rows.Add( new FlatRow {
                    Depth = 1, Name = $"轨道 {i}¦Track {i}", Kind = "轨道¦Track", StartsClosed = file.Tracks.Count > 1, Draw = () => DrawTrack( track ),
                    About = by.Length > 0 ? $"声音 {by} 在用¦used by sound {by}" : "没有声音用它¦not used",
                    // Without its end the copy could not be read again
                    Duplicate = track.Items.Count > 0 && IsEnd( track.Items[^1] ) ? () => Choose( file, ListRows.Add( file.Tracks, ListRows.Copy( track.Write, new ScdTrackEntry(), ( t, r ) => t.Read( r ) ) ) ) : null,
                }.In( file.Tracks, i, false ) );
                for( var n = 0; n < track.Items.Count; n++ ) {
                    var (item, place) = (track.Items[n], n);
                    var row = new FlatRow {
                        Depth = 2, Name = $"{n + 1}  {NameOf( item.Type.Value )}", Kind = "命令¦Command", Words = $"{item.Type.Value}", Draw = item.Draw,
                        Duplicate = () => Choose( file, ListRows.Add( track.Items, ListRows.Copy( item.Write, new ScdTrackItem(), ( t, r ) => t.Read( r ) ), place + 1 ) ),
                    }.In( track.Items, n );
                    // The game reads on until the end, so the last one stays and stays last
                    if( n == track.Items.Count - 1 && IsEnd( item ) ) (row.Delete, row.Duplicate, row.List, row.Move) = (null, null, null, null);
                    rows.Add( row );
                }
            }

            if( file.Attributes.Count > 0 ) rows.Add( new() { Item = Attributes, Name = Attributes, About = $"{file.Attributes.Count}" } );
            for( var i = 0; i < file.Attributes.Count; i++ ) rows.Add( new() {
                Item = file.Attributes[i], Depth = 1, Name = $"属性 {i}¦Attribute {i}", About = $"ID {file.Attributes[i].AttributeId.Value}", Kind = "属性¦Attribute", Draw = file.Attributes[i].Draw,
            } );
            return rows;
        }

        private static ScdSoundEntry Copy( ScdSoundEntry sound ) => ListRows.Copy( sound.Write, new ScdSoundEntry( ListRows.Copy( sound.Layout.Write, new ScdLayoutEntry(), ( t, r ) => t.Read( r ) ) ), ( t, r ) => t.Read( r ) );
        private static void Choose( ScdFile file, object item ) => Lists.GetValue( file, _ => new( "scd" ) ).Choose( item );

        public static ScdSoundEntry AddSound( ScdFile file ) => ListRows.Add( file.Sounds, new ScdSoundEntry() );

        /// <summary>A track with nothing but its end.</summary>
        public static ScdTrackEntry AddTrack( ScdFile file ) {
            var track = new ScdTrackEntry();
            track.Items.Add( new() );
            return ListRows.Add( file.Tracks, track );
        }

        /// <summary>After the chosen command, or before the end of the track.</summary>
        public static ScdTrackItem AddCommand( ScdTrackEntry track, ScdTrackItem after ) {
            var item = new ScdTrackItem();
            item.Type.Value = TrackCmd.Volume;
            item.UpdateData();
            var end = track.Items.Count > 0 && IsEnd( track.Items[^1] ) ? track.Items.Count - 1 : track.Items.Count;
            var at = after == null ? -1 : track.Items.IndexOf( after );
            return ListRows.Add( track.Items, item, at < 0 ? end : Math.Min( at + 1, end ) );
        }

        private static void DrawTrack( ScdTrackEntry track ) {
            for( var i = 0; i < track.Items.Count; i++ ) {
                ImGui.PushID( i );
                ImGui.SeparatorText( $"{i + 1}  {NameOf( track.Items[i].Type.Value )}" );
                track.Items[i].Draw();
                ImGui.PopID();
            }
        }

        public static void Draw( ScdFile file ) {
            var list = Lists.GetValue( file, _ => new( "scd" ) );
            var add = new List<(string, Action)> {
                ("声音¦Sound", () => Choose( file, AddSound( file ) )),
                ("轨道¦Track", () => Choose( file, AddTrack( file ) )),
            };
            var command = list.Chosen as ScdTrackItem;
            if( ( list.Chosen as ScdTrackEntry ?? ( command == null ? null : file.Tracks.Find( t => t.Items.Contains( command ) ) ) ) is { } track )
                add.Add( ("命令，加到选中的轨道¦Command, in the chosen track", () => Choose( file, AddCommand( track, command ) )) );
            list.Draw( file, () => Rows( file ), [.. add] );
        }
    }
}
