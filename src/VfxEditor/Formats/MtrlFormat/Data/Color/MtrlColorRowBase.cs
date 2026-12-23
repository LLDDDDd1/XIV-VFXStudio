using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System.IO;
using VfxEditor.Data.Command;
using VfxEditor.DirectX;
using VfxEditor.Formats.MtrlFormat.Data.Table;
using VfxEditor.Formats.MtrlFormat.Stm;
using VfxEditor.Ui.Interfaces;

namespace VfxEditor.Formats.MtrlFormat.Data.Color {
    public abstract class MtrlColorRowBase : IUiItem {
        public readonly int RenderId = RenderInstance.NewId;
        public readonly MtrlTableBase Table;
        public readonly MtrlFile File;

        // standalone: the dye chosen for the place this row follows, and what it makes of the row
        public MtrlStain Stain => Standalone.Preview.DyePreview.Of( DyeChannel );
        public StmDyeData StainTemplate => GetStainTemplate();
        /// <summary>Which of the gear's places to dye this row follows, or -1 when no dye changes it.</summary>
        public abstract int DyeChannel { get; }

        public MtrlColorRowBase( MtrlFile file, MtrlTableBase table ) {
            Table = table;
            File = file;
        }

        public abstract void Read( BinaryReader reader );

        public abstract void ReadDye( BinaryReader reader );

        public abstract void Write( BinaryWriter writer );

        public abstract void WriteDye( BinaryWriter writer );

        /// <summary>The settings in groups: name, whether it starts open on the material page, what draws it.</summary>
        protected abstract (string Name, bool Open, System.Action Draw)[] Parts { get; }

        private void DrawTabs() {
            foreach( var (name, _, draw) in Parts ) {
                using var tab = ImRaii.TabItem( UiText.Label( name ) );
                if( tab ) draw();
            }
        }

        /// <summary>standalone: everything of the row in one column, the ball on top.</summary>
        public void DrawPage( string title ) {
            using var editing = new Edited();
            DrawLiveMaterialBall( title );
            foreach( var (name, open, draw) in Parts ) {
                if( ImGui.CollapsingHeader( UiText.Label( name ), open ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None ) ) draw();
            }
            if( ImGui.CollapsingHeader( UiText.Label( "Dye" ) ) ) {
                if( Table.File.DyeTableEnabled ) DrawDye();
                else Standalone.Gui.TextDisabled( "这个材质不能染色。在“着色器”页的标志里可以打开¦This material cannot be dyed. The flags on the Shader page turn it on" );
            }
            if( editing.IsEdited ) UpdateRender();
        }

        /// <summary>The rows go in pairs that the id texture blends between, so they are called 1A, 1B, 2A…</summary>
        public static string NameOf( int idx, int count ) => count > 16 ? $"{idx / 2 + 1}{( idx % 2 == 0 ? "A" : "B" )}" : $"{idx + 1}";

        protected abstract void DrawDye();

        public void Draw() {
            using var editing = new Edited();

            using var tabBar = ImRaii.TabBar( "Tabs", ImGuiTabBarFlags.NoCloseWithMiddleMouseButton );
            if( !tabBar ) return;

            DrawTabs();

            using( var disabled = ImRaii.Disabled( !Table.File.DyeTableEnabled ) )
            using( var tab = ImRaii.TabItem( UiText.Label( "Dye" ) ) ) {
                if( tab ) DrawDye();
            }

            DrawPreview( editing.IsEdited );
        }

        protected abstract void DrawLeftItemColors();

        public bool DrawLeftItem( int idx, bool selected ) {
            var ret = false;
            using( var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing ) ) {
                DrawLeftItemColors();
            }
            if( ImGui.Selectable( Standalone.Editor.Pages.New ? NameOf( idx, Table.Count ) : UiText.Label( $"#{idx}" ), selected ) ) ret = true;


            if( StainTemplate != null ) {
                ImGui.SameLine();
                using var font = ImRaii.PushFont( UiBuilder.IconFont );
                ImGui.TextDisabled( UiText.Text( FontAwesomeIcon.PaintBrush.ToIconString() ) );
            }

            return ret;
        }

        private float PreviewLightYaw = -0.55f;
        private float PreviewLightPitch = 0.45f;
        private int PreviewChannel; // 0=Final PBR, 1=Roughness, 2=Metalness, 3=Sheen, 4=Emissive

