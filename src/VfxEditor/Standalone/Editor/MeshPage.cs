using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using VfxEditor.Formats.MdlFormat;
using VfxEditor.Localization;
using VfxEditor.Standalone.Preview;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A model's meshes and their submeshes in one list, each shown or hidden with a click. The list is also over the
    /// preview's picture; the model editor's page has the settings of the chosen one beside it.
    /// </summary>
    public static class MeshPage {
        private static float S => ImGuiHelpers.GlobalScale;
        private static readonly Vector4 Bright = new( 0.93f, 0.94f, 0.95f, 1 ), Dim = new( 0.6f, 0.61f, 0.64f, 1 ), Off = new( 0.42f, 0.43f, 0.45f, 1 );

        /// <summary>"top_a" of /mt_c0101e0852_top_a.mtrl.</summary>
        public static string Short( string material ) {
            var name = System.IO.Path.GetFileNameWithoutExtension( material ?? "" );
            if( name.StartsWith( "mt_", StringComparison.OrdinalIgnoreCase ) ) name = name[3..];
            var cut = name.IndexOf( '_' );
            return cut > 0 && cut < name.Length - 1 && name[0] is 'c' or 'w' or 'm' or 'd' ? name[( cut + 1 )..] : name;
        }

        // ===== The list =====

        private static bool Small( FontAwesomeIcon icon, string text, bool on = false ) {
            ImGui.PushStyleColor( ImGuiCol.Button, on ? Gui.Accent : new Vector4( 1, 1, 1, 0.09f ) );
            ImGui.PushStyleVar( ImGuiStyleVar.FrameRounding, 5 * S );
            var hit = ImGui.Button( $"{icon.ToIconString()} {Gui.T( text )}###{text}" );
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
            return hit;
        }

        /// <summary>Goes on beside the last button when there is room.</summary>
        private static void Beside( string text ) {
            var width = ImGui.CalcTextSize( $"{FontAwesomeIcon.EyeSlash.ToIconString()} {Gui.T( text )}" ).X + ImGui.GetStyle().FramePadding.X * 2;
            if( ImGui.GetItemRectMax().X + 4 * S + width <= ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X ) ImGui.SameLine( 0, 4 * S );
        }

        /// <param name="material">The material being edited: the pieces that wear it are marked.</param>
        public static void Buttons( MeshView view, string material = "" ) {
            if( Small( FontAwesomeIcon.Eye, "全部显示¦Show all" ) ) view.All();
            Beside( "全部隐藏¦Hide all" );
            if( Small( FontAwesomeIcon.EyeSlash, "全部隐藏¦Hide all" ) ) view.None();
            if( material.Length == 0 ) return;
            var wearing = view.Pieces.Where( p => Wears( p, material ) ).Select( p => p.Id ).ToHashSet();
            if( wearing.Count == 0 || wearing.Count == view.Pieces.Count ) return;
            var on = view.Pieces.All( p => view.Hidden.Contains( p.Id ) != wearing.Contains( p.Id ) );
            Beside( "只看这个材质¦Only this material" );
            if( Small( FontAwesomeIcon.Palette, "只看这个材质¦Only this material", on ) ) {
                if( on ) view.All();
                else { view.None(); view.Hidden.ExceptWith( wearing ); }
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "只显示用到正在编辑的材质的网格¦Shows only the meshes with the material being edited" );
        }

        public static bool Wears( MeshView.Piece piece, string material ) => material.Length > 0 && System.IO.Path.GetFileName( piece.Material ?? "" ).Equals( System.IO.Path.GetFileName( material ), StringComparison.OrdinalIgnoreCase );

        public static int Lines( MeshView view ) => view.Pieces.GroupBy( p => p.Id.Mesh ).Sum( g => g.Count() > 1 ? g.Count() + 1 : 1 );
        public static float LineHeight => ImGui.GetFrameHeight();

        public static void List( MeshView view, string material = "" ) {
            ImGui.PushStyleVar( ImGuiStyleVar.ItemSpacing, new Vector2( ImGui.GetStyle().ItemSpacing.X, 0 ) );
            foreach( var mesh in view.Pieces.GroupBy( p => p.Id.Mesh ) ) {
                var pieces = mesh.ToList();
                var name = Gui.T( $"网格 {mesh.Key}¦Mesh {mesh.Key}" );
                var one = pieces.Count == 1;
                var called = one ? view.NameOf( pieces[0] ) : "";
                Line( view, one ? pieces[0].Id : new( mesh.Key, -1 ), 0, called.Length > 0 ? $"{name} · {called}" : name, Short( pieces[0].Material ), pieces.Sum( p => p.Triangles ), Wears( pieces[0], material ), pieces[0].Material );
                if( one ) continue;
                foreach( var piece in pieces ) {
                    called = view.NameOf( piece );
                    var attributes = string.Join( ", ", piece.Attributes );
                    Line( view, piece.Id, 18 * S, called.Length > 0 ? $"{mesh.Key}.{piece.Id.Sub}  {called}" : $"{mesh.Key}.{piece.Id.Sub}  {( attributes.Length > 0 ? attributes : Gui.T( "子网格¦Submesh" ) )}", called.Length > 0 ? attributes : "", piece.Triangles, false, attributes );
                }
            }
            ImGui.PopStyleVar();
        }

        /// <summary>An eye, a name, how many triangles, and a button to see only this one.</summary>
        private static void Line( MeshView view, MeshView.Id id, float indent, string name, string about, int triangles, bool marked, string tip ) {
            var height = LineHeight;
            var width = ImGui.GetContentRegionAvail().X;
            var at = ImGui.GetCursorScreenPos();
            ImGui.PushID( id.Mesh * 1000 + id.Sub + 1 );
            var hit = ImGui.InvisibleButton( "line", new Vector2( MathF.Max( 1, width ), height ) );
            var over = ImGui.IsItemHovered();
            var twice = over && ImGui.IsMouseDoubleClicked( ImGuiMouseButton.Left );
            ImGui.PopID();
            var mouse = ImGui.GetIO().MousePos.X;
            var draw = ImGui.GetWindowDrawList();
            var (on, only, chosen) = (view.Has( id ), view.IsOnly( id ), view.Chosen == id);
            if( over ) (view.Pointed, view.PointedAt) = (id, ImGui.GetFrameCount());
            if( chosen || over ) draw.AddRectFilled( at, at + new Vector2( width, height ), ImGui.GetColorU32( chosen ? Gui.AeSelectedBg : new Vector4( 1, 1, 1, 0.07f ) ), 4 * S );
            var y = at.Y + ( height - ImGui.GetTextLineHeight() ) / 2;

            var eye = ( on ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash ).ToIconString();
            var eyeEnd = at.X + 30 * S + indent;
            var overEye = over && mouse < eyeEnd;
            draw.AddText( new Vector2( at.X + 6 * S + indent, y ), ImGui.GetColorU32( overEye ? Vector4.One : on ? Gui.AeBlueActive : Off ), eye );

            var target = FontAwesomeIcon.Bullseye.ToIconString();
            var aim = at.X + width - ImGui.CalcTextSize( target ).X - 7 * S;
            var overAim = over && mouse >= aim - 5 * S;
            draw.AddText( new Vector2( aim, y ), ImGui.GetColorU32( only ? Gui.AeAmber : overAim ? Vector4.One : over ? Dim : Off ), target );
            var count = triangles >= 10000 ? $"{triangles / 1000.0:0.#}k" : triangles.ToString();
            var right = aim - 10 * S - ImGui.CalcTextSize( count ).X;
            draw.AddText( new Vector2( right, y ), ImGui.GetColorU32( Dim ), count );

            var room = right - 8 * S - eyeEnd;
            var shown = Pages.Fit( name, room );
            draw.AddText( new Vector2( eyeEnd, y ), ImGui.GetColorU32( !on ? Off : marked ? Gui.AeAmber : Bright ), shown );
            var used = ImGui.CalcTextSize( shown ).X + 10 * S;
            if( about.Length > 0 && room - used > 40 * S ) draw.AddText( new Vector2( eyeEnd + used, y ), ImGui.GetColorU32( marked ? Gui.AeAmber : Dim ), Pages.Fit( about, room - used ) );

            if( overEye ) Gui.SetTooltip( on ? "隐藏¦Hide" : "显示¦Show" );
            else if( overAim ) Gui.SetTooltip( only ? "再点一次：全部显示¦Again: show all" : "只显示这一个¦Show only this one" );
            else if( over ) ImGui.SetTooltip( Gui.T( $"{name}\n{( tip.Length > 0 ? tip + "\n" : "" )}{triangles} 个三角形。双击只看它¦{name}\n{( tip.Length > 0 ? tip + "\n" : "" )}{triangles} triangles. Double click to see only this" ) );
            if( hit && overEye ) view.Toggle( id );
            else if( hit && overAim ) { view.Only( id ); view.Chosen = id; }
            else if( hit ) view.Chosen = id;
            if( twice && !overEye && !overAim ) view.Only( id );
        }

        // ===== The model editor's page =====

        public static void Draw( MdlFile file ) {
            var view = MeshView.Of( file );
            view.Lod = Math.Clamp( view.Lod, 0, Math.Max( 0, file.UsedLods.Count - 1 ) );
            view.Pieces = MdlGeometry.Pieces( file, view.Lod );
            if( view.Pieces.Count == 0 && file.UsedLods.Count == 0 ) { Gui.TextDisabled( "这个模型没有网格¦This model has no meshes" ); return; }
            var lod = file.UsedLods[view.Lod];
            if( view.Chosen is not { } now || !view.Pieces.Any( p => p.Id.Mesh == now.Mesh && ( now.Sub < 0 || p.Id == now ) ) ) view.Chosen = view.Pieces.Count > 0 ? view.Of( view.Pieces[0].Id.Mesh ).Count() > 1 ? new( view.Pieces[0].Id.Mesh, -1 ) : view.Pieces[0].Id : null;

            Buttons( view );
            if( file.UsedLods.Count > 1 ) {
                Beside( "细节层级 0 1 2 3 4¦Level of detail 0 1 2" );
                Gui.TextDisabled( "细节¦Detail" );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "0 是近看用的，数字越大离得越远、越简单¦0 is for close up; the larger, the farther away and simpler" );
                for( var i = 0; i < file.UsedLods.Count; i++ ) {
                    ImGui.SameLine( 0, 4 * S );
                    ImGui.PushStyleColor( ImGuiCol.Button, view.Lod == i ? Gui.Accent : new Vector4( 1, 1, 1, 0.09f ) );
                    if( ImGui.Button( $"{i}##lod" ) && view.Lod != i ) { view.Lod = i; view.Hidden.Clear(); }
                    ImGui.PopStyleColor();
                }
            }

            var room = ImGui.GetContentRegionAvail();
            var wide = room.X >= 640 * S;
            var wanted = Lines( view ) * LineHeight + 12 * S;
            ImGui.PushStyleColor( ImGuiCol.ChildBg, Gui.AeCardBg );
            ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 6, 6 ) * S );
            ImGui.PushStyleVar( ImGuiStyleVar.ChildRounding, 5 * S );
            var open = ImGui.BeginChild( "##meshes", wide ? new Vector2( room.X * 0.46f, 0 ) : new Vector2( 0, MathF.Min( wanted, MathF.Max( 120 * S, room.Y * 0.5f ) ) ), ImGuiChildFlags.AlwaysUseWindowPadding );
            ImGui.PopStyleVar( 2 );
            ImGui.PopStyleColor();
            if( open ) List( view );
            ImGui.EndChild();
            if( wide ) ImGui.SameLine( 0, 10 * S );
            if( ImGui.BeginChild( "##settings" ) ) Settings( file, lod, view );
            ImGui.EndChild();
        }

        private static void Settings( MdlFile file, Formats.MdlFormat.Lod.MdlLod lod, MeshView view ) {
            if( view.Chosen is { } id && id.Mesh < lod.AllMeshes.Count ) {
                var mesh = lod.AllMeshes[id.Mesh];
                ImGui.PushID( id.Mesh * 1000 + id.Sub + 1 );
                Gui.SeparatorText( $"网格 {id.Mesh}¦Mesh {id.Mesh}" );
                Gui.TextDisabled( $"{mesh.GetIndexCount() / 3} 个三角形，{mesh.Vertices} 个顶点¦{mesh.GetIndexCount() / 3} triangles, {mesh.Vertices} vertices" );
                mesh.DrawSettings();
                var shapes = mesh.ShapeNames.ToList();
                if( shapes.Count > 0 ) Gui.TextWrapped( $"形状键：{string.Join( "、", shapes )}¦Shapes: {string.Join( ", ", shapes )}" );
                // A mesh with one submesh is one line in the list, so that one's settings are here too
                var subs = id.Sub >= 0 ? [id.Sub] : mesh.Pieces.Count == 1 ? new[] { 0 } : [];
                foreach( var i in subs.Where( i => i < mesh.Pieces.Count ) ) {
                    var sub = mesh.Pieces[i];
                    ImGui.PushID( i );
                    Gui.SeparatorText( $"子网格 {id.Mesh}.{i}¦Submesh {id.Mesh}.{i}" );
                    if( Gui.CollapsingHeader( $"部件属性（{sub.Attributes.Count}）¦Attributes ({sub.Attributes.Count})###attributes", ImGuiTreeNodeFlags.DefaultOpen ) ) {
                        Gui.TextDisabled( "决定这块在哪些款式里显示¦Which looks this piece shows in" );
                        sub.AttributeView.Draw();
                    }
                    if( Gui.CollapsingHeader( $"用到的骨骼（{sub.Bones.Count}）¦Bones used ({sub.Bones.Count})###bones" ) ) sub.BoneView.Draw();
                    ImGui.PopID();
                }
                ImGui.PopID();
            }
            foreach( var (name, count, draw) in lod.Others.Where( o => o.Count > 0 ) ) {
                ImGui.PushID( name );
                if( ImGui.CollapsingHeader( $"{UiText.Text( name )} ({count})###other" ) ) {
                    if( ImGui.BeginChild( "in", new Vector2( 0, 260 * S ) ) ) draw();
                    ImGui.EndChild();
                }
                ImGui.PopID();
            }
            if( Gui.CollapsingHeader( "切换距离¦Distances" ) ) lod.DrawRanges();
        }
    }
}
