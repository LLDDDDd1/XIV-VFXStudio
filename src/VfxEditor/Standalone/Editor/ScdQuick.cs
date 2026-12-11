using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.ScdFormat;

namespace VfxEditor.Standalone {
    /// <summary>
    /// Replacing a sound in a few clicks: a row per recording with a "Replace…" button (or a file dropped on the window), and
    /// the file then replaces the game's own (its replace path is set to where it came from), ready for the mod export.
    /// </summary>
    public static class ScdQuick {
        /// <summary>The host's file dialog for audio files: a path, or null.</summary>
        public static Func<string> PickAudio { get; set; }
        /// <summary>The host's message line (a toast): text, whether it is a problem.</summary>
        private static Action<string, bool> Shown = ( _, _ ) => { };
        /// <summary>The host's message line (a toast): text, whether it is a problem. Logged too.</summary>
        public static Action<string, bool> Say {
            get => ( text, problem ) => { Dalamud.Log( $"[scd] {text}" ); Shown( text, problem ); };
            set => Shown = value;
        }

        public static void Draw( ScdFile file ) {
            var entries = file.Audio.Select( ( a, i ) => (Entry: a, Index: i) ).Where( x => x.Entry.DataLength > 0 ).ToList();
            if( entries.Count == 0 ) return;
            ImGui.TextUnformatted( Gui.T( "替换声音¦Replace a sound" ) );
            ImGui.SameLine();
            Gui.TextDisabled( "点“替换…”选 .wav / .ogg / .mp3，或把音频文件拖进窗口（替换选中的那条）¦Click Replace… and pick a .wav / .ogg / .mp3, or drop an audio file on the window (it replaces the one picked)" );
            using var table = ImRaii.Table( "##quick", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp );
            if( !table ) return;
            ImGui.TableSetupColumn( "##name", ImGuiTableColumnFlags.WidthStretch, 1 );
            ImGui.TableSetupColumn( "##what", ImGuiTableColumnFlags.WidthStretch, 2 );
            ImGui.TableSetupColumn( "##do", ImGuiTableColumnFlags.WidthFixed );
            foreach( var (entry, index) in entries ) {
                using var id = ImRaii.PushId( index );
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if( ImGui.Selectable( $"{Gui.T( "音频¦Audio" )} {index}", file.AudioSplitView.Chosen == entry, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowOverlap ) ) file.AudioSplitView.Chosen = entry;
                ImGui.TableNextColumn();
                var seconds = entry.SampleRate > 0 && entry.NumChannels > 0 ? entry.DataLength / ( float )( entry.SampleRate * entry.NumChannels * 2 ) : 0;
                Gui.TextDisabled( $"{entry.Format}  ·  {entry.NumChannels} {Gui.T( "声道¦ch" )}  ·  {entry.SampleRate / 1000f:0.#} kHz" + ( entry.Format == SscfWaveFormat.Pcm && seconds > 0 ? $"  ·  {seconds:0.0} {Gui.T( "秒¦s" )}" : "" ) + $"  ·  {entry.DataLength / 1024f:0} KB" );
                ImGui.TableNextColumn();
                if( Gui.SmallButton( "替换…¦Replace…" ) && PickAudio?.Invoke() is { Length: > 0 } path ) Replace( file, entry, path );
            }
        }

        /// <summary>A dropped audio file: replaces the picked recording of the sound file in front, or its only one.</summary>
        public static bool Drop( string path ) {
            var doc = Plugin.ScdManager?.Managers.Select( m => m.ActiveDocument ).FirstOrDefault( d => d?.File != null );
            if( doc?.File is not { } file ) { Say( Gui.T( "先在“声音”编辑器里打开一个 .scd，再把音频拖进来¦Open an .scd in the Sounds editor first, then drop the audio on it" ), true ); return false; }
            var playable = file.Audio.Where( a => a.DataLength > 0 ).ToList();
            var entry = file.AudioSplitView.Chosen ?? ( playable.Count == 1 ? playable[0] : null );
            if( entry == null ) { Say( Gui.T( "这个 .scd 有好几条声音：先在“替换声音”里点选一条¦This .scd has several recordings: pick one under Replace a sound first" ), true ); return false; }
            Replace( file, entry, path );
            return true;
        }

        public static void Replace( ScdFile file, ScdAudioEntry entry, string path ) {
            var extension = Path.GetExtension( path ).TrimStart( '.' ).ToLowerInvariant();
            var kinds = entry.Data.GetImportActions().Keys.ToList();
            // .mp3, .flac, .m4a…: decoded to a .wav first (by Windows' own decoders), which every recording takes
            if( !kinds.Contains( extension ) && kinds.Contains( "wav" ) ) {
                try {
                    var wav = Path.Combine( Plugin.Configuration.WriteLocation, "scd_import.wav" );
                    using( var reader = new NAudio.Wave.MediaFoundationReader( path ) ) NAudio.Wave.WaveFileWriter.CreateWaveFile16( wav, NAudio.Wave.WaveExtensionMethods.ToSampleProvider( reader ) );
                    Say( Gui.T( $"已把 {Path.GetFileName( path )} 转成 wav¦Converted {Path.GetFileName( path )} to wav" ), false );
                    (path, extension) = (wav, "wav");
                }
                catch( Exception e ) { Say( Gui.T( $"读不了 {Path.GetFileName( path )}：{e.Message}¦Cannot read {Path.GetFileName( path )}: {e.Message}" ), true ); return; }
            }
            if( !kinds.Contains( extension ) ) {
                Say( Gui.T( $"这条声音只能换成 {string.Join( " / ", kinds.Select( k => "." + k ) )} 文件（先用别的软件转换 .{extension}）¦This recording takes {string.Join( " / ", kinds.Select( k => "." + k ) )} files (convert the .{extension} first)" ), true );
                return;
            }
            var index = file.Audio.IndexOf( entry );
            entry.Player.Reset();
            file.Import( path, entry );
            // It replaces the game's file it came from, unless something else was chosen
            var doc = Plugin.ScdManager?.Documents.FirstOrDefault( d => d.File == file );
            doc?.ReplaceWhereFrom();
            Say( Gui.T( $"已把音频 {index} 换成 {Path.GetFileName( path )}；用 文件 → 导出 做成 mod¦Audio {index} is now {Path.GetFileName( path )}; File → Export makes the mod" ), false );
        }
    }
}
