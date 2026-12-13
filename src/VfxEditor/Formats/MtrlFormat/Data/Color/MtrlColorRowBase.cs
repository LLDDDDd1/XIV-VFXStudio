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

        public MtrlStain Stain { get; protected set; }
        public StmDyeData StainTemplate { get; protected set; }

        public MtrlColorRowBase( MtrlFile file, MtrlTableBase table ) {
            Table = table;
            File = file;
        }

        public abstract void Read( BinaryReader reader );

        public abstract void ReadDye( BinaryReader reader );

        public abstract void Write( BinaryWriter writer );

        public abstract void WriteDye( BinaryWriter writer );

        protected abstract void DrawTabs();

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
            if( ImGui.Selectable( UiText.Label( $"#{idx}" ), selected ) ) ret = true;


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
        private void DrawLiveMaterialBall() {
            var diffuse = System.Numerics.Vector3.One;
            var specular = System.Numerics.Vector3.One;
            var emissive = System.Numerics.Vector3.Zero;
            var roughness = 0.5f;
            var metalness = 0.0f;
            var sheenRate = 0.0f;
            var sheenTint = 0.2f;
            var sheenAperture = 5.0f;

            if( this is MtrlColorRow pbr ) {
                diffuse = pbr.Diffuse.Value;
                specular = pbr.Specular.Value;
                emissive = pbr.Emissive.Value;
                roughness = System.Math.Clamp( pbr.Roughness.Value, 0.04f, 1f );
                metalness = System.Math.Clamp( pbr.Metalness.Value, 0f, 1f );
                sheenRate = System.Math.Clamp( pbr.SheenRate.Value, 0f, 2f );
                sheenTint = System.Math.Clamp( pbr.SheenTint.Value, 0f, 1f );
                sheenAperture = System.Math.Clamp( pbr.SheenAperature.Value, 0.5f, 12f );
                if( StainTemplate != null ) {
                    var f = pbr.DyeRow.Flags.Value;
                    if( f.HasFlag( Dye.DyeRowFlags.Diffuse ) ) diffuse = StainTemplate.Diffuse;
                    if( f.HasFlag( Dye.DyeRowFlags.Specular ) ) specular = StainTemplate.Specular;
                    if( f.HasFlag( Dye.DyeRowFlags.Emissive ) ) emissive = StainTemplate.Emissive;
                }
            }
            else if( this is MtrlColorRowLegacy leg ) {
                diffuse = leg.Diffuse.Value;
                specular = leg.Specular.Value * System.Math.Clamp( leg.SpecularStrength.Value, 0f, 3f );
                emissive = leg.Emissive.Value;
                roughness = System.Math.Clamp( 1f - System.MathF.Sqrt( System.Math.Clamp( leg.GlossStrength.Value / 64f, 0f, 1f ) ), 0.06f, 0.96f );
                if( StainTemplate != null ) {
                    diffuse = StainTemplate.Diffuse;
                    specular = StainTemplate.Specular;
                    emissive = StainTemplate.Emissive;
                }
            }

            ImGui.Spacing();
            ImGui.Separator();
            // Channel switcher strip
            string[] chNames = ["最终着色", "粗糙度", "金属度", "绒光", "自发光"];
            for( var i = 0; i < chNames.Length; i++ ) {
                if( i > 0 ) ImGui.SameLine( 0, 4 );
                var act = PreviewChannel == i;
                if( act ) ImGui.PushStyleColor( ImGuiCol.Button, Standalone.Gui.Accent );
                if( ImGui.SmallButton( $"{chNames[i]}##mch{i}" ) ) PreviewChannel = i;
                if( act ) ImGui.PopStyleColor();
            }
            ImGui.SameLine();
            ImGui.TextDisabled( "拖动材质球旋转光源" );

            var avail = ImGui.GetContentRegionAvail();
            var h = System.Math.Clamp( avail.Y - 4, 150f, 230f );
            var w = System.MathF.Max( 180f, avail.X );
            var pos = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton( $"##mtrlBall_{RenderId}", new( w, h ) );
            if( ImGui.IsItemActive() && ImGui.IsMouseDragging( ImGuiMouseButton.Left ) ) {
                var d = ImGui.GetIO().MouseDelta;
                PreviewLightYaw += d.X * 0.015f;
                PreviewLightPitch = System.Math.Clamp( PreviewLightPitch - d.Y * 0.015f, -1.2f, 1.2f );
            }

            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled( pos, pos + new System.Numerics.Vector2( w, h ), 0xFF161616, 6f );
            draw.AddRect( pos, pos + new System.Numerics.Vector2( w, h ), 0xFF383838, 6f );

            var radius = System.MathF.Min( w, h ) * 0.40f;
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
            draw.AddText( pos + new System.Numerics.Vector2( 10, h - 20 ), 0xFF7EB338, $"⚡ 实时预览  粗糙 {roughness:0.00} · 金属 {metalness:0.00} · 绒光 {sheenRate:0.00}" );
        }

        public void SetPreviewStain( MtrlStain stain ) {
            Stain = stain;
            StainTemplate = GetStainTemplate();
        }

        public abstract StmDyeData GetStainTemplate();

        public abstract void UpdateRender();
    }
}
