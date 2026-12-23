using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.MtrlFormat;
using VfxEditor.Formats.MtrlFormat.Data.Color;
using VfxEditor.Formats.MtrlFormat.Shader;
using VfxEditor.Formats.ShpkFormat.Materials;
using VfxEditor.Parsing;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A material on one page: the colour table's rows on the left, the chosen row's settings on the right, and under
    /// them the constants the material gives its shader.
    /// </summary>
    public static class MaterialPage {
        private static float S => ImGuiHelpers.GlobalScale;

        // ===== The constants' names =====
        // The file only has a checksum of each name; these names give the checksums found in the game's materials.

        public readonly record struct Constant( string Name, string Shown, bool Color );

        private const string Named = """
            g_DiffuseColor=漫反射颜色¦Diffuse colour*
            g_EmissiveColor=自发光颜色¦Emissive colour*
            g_SpecularColor=高光颜色¦Specular colour*
            g_SpecularColorMask=高光颜色遮罩¦Specular colour mask*
            g_OutlineColor=描边颜色¦Outline colour*
            g_WhiteEyeColor=眼白颜色¦Eye white colour*
            g_IrisRingColor=虹膜环颜色¦Iris ring colour*
            g_RefractionColor=折射颜色¦Refraction colour*
            g_TranslucencyColor=透光颜色¦Translucency colour*
            g_DetailColor=细节颜色¦Detail colour*
            g_MultiDiffuseColor=第二层漫反射颜色¦Second diffuse colour*
            g_MultiEmissiveColor=第二层自发光颜色¦Second emissive colour*
            g_MultiSpecularColor=第二层高光颜色¦Second specular colour*
            g_AlphaThreshold=透明裁剪阈值¦Alpha cutoff
            g_ShadowAlphaThreshold=影子的透明裁剪阈值¦Shadow alpha cutoff
            g_ShaderID=着色器编号¦Shader number
            g_NormalScale=法线强度¦Normal strength
            g_MultiNormalScale=第二层法线强度¦Second normal strength
            g_DetailNormalScale=细节法线强度¦Detail normal strength
            g_HeightScale=视差高度¦Height
            g_MultiHeightScale=第二层视差高度¦Second height
            g_SSAOMask=环境光遮蔽（屏幕）¦Screen occlusion
            g_MultiSSAOMask=第二层环境光遮蔽（屏幕）¦Second screen occlusion
            g_AmbientOcclusionMask=环境光遮蔽（贴图）¦Occlusion from the texture
            g_TextureMipBias=贴图清晰度偏移¦Texture sharpness
            g_LodBias=细节层级偏移¦Detail bias
            g_VertexMovementScale=顶点飘动幅度¦Vertex movement
            g_VertexMovementMaxLength=顶点飘动上限¦Vertex movement limit
            g_TileIndex=平铺纹理编号¦Tile number
            g_TileScale=平铺缩放¦Tile scale
            g_TileAlpha=平铺强度¦Tile strength
            g_NormalAlpha=法线透明¦Normal alpha
            g_SheenRate=绒光强度¦Sheen strength
            g_SheenTintRate=绒光染色¦Sheen tint
            g_SheenAperture=绒光张角¦Sheen aperture
            g_SphereMapIndex=球面反射编号¦Sphere map number
            g_SphereMapID=球面反射编号¦Sphere map number
            g_ScatteringLevel=散射程度¦Scattering
            g_IrisThickness=虹膜厚度¦Iris thickness
            g_IrisRingEmissiveIntensity=虹膜环发光强度¦Iris ring glow
            g_IrisOptionColorRate=虹膜附加色比例¦Iris extra colour
            g_IrisOptionColorEmissiveRate=虹膜附加色发光比例¦Iris extra colour glow
            g_IrisOptionColorEmissiveIntensity=虹膜附加色发光强度¦Iris extra colour glow strength
            g_LipRoughnessScale=嘴唇粗糙度¦Lip roughness
            g_GlassIOR=玻璃折射率¦Glass refraction index
            g_GlassThicknessMax=玻璃最大厚度¦Glass thickness limit
            g_OutlineWidth=描边宽度¦Outline width
            g_UVScrollTime=贴图滚动时间¦Texture scroll time
            g_ScrollAmount=贴图滚动量¦Texture scroll amount
            g_ShadowPosOffset=影子位置偏移¦Shadow offset
            g_ToonIndex=卡通着色编号¦Toon number
            g_ToonLightScale=卡通光照强度¦Toon light
            g_ToonReflectionScale=卡通反射强度¦Toon reflection
            g_ToonSpecIndex=卡通高光编号¦Toon specular number
            g_Fresnel=菲涅尔¦Fresnel
            g_FresnelValue0=正面反射率¦Reflection at the front
            g_Shininess=光泽¦Shininess
            g_ColorUVScale=颜色贴图缩放¦Colour texture scale
            g_DetailID=细节纹理编号¦Detail number
            g_DetailColorUvScale=细节颜色缩放¦Detail colour scale
            g_DetailNormalUvScale=细节法线缩放¦Detail normal scale
            g_Intensity=强度¦Intensity
            g_Transparency=透明度¦Transparency
            g_SubSurfacePower=次表面散射强度¦Subsurface strength
            g_SubSurfaceProfileID=次表面散射配置¦Subsurface profile
            g_SubSurfaceWidth=次表面散射宽度¦Subsurface width
            """;

        private static readonly Dictionary<uint, Constant> Names = Named.Split( '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ).Select( line => {
            var cut = line.IndexOf( '=' );
            return new Constant( line[..cut], line[( cut + 1 )..].TrimEnd( '*' ), line.EndsWith( '*' ) );
        } ).ToDictionary( c => Sum( c.Name ) );

        /// <summary>The checksum the game keeps instead of a name: CRC-32 begun at zero and not turned over at the end.</summary>
        public static uint Sum( string name ) {
            var crc = 0u;
            foreach( var b in Encoding.ASCII.GetBytes( name ) ) {
                crc ^= b;
                for( var i = 0; i < 8; i++ ) crc = ( crc & 1 ) != 0 ? ( crc >> 1 ) ^ 0xEDB88320u : crc >> 1;
            }
            return crc;
        }

        private static string Shown( uint id ) => Names.TryGetValue( id, out var c ) ? Gui.T( c.Shown ) : Gui.T( $"未知 0x{id:X8}¦Unknown 0x{id:X8}" );

        /// <summary>What a constant is for and its name in the shader's source, or null.</summary>
        public static Constant? Known( uint id ) => Names.TryGetValue( id, out var c ) ? c : null;

        // ===== The page =====

        private static string Words = "";
        private static object Dragging;

        public static void Draw( MtrlFile file ) {
            var room = ImGui.GetContentRegionAvail();
            if( file.ColorTable is not { Picked: { } row } table ) {
                Constants( file, 0 );
                return;
            }
            var left = Math.Clamp( room.X * 0.27f, 138 * S, 220 * S );
            ImGui.BeginGroup();
            var places = table.DyeChannels;
            if( places != 0 ) {
                // The combos fill what is left of their lines, so they are in a child as wide as the list
                var lines = places == 3 ? 2 : 1;
                if( ImGui.BeginChild( "##dye", new Vector2( left, ImGui.GetFrameHeightWithSpacing() * lines - ImGui.GetStyle().ItemSpacing.Y ) ) ) table.DrawDyeCombo();
                ImGui.EndChild();
            }
            ImGui.PushStyleColor( ImGuiCol.ChildBg, Gui.AeCardBg );
            ImGui.PushStyleVar( ImGuiStyleVar.WindowPadding, new Vector2( 6, 6 ) * S );
            ImGui.PushStyleVar( ImGuiStyleVar.ChildRounding, 5 * S );
            var open = ImGui.BeginChild( "##rows", new Vector2( left, 0 ), ImGuiChildFlags.AlwaysUseWindowPadding );
            ImGui.PopStyleVar( 2 );
            ImGui.PopStyleColor();
            if( open ) table.DrawRows();
            ImGui.EndChild();
            ImGui.EndGroup();
            ImGui.SameLine( 0, 10 * S );

            ImGui.BeginGroup();
            var line = ImGui.GetFrameHeightWithSpacing();
            var wanted = line * ( file.Constants.Count + 1.6f );
            var below = MathF.Min( wanted, MathF.Max( line * 4, room.Y * 0.44f ) );
            if( ImGui.BeginChild( "##row", new Vector2( 0, MathF.Max( 120 * S, room.Y - below - ImGui.GetStyle().ItemSpacing.Y ) ) ) ) {
                var index = table.PickedIndex;
                ImGui.PushID( index );
                var name = MtrlColorRowBase.NameOf( index, table.Count );
                row.DrawPage( Gui.T( $"颜色行 {name}¦Colour row {name}" ) );
                ImGui.PopID();
            }
            ImGui.EndChild();
            Constants( file, below );
            ImGui.EndGroup();
        }

        // ===== The constants =====

        private static void Constants( MtrlFile file, float height ) {
            if( !ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Dragging = null;
            if( !ImGui.BeginChild( "##constants", new Vector2( 0, height ) ) ) { ImGui.EndChild(); return; }
            ImGui.AlignTextToFramePadding();
            Gui.TextUnformatted( $"材质常量（{file.Constants.Count}）¦Material constants ({file.Constants.Count})" );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "这个材质交给着色器的数值，没有列出的用着色器的默认值¦The numbers this material gives its shader; those not listed stay at the shader's defaults" );
            ImGui.SameLine( 0, 12 * S );
            Add( file );

            var flags = ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY;
            if( ImGui.BeginTable( "##list", 3, flags, ImGui.GetContentRegionAvail() ) ) {
                var button = ImGui.GetFrameHeight();
                ImGui.TableSetupColumn( "name", ImGuiTableColumnFlags.WidthStretch, 0.42f );
                ImGui.TableSetupColumn( "value", ImGuiTableColumnFlags.WidthStretch, 0.58f );
                ImGui.TableSetupColumn( "do", ImGuiTableColumnFlags.WidthFixed, button * 2 + 4 * S );
                for( var i = 0; i < file.Constants.Count; i++ ) {
                    ImGui.PushID( i );
                    ImGui.TableNextRow();
                    Line( file, file.Constants[i], button );
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            ImGui.EndChild();
        }

        private static ShpkMaterialParmeter Source( MtrlFile file, uint id ) => file.ShaderFile?.MaterialParameters.FirstOrDefault( p => p.Id.Value == id );
        private static float[] Default( ShpkMaterialParmeter source ) => source is { File.HasDefaultMaterialValues.Value: true } ? source.Default : null;

        private static void Line( MtrlFile file, MtrlMaterialParameter item, float button ) {
            var id = item.Id.Value;
            var known = Names.TryGetValue( id, out var constant );
            var source = Source( file, id );
            var normal = Default( source );
            var values = item.Values.Select( v => v.Value ).ToArray();
            var changed = normal != null && !normal.SequenceEqual( values );

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var name = Shown( id );
            var fit = Pages.Fit( name, ImGui.GetContentRegionAvail().X );
            if( known ) ImGui.TextUnformatted( fit ); else ImGui.TextDisabled( fit );
            if( ImGui.IsItemHovered() ) ImGui.SetTooltip( $"{name}\n{( known ? constant.Name + "  " : "" )}0x{id:X8}{( source != null ? "\n" + source.GetText() : "" )}{( normal != null ? "\n" + Gui.T( "默认¦Default" ) + " " + string.Join( ", ", normal.Select( n => n.ToString( "0.###" ) ) ) : "" )}" );

            ImGui.TableNextColumn();
            var before = ( float[] )values.Clone();
            var edited = false;
            if( known && constant.Color && values.Length >= 3 ) {
                var color = new Vector3( values[0], values[1], values[2] );
                if( ImGui.ColorEdit3( "##color", ref color, ImGuiColorEditFlags.Float | ImGuiColorEditFlags.Hdr | ImGuiColorEditFlags.NoInputs ) ) { (values[0], values[1], values[2]) = (color.X, color.Y, color.Z); edited = true; }
                ImGui.SameLine( 0, 4 * S );
            }
            ImGui.SetNextItemWidth( ImGui.GetContentRegionAvail().X );
            if( values.Length > 0 ) edited |= Scrub.Fields( "##values", values );
            if( edited ) Set( item, before, values );

            ImGui.TableNextColumn();
            ImGui.PushStyleVar( ImGuiStyleVar.FramePadding, Vector2.Zero );
            ImGui.PushStyleColor( ImGuiCol.Button, Vector4.Zero );
            ImGui.BeginDisabled( !changed );
            if( ImGui.Button( FontAwesomeIcon.Undo.ToIconString() + "##reset", new Vector2( button ) ) && normal != null ) Set( item, before, normal );
            ImGui.EndDisabled();
            if( ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( normal == null ? "着色器没有写默认值¦The shader has no default for this" : changed ? "改回默认值¦Back to the default" : "已经是默认值¦Already the default" );
            ImGui.SameLine( 0, 4 * S );
            if( ImGui.Button( FontAwesomeIcon.Trash.ToIconString() + "##remove", new Vector2( button ) ) ) CommandManager.Add( new ListRemoveCommand<MtrlMaterialParameter>( file.Constants, item ) );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "去掉，改用着色器的默认值¦Take it out; the shader's default is used" );
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
        }

        /// <summary>One change; all of a drag is one step to undo.</summary>
        private static void Set( MtrlMaterialParameter item, float[] before, float[] after ) {
            var manager = CommandManager.Current;
            if( manager == null ) return;
            if( ImGui.IsMouseDown( ImGuiMouseButton.Left ) ) Dragging ??= new object();
            var was = manager.Gesture;
            manager.Gesture ??= Dragging;
            CommandManager.Add( new ValueCommand( item.Values, before, after ) );
            manager.Gesture = was;
        }

        private sealed class ValueCommand : ICommand {
            private readonly List<ParsedFloat> Values;
            private readonly float[] Before, After;
            public ValueCommand( List<ParsedFloat> values, float[] before, float[] after ) { (Values, Before, After) = (values, before, after); Redo(); }
            public void Undo() => Put( Before );
            public void Redo() => Put( After );
            private void Put( float[] to ) { for( var i = 0; i < Math.Min( to.Length, Values.Count ); i++ ) Values[i].Value = to[i]; }
        }

        private static void Add( MtrlFile file ) {
            var have = file.Constants.Select( c => c.Id.Value ).ToHashSet();
            var free = file.ShaderFile?.MaterialParameters.Where( p => !have.Contains( p.Id.Value ) ).ToList() ?? [];
            ImGui.BeginDisabled( free.Count == 0 );
            if( ImGui.SmallButton( $"{FontAwesomeIcon.Plus.ToIconString()} {Gui.T( "添加常量¦Add a constant" )}###add" ) ) { Words = ""; ImGui.OpenPopup( "##pick" ); }
            ImGui.EndDisabled();
            if( free.Count == 0 && ImGui.IsItemHovered( ImGuiHoveredFlags.AllowWhenDisabled ) ) Gui.SetTooltip( file.ShaderFile == null ? "没有读到着色器，不知道有哪些常量¦The shader was not found, so its constants are not known" : "着色器的常量都已经在这里了¦All of the shader's constants are here" );
            ImGui.SetNextWindowSize( new Vector2( 380, 420 ) * S );
            if( !ImGui.BeginPopup( "##pick" ) ) return;
            if( ImGui.IsWindowAppearing() ) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth( -1 );
            Gui.InputTextWithHint( "##find", "搜索¦Search", ref Words, 64 );
            if( ImGui.BeginChild( "##free" ) ) {
                foreach( var source in free.OrderBy( p => Names.ContainsKey( p.Id.Value ) ? 0 : 1 ) ) {
                    var id = source.Id.Value;
                    var name = Shown( id );
                    var raw = Names.TryGetValue( id, out var c ) ? c.Name : "";
                    if( Words.Trim().Length > 0 && !$"{name} {raw} {id:X8}".Contains( Words.Trim(), StringComparison.OrdinalIgnoreCase ) ) continue;
                    if( ImGui.Selectable( $"{name}##{id}" ) ) {
                        var item = new MtrlMaterialParameter( file );
                        item.Id.Value = id;
                        foreach( var value in Default( source ) ?? new float[( int )source.Size.Value / 4] ) item.Values.Add( new ParsedFloat( "##Value", value ) );
                        CommandManager.Add( new ListAddCommand<MtrlMaterialParameter>( file.Constants, item ) );
                        ImGui.CloseCurrentPopup();
                    }
                    if( ImGui.IsItemHovered() && raw.Length > 0 ) ImGui.SetTooltip( raw );
                }
            }
            ImGui.EndChild();
            ImGui.EndPopup();
        }
    }
}