        protected void DrawPreview( bool edited ) {
            if( Stain != null ) {
                using var child = ImRaii.Child( "Child", new( -1, ImGui.GetFrameHeight() + ImGui.GetStyle().WindowPadding.Y * 2 ), true );
                using var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemInnerSpacing );
                if( StainTemplate == null ) ImGui.TextDisabled( UiText.Text( "[NO DYE VALUE]" ) );
                else StainTemplate.Draw();
            }

            if( edited ) UpdateRender();

            DrawLiveMaterialBall();
        }

        /// <summary>
        /// Real-time shaded PBR LookDev sphere preview for both Dawntrail 7.0 (MtrlColorRow) and Legacy (MtrlColorRowLegacy) rows.
        /// Reflects Diffuse, Specular, Emissive, Roughness, Metalness, Anisotropy, Sheen and active Dye Stain live as parameters change.
        /// </summary>
        private void DrawLiveMaterialBall( string title = null ) {
            var diffuse = System.Numerics.Vector3.One;
            var specular = System.Numerics.Vector3.One;
            var emissive = System.Numerics.Vector3.Zero;
            var roughness = 0.5f;
            var metalness = 0.0f;
            var sheenRate = 0.0f;
            var sheenTint = 0.2f;
            var sheenAperture = 5.0f;

            var dyed = StainTemplate;
            if( this is MtrlColorRow pbr ) {
                diffuse = pbr.Diffuse.Value;
                specular = pbr.Specular.Value;
                emissive = pbr.Emissive.Value;
                roughness = System.Math.Clamp( pbr.Roughness.Value, 0.04f, 1f );
                metalness = System.Math.Clamp( pbr.Metalness.Value, 0f, 1f );
                sheenRate = System.Math.Clamp( pbr.SheenRate.Value, 0f, 2f );
                sheenTint = System.Math.Clamp( pbr.SheenTint.Value, 0f, 1f );
                sheenAperture = System.Math.Clamp( pbr.SheenAperature.Value, 0.5f, 12f );
                if( dyed != null ) {
                    var f = pbr.DyeRow.Flags.Value;
                    if( f.HasFlag( Dye.DyeRowFlags.Diffuse ) ) diffuse = dyed.Diffuse;
                    if( f.HasFlag( Dye.DyeRowFlags.Specular ) ) specular = dyed.Specular;
                    if( f.HasFlag( Dye.DyeRowFlags.Emissive ) ) emissive = dyed.Emissive;
                    if( f.HasFlag( Dye.DyeRowFlags.Metalness ) ) metalness = System.Math.Clamp( dyed.Metalness, 0f, 1f );
                    if( f.HasFlag( Dye.DyeRowFlags.Rougness ) ) roughness = System.Math.Clamp( dyed.Roughness, 0.04f, 1f );
                    if( f.HasFlag( Dye.DyeRowFlags.Sheen_Rate ) ) sheenRate = System.Math.Clamp( dyed.SheenRate, 0f, 2f );
                    if( f.HasFlag( Dye.DyeRowFlags.Sheen_Tint_Rate ) ) sheenTint = System.Math.Clamp( dyed.SheenTint, 0f, 1f );
                    if( f.HasFlag( Dye.DyeRowFlags.Sheen_Aperature ) ) sheenAperture = System.Math.Clamp( dyed.SheenAperture, 0.5f, 12f );
                }
            }
            else if( this is MtrlColorRowLegacy leg ) {
                diffuse = leg.Diffuse.Value;
                specular = leg.Specular.Value * System.Math.Clamp( leg.SpecularStrength.Value, 0f, 3f );
                emissive = leg.Emissive.Value;
                roughness = System.Math.Clamp( 1f - System.MathF.Sqrt( System.Math.Clamp( leg.GlossStrength.Value / 64f, 0f, 1f ) ), 0.06f, 0.96f );
                if( dyed != null ) {
                    var f = leg.DyeRow.Flags.Value;
                    if( f.HasFlag( Dye.DyeRowFlags_Legacy.Diffuse ) ) diffuse = dyed.Diffuse;
                    if( f.HasFlag( Dye.DyeRowFlags_Legacy.Specular ) ) specular = dyed.Specular;
                    if( f.HasFlag( Dye.DyeRowFlags_Legacy.Emissive ) ) emissive = dyed.Emissive;
                }
            }

            var compact = title != null; // the material page: the ball on the left, its buttons and numbers beside it
            if( !compact ) {
                ImGui.Spacing();
                ImGui.Separator();
                DrawBallChannels();
            }

            var scale = global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            var avail = ImGui.GetContentRegionAvail();
            var h = compact ? 108f * scale : System.Math.Clamp( avail.Y - 4, 150f, 230f );
            var w = compact ? h : System.MathF.Max( 180f, avail.X );
            var pos = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton( $"##mtrlBall_{RenderId}", new( w, h ) );
            if( ImGui.IsItemHovered() && !ImGui.IsItemActive() ) Standalone.Gui.SetTooltip( "拖动：转动光源¦Drag: turn the light" );
            if( ImGui.IsItemActive() && ImGui.IsMouseDragging( ImGuiMouseButton.Left ) ) {
                var d = ImGui.GetIO().MouseDelta;
                PreviewLightYaw += d.X * 0.015f;
                PreviewLightPitch = System.Math.Clamp( PreviewLightPitch - d.Y * 0.015f, -1.2f, 1.2f );
            }

            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled( pos, pos + new System.Numerics.Vector2( w, h ), 0xFF161616, 6f );
            draw.AddRect( pos, pos + new System.Numerics.Vector2( w, h ), 0xFF383838, 6f );

            var radius = System.MathF.Min( w, h ) * ( compact ? 0.44f : 0.40f );
            var center = pos + new System.Numerics.Vector2( w * 0.5f, h * 0.5f );

            // Light direction from interactive yaw/pitch
            var cp = System.MathF.Cos( PreviewLightPitch );
            var lightDir = System.Numerics.Vector3.Normalize( new( System.MathF.Sin( PreviewLightYaw ) * cp, System.MathF.Sin( PreviewLightPitch ), System.MathF.Cos( PreviewLightYaw ) * cp ) );
            var viewDir = new System.Numerics.Vector3( 0, 0, 1 );
            var halfVec = System.Numerics.Vector3.Normalize( lightDir + viewDir );

            // Render smooth real-time shaded LookDev sphere using concentric latitude/longitude quads
            const int rings = 14;
            const int segs = 28;
            var specExp = System.MathF.Pow( 2f, ( 1f - roughness ) * 8f + 1.5f );
            var f0 = System.Numerics.Vector3.Lerp( new System.Numerics.Vector3( 0.04f ) * specular, diffuse, metalness );

            for( var r = 0; r < rings; r++ ) {
                var r0 = ( float )r / rings;
                var r1 = ( float )( r + 1 ) / rings;
                var rm = ( r0 + r1 ) * 0.5f;
                for( var s = 0; s < segs; s++ ) {
                    var a0 = s * ( System.MathF.PI * 2f / segs );
                    var a1 = ( s + 1 ) * ( System.MathF.PI * 2f / segs );
                    var am = ( a0 + a1 ) * 0.5f;

                    var nx = rm * System.MathF.Cos( am );
                    var ny = -rm * System.MathF.Sin( am );
                    var nz = System.MathF.Sqrt( System.MathF.Max( 0.001f, 1f - nx * nx - ny * ny ) );
                    var n = new System.Numerics.Vector3( nx, ny, nz );

                    System.Numerics.Vector3 col;
                    if( PreviewChannel == 1 ) col = new( roughness );
                    else if( PreviewChannel == 2 ) col = new( metalness );
                    else if( PreviewChannel == 3 ) {
                        var rim = System.MathF.Pow( 1f - nz, System.Math.Clamp( sheenAperture * 0.6f, 0.5f, 6f ) ) * sheenRate;
                        col = System.Numerics.Vector3.Lerp( System.Numerics.Vector3.One, diffuse, sheenTint ) * rim;
                    }
                    else if( PreviewChannel == 4 ) col = emissive;
                    else {
                        var ndl = System.MathF.Max( 0f, System.Numerics.Vector3.Dot( n, lightDir ) );
                        var ndh = System.MathF.Max( 0f, System.Numerics.Vector3.Dot( n, halfVec ) );
                        var fresnel = System.MathF.Pow( 1f - nz, 5f );
                        var diffTerm = diffuse * ( 1f - metalness ) * ( 0.18f + 0.82f * ndl );
                        var specTerm = ( f0 + ( System.Numerics.Vector3.One - f0 ) * fresnel ) * System.MathF.Pow( ndh, specExp ) * ( 0.5f + ( 1f - roughness ) * 1.4f );
                        var rimSheen = System.Numerics.Vector3.Lerp( System.Numerics.Vector3.One, diffuse, sheenTint ) * System.MathF.Pow( 1f - nz, System.Math.Clamp( sheenAperture * 0.55f, 0.5f, 6f ) ) * sheenRate * 0.65f;
                        var skyBounce = new System.Numerics.Vector3( 0.08f, 0.11f, 0.16f ) * ( 0.5f + 0.5f * ny ) * ( 0.3f + 0.7f * metalness );
                        col = diffTerm + specTerm + rimSheen + skyBounce + emissive;
                    }

                    // Tone-map & gamma
                    col = new(
                        System.MathF.Pow( System.Math.Clamp( col.X / ( 1f + col.X * 0.35f ), 0f, 1f ), 1f / 2.2f ),
                        System.MathF.Pow( System.Math.Clamp( col.Y / ( 1f + col.Y * 0.35f ), 0f, 1f ), 1f / 2.2f ),
                        System.MathF.Pow( System.Math.Clamp( col.Z / ( 1f + col.Z * 0.35f ), 0f, 1f ), 1f / 2.2f )
                    );
                    var u32 = ImGui.ColorConvertFloat4ToU32( new( col, 1f ) );

                    var p0 = center + new System.Numerics.Vector2( System.MathF.Cos( a0 ) * r0, System.MathF.Sin( a0 ) * r0 ) * radius;
                    var p1 = center + new System.Numerics.Vector2( System.MathF.Cos( a1 ) * r0, System.MathF.Sin( a1 ) * r0 ) * radius;
                    var p2 = center + new System.Numerics.Vector2( System.MathF.Cos( a1 ) * r1, System.MathF.Sin( a1 ) * r1 ) * radius;
                    var p3 = center + new System.Numerics.Vector2( System.MathF.Cos( a0 ) * r1, System.MathF.Sin( a0 ) * r1 ) * radius;
                    draw.AddQuadFilled( p0, p1, p2, p3, u32 );
                }
            }
            draw.AddCircle( center, radius, 0x60FFFFFF, 48, 1.2f );
            var numbers = Standalone.Gui.T( $"粗糙 {roughness:0.00} · 金属 {metalness:0.00} · 绒光 {sheenRate:0.00}¦Rough {roughness:0.00} · Metal {metalness:0.00} · Sheen {sheenRate:0.00}" );
            if( !compact ) {
                draw.AddText( pos + new System.Numerics.Vector2( 10, h - ImGui.GetTextLineHeight() - 5 ), ImGui.GetColorU32( ImGuiCol.TextDisabled ), numbers );
                return;
            }
            ImGui.SameLine( 0, 12 * scale );
            ImGui.BeginGroup();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted( title );
            DrawBallChannels();
            ImGui.TextDisabled( numbers );
            if( dyed != null ) ImGui.TextDisabled( Standalone.Gui.T( $"染色 {DyeChannel + 1}：{Stain.Name}¦Dye {DyeChannel + 1}: {Stain.Name}" ) );
            else if( Standalone.Preview.DyePreview.Any && DyeChannel < 0 ) ImGui.TextDisabled( Standalone.Gui.T( "这一行不随染色变化¦No dye changes this row" ) );
            ImGui.EndGroup();
        }

        private void DrawBallChannels() {
            string[] names = ["最终着色¦Final", "粗糙度¦Roughness", "金属度¦Metalness", "绒光¦Sheen", "自发光¦Emissive"];
            var end = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            for( var i = 0; i < names.Length; i++ ) {
                var words = Standalone.Gui.T( names[i] );
                if( i > 0 && ImGui.GetItemRectMax().X + 4 + ImGui.CalcTextSize( words ).X + ImGui.GetStyle().FramePadding.X * 2 <= end ) ImGui.SameLine( 0, 4 );
                var on = PreviewChannel == i;
                if( on ) ImGui.PushStyleColor( ImGuiCol.Button, Standalone.Gui.Accent );
                if( ImGui.SmallButton( $"{words}##mch{i}" ) ) PreviewChannel = i;
                if( on ) ImGui.PopStyleColor();
            }
        }

        public abstract StmDyeData GetStainTemplate();

        public abstract void UpdateRender();
    }
}
