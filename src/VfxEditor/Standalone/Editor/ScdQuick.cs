using Dalamud.Interface;
using Hexa.NET.ImGui;
using NAudio.Wave;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Parsing;
using VfxEditor.ScdFormat;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone {
    /// <summary>
    /// A sound file's recordings in one list: each line plays, shows its waveform (a click goes there), is replaced and
    /// saved; the chosen one opens in place with its loop and its loudness in the game. Everything can be undone.
    /// </summary>
    public static class ScdQuick {
        /// <summary>The host's file dialog for audio files: a path, or null.</summary>
        public static Func<string> PickAudio { get; set; }
        private static Action<string, bool> Shown = ( _, _ ) => { };
        /// <summary>The host's message line (a toast): text, whether it is a problem. Logged too.</summary>
        public static Action<string, bool> Say {
            get => ( text, problem ) => { Dalamud.Log( $"[scd] {text}" ); Shown( text, problem ); };
            set => Shown = value;
        }

        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Bright = new( 0.93f, 0.94f, 0.95f, 1 ), Dim = new( 0.6f, 0.61f, 0.64f, 1 );
        private static uint Ink( Vector4 colour, float alpha = 1 ) => ImGui.GetColorU32( colour with { W = colour.W * alpha } );

        // ===== Waveforms, read in the background one after another =====

        private sealed class Wave { public float[] Peaks = []; public double Seconds; public bool Ready; }
        private static readonly ConditionalWeakTable<ScdAudioEntry, Wave> Waves = [];
        private static Task Reading = Task.CompletedTask;

        private static Wave WaveOf( ScdAudioEntry entry ) {
            if( Waves.TryGetValue( entry, out var wave ) ) return wave;
            wave = new();
            Waves.Add( entry, wave );
            var (made, data) = (wave, entry.Data);
            Reading = Reading.ContinueWith( _ => {
                try { (made.Peaks, made.Seconds) = Shape( data ); }
                catch( Exception e ) { Dalamud.Error( e, "Waveform" ); }
                made.Ready = true;
            }, TaskScheduler.Default );
            return wave;
        }

        private const int Columns = 800;

        /// <summary>The loudest of each 800th of a recording, 0 to 1, and how long it is.</summary>
        public static (float[] Peaks, double Seconds) Shape( VfxEditor.ScdFormat.Music.Data.ScdAudioData data ) {
            using var source = data.GetStream();
            using var stream = AudioPlayer.ConvertStream( source );
            var format = stream.WaveFormat;
            var real = format.BitsPerSample == 32;
            var peaks = new List<float>(); // every 10 ms first: the length is known for certain only at the end
            var step = Math.Max( 1, format.SampleRate / 100 ) * format.Channels;
            var chunk = new byte[step * ( real ? 4 : 2 ) * 50];
            long total = 0;
            var (at, most) = (0, 0f);
            void Take( float value ) {
                most = Math.Max( most, Math.Abs( value ) );
                if( ++at < step ) return;
                peaks.Add( most );
                (at, most) = (0, 0);
            }
            for( int read; ( read = stream.Read( chunk, 0, chunk.Length ) ) > 0; total += read ) {
                if( real ) foreach( var v in MemoryMarshal.Cast<byte, float>( chunk.AsSpan( 0, read / 4 * 4 ) ) ) Take( v );
                else foreach( var v in MemoryMarshal.Cast<byte, short>( chunk.AsSpan( 0, read / 2 * 2 ) ) ) Take( v / 32768f );
            }
            if( at > 0 ) peaks.Add( most );
            var seconds = total / ( double )format.AverageBytesPerSecond;
            if( peaks.Count <= Columns ) return ([.. peaks], seconds);
            var fewer = new float[Columns];
            for( var i = 0; i < peaks.Count; i++ ) { var to = ( int )( ( long )i * Columns / peaks.Count ); fewer[to] = Math.Max( fewer[to], peaks[i] ); }
            return (fewer, seconds);
        }

        // ===== Changes =====

        private sealed class LoopCommand : ICommand {
            private readonly ScdAudioEntry Entry;
            private readonly (int, int) Was, Now;
            public LoopCommand( ScdAudioEntry entry, (int, int) now ) { (Entry, Was, Now) = (entry, entry.Loop, now); Redo(); }
            public void Redo() => Entry.Loop = Now;
            public void Undo() => Entry.Loop = Was;
        }

        private sealed class SwapCommand : ICommand {
            private readonly ScdFile File;
            private readonly ScdAudioEntry Was, Now;
            public SwapCommand( ScdFile file, ScdAudioEntry was, ScdAudioEntry now ) { (File, Was, Now) = (file, was, now); Redo(); }
            public void Redo() => Put( Was, Now );
            public void Undo() => Put( Now, Was );
            private void Put( ScdAudioEntry from, ScdAudioEntry to ) {
                File.Replace( from, to );
                to.Marker.SetEntry( to );
                if( File.AudioSplitView.Chosen == from ) File.AudioSplitView.Chosen = to;
            }
        }

        public static ICommand Swap( ScdFile file, ScdAudioEntry was, ScdAudioEntry now ) => new SwapCommand( file, was, now );

        private static object Gesture = new();
        private static uint GestureItem;

        /// <summary>One drag is one step to undo.</summary>
        private static void Change( ScdFile file, Func<ICommand> change ) {
            file.Command.Gesture = Gesture;
            try { file.Command.AddAndExecute( change() ); }
            finally { file.Command.Gesture = null; }
        }

        /// <summary>The sound numbers that play a recording: what effects and skills name.</summary>
        public static List<int> SoundsOf( ScdFile file, ScdAudioEntry entry ) {
            var index = file.Audio.IndexOf( entry );
            return [.. file.Sounds.Select( ( s, i ) => (Sound: s, Index: i) ).Where( x => x.Sound.RandomTracks.Entries.Select( r => r.Track ).Concat( x.Sound.Tracks.Entries ).Any( t => t.AudioIdx.Value == index ) ).Select( x => x.Index )];
        }

        /// <summary>Loops the whole recording: its end is the last point the format can name.</summary>
        public static (int Start, int End) Whole( ScdAudioEntry entry, double seconds ) {
            if( entry.Format == SscfWaveFormat.Vorbis ) return (0, entry.DataLength);
            var end = entry.Data.TimeToRaw( ( float )seconds );
            for( var back = 0.005; end > 0 && entry.Data.RawToTime( end ) > seconds + 1e-4 && back < 1; back += 0.005 ) end = entry.Data.TimeToRaw( ( float )( seconds - back ) );
            return (0, end);
        }

        /// <summary>The loop points, and the loop setting of the sounds that play it: files that loop have both.</summary>
        public static ICommand SetLoop( ScdFile file, ScdAudioEntry entry, (int Start, int End) loop ) {
            var commands = new List<ICommand> { new LoopCommand( entry, loop ) };
            foreach( var sound in SoundsOf( file, entry ).Select( i => file.Sounds[i] ) ) {
                var with = loop.End > 0 ? sound.Attributes.Value | SoundAttribute.Loop : sound.Attributes.Value & ~SoundAttribute.Loop;
                if( with != sound.Attributes.Value ) commands.Add( new ParsedSimpleCommand<SoundAttribute>( sound.Attributes, with ) );
            }
            return new CompoundCommand( commands );
        }

        // ===== Replacing =====

        private static (ScdFile File, ScdAudioEntry Entry, string Name, Task<(ScdAudioEntry Made, double Seconds)> Work)? Import;

        /// <summary>A dropped audio file: replaces the picked recording of the sound file in front, or its only one.</summary>
        public static bool Drop( string path ) {
            var doc = Plugin.ScdManager?.Managers.Select( m => m.ActiveDocument ).FirstOrDefault( d => d?.File != null );
            if( doc?.File is not { } file ) { Say( Gui.T( "先在“声音”编辑器里打开一个 .scd，再把音频拖进来¦Open an .scd in the Sounds editor first, then drop the audio on it" ), true ); return false; }
            var playable = file.Audio.Where( a => a.DataLength > 0 ).ToList();
            var entry = file.AudioSplitView.Chosen ?? ( playable.Count == 1 ? playable[0] : null );
            if( entry == null ) { Say( Gui.T( "这个 .scd 有好几条声音：先点选要替换的那条¦This .scd has several recordings: pick the one to replace first" ), true ); return false; }
            Replace( file, entry, path );
            return true;
        }

        /// <summary>Converts an audio file in the background and puts it in the recording's place.</summary>
        public static void Replace( ScdFile file, ScdAudioEntry entry, string path ) {
            if( Import != null ) { Say( Gui.T( "上一个音频还在转换，稍等一下¦The last audio file is still being converted" ), true ); return; }
            if( entry.Data == null ) return;
            Import = (file, entry, Path.GetFileName( path ), Task.Run( () => Convert( entry, path ) ));
        }

        /// <summary>A recording made of an audio file. One that looped still does, all of it.</summary>
        public static (ScdAudioEntry Made, double Seconds) Convert( ScdAudioEntry entry, string path ) {
            var kinds = entry.Data.GetImportActions();
            var extension = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
            // .mp3, .flac, .m4a…: decoded to a .wav first (by Windows' own decoders), which every recording takes
            if( !kinds.ContainsKey( extension ) && kinds.ContainsKey( "wav" ) ) {
                var wav = Path.Combine( Plugin.Configuration.WriteLocation, "scd_import.wav" );
                using( var reader = new MediaFoundationReader( path ) ) WaveFileWriter.CreateWaveFile16( wav, WaveExtensionMethods.ToSampleProvider( reader ) );
                (path, extension) = (wav, "wav");
            }
            if( !kinds.TryGetValue( extension, out var import ) ) throw new NotSupportedException( Gui.T( $"这条声音只能换成 {string.Join( " / ", kinds.Keys.Select( k => "." + k ) )} 文件¦This recording takes {string.Join( " / ", kinds.Keys.Select( k => "." + k ) )} files" ) );
            var made = import( path, entry ) ?? throw new InvalidDataException( Gui.T( "转换没有成功¦It could not be converted" ) );
            var (peaks, seconds) = Shape( made.Data );
            Waves.Add( made, new() { Peaks = peaks, Seconds = seconds, Ready = true } );
            if( entry.LoopEnd > 0 && made.LoopEnd <= 0 ) made.Loop = Whole( made, seconds );
            return (made, seconds);
        }

        /// <summary>Puts in what has been converted.</summary>
        private static void Finish() {
            if( Import is not { Work.IsCompleted: true } done ) return;
            Import = null;
            if( done.Work.IsFaulted ) { Say( Gui.T( $"没能换成 {done.Name}：{done.Work.Exception.InnerException?.Message}¦Could not use {done.Name}: {done.Work.Exception.InnerException?.Message}" ), true ); return; }
            var index = done.File.Audio.IndexOf( done.Entry );
            if( index < 0 ) return;
            var (made, seconds) = done.Work.Result;
            var playing = !done.Entry.Player.Stopped;
            done.File.Command.AddAndExecute( Swap( done.File, done.Entry, made ) );
            // It replaces the game's file it came from, unless something else was chosen
            Plugin.ScdManager?.Documents.FirstOrDefault( d => d.File == done.File )?.ReplaceWhereFrom();
            if( playing ) Play( done.File, made );
            var loops = made.LoopEnd > 0 && done.Entry.LoopEnd > 0;
            Say( Gui.T( $"音频 {index} 已换成 {done.Name}（{seconds:0.0} 秒{( loops ? "，整段循环" : "" )}），Ctrl+Z 撤销¦Audio {index} is now {done.Name} ({seconds:0.0} s{( loops ? ", looping" : "" )}); Ctrl+Z undoes it" ), false );
        }

        // ===== Playing =====

        private static void Play( ScdFile file, ScdAudioEntry entry ) {
            foreach( var other in file.Audio ) if( other != entry && !other.Player.Stopped ) other.Player.Reset();
            entry.Player.Gain = SoundsOf( file, entry ) is { Count: > 0 } sounds ? file.Sounds[sounds[0]].Volume.Value : 1;
            entry.Player.UpdateVolume();
            entry.Player.Toggle();
        }

        private static bool Loops => Plugin.Configuration.LoopMusic && Plugin.Configuration.LoopSoundEffects;

        // ===== The page =====

        private static string Words = "";
        private static (ScdAudioEntry Entry, int End, (int Start, int End) Was)? Dragged;

        public static void Draw( ScdFile file ) {
            Finish();
            var active = ImGuiP.GetActiveID();
            if( active == 0 || active != GestureItem ) (Gesture, GestureItem) = (new(), active);
            foreach( var entry in file.Audio ) if( !entry.Player.Stopped || entry == file.AudioSplitView.Chosen ) entry.Player.Tick();

            var all = file.Audio.Select( ( a, i ) => (Entry: a, Index: i, Sounds: SoundsOf( file, a )) ).Where( x => x.Entry.DataLength > 0 && x.Entry.Data != null ).ToList();
            DrawBar( file, all.Count );
            if( all.Count == 0 ) {
                ImGui.Spacing();
                Gui.TextWrapped( "这个文件里没有音频。点上面的“加一条”，再替换成自己的声音¦There is no audio in this file. Add one above, then replace it with your own" );
                return;
            }
            var chosen = file.AudioSplitView.Chosen;
            if( chosen == null || !all.Any( x => x.Entry == chosen ) ) file.AudioSplitView.Chosen = chosen = all[0].Entry;
            var words = all.Count > 6 ? Words.Trim() : "";
            var shown = words.Length == 0 ? all : all.Where( x => x.Index.ToString() == words || x.Sounds.Any( s => s.ToString() == words ) ).ToList();

            if( ImGui.BeginChild( "##recordings" ) ) {
                if( shown.Count == 0 ) Gui.TextDisabled( "没有这个编号¦No such number" );
                ImGui.PushStyleVar( ImGuiStyleVar.ItemSpacing, new Vector2( ImGui.GetStyle().ItemSpacing.X, 5 * S ) );
                foreach( var (entry, index, sounds) in shown ) DrawLine( file, entry, index, sounds, entry == file.AudioSplitView.Chosen );
                ImGui.PopStyleVar();
                Keys( file, [.. shown.Select( x => x.Entry )] );
            }
            ImGui.EndChild();
        }

        /// <summary>Space plays, up and down go through the list (and keep playing).</summary>
        private static void Keys( ScdFile file, List<ScdAudioEntry> list ) {
            if( !ImGui.IsWindowFocused( ImGuiFocusedFlags.ChildWindows ) || ImGui.GetIO().WantTextInput || list.Count == 0 ) return;
            var at = list.IndexOf( file.AudioSplitView.Chosen );
            if( ImGui.IsKeyPressed( ImGuiKey.Space, false ) && at >= 0 ) Play( file, list[at] );
            var step = ImGui.IsKeyPressed( ImGuiKey.DownArrow ) ? 1 : ImGui.IsKeyPressed( ImGuiKey.UpArrow ) ? -1 : 0;
            if( step == 0 || at + step < 0 || at + step >= list.Count ) return;
            var going = at >= 0 && list[at].Player.Playing;
            file.AudioSplitView.Chosen = list[at + step];
            Reveal = true;
            if( going ) Play( file, list[at + step] );
        }
        private static bool Reveal;

        /// <summary>For listening only: loop, loudness. And finding a number, when there are many.</summary>
        private static void DrawBar( ScdFile file, int count ) {
            var looping = Loops;
            if( Pill( FontAwesomeIcon.Redo, "循环试听¦Loop", looping, "试听时放完从头再放（有循环点的按循环点）。只影响试听¦Plays again at the end (at the loop points, if it has them). For listening only" ) )
                { Plugin.Configuration.LoopMusic = Plugin.Configuration.LoopSoundEffects = Plugin.Configuration.SimulateScdLoop = !looping; Plugin.Configuration.Save(); }
            ImGui.SameLine( 0, 10 * S );
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored( Dim, FontAwesomeIcon.VolumeUp.ToIconString() );
            ImGui.SameLine( 0, 5 * S );
            ImGui.SetNextItemWidth( 110 * S );
            var volume = Plugin.Configuration.ScdVolume * 100;
            if( ImGui.SliderFloat( "##volume", ref volume, 0, 100, "%.0f%%" ) ) { Plugin.Configuration.ScdVolume = Math.Clamp( volume / 100, 0, 1 ); foreach( var a in file.Audio ) a.Player.UpdateVolume(); }
            if( ImGui.IsItemDeactivatedAfterEdit() ) Plugin.Configuration.Save();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "试听音量，不写进文件¦How loud it plays here; not written into the file" );
            Beside( FontAwesomeIcon.Plus, "加一条¦Add" );
            if( Pill( FontAwesomeIcon.Plus, "加一条¦Add", false, "加一条新的音频，再替换成自己的声音¦Adds a recording, to replace with your own" ) ) {
                var added = ScdAudioEntry.Default( file );
                file.Command.AddAndExecute( new ListAddCommand<ScdAudioEntry>( file.Audio, added ) );
                file.AudioSplitView.Chosen = added;
                Reveal = true;
            }
            if( count > 6 ) {
                var wide = 130 * S;
                if( ImGui.GetItemRectMax().X + 10 * S + wide <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X ) ImGui.SameLine( 0, 10 * S );
                ImGui.SetNextItemWidth( wide );
                Gui.InputTextWithHint( "##number", "找编号¦Number", ref Words, 8 );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "音频编号，或特效、技能里写的声音编号¦The recording's number, or the sound number an effect or skill names" );
            }
            if( Import is { } working ) Gui.TextDisabled( $"正在转换 {working.Name}…¦Converting {working.Name}…" );
        }

        private static bool Pill( FontAwesomeIcon icon, string text, bool on, string help ) {
            ImGui.PushStyleColor( ImGuiCol.Button, on ? Gui.Accent : new Vector4( 1, 1, 1, 0.08f ) );
            ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 5 * S );
            var hit = ImGui.Button( $"{icon.ToIconString()} {Gui.T( text )}###{text}" );
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
            if( help.Length > 0 && ImGui.IsItemHovered() ) Gui.SetTooltip( help );
            return hit;
        }

        private static float WidthOf( FontAwesomeIcon icon, string text ) => ImGui.CalcTextSize( $"{icon.ToIconString()} {Gui.T( text )}" ).X + ImGui.GetStyle().FramePadding.X * 2;

        private static void Beside( FontAwesomeIcon icon, string text, float gap = 8 ) {
            if( ImGui.GetItemRectMax().X + gap * S + WidthOf( icon, text ) <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X ) ImGui.SameLine( 0, gap * S );
        }

        private static string Clock( double seconds ) => seconds >= 60 ? $"{( int )seconds / 60}:{seconds % 60:00.0}" : $"{seconds:0.0}";

        private static void DrawLine( ScdFile file, ScdAudioEntry entry, int index, List<int> sounds, bool chosen ) {
            var line = ImGui.GetFrameHeight();
            var waveHeight = 38 * S;
            var pad = 7 * S;
            var high = MathF.Floor( pad * 2 + line + 4 * S + waveHeight ); // whole: the group must not end past its last item
            var width = ImGui.GetContentRegionAvail().X;
            var corner = ImGui.GetCursorScreenPos();
            if( chosen && Reveal ) { ImGui.SetScrollHereY( 0.3f ); Reveal = false; }
            if( !chosen && !ImGui.IsRectVisible( new Vector2( width, high ) ) ) { ImGui.Dummy( new Vector2( width, high ) ); return; }

            ImGui.PushID( index );
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSplit( 2 );
            draw.ChannelsSetCurrent( 1 );
            ImGui.BeginGroup();
            ImGui.SetNextItemAllowOverlap();
            if( ImGui.InvisibleButton( "##line", new Vector2( width, high ) ) ) file.AudioSplitView.Chosen = entry;
            var over = ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenOverlappedByItem );

            // Play, as tall as the line
            var side = high - pad * 2;
            var player = entry.Player;
            ImGui.SetCursorScreenPos( corner + new Vector2( pad ) );
            var round = new Vector2( MathF.Min( side, 48 * S ), side );
            if( ImGui.InvisibleButton( "##play", round ) ) { file.AudioSplitView.Chosen = entry; Play( file, entry ); }
            var onPlay = ImGui.IsItemHovered();
            if( onPlay ) Gui.SetTooltip( player.Playing ? "暂停（空格）¦Pause (space)" : "播放（空格）¦Play (space)" );
            var centre = corner + new Vector2( pad ) + round / 2;
            draw.AddCircleFilled( centre, 18 * S, player.Stopped && !onPlay ? Ink( new( 1, 1, 1, 0.1f ) ) : Ink( Gui.Accent, onPlay ? 1 : 0.85f ) );
            if( player.Playing ) foreach( var x in new[] { -4.5f, 4.5f } ) draw.AddRectFilled( centre + new Vector2( x - 2, -6.5f ) * S, centre + new Vector2( x + 2, 6.5f ) * S, 0xFFFFFFFF, 1 );
            else draw.AddTriangleFilled( centre + new Vector2( -4.5f, -7.5f ) * S, centre + new Vector2( 8, 0 ) * S, centre + new Vector2( -4.5f, 7.5f ) * S, 0xFFFFFFFF );

            var left = corner.X + pad + round.X + 8 * S;
            var right = corner.X + width - pad;
            var wave = WaveOf( entry );
            var time = Clock( wave.Seconds );
            if( !player.Stopped ) time = $"{Clock( player.Time )} / {time}";

            // The buttons at the right first: the words get what is left
            var wordy = right - left > 330 * S;
            var replaceWidth = wordy ? WidthOf( FontAwesomeIcon.FileImport, "替换…¦Replace…" ) : WidthOf( FontAwesomeIcon.FileImport, "" );
            var saveWidth = WidthOf( FontAwesomeIcon.Save, "" );
            var buttons = right - replaceWidth - saveWidth - 4 * S;
            ImGui.SetCursorScreenPos( new Vector2( buttons, corner.Y + pad ) );
            var busy = Import != null;
            ImGui.BeginDisabled( busy );
            if( Pill( FontAwesomeIcon.FileImport, wordy ? "替换…¦Replace…" : "###replace", chosen, "换成自己的 .wav / .ogg / .mp3 / .flac / .m4a，也可以直接把文件拖进窗口¦Your own .wav / .ogg / .mp3 / .flac / .m4a; or drop a file on the window" ) ) {
                file.AudioSplitView.Chosen = entry;
                if( PickAudio?.Invoke() is { Length: > 0 } path ) Replace( file, entry, path );
            }
            ImGui.EndDisabled();
            ImGui.SameLine( 0, 4 * S );
            if( Pill( FontAwesomeIcon.Save, "###save", false, "另存这条声音¦Save this recording" ) ) {
                if( player.NativeExtension.Length == 0 ) player.SaveDialog( false );
                else ImGui.OpenPopup( "##saveas" );
            }
            if( ImGui.BeginPopup( "##saveas" ) ) {
                if( ImGui.Selectable( ".wav" ) ) player.SaveDialog( false );
                if( ImGui.Selectable( $".{player.NativeExtension}" ) ) player.SaveDialog( true );
                ImGui.EndPopup();
            }

            var y = corner.Y + pad + ( line - ImGui.GetFontSize() ) / 2;
            draw.PushClipRect( new Vector2( left, corner.Y ), new Vector2( buttons - 6 * S, corner.Y + high ), true );
            var name = $"{Gui.T( "音频¦Audio" )} {index}";
            draw.AddText( new Vector2( left, y ), Ink( Bright ), name );
            var x2 = left + ImGui.CalcTextSize( name ).X + 8 * S;
            draw.AddText( new Vector2( x2, y ), Ink( player.Stopped ? Dim : Gui.AeCyan ), $"{time} {Gui.T( "秒¦s" )}" );
            x2 += ImGui.CalcTextSize( $"{time} {Gui.T( "秒¦s" )}" ).X + 10 * S;
            var channels = entry.NumChannels switch { 1 => Gui.T( "单声道¦mono" ), 2 => Gui.T( "立体声¦stereo" ), var n => $"{n} {Gui.T( "声道¦ch" )}" };
            draw.AddText( new Vector2( x2, y ), Ink( Dim ), ( entry.LoopEnd > 0 ? Gui.T( "循环¦loops" ) + " · " : "" ) + $"{Gui.T( "声音¦Sound" )} {( sounds.Count == 0 ? "–" : string.Join( ", ", sounds.Take( 6 ) ) + ( sounds.Count > 6 ? "…" : "" ) )} · {channels} · {entry.DataLength / 1024f:0} KB" );
            draw.PopClipRect();

            DrawWave( file, entry, wave, new Vector2( left, corner.Y + pad + line + 4 * S ), new Vector2( right - left, waveHeight ), chosen );
            ImGui.SetCursorScreenPos( corner + new Vector2( 0, high - 1 ) );
            ImGui.Dummy( new Vector2( 1, 1 ) );
            if( chosen ) DrawMore( file, entry, wave, index, sounds, pad );
            ImGui.EndGroup();

            var bottom = ImGui.GetItemRectMax().Y;
            draw.ChannelsSetCurrent( 0 );
            draw.AddRectFilled( corner, new Vector2( corner.X + width, bottom ), Ink( new( 1, 1, 1, chosen ? 0.07f : over ? 0.05f : 0.025f ) ), 7 * S );
            if( chosen ) draw.AddRect( corner, new Vector2( corner.X + width, bottom ), Ink( Gui.Accent, 0.8f ), 7 * S );
            draw.ChannelsMerge();
            ImGui.PopID();
        }

        /// <summary>The waveform: a click goes there; the chosen one's loop points are dragged on it.</summary>
        private static void DrawWave( ScdFile file, ScdAudioEntry entry, Wave wave, Vector2 at, Vector2 size, bool chosen ) {
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled( at, at + size, 0x50000000, 4 * S );
            if( !wave.Ready ) { draw.AddText( at + new Vector2( 8 * S, ( size.Y - ImGui.GetFontSize() ) / 2 ), Ink( Dim ), Gui.T( "读取波形…¦Reading…" ) ); return; }
            if( wave.Seconds <= 0 ) { draw.AddText( at + new Vector2( 8 * S, ( size.Y - ImGui.GetFontSize() ) / 2 ), Ink( Dim ), Gui.T( "读不出波形¦No waveform" ) ); return; }
            float X( double seconds ) => at.X + size.X * ( float )Math.Clamp( seconds / wave.Seconds, 0, 1 );
            var loop = entry.LoopEnd > 0 ? entry.LoopTime : Vector2.Zero;
            if( loop.Y > 0 ) draw.AddRectFilled( new Vector2( X( loop.X ), at.Y ), new Vector2( X( loop.Y ), at.Y + size.Y ), Ink( Gui.AeGreen, 0.13f ) );

            var played = entry.Player.Stopped ? 0 : X( entry.Player.Time ) - at.X;
            var step = 3 * S;
            for( var x = 0f; x < size.X - step / 2; x += step ) {
                int a = ( int )( x / size.X * wave.Peaks.Length ), b = Math.Max( a + 1, ( int )( ( x + step ) / size.X * wave.Peaks.Length ) );
                var peak = 0f;
                for( var i = a; i < b && i < wave.Peaks.Length; i++ ) peak = MathF.Max( peak, wave.Peaks[i] );
                var half = MathF.Max( 0.8f * S, MathF.Min( 1, peak ) * ( size.Y / 2 - 3 * S ) );
                draw.AddRectFilled( new Vector2( at.X + x, at.Y + size.Y / 2 - half ), new Vector2( at.X + x + step - 1 * S, at.Y + size.Y / 2 + half ), Ink( x < played ? Gui.AeCyan : new( 0.55f, 0.6f, 0.68f, 1 ), x < played ? 1 : 0.75f ) );
            }
            if( played > 0 ) draw.AddRectFilled( new Vector2( at.X + played - 0.7f * S, at.Y ), new Vector2( at.X + played + 0.7f * S, at.Y + size.Y ), 0xFFFFFFFF );

            ImGui.SetCursorScreenPos( at );
            ImGui.InvisibleButton( "##wave", size );
            var mouse = ImGui.GetIO().MousePos.X;
            var seconds = Math.Clamp( ( mouse - at.X ) / size.X, 0, 1 ) * wave.Seconds;
            // The ends of the loop
            var near = -1;
            if( chosen && loop.Y > 0 ) {
                if( MathF.Abs( mouse - X( loop.Y ) ) < 6 * S ) near = 1;
                else if( MathF.Abs( mouse - X( loop.X ) ) < 6 * S ) near = 0;
                var held = Dragged is { } d && d.Entry == entry ? d.End : -1;
                for( var end = 0; end < 2; end++ ) {
                    var x = X( end == 0 ? loop.X : loop.Y );
                    var lit = held == end || held < 0 && near == end && ImGui.IsItemHovered();
                    draw.AddRectFilled( new Vector2( x - 1 * S, at.Y ), new Vector2( x + 1 * S, at.Y + size.Y ), Ink( Gui.AeGreen, lit ? 1 : 0.8f ) );
                    var tip = end == 0 ? 7 * S : -7 * S;
                    draw.AddTriangleFilled( new Vector2( x, at.Y ), new Vector2( x + tip, at.Y ), new Vector2( x, at.Y + 8 * S ), Ink( Gui.AeGreen ) );
                }
            }
            if( ImGui.IsItemActivated() ) {
                file.AudioSplitView.Chosen = entry;
                if( near >= 0 ) Dragged = (entry, near, entry.Loop);
                else {
                    if( entry.Player.Stopped ) Play( file, entry );
                    entry.Player.Seek( seconds );
                }
            }
            else if( ImGui.IsItemActive() && Dragged is { } drag && drag.Entry == entry ) {
                if( ImGui.IsMouseDragging( ImGuiMouseButton.Left, 1 ) ) {
                    var raw = entry.Data.TimeToRaw( ( float )seconds );
                    var now = drag.End == 0 ? (Math.Min( raw, entry.LoopEnd - 1 ), entry.LoopEnd) : (entry.LoopStart, Math.Min( Math.Max( raw, entry.LoopStart + 1 ), Whole( entry, wave.Seconds ).End ));
                    if( now != entry.Loop ) Change( file, () => new LoopCommand( entry, now ) );
                }
            }
            else if( ImGui.IsItemActive() && ImGui.IsMouseDragging( ImGuiMouseButton.Left, 3 * S ) ) entry.Player.Seek( seconds );
            if( Dragged?.Entry == entry && !ImGui.IsItemActive() ) Dragged = null;
            if( ImGui.IsItemHovered() || ImGui.IsItemActive() ) {
                if( near >= 0 || Dragged?.Entry == entry ) { ImGui.SetMouseCursor( ImGuiMouseCursor.ResizeEw ); Gui.SetTooltip( $"循环{( ( Dragged?.End ?? near ) == 0 ? "起点" : "终点" )}：拖动调整¦Loop {( ( Dragged?.End ?? near ) == 0 ? "start" : "end" )}: drag it" ); }
                else Gui.SetTooltip( Gui.T( "从这里听¦Play from here" ) + $"  {Clock( seconds )}" );
            }
        }

        private static float NameWidth => MathF.Max( ImGui.CalcTextSize( Gui.T( "游戏里音量¦Loudness" ) ).X, ImGui.CalcTextSize( Gui.T( "游戏里循环¦Looping" ) ).X ) + 14 * S;

        private static void Name( string text, string help, float pad ) {
            ImGui.SetCursorPosX( ImGui.GetCursorPosX() + pad + 2 * S );
            var start = ImGui.GetCursorPosX();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored( Dim, Gui.T( text ) );
            if( help.Length > 0 && ImGui.IsItemHovered() ) Gui.SetTooltip( help );
            ImGui.SameLine( start + NameWidth );
        }

        /// <summary>What the chosen recording has besides: looping, loudness, the rest folded away.</summary>
        private static void DrawMore( ScdFile file, ScdAudioEntry entry, Wave wave, int index, List<int> sounds, float pad ) {
            var whole = wave.Ready && wave.Seconds > 0 ? Whole( entry, wave.Seconds ) : (Start: 0, End: 0);
            var loops = entry.LoopEnd > 0;
            var all = loops && entry.LoopStart <= 0 && Math.Abs( entry.Data.RawToTime( entry.LoopEnd ) - entry.Data.RawToTime( whole.End ) ) < 0.03f;
            Name( "游戏里循环¦Looping", "游戏里播放时是否一直重复。同时改循环点和声音的“循环”设置¦Whether the game repeats it: the loop points, and the sound's own loop setting", pad );
            if( Pill( FontAwesomeIcon.Stop, "只放一遍¦Once", !loops, "" ) && loops ) file.Command.AddAndExecute( SetLoop( file, entry, (0, 0) ) );
            ImGui.SameLine( 0, 3 * S );
            ImGui.BeginDisabled( whole.End <= 0 );
            if( Pill( FontAwesomeIcon.Redo, "整段循环¦All of it", all, "" ) && !all ) file.Command.AddAndExecute( SetLoop( file, entry, whole ) );
            ImGui.EndDisabled();
            if( loops ) {
                ImGui.SameLine( 0, 8 * S );
                if( ImGui.GetContentRegionAvail().X < 130 * S ) { ImGui.NewLine(); ImGui.SetCursorPosX( ImGui.GetCursorPosX() + pad + 2 * S + NameWidth ); }
                ImGui.SetNextItemWidth( MathF.Min( 170 * S, ImGui.GetContentRegionAvail().X - pad ) );
                var time = entry.LoopTime;
                if( Editor.Scrub.Float2( "##loop", ref time, "%.2f" ) ) {
                    var now = (Start: Math.Max( 0, entry.Data.TimeToRaw( MathF.Max( 0, time.X ) ) ), End: Math.Min( entry.Data.TimeToRaw( MathF.Max( 0, time.Y ) ), whole.End > 0 ? whole.End : int.MaxValue ));
                    if( now.End > now.Start && now != entry.Loop ) Change( file, () => new LoopCommand( entry, now ) );
                }
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "从第几秒循环到第几秒，也可以拖波形上的绿线¦Seconds it loops from and to; or drag the green lines on the waveform" );
            }

            foreach( var number in sounds.Take( 4 ) ) {
                var sound = file.Sounds[number];
                ImGui.PushID( number );
                Name( sounds.Count > 1 ? $"声音 {number} 音量¦Sound {number}" : "游戏里音量¦Loudness", $"声音 {number} 在游戏里的音量，写进文件，不损失音质¦How loud the game plays sound {number}; written into the file, without loss", pad );
                var value = sound.Volume.Value;
                ImGui.SetNextItemWidth( MathF.Min( 220 * S, ImGui.GetContentRegionAvail().X - pad - 60 * S ) );
                if( ImGui.SliderFloat( "##loud", ref value, 0, 2, "×%.2f" ) ) {
                    Change( file, () => new ParsedSimpleCommand<float>( sound.Volume, MathF.Max( 0, value ) ) );
                    if( number == sounds[0] ) { entry.Player.Gain = value; entry.Player.UpdateVolume(); }
                }
                ImGui.SameLine( 0, 6 * S );
                if( Pill( FontAwesomeIcon.Share, "###go", false, $"声音 {number} 的全部设置¦All settings of sound {number}" ) ) Standalone.Reveal.Show( sound );
                ImGui.PopID();
            }
            if( sounds.Count == 0 ) { Name( "游戏里音量¦Loudness", "", pad ); ImGui.AlignTextToFramePadding(); Gui.TextDisabled( "没有声音用到这条音频¦No sound plays this recording" ); }

            ImGui.SetCursorPosX( ImGui.GetCursorPosX() + pad );
            var open = ImGui.TreeNodeEx( Gui.T( "更多设置¦More" ) + "###more", ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth );
            if( open ) {
                ImGui.Indent( pad + 14 * S );
                ImGui.PushItemWidth( MathF.Min( 220 * S, ImGui.GetContentRegionAvail().X * 0.6f ) );
                CommandManager.Push( file.Command );
                try {
                    Gui.TextDisabled( $"{entry.Format} · {entry.SampleRate} Hz · {entry.DataLength} {Gui.T( "字节¦bytes" )}" );
                    entry.Player.DrawChannelChoice();
                    entry.Flags.Draw();
                    if( entry.HasMarker ) {
                        ImGui.BeginChild( "##marker", new Vector2( ImGui.GetContentRegionAvail().X - pad, 170 * S ) );
                        entry.Marker.Draw();
                        ImGui.EndChild();
                    }
                }
                finally { CommandManager.Pop(); }
                ImGui.BeginDisabled( file.Audio.Count < 2 );
                if( Pill( FontAwesomeIcon.TrashAlt, "删除这条¦Delete", false, "后面的音频编号会往前移，用到它们的声音要跟着改¦Later recordings move up by one: the sounds that play them have to follow" ) ) {
                    entry.Player.Reset();
                    file.Command.AddAndExecute( new ListRemoveCommand<ScdAudioEntry>( file.Audio, entry ) );
                    file.AudioSplitView.Chosen = null;
                }
                ImGui.EndDisabled();
                ImGui.PopItemWidth();
                ImGui.Unindent( pad + 14 * S );
            }
            ImGui.Dummy( new Vector2( 1, 2 * S ) );
        }
    }
}
