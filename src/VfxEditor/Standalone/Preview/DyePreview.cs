using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Hexa.NET.ImGui;
using VfxEditor.Formats.MtrlFormat;
using VfxEditor.Formats.MtrlFormat.Stm;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// The dyes gear is tried on in: gear has up to two places to dye, each row of a material's colour table names which one it
    /// follows. Shown on the material ball and on a model on its own; no file is changed.
    /// </summary>
    public static class DyePreview {
        private static readonly MtrlStain[] Chosen = new MtrlStain[2];
        /// <summary>Goes up whenever another dye is chosen.</summary>
        public static int Version { get; private set; }

        public static MtrlStain Of( int channel ) => channel is 0 or 1 ? Chosen[channel] : null;
        public static bool Any => Chosen.Any( c => c != null );

        public static void Choose( int channel, MtrlStain stain ) {
            if( Chosen[channel] == stain ) return;
            Chosen[channel] = stain;
            Version++;
            MdlMaterials.Forget();
        }

        /// <summary>What a dye makes of a row, or null when its template has nothing for it.</summary>
        public static StmDyeData Colours( bool legacy, int template, MtrlStain stain ) {
            if( stain == null || template <= 0 || Plugin.MtrlManager is not { } materials ) return null;
            return legacy ? materials.StmFileLegacy?.GetDye( template, ( int )stain.Id ) : materials.StmFile?.GetDye( template, ( int )stain.Id );
        }

        private static (long Table, int Rows, int RowBytes) Find( byte[] data ) {
            if( data == null || data.Length < 16 ) return default;
            int dataSet = BitConverter.ToUInt16( data, 6 ), strings = BitConverter.ToUInt16( data, 8 ), sets = data[12] + data[13] + data[14], additional = data[15];
            var flags = 16 + sets * 4 + strings;
            if( additional < 1 || flags >= data.Length || ( data[flags] & 0x8 ) == 0 ) return default; // not dyeable
            var (rows, rowBytes, dye) = dataSet >= 2048 ? (32, 64, 4) : (16, 32, 2);
            var table = flags + additional;
            return dataSet < rows * ( rowBytes + dye ) || table + rows * ( rowBytes + dye ) > data.Length ? default : (table, rows, rowBytes);
        }

        /// <summary>Per row that a dye changes: where it is, which place's dye it follows, its template, and whether its diffuse colour changes.</summary>
        private static IEnumerable<(int At, bool Legacy, int Channel, int Template, bool Diffuse)> Rows( byte[] data ) {
            var (table, rows, rowBytes) = Find( data );
            for( var i = 0; i < rows; i++ ) {
                var legacy = rows == 16;
                var value = legacy ? BitConverter.ToUInt16( data, ( int )table + rows * rowBytes + i * 2 ) : BitConverter.ToUInt32( data, ( int )table + rows * rowBytes + i * 4 );
                var (template, channel) = legacy ? (( int )( value >> 5 ), 0) : (( int )( value >> 16 & 0x7FF ), ( int )( value >> 27 & 3 ));
                if( template > 0 ) yield return (( int )table + i * rowBytes, legacy, channel, template, ( value & 1 ) != 0);
            }
        }

        /// <summary>Which places' dyes a .mtrl follows: 1 the first, 2 the second, 3 both, 0 none.</summary>
        public static int Channels( byte[] data ) => Rows( data ).Where( r => r.Channel < 2 ).Aggregate( 0, ( all, r ) => all | 1 << r.Channel );

        /// <summary>The .mtrl with its rows' diffuse colours as the chosen dyes make them; the same bytes when none applies.</summary>
        public static byte[] Apply( byte[] data ) => Any ? Apply( data, Of ) : data;

        public static byte[] Apply( byte[] data, Func<int, MtrlStain> dyes ) {
            byte[] made = null;
            foreach( var row in Rows( data ) ) {
                if( !row.Diffuse || Colours( row.Legacy, row.Template, dyes( row.Channel ) ) is not { } dyed ) continue;
                made ??= [.. data];
                var c = dyed.Diffuse;
                foreach( var (value, i) in new[] { c.X, c.Y, c.Z }.Select( ( v, i ) => (v, i) ) ) BitConverter.GetBytes( ( Half )value ).CopyTo( made, row.At + i * 2 );
            }
            return made ?? data;
        }

        // ===== Choosing =====

        private static string Words = "";

        /// <summary>One combo for each of these places, as wide as given; side by side when there is room for that.</summary>
        public static void Combos( int channels, float width, bool beside ) {
            var both = channels == 3;
            var gap = ImGui.GetStyle().ItemInnerSpacing.X;
            var one = both && beside ? ( width - gap ) / 2 : width;
            for( var channel = 0; channel < 2; channel++ ) {
                if( ( channels & 1 << channel ) == 0 ) continue;
                if( both && beside && channel == 1 ) ImGui.SameLine( 0, gap );
                Combo( channel, one );
            }
        }

        private static void Combo( int channel, float width ) {
            var stain = Chosen[channel];
            ImGui.PushID( $"dye{channel}" );
            Swatch( stain );
            ImGui.SameLine( 0, ImGui.GetStyle().ItemInnerSpacing.X );
            ImGui.SetNextItemWidth( width - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X );
            if( ImGui.BeginCombo( "##dye", stain?.Name ?? Gui.T( $"染色 {channel + 1}¦Dye {channel + 1}" ), ImGuiComboFlags.HeightLarge ) ) {
                if( ImGui.IsWindowAppearing() ) { Words = ""; ImGui.SetKeyboardFocusHere(); }
                ImGui.SetNextItemWidth( MathF.Max( ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight() * 9 ) );
                ImGui.InputTextWithHint( "##find", Gui.T( "搜索¦Search" ), ref Words, 40 );
                var enter = ImGui.IsItemDeactivated() && ImGui.IsKeyPressed( ImGuiKey.Enter ) && Words.Trim().Length > 0; // the first one found
                if( Words.Length == 0 && Line( null, stain == null ) ) Choose( channel, null );
                foreach( var item in Plugin.MtrlManager.Stains ) {
                    if( Words.Length > 0 && !item.Name.Contains( Words.Trim(), StringComparison.OrdinalIgnoreCase ) ) continue;
                    if( !Line( item, item == stain ) && !enter ) continue;
                    Choose( channel, item );
                    if( enter ) ImGui.CloseCurrentPopup();
                    enter = false;
                }
                ImGui.EndCombo();
            }
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( $"试染色：模型和材质球上看染色 {channel + 1} 的效果，不改文件¦Try dye {channel + 1} on the model and the material ball; no file is changed" );
            ImGui.PopID();
        }

        private static bool Line( MtrlStain stain, bool on ) {
            ImGui.PushID( ( int )( stain?.Id ?? 0 ) );
            Swatch( stain );
            ImGui.SameLine( 0, ImGui.GetStyle().ItemInnerSpacing.X );
            ImGui.AlignTextToFramePadding();
            var chosen = ImGui.Selectable( stain?.Name ?? Gui.T( "不染色¦No dye" ), on );
            if( on && ImGui.IsWindowAppearing() ) ImGui.SetScrollHereY();
            ImGui.PopID();
            return chosen;
        }

        private static void Swatch( MtrlStain stain ) {
            var side = ImGui.GetFrameHeight();
            var at = ImGui.GetCursorScreenPos();
            ImGui.Dummy( new Vector2( side ) );
            var draw = ImGui.GetWindowDrawList();
            var (low, high) = (at + new Vector2( 2 ), at + new Vector2( side - 2 ));
            if( stain != null ) draw.AddRectFilled( low, high, ImGui.GetColorU32( new Vector4( stain.Color, 1 ) ), 4 );
            else draw.AddLine( new( low.X + 3, high.Y - 3 ), new( high.X - 3, low.Y + 3 ), ImGui.GetColorU32( ImGuiCol.TextDisabled ), 1.5f );
            draw.AddRect( low, high, ImGui.GetColorU32( ImGuiCol.Border ), 4 );
        }
    }
}
