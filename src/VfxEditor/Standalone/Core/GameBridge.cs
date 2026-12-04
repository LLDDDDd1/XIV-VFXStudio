using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace VfxEditor.Standalone.Core {
    /// <summary>Talks to the bridge plugin in the running game (bridge/VfxBridge), over a named pipe on this computer.</summary>
    public static class GameBridge {
        private const string PipeName = "ffxiv-vfx-bridge";

        public static JsonObject Send( JsonObject request ) {
            using var pipe = new NamedPipeClientStream( ".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly );
            try { pipe.Connect( 700 ); }
            catch( Exception e ) when( e is TimeoutException or IOException ) { throw new ArgumentException( "没有连上游戏：请先启动游戏并启用 VFX Editor Bridge 插件 / the game is not running or the bridge plugin is off" ); }
            using var timeout = new CancellationTokenSource( 10_000 );
            pipe.WriteAsync( Encoding.UTF8.GetBytes( request.ToJsonString() + "\n" ), timeout.Token ).AsTask().GetAwaiter().GetResult();
            using var reader = new StreamReader( pipe, Encoding.UTF8 );
            var line = reader.ReadLineAsync( timeout.Token ).AsTask().GetAwaiter().GetResult() ?? throw new IOException( "游戏端断开了连接 / the game closed the connection" );
            var reply = ( JsonObject )JsonNode.Parse( line );
            return reply["ok"]?.GetValue<bool>() == true ? reply : throw new ArgumentException( $"游戏端 / in the game: {reply["error"]}" );
        }

        /// <summary>Applies the files in the game as a temporary mod, in place of what was sent before.</summary>
        public static void Push( IEnumerable<ModExport.Item> items ) {
            var files = new JsonObject();
            foreach( var item in items ) files[item.GamePath] = SkillReplace.Store( item.GamePath, item.Data );
            Send( new JsonObject { ["command"] = "push", ["files"] = files } );
        }
    }
}
