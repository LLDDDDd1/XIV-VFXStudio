using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace VfxStudio;

/// <summary>
/// One JSON request per line over a named pipe, one JSON reply per line. Only programs of the same Windows user can connect.
/// Knows nothing about the game, so it is tested without it.
/// </summary>
public sealed class BridgeServer : IDisposable {
    public const string PipeName = "ffxiv-vfx-bridge";
    private const int MaxRequest = 4 * 1024 * 1024;

    private readonly Func<JsonObject, Task<JsonObject>> handle;
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;

    public BridgeServer( Func<JsonObject, Task<JsonObject>> handle, string pipeName = PipeName ) {
        this.handle = handle;
        loop = Task.Run( () => Listen( pipeName ) );
    }

    private async Task Listen( string name ) {
        while( !stop.IsCancellationRequested ) {
            try {
                await using var pipe = new NamedPipeServerStream( name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly );
                await pipe.WaitForConnectionAsync( stop.Token );
                await Serve( pipe );
            }
            catch( OperationCanceledException ) { return; }
            catch( Exception ) { await Task.Delay( 500 ); } // a client that left mid-sentence, or another copy holding the name
        }
    }

    private async Task Serve( Stream pipe ) {
        var buffer = new byte[65536];
        var line = new MemoryStream();
        while( true ) {
            var read = await pipe.ReadAsync( buffer, stop.Token );
            if( read == 0 ) return;
            for( var start = 0; start < read; ) {
                var end = Array.IndexOf( buffer, ( byte )'\n', start, read - start );
                line.Write( buffer, start, ( end < 0 ? read : end ) - start );
                if( line.Length > MaxRequest ) return;
                if( end < 0 ) break;
                start = end + 1;
                JsonObject reply;
                try { reply = await handle( JsonNode.Parse( Encoding.UTF8.GetString( line.ToArray() ) ) as JsonObject ?? [] ); }
                catch( Exception e ) { reply = new JsonObject { ["ok"] = false, ["error"] = e.Message }; }
                line.SetLength( 0 );
                await pipe.WriteAsync( Encoding.UTF8.GetBytes( reply.ToJsonString() + "\n" ), stop.Token );
            }
        }
    }

    public void Dispose() {
        stop.Cancel();
        try { loop.Wait( 2000 ); }
        catch( AggregateException ) { }
        stop.Dispose();
    }
}
