using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using VfxEditor.ScdFormat;
using VfxEditor.Standalone.Core;

namespace VfxEditor.Standalone.Preview {
    /// <summary>Plays the sounds effects and skills start, several at once. Files come from the open mod or the game.</summary>
    public sealed class PreviewSound : ISampleProvider, IDisposable {
        private const int Rate = 48000;
        private const int LongestSeconds = 30; // looped sounds and music are cut here

        private sealed class Voice { public float[] Samples; public int At; public float Gain; }

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat( Rate, 2 );
        private readonly Dictionary<string, ScdFile> Files = new( StringComparer.OrdinalIgnoreCase );
        private readonly Dictionary<ScdAudioEntry, float[]> Decoded = [];
        private readonly List<Voice> Voices = [];
        private IWavePlayer Output;
        private bool Broken;

        /// <summary>Plays a sound; what cannot be played stays silent and is reported once in the log.</summary>
        public bool Play( string path, int index ) {
            path = path?.TrimEnd( ( char )0 );
            if( string.IsNullOrEmpty( path ) || Broken ) return false;
            try {
                if( Find( path, index ) is not { } found ) return false;
                lock( Voices ) if( Voices.Count < 32 ) Voices.Add( new Voice { Samples = found.Samples, Gain = found.Volume * Plugin.Configuration.ScdVolume } );
            }
            catch( Exception e ) {
                Files[path] = null;
                Dalamud.Error( e, $"Could not play {path}" );
                return false;
            }
            try {
                if( Output != null ) return true;
                Output = new WasapiPlayerBuilder().WithSharedMode().Build();
                Output.Init( new SampleToWaveProvider( this ) );
                Output.Play();
            }
            catch( Exception e ) { // no sound device
                Broken = true;
                Dalamud.Error( e, "No sound output" );
            }
            return !Broken;
        }

        /// <summary>The recording a sound number stands for, decoded to 48 kHz stereo.</summary>
        /// <summary>The .scd open in the editor for a game path, as it is now (a replaced recording is heard at once).</summary>
        public static Func<string, ScdFile> Open { get; set; }

        public (float[] Samples, float Volume)? Find( string path, int index ) {
            if( Open?.Invoke( path ) is { } open ) Files[path] = open;
            else if( Files.TryGetValue( path, out var cached ) && cached != null && Plugin.ScdManager?.Documents.Any( d => d.File == cached ) == true ) Files.Remove( path ); // was the editor's, now closed
            if( !Files.TryGetValue( path, out var file ) ) {
                file = FormatRegistry.Parse( FormatRegistry.ReadBytes( EffectMod.Resolve( path ) ?? path, out _ ), path, verify: false ) as ScdFile;
                Files[path] = file;
            }
            if( file == null || file.Audio.Count == 0 ) return null;
            var sound = index >= 0 && index < file.Sounds.Count ? file.Sounds[index] : file.Sounds.FirstOrDefault();
            var tracks = sound == null ? [] : sound.RandomTracks.Entries.Select( r => r.Track ).Concat( sound.Tracks.Entries ).ToList();
            var audio = tracks.Count == 0 ? 0 : tracks[Random.Shared.Next( tracks.Count )].AudioIdx.Value;
            var entry = file.Audio[audio >= 0 && audio < file.Audio.Count ? audio : 0];
            if( !Decoded.TryGetValue( entry, out var samples ) ) Decoded[entry] = samples = Decode( entry );
            return (samples, sound?.Volume.Value ?? 1);
        }

        private static float[] Decode( ScdAudioEntry entry ) {
            using var source = entry.Data.GetStream();
            using var stream = source.WaveFormat.Encoding == WaveFormatEncoding.Adpcm ? WaveFormatConversionStream.CreatePcmStream( source ) : source;
            var format = stream.WaveFormat;
            var bytes = new MemoryStream();
            var chunk = new byte[format.AverageBytesPerSecond / format.BlockAlign * format.BlockAlign];
            for( int read; bytes.Length < ( long )format.AverageBytesPerSecond * LongestSeconds && ( read = stream.Read( chunk, 0, chunk.Length ) ) > 0; ) bytes.Write( chunk, 0, read );
            var data = bytes.ToArray();
            float[] raw = format.BitsPerSample == 32 ? MemoryMarshal.Cast<byte, float>( data.AsSpan( 0, data.Length / 4 * 4 ) ).ToArray()
                : [.. MemoryMarshal.Cast<byte, short>( data.AsSpan( 0, data.Length / 2 * 2 ) ).ToArray().Select( s => s / 32768f )];
            int channels = format.Channels, frames = raw.Length / channels, second = channels > 1 ? 1 : 0;
            if( frames == 0 ) return [];
            var result = new float[( int )( ( long )frames * Rate / format.SampleRate ) * 2];
            for( var i = 0; i < result.Length / 2; i++ ) {
                var at = i * ( double )format.SampleRate / Rate;
                int a = Math.Min( ( int )at, frames - 1 ), b = Math.Min( a + 1, frames - 1 );
                var u = ( float )( at - a );
                result[i * 2] = raw[a * channels] * ( 1 - u ) + raw[b * channels] * u;
                result[i * 2 + 1] = raw[a * channels + second] * ( 1 - u ) + raw[b * channels + second] * u;
            }
            return result;
        }

        public int Read( Span<float> buffer ) {
            buffer.Clear();
            lock( Voices ) {
                foreach( var voice in Voices ) {
                    var count = Math.Min( buffer.Length, voice.Samples.Length - voice.At );
                    for( var i = 0; i < count; i++ ) buffer[i] += voice.Samples[voice.At + i] * voice.Gain;
                    voice.At += count;
                }
                Voices.RemoveAll( v => v.At >= v.Samples.Length );
            }
            foreach( ref var sample in buffer ) sample = Math.Clamp( sample, -1, 1 );
            return buffer.Length;
        }

        public void Stop() { lock( Voices ) Voices.Clear(); }

        /// <summary>Forgets loaded files, so that edited or replaced ones are read again.</summary>
        public void Refresh() {
            Stop();
            Files.Clear();
            Decoded.Clear();
        }

        public void Dispose() {
            Stop();
            Output?.Dispose();
            Output = null;
        }
    }
}
