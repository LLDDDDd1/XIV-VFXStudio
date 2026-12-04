using System.Text.Json.Nodes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace VfxBridge;

/// <summary>Applies files from the standalone editor as a temporary Penumbra mod, and reports which effects the game loads.</summary>
public sealed class Plugin : IDalamudPlugin {
    private const string Tag = "VFX Editor";
    private const int Priority = 9999; // over the installed mods
    private static readonly string[] Followed = [".avfx", ".tmb", ".pap", ".scd"];

    private readonly IFramework framework;
    private readonly AddTemporaryModAll addMod;
    private readonly RemoveTemporaryModAll removeMod;
    private readonly RedrawObject redraw;
    private readonly ApiVersion version;
    private readonly Penumbra.Api.Helpers.EventSubscriber<nint, string, string> loaded;
    private readonly LinkedList<(string Path, string File, DateTime Time)> recent = [];
    private readonly BridgeServer server;

    public Plugin( IDalamudPluginInterface dalamud, IFramework framework ) {
        this.framework = framework;
        addMod = new( dalamud );
        removeMod = new( dalamud );
        redraw = new( dalamud );
        version = new( dalamud );
        loaded = GameObjectResourcePathResolved.Subscriber( dalamud, OnLoaded );
        server = new BridgeServer( request => this.framework.RunOnFrameworkThread( () => Handle( request ) ) );
    }

    private void OnLoaded( nint _, string gamePath, string file ) {
        if( !Followed.Contains( Path.GetExtension( gamePath ) ) ) return;
        lock( recent ) {
            for( var node = recent.First; node != null; node = node.Next ) if( node.Value.Path == gamePath ) { recent.Remove( node ); break; }
            recent.AddFirst( (gamePath, file, DateTime.UtcNow) );
            if( recent.Count > 200 ) recent.RemoveLast();
        }
    }

    private JsonObject Handle( JsonObject request ) {
        switch( request["command"]?.ToString() ) {
            case "status": {
                var (breaking, feature) = version.Invoke();
                return new JsonObject { ["ok"] = true, ["penumbra"] = $"{breaking}.{feature}" };
            }
            case "push": {
                var files = ( request["files"] as JsonObject ?? [] ).ToDictionary( f => f.Key, f => f.Value!.ToString() );
                if( files.Count == 0 ) throw new ArgumentException( "no files" );
                foreach( var file in files.Values ) if( !Path.IsPathFullyQualified( file ) || !File.Exists( file ) ) throw new FileNotFoundException( $"no such file: {file}" );
                var result = addMod.Invoke( Tag, files, "", Priority ); // the same tag replaces what was there
                if( result != PenumbraApiEc.Success ) throw new InvalidOperationException( $"Penumbra: {result}" );
                if( request["redraw"]?.GetValue<bool>() != false ) redraw.Invoke( 0 );
                return new JsonObject { ["ok"] = true, ["files"] = files.Count };
            }
            case "clear":
                removeMod.Invoke( Tag, Priority );
                redraw.Invoke( 0 );
                return new JsonObject { ["ok"] = true };
            case "recent":
                lock( recent )
                    return new JsonObject { ["ok"] = true, ["loaded"] = new JsonArray( [.. recent.Select( r => ( JsonNode )new JsonObject { ["path"] = r.Path, ["file"] = r.File, ["secondsAgo"] = Math.Round( ( DateTime.UtcNow - r.Time ).TotalSeconds, 1 ) } )] ) };
            default: throw new ArgumentException( "unknown command" );
        }
    }

    public void Dispose() {
        server.Dispose();
        loaded.Dispose();
        try { removeMod.Invoke( Tag, Priority ); }
        catch( Exception ) { } // Penumbra may already be gone
    }
}
