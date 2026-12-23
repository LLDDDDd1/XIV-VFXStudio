using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.PhybFormat.Extended.Ephb;
using VfxEditor.Parsing;
using VfxEditor.Parsing.Int;
using VfxEditor.PhybFormat;
using VfxEditor.PhybFormat.Collision.Capsule;
using VfxEditor.PhybFormat.Collision.Ellipsoid;
using VfxEditor.PhybFormat.Collision.NormalPlane;
using VfxEditor.PhybFormat.Collision.Sphere;
using VfxEditor.PhybFormat.Collision.ThreePointPlane;
using VfxEditor.PhybFormat.Simulator;
using VfxEditor.PhybFormat.Simulator.Attract;
using VfxEditor.PhybFormat.Simulator.Chain;
using VfxEditor.PhybFormat.Simulator.CollisionData;
using VfxEditor.PhybFormat.Simulator.Connector;
using VfxEditor.PhybFormat.Simulator.Pin;
using VfxEditor.PhybFormat.Simulator.PostAlignment;
using VfxEditor.PhybFormat.Simulator.Spring;
using VfxEditor.Standalone.Core;
using VfxEditor.Utils;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A physics file without tabs: its collision shapes, then each simulator with its chains, their nodes and what joins them.
    /// Chains and nodes go by the names of their bones.
    /// </summary>
    public static class PhybPage {
        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Pale = new( 0.42f, 0.43f, 0.45f, 1 );

        private sealed class State {
            public readonly FlatList List = new( "phyb" );
            public IReadOnlyList<string> Bones = [];
        }

        private static readonly ConditionalWeakTable<PhybFile, State> States = [];

        /// <summary>The bones of who the preview shows the file on, to choose from.</summary>
        public static void SetBones( PhybFile file, IReadOnlyList<string> bones ) {
            var state = States.GetOrCreateValue( file );
            if( ReferenceEquals( state.Bones, bones ) ) return;
            state.Bones = bones;
            Guess( file );
        }

        /// <summary>Extended data has only the checksums of its bones' names.</summary>
        private static void Guess( PhybFile file ) {
            var names = States.GetOrCreateValue( file ).Bones.ToList();
            foreach( var gamma in file.Extended?.Table?.Alpha.SelectMany( a => a.Beta ).SelectMany( b => b.Gamma ) ?? [] ) gamma.Bone.Guess( names );
        }

        // ===== Names =====

        private const string Chains = "骨链¦Chains", Nodes = "节点¦Nodes", Extra = "扩展数据¦Extended data";
        private const string Shapes = "碰撞体¦Collision shapes";

        private static string Or( string name, string other ) => string.IsNullOrEmpty( name ) ? other : name;
        private static string NameOf( PhybChain chain ) => Or( PhybEdit.NameOf( chain ), "没有骨骼的骨链¦Chain without bones" );
        private static string NameOf( PhybChain chain, int node ) => Or( chain.Nodes[node].BoneName.Value, node == chain.Nodes.Count - 1 ? "末端¦Tip" : "没有骨骼¦No bone" );

        /// <summary>What a link's two numbers stand for.</summary>
        private static string At( PhybSimulator simulator, int chain, int node ) {
            if( simulator.Chains.ElementAtOrDefault( chain ) is not { } found ) return Gui.T( $"没有骨链 {chain}¦No chain {chain}" );
            if( found.Nodes.ElementAtOrDefault( node ) is not { } point ) return Gui.T( $"{Gui.T( NameOf( found ) )} 没有节点 {node}¦{Gui.T( NameOf( found ) )} has no node {node}" );
            return point.BoneName.Value.Length > 0 ? point.BoneName.Value : $"{Gui.T( NameOf( found ) )} {Gui.T( NameOf( found, node ) )}";
        }

        // ===== Rows =====

        public static List<FlatRow> Rows( PhybFile file ) {
            var rows = new List<FlatRow>();
            void Run( Action edit ) => PhybEdit.Edit( file, edit );

            // A part in a list. "set" puts other contents into the list, "make" an empty one for a copy
            FlatRow Part<T>( List<T> list, int i, int depth, string name, string about, string kind, Vector4? color, Action<IEnumerable<T>> set, Func<T> copy, Action draw, Action delete = null ) where T : class {
                var item = list[i];
                var row = new FlatRow {
                    Item = item, Depth = depth, Name = name, About = about, Kind = kind, Color = color, Draw = draw, List = list, Index = i,
                    Delete = delete ?? ( () => Run( () => set( list.Where( x => x != item ) ) ) ),
                    Duplicate = () => {
                        var made = copy();
                        Run( () => set( [.. list.Take( i + 1 ), made, .. list.Skip( i + 1 )] ) );
                        Show( file, made );
                    },
                    Move = ( from, to ) => Run( () => {
                        var next = list.ToList();
                        next.RemoveAt( from );
                        next.Insert( to, list[from] );
                        set( next );
                    } ),
                };
                rows.Add( row );
                return row;
            }

            rows.Add( new() { Item = Shapes, Name = Shapes, About = PhybEdit.Names( file.Collision ).Count().ToString() } );
            void ShapeRows<T>( List<T> list, string about, string kind, Func<T, string> bone, Func<T> make, Func<T, ParsedSimpleBase<string>> name ) where T : PhybData {
                for( var i = 0; i < list.Count; i++ ) {
                    var item = list[i];
                    T Copy() {
                        var made = Fill( item, make() );
                        name( made ).Value = Free( file, name( item ).Value );
                        return made;
                    }
                    Part( list, i, 1, Or( name( item ).Value, "没有名称¦No name" ), $"{Gui.T( about )} · {bone( item )}", kind, Gui.AeRed, next => SetList( list, next ), Copy, () => Settings( file, item ), () => Run( () => PhybEdit.Remove( file, list, item ) ) );
                }
            }
            ShapeRows( file.Collision.Capsules, "胶囊¦Capsule", "胶囊¦Capsules", s => s.StartBone.Value == s.EndBone.Value ? s.StartBone.Value : $"{s.StartBone.Value} → {s.EndBone.Value}", () => new PhybCapsule( file ), s => s.Name );
            ShapeRows( file.Collision.Ellipsoids, "椭球¦Ellipsoid", "椭球¦Ellipsoids", s => s.Bone.Value, () => new PhybEllipsoid( file ), s => s.Name );
            ShapeRows( file.Collision.NormalPlanes, "法线平面¦Normal plane", "法线平面¦Normal planes", s => s.Bone.Value, () => new PhybNormalPlane( file ), s => s.Name );
            ShapeRows( file.Collision.ThreePointPlanes, "三点平面¦Three-point plane", "三点平面¦Three-point planes", s => s.Bone.Value, () => new PhybThreePointPlane( file ), s => s.Name );
            ShapeRows( file.Collision.Spheres, "球¦Sphere", "球¦Spheres", s => s.Bone.Value, () => new PhybSphere( file ), s => s.Name );

            var simulators = file.Simulation.Simulators;
            var many = simulators.Sum( s => s.Chains.Sum( c => c.Nodes.Count ) ) > 120;
            for( var s = 0; s < simulators.Count; s++ ) {
                var simulator = simulators[s];
                Part( simulators, s, 0, $"模拟器 {s + 1}¦Simulator {s + 1}", $"{simulator.Chains.Count} 条骨链¦{simulator.Chains.Count} chains", "", null, next => SetList( simulators, next ), () => Copy( file, simulator ), () => {
                    Settings( file, simulator.Params );
                    ImGui.Spacing();
                    if( Gui.Button( $"{FontAwesomeIcon.Save.ToIconString()} 导出这个模拟器…¦{FontAwesomeIcon.Save.ToIconString()} Export this simulator…" ) ) PhybSimulation.Export( simulator );
                } ).Menu = () => { if( Gui.MenuItem( "导出…¦Export…" ) ) PhybSimulation.Export( simulator ); };

                for( var c = 0; c < simulator.Chains.Count; c++ ) {
                    var chain = simulator.Chains[c];
                    Part( simulator.Chains, c, 1, NameOf( chain ), $"骨链 {c} · {Math.Max( 0, chain.Nodes.Count - 1 )} 节¦Chain {c} · {Math.Max( 0, chain.Nodes.Count - 1 )} bones", Chains, Gui.AeCyan,
                        next => PhybEdit.Change( simulator, simulator.Chains, next ), () => Copy( file, chain ), () => Settings( file, chain ) ).StartsClosed = many;
                    for( var n = 0; n < chain.Nodes.Count; n++ ) {
                        var node = chain.Nodes[n];
                        Part( chain.Nodes, n, 2, NameOf( chain, n ), $"节点 {n}¦Node {n}", Nodes, Pale, next => PhybEdit.Change( simulator, chain.Nodes, next ), () => Fill( node, new PhybNode( file, simulator ) ), () => {
                            Reveal.Look( chain ); // the preview wants to know whose node it is
                            Settings( file, node );
                            Touches( file, node.CollisionFlag, simulator, chain.Collisions );
                        } );
                    }
                }

                void Others<T>( List<T> list, string about, string kind, Func<T, string> name, Func<T> make, Action<T> more = null ) where T : PhybData {
                    for( var i = 0; i < list.Count; i++ ) {
                        var item = list[i];
                        Part( list, i, 1, name( item ), about, kind, Gui.AeAmber, next => PhybEdit.Change( simulator, list, next ), () => Fill( item, make() ), () => {
                            Settings( file, item );
                            more?.Invoke( item );
                        } );
                    }
                }
                PhybCollisionData Data() => new( file, simulator );
                string Between( int chain1, int node1, int chain2, int node2 ) => $"{At( simulator, chain1, node1 )} – {At( simulator, chain2, node2 )}";
                Others( simulator.CollisionObjects, "碰撞对象¦Collision object", "碰撞对象¦Collision objects", x => Or( x.CollisionName.Value, "没有名称¦No name" ), Data );
                Others( simulator.CollisionConnections, "连接器的碰撞对象¦For connectors", "连接器的碰撞对象¦Collision connectors", x => Or( x.CollisionName.Value, "没有名称¦No name" ), Data );
                Others( simulator.Connectors, "连接器¦Connector", "连接器¦Connectors", x => Between( x.ChainId1.Value, x.NodeId1.Value, x.ChainId2.Value, x.NodeId2.Value ), () => new PhybConnector( file, simulator ),
                    x => Touches( file, x.CollisionFlag, simulator, simulator.CollisionConnections ) );
                Others( simulator.Attracts, "吸引¦Attract", "吸引¦Attracts", x => $"{At( simulator, x.ChainId.Value, x.NodeId.Value )} → {x.BoneName.Value}", () => new PhybAttract( file, simulator ) );
                Others( simulator.Pins, "固定点¦Pin", "固定点¦Pins", x => $"{At( simulator, x.ChainId.Value, x.NodeId.Value )} → {x.BoneName.Value}", () => new PhybPin( file, simulator ) );
                Others( simulator.Springs, "弹簧¦Spring", "弹簧¦Springs", x => Between( x.ChainId1.Value, x.NodeId1.Value, x.ChainId2.Value, x.NodeId2.Value ), () => new PhybSpring( file, simulator ) );
                Others( simulator.PostAlignments, "后对齐¦Post alignment", "后对齐¦Post alignments", x => $"{At( simulator, x.ChainId.Value, x.NodeId.Value )} → {x.CollisionName.Value}", () => new PhybPostAlignment( file, simulator ) );
            }

            if( file.Extended != null ) {
                var table = file.Extended.Table;
                rows.Add( new() { Item = file.Extended, Name = Extra, About = "EPHB", Draw = () => {
                    if( table == null ) Gui.TextWrapped( "这个文件的扩展数据读不懂，保存时原样写回¦The extended data of this file cannot be read; it is saved as it was" );
                    else {
                        Gui.TextWrapped( "7.0 起的布料数据。里面的各组在左边的列表里¦Cloth data, since 7.0. Its groups are in the list" );
                        Unknown( [table.Unknown1, table.Unknown2] );
                    }
                } } );
                for( var a = 0; a < ( table?.Alpha.Count ?? 0 ); a++ ) {
                    var alpha = table.Alpha[a];
                    Part( table.Alpha, a, 1, $"组 {a + 1}¦Group {a + 1}", $"Alpha · {alpha.Beta.Count}", Extra, Gui.AeLavender, next => SetList( table.Alpha, next ), () => new PhybEphbAlpha( alpha.Export() ), () => {
                        alpha.Zeta.Draw();
                        Unknown( [alpha.Unknown1, alpha.Unknown2, alpha.Unknown3] );
                    } );
                    for( var b = 0; b < alpha.Beta.Count; b++ ) {
                        var beta = alpha.Beta[b];
                        Part( alpha.Beta, b, 2, $"骨骼列 {b + 1}¦Row of bones {b + 1}", $"Beta · {beta.Gamma.Count}", Extra, Pale, next => SetList( alpha.Beta, next ), () => new PhybEphbBeta( beta.Export() ),
                            () => Gui.TextDisabled( $"{beta.Gamma.Count} 个骨骼，在左边的列表里¦{beta.Gamma.Count} bones, in the list" ) ).StartsClosed = many;
                        for( var g = 0; g < beta.Gamma.Count; g++ ) {
                            var gamma = beta.Gamma[g];
                            Part( beta.Gamma, g, 3, gamma.Bone.Hash == FnvUtils.Encode( "" ) ? "末端¦Tip" : gamma.Bone.GetText(), $"Gamma {g + 1}", Extra, Pale, next => SetList( beta.Gamma, next ), () => new PhybEphbGamma( gamma.Export() ) { Bone = { Value = gamma.Bone.Value } }, () => {
                                Pick( file, gamma.Bone, gamma.Bone.Name, Bones( file ), next => gamma.Bone.Update( (next, FnvUtils.Encode( next )) ) );
                                gamma.Eta1.Draw();
                                gamma.Delta.Draw();
                                gamma.Eta2.Draw();
                                Unknown( [gamma.Unknown3, gamma.Unknown4] );
                            } );
                        }
                    }
                }
            }

            rows.Add( new() { Item = file, Name = "文件版本¦File version", About = string.Join( ".", BitConverter.GetBytes( file.Version.Value ) ), Draw = () => { file.Version.Draw(); file.DataType.Draw(); } } );
            rows.Add( new() { Item = file.Skeleton, Name = "3D 视图¦3D view", About = "骨骼和碰撞体的线框¦Wireframe of bones and shapes", Draw = file.Skeleton.Draw } );
            return rows;
        }

        private static void SetList<T>( List<T> list, IEnumerable<T> next ) => CommandManager.Add( new ListSetCommand<T>( list, next.ToList() ) );
        private static void Show( PhybFile file, object part ) {
            Guess( file );
            States.GetOrCreateValue( file ).List.Choose( part );
        }

        // ===== Copies =====

        private static T Fill<T>( T from, T to ) where T : PhybData {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter( stream );
            foreach( var value in from.Values ) value.Write( writer );
            stream.Position = 0;
            using var reader = new BinaryReader( stream );
            foreach( var value in to.Values ) value.Read( reader );
            return to;
        }

        private static PhybChain Copy( PhybFile file, PhybChain chain ) {
            var made = Fill( chain, new PhybChain( file, chain.Simulator ) );
            made.Collisions.AddRange( chain.Collisions.Select( c => Fill( c, new PhybCollisionData( file, chain.Simulator ) ) ) );
            made.Nodes.AddRange( chain.Nodes.Select( n => Fill( n, new PhybNode( file, chain.Simulator ) ) ) );
            return made;
        }

        private static PhybSimulator Copy( PhybFile file, PhybSimulator simulator ) {
            using var reader = new BinaryReader( new MemoryStream( simulator.ToBytes() ) );
            reader.ReadInt32(); // how many: 1
            return new( file, reader, 0 );
        }

        /// <summary>A name no shape of the file has: chains find shapes by name.</summary>
        private static string Free( PhybFile file, string name ) {
            var used = PhybEdit.Names( file.Collision ).ToHashSet();
            var free = name;
            for( var i = 2; used.Contains( free ); i++ ) free = $"{( name.Length > 27 ? name[..27] : name )}_{i}";
            return free;
        }

        // ===== What can be added =====

        /// <summary>New parts, each into the list it belongs in: a simulator's into the one that holds what is chosen, a node after the chosen one.</summary>
        public static List<(string Text, Action Do)> Adds( PhybFile file, object chosen ) {
            var adds = new List<(string, Action)>();
            void Add<T>( string text, List<T> list, Func<T> make, Action<IEnumerable<T>> set = null, int at = -1 ) => adds.Add( (text, () => {
                var made = make();
                var next = list.ToList();
                next.Insert( at < 0 ? next.Count : at, made );
                PhybEdit.Edit( file, () => { if( set == null ) SetList( list, next ); else set( next ); } );
                Show( file, made );
            }) );

            var simulators = file.Simulation.Simulators;
            var into = simulators.Find( s => Holds( s, chosen ) ) ?? simulators.LastOrDefault();
            var chain = into?.Chains.Find( c => c == chosen || chosen is PhybNode n && c.Nodes.Contains( n ) );
            void Inside<T>( string text, string english, List<T> list, Func<T> make, int at = -1 ) {
                var number = simulators.IndexOf( into ) + 1;
                Add( simulators.Count > 1 ? $"{text}（模拟器 {number}）¦{english} (simulator {number})" : $"{text}¦{english}", list, make, next => PhybEdit.Change( into, list, next ), at );
            }
            if( chain != null ) Add( $"节点（{Gui.T( NameOf( chain ) )}）¦Node ({Gui.T( NameOf( chain ) )})", chain.Nodes, () => new PhybNode( file, into ), next => PhybEdit.Change( into, chain.Nodes, next ), chosen is PhybNode node ? chain.Nodes.IndexOf( node ) + 1 : -1 );
            if( into != null ) Inside( "骨链", "Chain", into.Chains, () => new PhybChain( file, into ) );
            Add( "胶囊碰撞体¦Capsule", file.Collision.Capsules, () => new PhybCapsule( file ) );
            Add( "球碰撞体¦Sphere", file.Collision.Spheres, () => new PhybSphere( file ) );
            Add( "椭球碰撞体¦Ellipsoid", file.Collision.Ellipsoids, () => new PhybEllipsoid( file ) );
            Add( "法线平面¦Normal plane", file.Collision.NormalPlanes, () => new PhybNormalPlane( file ) );
            Add( "三点平面¦Three-point plane", file.Collision.ThreePointPlanes, () => new PhybThreePointPlane( file ) );
            if( into != null ) {
                Inside( "碰撞对象", "Collision object", into.CollisionObjects, () => new PhybCollisionData( file, into ) );
                Inside( "连接器的碰撞对象", "Collision connector", into.CollisionConnections, () => new PhybCollisionData( file, into ) );
                Inside( "连接器", "Connector", into.Connectors, () => new PhybConnector( file, into ) );
                Inside( "吸引", "Attract", into.Attracts, () => new PhybAttract( file, into ) );
                Inside( "固定点", "Pin", into.Pins, () => new PhybPin( file, into ) );
                Inside( "弹簧", "Spring", into.Springs, () => new PhybSpring( file, into ) );
                Inside( "后对齐", "Post alignment", into.PostAlignments, () => new PhybPostAlignment( file, into ) );
            }
            Add( "模拟器¦Simulator", simulators, () => new PhybSimulator( file ) );
            adds.Add( ("从文件导入模拟器…¦Simulator from a file…", file.Simulation.Import) );
            if( file.Extended?.Table is { } table ) {
                Add( "扩展数据：组¦Extended data: group", table.Alpha, () => new PhybEphbAlpha() );
                var alpha = table.Alpha.Find( a => a == chosen || a.Beta.Exists( b => b == chosen || chosen is PhybEphbGamma g && b.Gamma.Contains( g ) ) );
                var beta = alpha?.Beta.Find( b => b == chosen || chosen is PhybEphbGamma g && b.Gamma.Contains( g ) );
                if( alpha != null ) Add( "扩展数据：骨骼列¦Extended data: row of bones", alpha.Beta, () => new PhybEphbBeta() );
                if( beta != null ) Add( "扩展数据：骨骼¦Extended data: bone", beta.Gamma, () => new PhybEphbGamma(), null, chosen is PhybEphbGamma g ? beta.Gamma.IndexOf( g ) + 1 : -1 );
            }
            return adds;
        }

        private static bool Holds( PhybSimulator s, object part ) => part switch {
            PhybSimulator => s == part, PhybChain x => s.Chains.Contains( x ), PhybNode x => s.Chains.Exists( c => c.Nodes.Contains( x ) ), PhybCollisionData x => s.CollisionObjects.Contains( x ) || s.CollisionConnections.Contains( x ),
            PhybConnector x => s.Connectors.Contains( x ), PhybAttract x => s.Attracts.Contains( x ), PhybPin x => s.Pins.Contains( x ), PhybSpring x => s.Springs.Contains( x ), PhybPostAlignment x => s.PostAlignments.Contains( x ), _ => false,
        };

        // ===== The page =====

        public static void Draw( PhybFile file ) {
            var list = States.GetOrCreateValue( file ).List;
            list.Draw( file, () => Rows( file ), [.. Adds( file, list.Chosen )] );
        }

        /// <summary>A part's values: bones and shapes can be picked, and what nobody knows the meaning of is closed at the end.</summary>
        private static void Settings( PhybFile file, PhybData part ) {
            Reveal.Look( part );
            var unknown = new List<ParsedBase>();
            foreach( var value in part.Values ) {
                var name = value switch { ParsedString s => s.Name, ParsedSimpleBase<Vector3> v => v.Name, ParsedSimpleBase<Vector4> v => v.Name, _ => "" };
                if( name.StartsWith( "Unknown" ) ) unknown.Add( value );
                else if( value is ParsedString text && name.Contains( "Bone" ) ) Pick( file, text, name, Bones( file ), text.Update );
                else if( value is ParsedString shape && name == "Collision Name" ) Pick( file, shape, name, ShapeNames( file ), shape.Update );
                else value.Draw();
            }
            Unknown( unknown );
            if( part is PhybChain chain ) Own( file, chain );
        }

        private static void Unknown( IReadOnlyList<ParsedBase> values ) {
            if( values.Count == 0 ) return;
            ImGui.Spacing();
            if( !Gui.CollapsingHeader( "含义不明的数值¦Values of unknown meaning" ) ) return;
            foreach( var value in values ) value.Draw();
        }

        /// <summary>The collision objects that only this chain has.</summary>
        private static void Own( PhybFile file, PhybChain chain ) {
            void Set( IEnumerable<PhybCollisionData> next ) => PhybEdit.Edit( file, () => PhybEdit.Change( chain.Simulator, chain.Collisions, next ) );
            Gui.SeparatorText( $"这条骨链自己的碰撞对象（{chain.Collisions.Count}）¦Collision objects of this chain only ({chain.Collisions.Count})###own" );
            PhybCollisionData gone = null;
            for( var i = 0; i < chain.Collisions.Count; i++ ) {
                var own = chain.Collisions[i];
                ImGui.PushID( i );
                ImGui.BeginGroup();
                Pick( file, own.CollisionName, own.CollisionName.Name, ShapeNames( file ), own.CollisionName.Update );
                own.Type.Draw();
                if( Gui.Button( $"{FontAwesomeIcon.Trash.ToIconString()} 删除¦{FontAwesomeIcon.Trash.ToIconString()} Delete" ) ) gone = own;
                ImGui.EndGroup();
                if( ImGui.IsItemHovered() ) Reveal.Look( own ); // the preview marks its shape
                ImGui.Spacing();
                ImGui.PopID();
            }
            if( Gui.Button( $"{FontAwesomeIcon.Plus.ToIconString()} 碰撞对象¦{FontAwesomeIcon.Plus.ToIconString()} Collision object" ) ) Set( chain.Collisions.Append( new( file, chain.Simulator ) ) );
            if( gone != null ) Set( chain.Collisions.Where( c => c != gone ) );
        }

        /// <summary>The bits of the collision flags by the names of what they stand for.</summary>
        private static void Touches( PhybFile file, ParsedUInt flags, PhybSimulator simulator, List<PhybCollisionData> own ) {
            var all = PhybEdit.Touchable( simulator, own );
            if( all.Count == 0 ) return;
            Gui.SeparatorText( "会碰到（碰撞标志）¦Collides with (collision flags)" );
            for( var i = 0; i < Math.Min( 32, all.Count ); i++ ) {
                var on = ( flags.Value & 1u << i ) != 0;
                if( ImGui.Checkbox( $"{Gui.T( Or( all[i].CollisionName.Value, "没有名称¦No name" ) )}###touch{i}", ref on ) ) PhybEdit.Edit( file, () => PhybEdit.Set( flags, flags.Value ^ 1u << i ) );
            }
        }

        // ===== Choosing a name instead of typing it =====

        private static string Words = "";

        /// <summary>The bones of who is in the preview, then others the file names.</summary>
        private static IEnumerable<string> Bones( PhybFile file ) => States.GetOrCreateValue( file ).Bones.Concat( file.Simulation.Simulators.SelectMany( s => s.Chains ).SelectMany( c => c.Nodes ).Select( n => n.BoneName.Value ) )
            .Concat( file.Collision.Capsules.SelectMany( c => new[] { c.StartBone.Value, c.EndBone.Value } ) ).Where( n => n.Length > 0 ).Distinct();

        private static IEnumerable<string> ShapeNames( PhybFile file ) => PhybEdit.Names( file.Collision ).Concat( file.Simulation.Simulators.SelectMany( s => s.CollisionObjects ).Select( c => c.CollisionName.Value ) ).Where( n => n.Length > 0 ).Distinct();

        private static void Pick( PhybFile file, ParsedBase value, string name, IEnumerable<string> names, Action<string> choose ) {
            ImGui.PushID( name );
            using( Pages.Row( name, 480 ) ) {
                ImGui.SetNextItemWidth( MathF.Max( 40 * S, ImGui.CalcItemWidth() - ImGui.GetFrameHeight() - 8 * S ) );
                value.Draw();
                ImGui.SameLine( 0, 4 * S );
                if( ImGui.Button( FontAwesomeIcon.List.ToIconString() + "##pick" ) ) {
                    Words = "";
                    ImGui.OpenPopup( "##names" );
                }
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "从列表里选¦Choose from a list" );
                if( ImGui.BeginPopup( "##names" ) ) {
                    if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
                    ImGui.SetNextItemWidth( 240 * S );
                    Gui.InputTextWithHint( "##find", "搜索¦Search", ref Words, 64 );
                    if( ImGui.BeginChild( "##all", new Vector2( 240 * S, 300 * S ) ) )
                        foreach( var other in names.Where( n => n.Contains( Words.Trim(), StringComparison.OrdinalIgnoreCase ) ) )
                            if( ImGui.Selectable( other ) ) { choose( other ); ImGui.CloseCurrentPopup(); }
                    ImGui.EndChild();
                    ImGui.EndPopup();
                }
            }
            ImGui.PopID();
        }
    }
}
