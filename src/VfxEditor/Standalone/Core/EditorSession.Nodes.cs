using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using VfxEditor.Automation;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    /// <summary>Changing an effect's structure: nodes, the items inside them, what they point at, and curves. All undoable.</summary>
    public sealed partial class EditorSession {
        private AvfxFile Effect( string id ) => Get( id ).File as AvfxFile ?? throw new ArgumentException( "这不是特效文件 / not an .avfx document" );

        private interface INodes {
            int Count { get; }
            AvfxNode this[int index] { get; }
            string Default { get; }
            void Remove( int index );
        }

        private sealed class Nodes<T>( AvfxFile file, IUiNodeView<T> view ) : INodes where T : AvfxNode {
            public int Count => view.GetGroup().Items.Count;
            public AvfxNode this[int index] => index >= 0 && index < Count ? view.GetGroup().Items[index] : throw new ArgumentException( $"没有第 {index} 个，共 {Count} 个 / no such node" );
            public string Default => view.GetDefaultPath();
            public void Remove( int index ) => file.Command.AddAndExecute( new AvfxNodeViewRemoveCommand<T>( view, view.GetGroup(), ( T )this[index] ) );
        }

        private static INodes NodesOf( AvfxFile f, string kind ) => kind?.ToLowerInvariant().TrimEnd( 's' ) switch {
            "timeline" => new Nodes<AvfxTimeline>( f, f.TimelineView ),
            "emitter" => new Nodes<AvfxEmitter>( f, f.EmitterView ),
            "particle" => new Nodes<AvfxParticle>( f, f.ParticleView ),
            "effector" => new Nodes<AvfxEffector>( f, f.EffectorView ),
            "binder" => new Nodes<AvfxBinder>( f, f.BinderView ),
            "texture" => new Nodes<AvfxTexture>( f, f.TextureView ),
            "model" => new Nodes<AvfxModel>( f, f.ModelView ),
            _ => throw new ArgumentException( "kind: timeline, emitter, particle, effector, binder, texture, model" ),
        };

        private static readonly string[] Kinds = ["timeline", "emitter", "particle", "effector", "binder", "texture", "model"];

        /// <summary>Adds a default node, a copy of one, or one from another open effect together with everything it uses.</summary>
        public JsonObject AddNode( string id, string kind, int copyOf, string fromId ) => Run( () => {
            var file = Effect( id );
            var nodes = NodesOf( file, kind );
            var before = Kinds.ToDictionary( k => k, k => NodesOf( file, k ).Count );
            if( !string.IsNullOrEmpty( fromId ) ) {
                var temp = Path.Combine( StudioPaths.WorkTempDir, $"vfx-{Guid.NewGuid():N}.vfxedit2" );
                try {
                    AvfxFile.Export( NodesOf( Effect( fromId ), kind )[Math.Max( 0, copyOf )], temp, true );
                    file.Import( temp );
                }
                finally { File.Delete( temp ); }
            }
            else if( copyOf >= 0 ) {
                using var stream = new MemoryStream();
                nodes[copyOf].Write( new BinaryWriter( stream ) );
                stream.Position = 0;
                file.Import( new BinaryReader( stream ), ( int )stream.Length, false, null );
            }
            else file.Import( nodes.Default );
            var added = new JsonObject();
            foreach( var k in Kinds ) if( NodesOf( file, k ).Count is var now && now > before[k] ) added[k] = new JsonArray( Enumerable.Range( before[k], now - before[k] ).Select( i => ( JsonNode )i ).ToArray() );
            return Wire.Success( new JsonObject { ["added"] = added, ["index"] = nodes.Count - 1, ["document"] = Summary( Get( id ) ) } );
        } );

        /// <summary>Removes a node; whatever pointed at it then points at nothing, and later ones move up.</summary>
        public JsonObject RemoveNode( string id, string kind, int index ) => Run( () => {
            var file = Effect( id );
            var nodes = NodesOf( file, kind );
            var users = nodes[index].Parents.Select( p => p.Node.GetText() ).Distinct().Select( n => ( JsonNode )n ).ToArray();
            nodes.Remove( index );
            return Wire.Success( new JsonObject { ["removed"] = $"{kind} {index}", ["wasUsedBy"] = new JsonArray( users ), ["document"] = Summary( Get( id ) ) } );
        } );

        /// <summary>One change to many nodes ("particle:0", "emitter:*"), as one undo step.</summary>
        public JsonObject Batch( string id, string[] nodes, string action, float[] values ) => Run( () => {
            var file = Effect( id );
            var chosen = new List<AvfxNode>();
            foreach( var text in nodes ?? [] ) {
                var parts = text.Split( ':' );
                var all = NodesOf( file, parts[0] );
                chosen.AddRange( parts.Length < 2 || parts[1] == "*" ? Enumerable.Range( 0, all.Count ).Select( i => all[i] ) : [all[int.TryParse( parts[1], out var index ) ? index : throw new ArgumentException( $"{text}: particle:0 / emitter:*" )]] );
            }
            if( chosen.Count == 0 ) throw new ArgumentException( "nodes: [\"particle:0\", \"emitter:*\"]" );
            float V( int i, float fallback ) => values != null && i < values.Length ? float.IsFinite( values[i] ) ? values[i] : throw new ArgumentException( "values" ) : fallback;
            Vector3 Three( float fallback ) => new( V( 0, fallback ), V( 1, values?.Length == 1 && fallback == 1 ? V( 0, 1 ) : fallback ), V( 2, values?.Length == 1 && fallback == 1 ? V( 0, 1 ) : fallback ) );
            var batch = new EffectBatch( file, chosen );
            var copies = new List<AvfxNode>();
            var changed = action?.ToLowerInvariant() switch {
                "move" => batch.Move( _ => Three( 0 ) ),
                "rotate" => batch.Rotate( Three( 0 ) ),
                "circle" => batch.Circle( new Orbit { Plane = ( OrbitPlane )Math.Clamp( ( int )V( 0, 1 ), 0, 2 ), Radius = V( 1, 1 ), Speed = V( 2, 180 ), Start = V( 3, 0 ), Rise = V( 4, 0 ) }, true ),
                "scale" => batch.Scale( Three( 1 ) ),
                "recolor" => batch.Recolor( V( 0, 0 ), V( 1, 1 ), V( 2, 1 ), V( 3, 1 ) ),
                "tint" => batch.Tint( Three( 1 ) ),
                "speed" => batch.Speed( V( 0, 1 ) ),
                "offset" => batch.Offset( ( int )V( 0, 0 ) ),
                "delay" => batch.Delay( ( int )V( 0, 0 ) ),
                "show" => batch.Show( true ),
                "hide" => batch.Show( false ),
                "delete" => batch.Delete(),
                "duplicate" => ( copies = batch.Duplicate() ).Count > 0,
                _ => throw new ArgumentException( "action: move, rotate, circle, scale, recolor, tint, speed, delay, offset, show, hide, delete, duplicate" ),
            };
            return Wire.Success( new JsonObject { ["changed"] = changed, ["nodes"] = chosen.Count, ["copies"] = new JsonArray( copies.Select( c => ( JsonNode )c.GetText() ).ToArray() ), ["document"] = Summary( Get( id ) ) } );
        } );

        // ===== Items inside nodes =====

        private static (object Owner, IList List, string Path) ListAt( AvfxFile file, string path ) {
            var dot = path.LastIndexOf( '.' );
            if( dot < 0 || Snapshot.Resolve( file, path ) is not IList list ) throw new ArgumentException( "path must be a list inside a node, such as Main.Emitters[0].Particles / 需要节点内的列表路径" );
            return (Snapshot.Resolve( file, path[..dot] ), list, path);
        }

        /// <summary>Adds an entry to a node's list: what an emitter creates, what a timeline plays, a particle's UV sets.</summary>
        public JsonObject AddItem( string id, string path ) => Run( () => {
            var file = Effect( id );
            var (owner, list, _) = ListAt( file, path );
            var count = list.Count;
            file.Command.ExecuteAutomation( () => ChangeItem( file, owner, list, null ) );
            if( list.Count == count ) throw new ArgumentException( $"不能再往 {path} 里添加 / nothing more can be added" );
            return Wire.Success( new JsonObject { ["path"] = $"{path}[{list.Count - 1}]", ["document"] = Summary( Get( id ) ) } );
        } );

        public JsonObject RemoveItem( string id, string path ) => Run( () => {
            var file = Effect( id );
            var bracket = path.LastIndexOf( '[' );
            if( bracket < 0 || !path.EndsWith( ']' ) ) throw new ArgumentException( "path must end with an index / 路径要以 [序号] 结尾" );
            var item = Snapshot.Resolve( file, path );
            var (owner, list, _) = ListAt( file, path[..bracket] );
            file.Command.ExecuteAutomation( () => ChangeItem( file, owner, list, item ) );
            return Wire.Success( new JsonObject { ["removed"] = path, ["document"] = Summary( Get( id ) ) } );
        } );

        private static void ChangeItem( AvfxFile file, object owner, IList list, object remove ) {
            if( owner is AvfxTimeline timeline && ReferenceEquals( list, timeline.Items ) ) {
                file.Command.AddAndExecute( remove == null ? new UiTimelineItemAddCommand( timeline.ItemSplit ) : new UiTimelineItemRemoveCommand( timeline.ItemSplit, ( AvfxTimelineItem )remove ) );
                return;
            }
            if( owner is AvfxScheduler scheduler && ReferenceEquals( list, scheduler.Items ) ) {
                static void Link( AvfxSchedulerItem item, bool add ) { if( add ) item.TimelineSelect.Enable(); else item.TimelineSelect.Disable(); }
                file.Command.AddAndExecute( remove == null ? new ListAddCommand<AvfxSchedulerItem>( scheduler.Items, new AvfxSchedulerItem( scheduler, "Item", true ), Link )
                    : new ListRemoveCommand<AvfxSchedulerItem>( scheduler.Items, ( AvfxSchedulerItem )remove, Link ) );
                return;
            }
            // Every other list has an editor view that knows how to add to it.
            foreach( var field in owner.GetType().GetFields( BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic ) ) {
                var type = field.FieldType;
                while( type != null && !( type.IsGenericType && type.GetGenericTypeDefinition() == typeof( AvfxItemSplitView<> ) ) ) type = type.BaseType;
                if( type == null || field.GetValue( owner ) is not { } view ) continue;
                FieldInfo items = null;
                for( var t = view.GetType(); t != null && items == null; t = t.BaseType ) items = t.GetField( "Items", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic );
                if( !ReferenceEquals( items?.GetValue( view ), list ) ) continue;
                var command = ( remove == null ? typeof( AvfxItemSplitViewAddCommand<> ) : typeof( AvfxItemSplitViewRemoveCommand<> ) ).MakeGenericType( type.GetGenericArguments() );
                file.Command.AddAndExecute( ( ICommand )Activator.CreateInstance( command, remove == null ? [view, list] : [view, list, remove] ) );
                return;
            }
            throw new ArgumentException( "这个列表不能增删 / this list cannot be changed" );
        }

        // ===== Links and types =====

        /// <summary>Values the editor keeps in step with other state, which a plain write would miss: links between nodes and node types.</summary>
        private static JsonObject SetSpecial( AvfxFile file, string path, JsonObject arguments ) {
            if( !path.EndsWith( ".Value", StringComparison.Ordinal ) ) return null;
            var target = path[..^6];
            if( target.EndsWith( ".Type", StringComparison.Ordinal ) && Snapshot.Resolve( file, target[..^5] ) is AvfxNode typed && FieldOf( typed, "Type" ) is AvfxBase type && type.GetType().Name.StartsWith( "AvfxDataEnum" ) ) {
                var parsed = type.GetType().GetField( "Parsed" )!.GetValue( type )!;
                var valueType = parsed.GetType().GetField( "Value" )!.FieldType;
                if( !Enum.TryParse( valueType, arguments["value"]?.ToString(), true, out var next ) ) throw new ArgumentException( $"可选类型 types: {string.Join( ", ", Enum.GetNames( valueType ) )}" );
                var previous = parsed.GetType().GetField( "Value" )!.GetValue( parsed );
                if( !Equals( previous, next ) ) file.Command.ExecuteAutomation( () => parsed.GetType().GetMethod( "Update", [valueType] )!.Invoke( parsed, [next] ) );
                return Wire.Success( new JsonObject { ["changed"] = !Equals( previous, next ), ["previous"] = previous?.ToString(), ["value"] = next.ToString() } );
            }

            // A node reference: "….TargetIdx.Value", or one entry of a list, "….ModelIdx[0].Value".
            var entry = 0;
            var bracket = target.EndsWith( ']' ) ? target.LastIndexOf( '[' ) : -1;
            var isList = bracket >= 0 && int.TryParse( target[( bracket + 1 )..^1], out entry );
            object literal;
            try { literal = Snapshot.Resolve( file, isList ? target[..bracket] : target ); }
            catch( ArgumentException ) { return null; }
            if( literal is not (AvfxInt or AvfxIntList) ) return null;
            foreach( var node in Kinds.SelectMany( k => Enumerable.Range( 0, NodesOf( file, k ).Count ).Select( i => NodesOf( file, k )[i] ) ).Concat( file.Main.Schedulers ) )
                foreach( var selector in node.Selectors ) {
                    if( !ReferenceEquals( selector.GetType().GetField( "Literal" )?.GetValue( selector ), literal ) ) continue;
                    var method = typeof( EditorSession ).GetMethod( isList ? nameof( SelectInList ) : nameof( SelectOne ), BindingFlags.Static | BindingFlags.NonPublic )!.MakeGenericMethod( selector.GetType().GetGenericArguments() );
                    var value = arguments["value"]?.GetValue<int>() ?? -1;
                    try { file.Command.ExecuteAutomation( () => method.Invoke( null, isList ? [file, selector, value, entry] : [file, selector, value] ) ); }
                    catch( TargetInvocationException e ) when( e.InnerException != null ) { throw e.InnerException; }
                    return Wire.Success( new JsonObject { ["changed"] = true, ["path"] = path, ["value"] = value, ["link"] = true } );
                }
            return null;
        }

        private static object FieldOf( object owner, string name ) {
            for( var type = owner.GetType(); type != null; type = type.BaseType )
                if( type.GetField( name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly ) is { } field ) return field.GetValue( owner );
            return null;
        }

        private static T Pick<T>( NodeGroup<T> group, int index ) where T : AvfxNode => index < 0 ? null
            : index < group.Items.Count ? group.Items[index] : throw new ArgumentException( $"没有第 {index} 个，共 {group.Items.Count} 个 / no such node" );

        private static void SelectOne<T>( AvfxFile file, AvfxNodeSelect<T> select, int index ) where T : AvfxNode {
            var node = Pick( select.Group, index );
            if( !select.Literal.IsAssigned() ) file.Command.AddAndExecute( new AvfxAssignCommand( select.Literal, true ) );
            file.Command.AddAndExecute( new AvfxNodeSelectCommand<T>( select, node ) );
        }

        private static void SelectInList<T>( AvfxFile file, AvfxNodeSelectList<T> select, int index, int entry ) where T : AvfxNode {
            var node = Pick( select.Group, index );
            if( entry == select.Selected.Count ) file.Command.AddAndExecute( new AvfxNodeSelectListAddCommand<T>( select ) );
            if( entry < 0 || entry >= select.Selected.Count ) throw new ArgumentException( $"列表只有 {select.Selected.Count} 项 / the list is shorter" );
            file.Command.AddAndExecute( new AvfxNodeSelectListCommand<T>( select, node, entry ) );
        }

        /// <summary>Switches an optional part of an effect on or off.</summary>
        public JsonObject Assign( string id, string path, bool assigned ) => Run( () => {
            var file = Effect( id );
            if( Snapshot.Resolve( file, path ) is not AvfxBase item ) throw new ArgumentException( "这不是可开关的部分 / not an optional part" );
            if( !assigned && item is AvfxOptional { Locked: true } ) throw new ArgumentException( "游戏需要这部分，不能移除；可以把它的 Enabled 设为 false / the game needs this part: set its Enabled to false instead" );
            file.Command.ExecuteAutomation( () => {
                if( assigned ) AssignParents( file, path );
                file.Command.AddAndExecute( new AvfxAssignCommand( item, assigned ) );
            } );
            return Wire.Success( new JsonObject { ["path"] = path, ["assigned"] = item.IsAssigned() } );
        } );

        /// <summary>An unassigned part is not written to the file, nor is anything inside it.</summary>
        private static void AssignParents( AvfxFile file, string path ) {
            for( var dot = path.IndexOf( '.' ); dot >= 0; dot = path.IndexOf( '.', dot + 1 ) )
                if( Snapshot.Resolve( file, path[..dot] ) is AvfxBase parent && !parent.IsAssigned() ) file.Command.AddAndExecute( new AvfxAssignCommand( parent, true ) );
        }

        // ===== Curves =====

        private static JsonObject Describe( AvfxCurveData curve, string path ) => new() {
            ["path"] = path,
            ["name"] = curve.Name,
            ["assigned"] = curve.IsAssigned(),
            ["kind"] = curve.Type.ToString().ToLowerInvariant(),
            ["unit"] = curve.Type == CurveType.Angle ? "degrees" : null,
            ["before"] = curve.PreBehavior.Value.ToString(),
            ["after"] = curve.PostBehavior.Value.ToString(),
            ["random"] = curve.Random.Value.ToString(),
            ["keys"] = new JsonArray( curve.Keys.Select( k => ( JsonNode )new JsonObject {
                ["time"] = k.Time.Value,
                ["type"] = k.Type.Value.ToString(),
                ["value"] = curve.IsColor ? new JsonArray( k.Data.Value.X, k.Data.Value.Y, k.Data.Value.Z ) : JsonValue.Create( curve.Type == CurveType.Angle ? MathF.Round( k.Data.Value.Z * 180 / MathF.PI, 4 ) : k.Data.Value.Z ),
                ["tangentIn"] = curve.IsColor ? null : k.Data.Value.X,
                ["tangentOut"] = curve.IsColor ? null : k.Data.Value.Y,
            } ).ToArray() ),
        };

        /// <summary>Reads a curve or, given keys, replaces its contents. A path to several curves lists them all.</summary>
        public JsonObject Curve( string id, string path, JsonArray keys, string before, string after, string random ) => Run( () => {
            var file = Effect( id );
            var target = Snapshot.Resolve( file, path );
            if( target is not AvfxCurveData curve ) {
                if( keys != null || target == null ) throw new ArgumentException( "path must be one curve, such as Main.Particles[0].Scale.X / 需要具体到一条曲线" );
                var all = target.GetType().GetFields( BindingFlags.Instance | BindingFlags.Public ).Select( f => (f.Name, Value: f.GetValue( target )) ).ToList();
                var found = all.Where( f => f.Value is AvfxCurveData ).Select( f => Describe( ( AvfxCurveData )f.Value, $"{path}.{f.Name}" ) )
                    .Concat( all.Where( f => f.Value is VfxEditor.Formats.AvfxFormat.Curve.AvfxCurveBase and not AvfxCurveData ).SelectMany( g => g.Value.GetType().GetFields( BindingFlags.Instance | BindingFlags.Public ).Where( f => f.FieldType == typeof( AvfxCurveData ) )
                        .Select( f => Describe( ( AvfxCurveData )f.GetValue( g.Value ), $"{path}.{g.Name}.{f.Name}" ) ) ) ).ToList();
                return Wire.Success( new JsonObject { ["curves"] = new JsonArray( found.Where( c => c["assigned"]!.GetValue<bool>() ).Select( c => ( JsonNode )c ).ToArray() ), ["unassigned"] = new JsonArray( found.Where( c => !c["assigned"]!.GetValue<bool>() ).Select( c => ( JsonNode )c["path"]!.GetValue<string>() ).ToArray() ) } );
            }

            static T Named<T>( string text ) where T : struct, Enum => Enum.TryParse<T>( text, true, out var value ) && Enum.IsDefined( value ) ? value : throw new ArgumentException( $"{text}: {string.Join( ", ", Enum.GetNames<T>() )}" );
            List<AvfxCurveKey> next = null;
            if( keys != null ) {
                next = [];
                foreach( var key in keys.OfType<JsonObject>() ) {
                    var time = key["time"]?.GetValue<int>() ?? throw new ArgumentException( "every key needs time and value / 每个关键帧都要有 time 和 value" );
                    if( time is < 0 or > short.MaxValue ) throw new ArgumentException( $"time {time}: 0..{short.MaxValue}" );
                    var type = Named<KeyType>( key["type"]?.GetValue<string>() ?? "Linear" );
                    if( curve.IsColor ) {
                        var c = key["value"] as JsonArray is { Count: >= 3 } rgb ? rgb : throw new ArgumentException( "a colour key's value is [r, g, b] / 颜色是 [r, g, b]" );
                        next.Add( new AvfxCurveKey( curve, type, time, Number( c[0] ), Number( c[1] ), Number( c[2] ) ) );
                    }
                    else {
                        var value = Number( key["value"] );
                        next.Add( new AvfxCurveKey( curve, type, time, key["tangentIn"] == null ? 1 : Number( key["tangentIn"] ), key["tangentOut"] == null ? 1 : Number( key["tangentOut"] ), curve.Type == CurveType.Angle ? value * MathF.PI / 180 : value ) );
                    }
                }
                if( next.Count == 0 ) throw new ArgumentException( "至少要有一个关键帧，或者用 vfx_assign 关闭曲线 / at least one key, or switch the curve off with vfx_assign" );
                next = [.. next.OrderBy( k => k.Time.Value )];
            }
            CurveBehavior? pre = before == null ? null : Named<CurveBehavior>( before ), post = after == null ? null : Named<CurveBehavior>( after );
            RandomType? rand = random == null ? null : Named<RandomType>( random );
            if( next != null || pre != null || post != null || rand != null )
                file.Command.ExecuteAutomation( () => {
                    AssignParents( file, path );
                    if( !curve.IsAssigned() ) file.Command.AddAndExecute( new AvfxAssignCommand( curve, true, recurse: true ) );
                    if( next != null ) file.Command.AddAndExecute( new ListSetCommand<AvfxCurveKey>( curve.Keys, next, curve.Cleanup ) );
                    if( pre != null ) curve.PreBehavior.Parsed.Update( pre.Value );
                    if( post != null ) curve.PostBehavior.Parsed.Update( post.Value );
                    if( rand != null ) curve.Random.Parsed.Update( rand.Value );
                } );
            return Wire.Success( Describe( curve, path ) );
        } );

        private static float Number( JsonNode node ) => node is JsonValue && double.TryParse( node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var number ) && float.IsFinite( ( float )number ) ? ( float )number : throw new ArgumentException( $"不是数字 / not a number: {node?.ToJsonString() ?? "null"}" );
    }
}
