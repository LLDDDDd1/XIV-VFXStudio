using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.ShcdFormat;
using VfxEditor.Formats.ShpkFormat;
using VfxEditor.Formats.ShpkFormat.Keys;
using VfxEditor.Formats.ShpkFormat.Materials;
using VfxEditor.Formats.ShpkFormat.Nodes;
using VfxEditor.Formats.ShpkFormat.Shaders;
using VfxEditor.Formats.ShpkFormat.Utils;
using VfxEditor.Parsing;
using static VfxEditor.Utils.ShaderUtils;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A shader package without tabs: its shaders, parameters, keys, nodes and clusters in one list. The aliases, up to
    /// hundreds of thousands of two numbers each, are one table on their heading's page. A single shader file has the same shader page.
    /// </summary>
    public static class ShpkPage {
        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Red = new( 0.95f, 0.45f, 0.42f, 1 );

        private sealed class State {
            public readonly FlatList List = new( "shpk" ) { Kept = true };
            public List<FlatRow> Rows;
            public (int Changes, Language Language) Made;
            public int MadeAt;
            /// <summary>The rows of the long lists with what they were made from: after a change only the others are made anew.</summary>
            public Dictionary<object, ((long, long) Print, FlatRow Row)> Kept = [];
            /// <summary>How many passes draw with each shader.</summary>
            public int[] Vertex = [], Pixel = [];
            /// <summary>The values the nodes have for each key, over all kinds of keys, and the key's default.</summary>
            public uint[][] Used = [];
            public object Gesture = new();
            public uint GestureItem;
            // What was found last, so that it is only searched for again after a change
            public string Find = "";
            public (List<ShpkAlias> Of, string Words, int Changes) FoundFor;
            public List<int> Found = [];
            public (ShpkShader Of, int Changes) UsersOf;
            public List<(int Node, int Pass)> Users = [];
        }

        private static readonly ConditionalWeakTable<VfxEditor.FileManager.FileManagerFile, State> States = new();

        // ===== The list =====

        /// <summary>All parts of a package. Draws nothing.</summary>
        public static List<FlatRow> Rows( ShpkFile file ) => Build( file, new State() );

        /// <summary>The same as the page gets them after a change, for measuring it.</summary>
        public static Func<List<FlatRow>> Again( ShpkFile file ) {
            var state = new State();
            return () => Build( file, state );
        }

        private static List<FlatRow> Build( ShpkFile file, State state ) {
            Count( file, state );
            var (before, kept) = (state.Kept, new Dictionary<object, ((long, long) Print, FlatRow Row)>( state.Kept.Count, ReferenceEqualityComparer.Instance ));
            state.Kept = kept;
            FlatRow Keep( object item, (long, long) print, Func<FlatRow> make ) {
                var row = before.TryGetValue( item, out var was ) && was.Print == print ? was.Row : make();
                kept[item] = (print, row);
                return row;
            }
            var rows = new List<FlatRow>( 400 + file.Nodes.Count + file.PixelShaders.Count );

            void Group<T>( List<T> of, string name, string kind, string help, Action page, string add, Func<T> make, Func<T, int, FlatRow> row, Func<T, ICommand> delete = null, Func<T, int, (long, long)> print = null ) where T : class {
                if( of.Count == 0 && page == null ) return;
                rows.Add( new FlatRow {
                    Item = of, Name = name, About = $"{of.Count}", StartsClosed = true,
                    Draw = () => {
                        Gui.TextWrapped( help );
                        if( make != null && Plus( add ) ) Add( state, of, make() );
                        page?.Invoke();
                    },
                } );
                for( var i = 0; i < of.Count; i++ ) rows.Add( print == null ? Made( of[i], i ) : Kept( of[i], i ) );

                FlatRow Kept( T item, int i ) {
                    var now = print( item, i );
                    var row = before.TryGetValue( item, out var was ) && was.Print == now ? was.Row : Made( item, i );
                    kept[item] = (now, row);
                    return row;
                }
                FlatRow Made( T item, int i ) {
                    var made = row( item, i );
                    (made.Item, made.Depth, made.Kind) = (item, 1, kind);
                    if( make != null ) made.Delete = delete == null ? () => CommandManager.Add( new ListRemoveCommand<T>( of, item ) ) : () => CommandManager.Add( delete( item ) );
                    return made;
                }
            }

            foreach( var (stage, name, english, of) in Stages( file ) ) {
                var uses = stage == ShaderStage.Vertex ? state.Vertex : stage == ShaderStage.Pixel ? state.Pixel : null;
                Group( of, $"{name}着色器¦{english} shaders", $"{name}¦{english}", "节点的通道按编号使用这里的着色器。新的加在最后；删掉一个，它后面的编号都会往前移，通道里写的编号不会跟着变。¦Nodes' passes use these shaders by number. A new one goes last. Deleting one moves the numbers of those after it, and the numbers in the passes stay as they are.",
                    null, $"添加{name}着色器¦Add a {english.ToLowerInvariant()} shader", () => file.NewShader( stage ), ( shader, i ) => new FlatRow {
                        Name = $"{name}着色器 {i}¦{english} shader {i}",
                        About = uses == null ? Size( shader ) : $"用 {uses[i]} 次 · {Size( shader )}¦used {uses[i]}× · {Size( shader )}",
                        WordsLater = () => string.Join( ' ', shader.Constants.Concat( shader.Samplers ).Concat( shader.Resources ).Concat( shader.Textures ).Select( p => p.GetText() ) ),
                        Draw = () => Shader( shader, file, state ),
                    } );
            }

            if( file.MaterialParameters.Count > 0 || !file.IsLegacy ) Group( file.MaterialParameters, "材质参数¦Material parameters", "材质参数¦Parameters", "材质交给着色器的数值，各占 g_MaterialParameter 里的几格。¦The numbers a material gives the shaders, each at its place in g_MaterialParameter.",
                () => {
                    if( !file.IsLegacy ) file.HasDefaultMaterialValues.Draw();
                    Slots( file, state, null );
                }, "添加材质参数¦Add a material parameter", file.NewParameter, ( p, i ) => {
                    var known = MaterialPage.Known( p.Id.Value );
                    return new FlatRow {
                        Name = known?.Shown ?? $"参数 {i}¦Parameter {i}", About = $"[{p.StartSlot / 4}].{p.GetText().Split( '.' )[^1]}", Words = $"0x{p.Id.Value:X8} {known?.Name} {p.GetText()}",
                        Draw = () => {
                            if( known is { } c ) Gui.TextDisabled( c.Name );
                            p.Draw();
                            ImGui.Spacing();
                            Slots( file, state, p );
                        },
                    };
                } );

            foreach( var (name, english, one, of) in new[] {
                ("常量", "Constants", "a constant", file.Constants), ("采样器", "Samplers", "a sampler", file.Samplers), ("贴图", "Textures", "a texture", file.Textures), ("资源", "Resources", "a resource", file.Resources) } ) {
                Group( of, $"{name}¦{english}", $"{name}¦{english}", "整个着色器包一共用到的；每个着色器自己的在它的页里。¦What the whole package uses; each shader's own are on its page.",
                    null, $"添加{name}¦Add {one}", () => new ShpkParameterInfo( ShaderFileType.Shpk ), ( p, i ) => new FlatRow {
                        Name = p.GetText().Length > 0 ? p.GetText() : $"{name} {i}¦{english[..^1]} {i}", Words = $"{i} 0x{p.Id:X8}",
                        Draw = () => {
                            p.Draw();
                            Gui.TextDisabled( $"校验值 0x{p.Id:X8}（由名称算出）¦Checksum 0x{p.Id:X8} (made from the name)" );
                        },
                    } );
            }

            var column = 0;
            foreach( var (keys, title, english) in KeyKinds( file ) ) {
                var from = column;
                var views = keys == file.SubViewKeys;
                Group( keys, $"{title}宏¦{english} keys", "着色器宏¦Keys", views ? "固定两个，文件里只存它们的默认值。¦Always two; the file only keeps their defaults." : "每个节点对每个宏都有一个值。添加或删除一个宏，会同时改所有节点；节点的选择器不会重新计算。¦Every node has a value for each key. Adding or deleting a key changes all nodes with it; the nodes' selectors are not calculated anew.",
                    null, $"添加{title}宏¦Add a {english.ToLowerInvariant()} key", views ? null : () => new ShpkKey(), ( key, i ) => new FlatRow {
                        Name = KeyName( keys, i, views ), Words = $"0x{key.Id.Value:X8} 0x{key.DefaultValue.Value:X8} {ParsedCrc.Shown( key.DefaultValue.Value, CrcMaps.Keys )}",
                        Draw = () => {
                            if( !views ) key.Id.DrawPicked( CrcMaps.Keys );
                            key.DefaultValue.DrawPicked( CrcMaps.Keys, from + i < state.Used.Length ? state.Used[from + i] : null );
                        },
                    }, key => file.DeleteKey( keys, key ) );
                column += keys.Count;
            }

            // The words are put together once for each value, not for each node
            var words = new Dictionary<uint, string>();
            string Word( uint value ) => words.TryGetValue( value, out var text ) ? text : words[value] = CrcMaps.Keys.TryGetValue( value, out var name ) ? $"{name} 0x{value:X8}" : $"0x{value:X8}";
            Group( file.Nodes, "节点¦Nodes", "节点¦Nodes", "一组宏的值对应一个节点，节点写明每个通道用哪个着色器。搜索选择器、宏的值或名称都能找到节点。¦A node is for one set of key values and says which shaders each pass draws with. Search for a selector, or for a key's value or its name.",
                null, "添加节点¦Add a node", file.NewNode, ( node, i ) => new FlatRow {
                    Name = $"0x{node.Selector.Value:X8}", About = $"#{i} · {node.Passes.Count} 个通道¦#{i} · {node.Passes.Count} passes", WordsLater = () => string.Join( ' ', node.KeyValues.Select( Word ) ),
                    Draw = () => Node( file, node, state ),
                    Duplicate = () => Add( state, file.Nodes, file.Copy( node ) ),
                }, null, ( node, i ) => (( long )i << 32 | node.Selector.Value, ( long )node.Passes.Count << 32 | file.SelectorOf( node )) );

            if( file.Aliases.Count > 0 || file.HasMoreStages ) rows.Add( new FlatRow {
                Item = file.Aliases, Name = "别名¦Aliases", About = $"{file.Aliases.Count}",
                Draw = () => {
                    Gui.TextWrapped( "另外的选择器，各指向一个节点。¦More selectors, each leading to a node." );
                    Aliases( file, file.Aliases, state, 0 );
                },
            } );

            if( file.HasClusters ) Group( file.NodeAliasClusters, "簇¦Clusters", "簇¦Clusters", "按子视图分组的别名。¦Aliases grouped by sub-view.", null, "添加簇¦Add a cluster", () => new ShpkNodeAliasCluster(), ( cluster, i ) => new FlatRow {
                Name = $"簇 {i}¦Cluster {i}", About = $"{cluster.SubClusters.Count}", Words = $"0x{cluster.SubView1.Value:X8} 0x{cluster.SubView2.Value:X8}", StartsClosed = true,
                Draw = () => {
                    cluster.SubView1.Draw();
                    cluster.SubView2.Draw();
                    if( Plus( "添加子簇¦Add a sub-cluster" ) ) Add( state, cluster.SubClusters, new ShpkNodeAliasSubCluster() );
                    if( Gui.CollapsingHeader( "未知值¦Unknown values" ) ) cluster.Unk141E.Draw();
                },
            } );
            // Those inside go in after their own cluster
            for( var at = rows.Count - 1; at >= 0 && rows[at].Item is ShpkNodeAliasCluster cluster; at-- ) rows.InsertRange( at + 1, cluster.SubClusters.Select( ( sub, i ) => Keep( sub, (i, sub.Aliases.Count), () => new FlatRow {
                Item = sub, Depth = 2, Kind = "子簇¦Sub-clusters", Name = $"子簇 {i}¦Sub-cluster {i}", About = $"{sub.Aliases.Count} 个别名¦{sub.Aliases.Count} aliases",
                Draw = () => {
                    sub.OwnIndex.Draw();
                    Aliases( file, sub.Aliases, state, 0 );
                },
                Delete = () => CommandManager.Add( new ListRemoveCommand<ShpkNodeAliasSubCluster>( cluster.SubClusters, sub ) ),
            } ) ) );
            return rows;
        }

        private static IEnumerable<(ShaderStage, string, string, List<ShpkShader>)> Stages( ShpkFile file ) => [
            (ShaderStage.Vertex, "顶点", "Vertex", file.VertexShaders), (ShaderStage.Pixel, "像素", "Pixel", file.PixelShaders), (ShaderStage.Hull, "外壳", "Hull", file.HullShaders),
            (ShaderStage.Domain, "域", "Domain", file.DomainShaders), (ShaderStage.Geometry, "几何", "Geometry", file.GeometryShaders) ];

        private static IEnumerable<(List<ShpkKey> Keys, string Name, string English)> KeyKinds( ShpkFile file ) => [
            (file.SystemKeys, "系统", "System"), (file.SceneKeys, "场景", "Scene"), (file.MaterialKeys, "材质", "Material"), (file.SubViewKeys, "子视图", "Sub-view") ];

        private static string KeyName( List<ShpkKey> keys, int i, bool views ) => views ? $"子视图 {i + 1}¦Sub-view {i + 1}" : ParsedCrc.Shown( keys[i].Id.Value, CrcMaps.Keys );

        private static string Size( ShpkShader shader ) => $"{shader.Program.Length / 1024f:0.0} KB";

        private static void Count( ShpkFile file, State state ) {
            (state.Vertex, state.Pixel) = (new int[file.VertexShaders.Count], new int[file.PixelShaders.Count]);
            var groups = file.KeyGroups;
            var used = groups.SelectMany( g => g.Keys ).Select( k => new HashSet<uint> { k.DefaultValue.Value } ).ToArray();
            var last = new uint[used.Length]; // neighbours mostly have the same values
            foreach( var node in file.Nodes ) {
                foreach( var pass in node.Passes ) {
                    if( pass.VertexShaderIdx.Value < state.Vertex.Length ) state.Vertex[pass.VertexShaderIdx.Value]++;
                    if( pass.PixelShaderIdx.Value < state.Pixel.Length ) state.Pixel[pass.PixelShaderIdx.Value]++;
                }
                var from = 0;
                foreach( var (keys, values) in groups ) {
                    var has = values( node );
                    for( var i = 0; i < keys.Count && i < has.Count; i++ ) {
                        var value = has[i].Id.Value;
                        if( value != last[from + i] || value == 0 ) used[from + i].Add( last[from + i] = value );
                    }
                    from += keys.Count;
                }
            }
            state.Used = [.. used.Select( u => u.ToArray() )];
        }

        private static void Add<T>( State state, List<T> to, T item ) where T : class {
            CommandManager.Add( new ListAddCommand<T>( to, item ) );
            state.List.Choose( item );
        }

        // ===== The page =====

        /// <summary>What the page can add, each one step to undo.</summary>
        public static List<(string Text, Action Do)> Adds( ShpkFile file ) {
            var state = States.GetOrCreateValue( file );
            var add = new List<(string, Action)>();
            foreach( var (stage, name, english, of) in Stages( file ) ) if( stage is ShaderStage.Vertex or ShaderStage.Pixel || file.HasMoreStages ) add.Add( ($"{name}着色器¦{english} shader", () => Add( state, of, file.NewShader( stage ) )) );
            add.Add( ("材质参数¦Material parameter", () => Add( state, file.MaterialParameters, file.NewParameter() )) );
            foreach( var (text, of) in new[] { ("常量¦Constant", file.Constants), ("采样器¦Sampler", file.Samplers), ("贴图¦Texture", file.Textures), ("资源¦Resource", file.Resources) } )
                if( of != file.Textures || !file.IsLegacy ) add.Add( (text, () => Add( state, of, new ShpkParameterInfo( ShaderFileType.Shpk ) )) );
            foreach( var (keys, name, english) in KeyKinds( file ) ) if( keys != file.SubViewKeys ) add.Add( ($"{name}宏¦{english} key", () => {
                var key = new ShpkKey();
                CommandManager.Add( file.AddKey( keys, key ) );
                state.List.Choose( key );
            }) );
            add.Add( ("节点¦Node", () => Add( state, file.Nodes, file.NewNode() )) );
            if( file.HasClusters ) add.Add( ("簇¦Cluster", () => Add( state, file.NodeAliasClusters, new ShpkNodeAliasCluster() )) );
            return add;
        }

        public static void Draw( ShpkFile file ) {
            var state = States.GetOrCreateValue( file );
            using var _ = new Step( file, state );
            state.List.Draw( file, () => {
                // Made anew after a change; while a value is being dragged, twice a second
                var now = (file.Command.Changes, Gui.Language);
                if( state.Rows == null || state.Made != now && ( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) || ImGui.GetFrameCount() - state.MadeAt > 30 ) ) {
                    if( state.Made.Language != now.Language ) state.Kept = []; // what a search looks through is in one language
                    (state.Rows, state.Made, state.MadeAt) = (Build( file, state ), now, ImGui.GetFrameCount());
                }
                return state.Rows;
            }, [.. Adds( file )] );
        }

        /// <summary>A single shader file: no list, only the shader.</summary>
        public static void Draw( ShcdFile file ) {
            var state = States.GetOrCreateValue( file );
            using var _ = new Step( file, state );
            if( ImGui.BeginChild( "##shader" ) ) Shader( file.Shader, null, state );
            ImGui.EndChild();
        }

        /// <summary>What is typed into one field, or dragged at once, is one step to undo.</summary>
        private readonly struct Step : IDisposable {
            private readonly CommandManager Manager;
            private readonly object Before;
            public Step( VfxEditor.FileManager.FileManagerFile file, State state ) {
                var active = ImGuiP.GetActiveID();
                if( active == 0 || active != state.GestureItem ) (state.Gesture, state.GestureItem) = (new(), active);
                (Manager, Before) = (file.Command, file.Command.Gesture);
                Manager.Gesture ??= state.Gesture;
            }
            public void Dispose() => Manager.Gesture = Before;
        }

        // ===== Small parts =====

        private static bool Plus( string text ) => ImGui.Button( $"{FontAwesomeIcon.Plus.ToIconString()} {Gui.T( text )}###{text}" );

        private static float ButtonWidth => ImGui.GetFrameHeight();

        private static bool Icon( FontAwesomeIcon icon, string id, string tip, bool on = true ) {
            ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, Vector2.Zero );
            ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
            ImGui.BeginDisabled( !on );
            var hit = ImGui.Button( $"{icon.ToIconString()}##{id}", new Vector2( ButtonWidth ) );
            ImGui.EndDisabled();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( tip );
            return hit;
        }

        /// <summary>A section's name, with a button at its right end to add to it.</summary>
        private static bool Section( string text, int count, string add ) {
            ImGui.Spacing();
            var start = ImGui.GetCursorPos();
            var right = start.X + ImGui.GetContentRegionAvail().X;
            ImGui.AlignTextToFramePadding();
            Gui.TextUnformatted( text );
            ImGui.SameLine( 0, 6 * S );
            ImGui.TextDisabled( $"{count}" );
            ImGui.SameLine();
            ImGui.SetCursorPosX( right - ButtonWidth );
            var hit = Icon( FontAwesomeIcon.Plus, "add" + text, add );
            ImGui.Separator();
            return hit;
        }

        private static bool Table( string id, params (string Name, float Width)[] columns ) {
            if( !ImGui.BeginTable( id, columns.Length, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.NoSavedSettings ) ) return false;
            foreach( var (name, width) in columns ) ImGui.TableSetupColumn( Gui.T( name ), width <= 1 ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed, width <= 1 ? width : width * S );
            return true;
        }

        /// <summary>A number in a table, as wide as its column.</summary>
        private static void Number( string id, int value, Action<int> set, float less = 0 ) {
            ImGui.SetNextItemWidth( less > 0 ? -less : -1 );
            if( ImGui.InputInt( $"##{id}", ref value, 0, 0 ) ) set( value );
        }

        // ===== A shader =====

        private static void Shader( ShpkShader shader, ShpkFile file, State state ) {
            ImGui.PushStyleVar( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
            shader.DrawExportReplace();
            ImGui.PopStyleVar();
            ImGui.SameLine( 0, 10 * S );
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled( $"{Size( shader )}  {shader.Extension}" );
            shader.DrawListing( MathF.Max( 160 * S, ImGui.GetContentRegionAvail().Y * 0.45f ) );

            Bindings( "常量¦Constants", "添加常量¦Add a constant", shader.Constants, shader.Type );
            Bindings( "采样器¦Samplers", "添加采样器¦Add a sampler", shader.Samplers, shader.Type );
            if( shader.HasResources ) Bindings( "资源¦Resources", "添加资源¦Add a resource", shader.Resources, shader.Type );
            if( shader.HasResources && !shader.IsLegacy ) Bindings( "贴图¦Textures", "添加贴图¦Add a texture", shader.Textures, shader.Type );

            ImGui.Spacing();
            if( file != null && shader.Stage is ShaderStage.Vertex or ShaderStage.Pixel && Gui.CollapsingHeader( "用它的节点¦Nodes that use it" ) ) Users( shader, file, state );
            if( Gui.CollapsingHeader( "未知值¦Unknown values" ) ) shader.unknown1.Draw();
        }

        private static void Bindings( string name, string add, List<ShpkParameterInfo> of, ShaderFileType type ) {
            ImGui.PushID( name );
            if( Section( name, of.Count, add ) ) CommandManager.Add( new ListAddCommand<ShpkParameterInfo>( of, new ShpkParameterInfo( type ) ) );
            if( of.Count > 0 && Table( "##of", ("名称¦Name", 1), ("槽位¦Slot", 58), ("寄存器¦Registers", 58), ("贴图标记¦Texture", 58), ("##do", ImGui.GetFrameHeight() / S) ) ) {
                ImGui.TableHeadersRow();
                for( var i = 0; i < of.Count; i++ ) {
                    var item = of[i];
                    ImGui.PushID( i );
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth( -1 );
                    using( Pages.Mute( item.Value.Name ) ) item.Value.Draw();
                    ImGui.TableNextColumn();
                    Number( "slot", item.Slot.Value, item.Slot.Update );
                    ImGui.TableNextColumn();
                    Number( "size", item.Size.Value, item.Size.Update );
                    ImGui.TableNextColumn();
                    Number( "texture", item.IsTexture.Value, item.IsTexture.Update );
                    ImGui.TableNextColumn();
                    var gone = Icon( FontAwesomeIcon.Trash, "delete", "删除¦Delete" );
                    ImGui.PopID();
                    if( gone ) { CommandManager.Add( new ListRemoveCommand<ShpkParameterInfo>( of, item ) ); break; }
                }
                ImGui.EndTable();
            }
            ImGui.PopID();
        }

        private static void Users( ShpkShader shader, ShpkFile file, State state ) {
            if( state.UsersOf != (shader, file.Command.Changes) ) {
                state.UsersOf = (shader, file.Command.Changes);
                state.Users.Clear();
                var vertex = shader.Stage == ShaderStage.Vertex;
                var at = ( vertex ? file.VertexShaders : file.PixelShaders ).IndexOf( shader );
                for( var n = 0; n < file.Nodes.Count; n++ ) for( var p = 0; p < file.Nodes[n].Passes.Count; p++ )
                    if( ( vertex ? file.Nodes[n].Passes[p].VertexShaderIdx : file.Nodes[n].Passes[p].PixelShaderIdx ).Value == at ) state.Users.Add( (n, p) );
            }
            if( state.Users.Count == 0 ) { Gui.TextDisabled( "没有节点用它¦No node uses it" ); return; }
            var line = ImGui.GetTextLineHeightWithSpacing();
            if( ImGui.BeginChild( "##users", new Vector2( 0, line * Math.Min( 10, state.Users.Count ) + 4 * S ) ) ) Lines( state.Users.Count, line, i => {
                var (n, p) = state.Users[i];
                if( n >= file.Nodes.Count || p >= file.Nodes[n].Passes.Count ) return;
                var node = file.Nodes[n];
                if( ImGui.Selectable( $"0x{node.Selector.Value:X8}  #{n}  {ParsedCrc.Shown( node.Passes[p].Id.Value, CrcMaps.Passes )}##{i}" ) ) state.List.Choose( node );
            } );
            ImGui.EndChild();
        }

        /// <summary>Only the lines in sight.</summary>
        private static void Lines( int count, float height, Action<int> draw ) {
            var start = ImGui.GetCursorPos();
            var first = Math.Max( 0, ( int )( ( ImGui.GetScrollY() - start.Y ) / height ) );
            var last = Math.Min( count - 1, first + ( int )( ImGui.GetWindowSize().Y / height ) + 1 );
            for( var i = first; i <= last; i++ ) {
                ImGui.SetCursorPos( start + new Vector2( 0, i * height ) );
                draw( i );
            }
            ImGui.SetCursorPos( start );
            ImGui.Dummy( new Vector2( 1, count * height ) );
        }

        // ===== Material parameters: which has which place =====

        private static void Slots( ShpkFile file, State state, ShpkMaterialParmeter chosen ) {
            var all = file.MaterialParameters;
            var end = all.Count == 0 ? 0 : all.Max( p => p.EndSlot );
            var at = new List<int>[Math.Clamp( ( end + 3 ) / 4 * 4, 0, 16384 )];
            for( var i = 0; i < all.Count; i++ ) for( var slot = Math.Max( 0, all[i].StartSlot ); slot < all[i].EndSlot && slot < at.Length; slot++ ) ( at[slot] ??= [] ).Add( i );
            if( at.Length == 0 || !Table( "##slots", ("##row", 34), ("x", 1), ("y", 1), ("z", 1), ("w", 1) ) ) return;
            ImGui.TableHeadersRow();
            for( var slot = 0; slot < at.Length; slot++ ) {
                if( slot % 4 == 0 ) {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled( $"[{slot / 4}]" );
                    if( ImGui.IsItemHovered() ) ImGui.SetTooltip( $"g_MaterialParameter[{slot / 4}]" );
                }
                ImGui.TableNextColumn();
                if( at[slot] is not { } here ) { ImGui.TextDisabled( "-" ); continue; }
                var p = all[here[0]];
                var name = MaterialPage.Known( p.Id.Value ) is { } known ? Gui.T( known.Shown ) : Gui.T( $"参数 {here[0]}¦Parameter {here[0]}" );
                // More than one in the same place: orange
                if( here.Count > 1 ) ImGui.PushStyleColor( ImGuiCol.Text, Gui.AeAmber );
                if( ImGui.Selectable( $"{( slot == p.StartSlot ? Pages.Fit( name, ImGui.GetContentRegionAvail().X ) : "·" )}##{slot}", here.Exists( i => all[i] == chosen ) ) ) state.List.Choose( p );
                if( here.Count > 1 ) ImGui.PopStyleColor();
                if( ImGui.IsItemHovered() ) ImGui.SetTooltip( string.Join( '\n', here.Select( i => ( MaterialPage.Known( all[i].Id.Value ) is { } k ? $"{Gui.T( k.Shown )}  {k.Name}" : Gui.T( $"参数 {i}¦Parameter {i}" ) ) + $"  0x{all[i].Id.Value:X8}" ) ) );
            }
            ImGui.EndTable();
        }

        // ===== A node =====

        private static void Node( ShpkFile file, ShpkNode node, State state ) {
            node.Selector.Draw();
            if( !file.Fits( node ) ) {
                ImGui.PushStyleColor( ImGuiCol.Text, Red );
                Gui.TextWrapped( "这个节点的值和着色器宏的数量不一样，这样存下来的文件读不回来。¦This node does not have one value for each key; a file saved like this cannot be read again." );
                ImGui.PopStyleColor();
                if( Gui.Button( "补齐¦Make them match" ) ) CommandManager.Add( file.Fit( node ) );
            }

            else if( file.SelectorOf( node ) is var right && right != node.Selector.Value ) {
                ImGui.PushStyleColor( ImGuiCol.Text, Gui.AeAmber );
                Gui.TextWrapped( $"按下面的值，选择器应该是 0x{right:X8}；不改的话游戏按这些值找不到这个节点。¦For the values below the selector would be 0x{right:X8}; as it is, the game does not find this node by them." );
                ImGui.PopStyleColor();
                if( Gui.Button( "按值算出选择器¦Make it from the values" ) ) node.Selector.Update( right );
            }

            ImGui.Spacing();
            Gui.TextUnformatted( "着色器宏的值¦Shader key values" );
            ImGui.Separator();
            if( Table( "##keys", ("key", 0.44f), ("value", 0.56f), ("do", ImGui.GetFrameHeight() / S) ) ) {
                var column = 0;
                foreach( var ((keys, values), (_, title, english)) in file.KeyGroups.Zip( KeyKinds( file ) ) ) {
                    var has = values( node );
                    if( keys.Count > 0 ) {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        Gui.TextDisabled( $"{title}¦{english}" );
                    }
                    for( var i = 0; i < keys.Count; i++, column++ ) {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.PushID( column );
                        ImGui.AlignTextToFramePadding();
                        var name = Gui.T( KeyName( keys, i, keys == file.SubViewKeys ) );
                        ImGui.TextUnformatted( Pages.Fit( name, ImGui.GetContentRegionAvail().X ) );
                        if( ImGui.IsItemHovered() ) ImGui.SetTooltip( $"{name}\n0x{keys[i].Id.Value:X8}\n{Gui.T( "默认¦Default" )} {ParsedCrc.Shown( keys[i].DefaultValue.Value, CrcMaps.Keys )}" );
                        ImGui.TableNextColumn();
                        if( i < has.Count ) {
                            var value = has[i].Id;
                            ImGui.SetNextItemWidth( -1 );
                            value.DrawPicked( CrcMaps.Keys, column < state.Used.Length ? state.Used[column] : null, false );
                            ImGui.TableNextColumn();
                            var normal = keys[i].DefaultValue.Value;
                            if( value.Value != normal && Icon( FontAwesomeIcon.Undo, "default", $"改回默认值 {ParsedCrc.Shown( normal, CrcMaps.Keys )}¦Back to the default {ParsedCrc.Shown( normal, CrcMaps.Keys )}" ) ) value.Update( normal );
                        }
                        else ImGui.TextDisabled( "-" );
                        ImGui.PopID();
                    }
                }
                ImGui.EndTable();
            }

            Passes( file, node, state );

            ImGui.Spacing();
            if( Gui.CollapsingHeader( "通道索引¦Pass indexes" ) && Table( "##indexes", ("a", 1), ("b", 1), ("c", 1), ("d", 1) ) ) {
                for( var i = 0; i < node.PassIndexes.Count; i++ ) {
                    var index = node.PassIndexes[i];
                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled( $"{i,2}" );
                    ImGui.SameLine( 0, 6 * S );
                    Number( $"index{i}", index.Value, v => index.Update( ( sbyte )Math.Clamp( v, sbyte.MinValue, sbyte.MaxValue ) ) );
                }
                ImGui.EndTable();
            }
            if( Gui.CollapsingHeader( "未知值¦Unknown values" ) ) {
                node.Unknown1.Draw();
                node.Unknown2.Draw();
                if( node.Passes.Count > 0 && Table( "##unknown", ("通道¦Pass", 1), ("1", 64), ("2", 64), ("3", 64) ) ) {
                    ImGui.TableHeadersRow();
                    for( var i = 0; i < node.Passes.Count; i++ ) {
                        var pass = node.Passes[i];
                        ImGui.PushID( i );
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextUnformatted( Pages.Fit( ParsedCrc.Shown( pass.Id.Value, CrcMaps.Passes ), ImGui.GetContentRegionAvail().X ) );
                        foreach( var (value, n) in new[] { (pass.Unknown1, 1), (pass.Unknown2, 2), (pass.Unknown3, 3) } ) {
                            ImGui.TableNextColumn();
                            Number( $"unknown{n}", value.Value, value.Update );
                        }
                        ImGui.PopID();
                    }
                    ImGui.EndTable();
                }
            }
        }

        private static void Passes( ShpkFile file, ShpkNode node, State state ) {
            if( Section( "通道¦Passes", node.Passes.Count, "添加通道¦Add a pass" ) ) CommandManager.Add( new ListAddCommand<ShpkPass>( node.Passes, new ShpkPass() ) );
            if( node.Passes.Count == 0 || !Table( "##passes", ("通道¦Pass", 1), ("顶点着色器¦Vertex", 84), ("像素着色器¦Pixel", 84), ("##do", ImGui.GetFrameHeight() / S) ) ) return;
            ImGui.TableHeadersRow();
            for( var i = 0; i < node.Passes.Count; i++ ) {
                var pass = node.Passes[i];
                ImGui.PushID( i );
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth( -1 );
                using( Pages.Mute( pass.Id.Name ) ) pass.Id.DrawPicked( CrcMaps.Passes, null, false );
                foreach( var (index, of, id) in new[] { (pass.VertexShaderIdx, file.VertexShaders, "vertex"), (pass.PixelShaderIdx, file.PixelShaders, "pixel") } ) {
                    ImGui.TableNextColumn();
                    var there = index.Value < of.Count;
                    if( !there ) ImGui.PushStyleColor( ImGuiCol.Text, Red );
                    Number( id, ( int )index.Value, v => index.Update( ( uint )v ), ButtonWidth );
                    if( !there ) ImGui.PopStyleColor();
                    ImGui.SameLine( 0, 0 );
                    if( Icon( FontAwesomeIcon.ArrowRight, "go" + id, there ? "去这个着色器¦Go to this shader" : "没有这个编号的着色器¦There is no shader with this number", there ) ) state.List.Choose( of[( int )index.Value] );
                }
                ImGui.TableNextColumn();
                var gone = Icon( FontAwesomeIcon.Trash, "delete", "删除¦Delete" );
                ImGui.PopID();
                if( gone ) { CommandManager.Add( new ListRemoveCommand<ShpkPass>( node.Passes, pass ) ); break; }
            }
            ImGui.EndTable();
        }

        // ===== Aliases =====

        private static void Aliases( ShpkFile file, List<ShpkAlias> of, State state, float height ) {
            if( Plus( "添加别名¦Add an alias" ) ) {
                CommandManager.Add( new ListAddCommand<ShpkAlias>( of, new ShpkAlias() ) );
                state.Find = "";
            }
            ImGui.SameLine( 0, 6 * S );
            ImGui.SetNextItemWidth( -1 );
            Gui.InputTextWithHint( "##find", "搜索选择器，或 # 加节点编号¦Search for a selector, or # and a node's number", ref state.Find, 32 );
            var words = state.Find.Trim();
            var asked = (of, words, file.Command.Changes);
            if( state.FoundFor != asked && !( state.FoundFor.Of == of && state.FoundFor.Words == words && ImGui.IsAnyItemActive() && state.Found.TrueForAll( i => i < of.Count ) ) ) {
                state.FoundFor = asked;
                state.Found = Find( of, words );
            }
            ImGui.PushStyleVar( ImGuiStyleVar.CellPadding, new Vector2( 4, 1 ) * S );
            var open = ImGui.BeginTable( "##aliases", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.NoSavedSettings, new Vector2( 0, height ) );
            ImGui.PopStyleVar();
            if( !open ) return;
            ImGui.TableSetupScrollFreeze( 0, 1 );
            ImGui.TableSetupColumn( Gui.T( "选择器¦Selector" ), ImGuiTableColumnFlags.WidthStretch, 1 );
            ImGui.TableSetupColumn( Gui.T( "节点编号¦Node" ), ImGuiTableColumnFlags.WidthFixed, 74 * S );
            ImGui.TableSetupColumn( Gui.T( "指向¦Leads to" ), ImGuiTableColumnFlags.WidthStretch, 1 );
            ImGui.TableSetupColumn( "##do", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() );
            ImGui.TableHeadersRow();
            ShpkAlias gone = null;
            var line = ImGui.GetFrameHeight() + 2 * S;
            // Only the rows in sight; the ones above and below are one empty row each
            var first = Math.Clamp( ( int )( ImGui.GetScrollY() / line ), 0, Math.Max( 0, state.Found.Count - 1 ) );
            first -= first % 2; // the stripes stay where they are
            var last = Math.Min( state.Found.Count - 1, first + ( int )( ImGui.GetWindowSize().Y / line ) + 2 );
            if( first > 0 ) ImGui.TableNextRow( ImGuiTableRowFlags.None, first * line );
            if( first > 0 ) ImGui.TableNextRow( ImGuiTableRowFlags.None, 0 );
            for( var i = first; i <= last; i++ ) {
                var alias = of[state.Found[i]];
                ImGui.PushID( state.Found[i] );
                ImGui.TableNextRow( ImGuiTableRowFlags.None, line );
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth( -1 );
                using( Pages.Mute( alias.Selector.Name ) ) alias.Selector.Draw();
                ImGui.TableNextColumn();
                Number( "node", ( int )alias.NodeIdx.Value, v => alias.NodeIdx.Update( ( uint )v ) );
                ImGui.TableNextColumn();
                if( alias.NodeIdx.Value < file.Nodes.Count ) {
                    var node = file.Nodes[( int )alias.NodeIdx.Value];
                    if( Icon( FontAwesomeIcon.ArrowRight, "go", "去这个节点¦Go to this node" ) ) state.List.Choose( node );
                    ImGui.SameLine( 0, 4 * S );
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextDisabled( $"0x{node.Selector.Value:X8}" );
                }
                else {
                    ImGui.AlignTextToFramePadding();
                    Gui.TextColored( Red, "没有这个节点¦No such node" );
                }
                ImGui.TableNextColumn();
                if( Icon( FontAwesomeIcon.Trash, "delete", "删除¦Delete" ) ) gone = alias;
                ImGui.PopID();
            }
            if( last < state.Found.Count - 1 ) ImGui.TableNextRow( ImGuiTableRowFlags.None, ( state.Found.Count - 1 - last ) * line );
            ImGui.EndTable();
            if( gone != null ) CommandManager.Add( new ListRemoveCommand<ShpkAlias>( of, gone ) );
        }

        /// <summary>The places of the aliases whose selector has these digits in it, or that lead to the node of a number ("#12").</summary>
        public static List<int> Find( List<ShpkAlias> of, string words ) {
            if( words.Length == 0 ) return [.. Enumerable.Range( 0, of.Count )];
            var found = new List<int>();
            var node = words[0] == '#' && uint.TryParse( words[1..], out var number ) ? number : ( uint? )null;
            var digits = words.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) ? words[2..] : words;
            Span<char> text = stackalloc char[8];
            for( var i = 0; i < of.Count; i++ ) {
                if( node != null ) { if( of[i].NodeIdx.Value == node ) found.Add( i ); continue; }
                of[i].Selector.Value.TryFormat( text, out _, "X8" );
                if( ( ( ReadOnlySpan<char> )text ).Contains( digits, StringComparison.OrdinalIgnoreCase ) ) found.Add( i );
            }
            return found;
        }
    }
}
