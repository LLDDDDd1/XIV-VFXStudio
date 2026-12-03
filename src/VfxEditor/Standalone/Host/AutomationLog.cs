using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace VfxEditor.Automation {
    /// <summary>Bounded in-memory log ring used by the CLI/MCP diagnostics tools.</summary>
    public static class AutomationLog {
        private static readonly object Lock = new();
        private static readonly Queue<JsonObject> Logs = new();
        private static long Sequence;

        public static void Record( string level, string message ) {
            lock( Lock ) {
                Logs.Enqueue( new JsonObject {
                    ["sequence"] = ++Sequence,
                    ["timeUtc"] = DateTimeOffset.UtcNow.ToString( "O" ),
                    ["level"] = level,
                    ["message"] = message.Length > 4096 ? message[..4096] : message
                } );
                while( Logs.Count > 500 ) Logs.Dequeue();
            }
        }

        public static JsonArray Read( long since, int limit ) {
            lock( Lock ) {
                return new JsonArray( Logs.Where( x => x["sequence"]!.GetValue<long>() > since ).Take( limit ).Select( x => (JsonNode)x.DeepClone() ).ToArray() );
            }
        }
    }
}
