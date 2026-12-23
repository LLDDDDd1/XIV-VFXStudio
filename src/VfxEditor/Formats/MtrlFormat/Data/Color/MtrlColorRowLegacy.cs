using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using System.IO;
using System.Numerics;
using VfxEditor.Formats.MtrlFormat.Data.Dye;
using VfxEditor.Formats.MtrlFormat.Data.Table;
using VfxEditor.Formats.MtrlFormat.Stm;
using VfxEditor.Parsing.HalfFloat;

namespace VfxEditor.Formats.MtrlFormat.Data.Color {
    public class MtrlColorRowLegacy : MtrlColorRowBase {
        public readonly ParsedHalf3Color Diffuse = new( "Diffuse", Vector3.One );
        public readonly ParsedHalf SpecularStrength = new( "Specular Strength", 1f );
        public readonly ParsedHalf3Color Specular = new( "Specular", Vector3.One );
        public readonly ParsedHalf GlossStrength = new( "Gloss Strength", 20f );
        public readonly ParsedHalf3Color Emissive = new( "Emissive" );
        public readonly ParsedTileMaterial TileMaterial = new( "Tile Material" );
        public readonly ParsedHalf TileRepeatX = new( "Repeat X", 16f );
        public readonly ParsedHalf2 TileSkew = new( "Skew" );
        public readonly ParsedHalf TileRepeatY = new( "Repeat Y", 16f );

        public readonly MtrlDyeRowLegacy DyeRow = new();

        public MtrlColorRowLegacy( MtrlFile file, MtrlTableBase table ) : base( file, table ) { }

        public override void Read( BinaryReader reader ) {
            Diffuse.Read( reader );
            SpecularStrength.Read( reader );
            Specular.Read( reader );
            GlossStrength.Read( reader );
            Emissive.Read( reader );
            TileMaterial.Read( reader );
            TileRepeatX.Read( reader );
            TileSkew.Read( reader );
            TileRepeatY.Read( reader );
        }

        public override void ReadDye( BinaryReader reader ) => DyeRow.Read( reader );

        public override void Write( BinaryWriter writer ) {
            Diffuse.Write( writer );
            SpecularStrength.Write( writer );
            Specular.Write( writer );
            GlossStrength.Write( writer );
            Emissive.Write( writer );
            TileMaterial.Write( writer );
            TileRepeatX.Write( writer );
            TileSkew.Write( writer );
            TileRepeatY.Write( writer );
        }

        public override void WriteDye( BinaryWriter writer ) => DyeRow.Write( writer );

        protected override void DrawDye() => DyeRow.Draw();

        protected override void DrawLeftItemColors() {
            Diffuse.DrawPreview();
            ImGui.SameLine();
            Specular.DrawPreview();
            ImGui.SameLine();
            Emissive.DrawPreview();
            ImGui.SameLine();
        }

        protected override (string Name, bool Open, System.Action Draw)[] Parts => [
            ("Color", true, () => {
                Diffuse.Draw();
                SpecularStrength.Draw();
                Specular.Draw();
                GlossStrength.Draw();
                Emissive.Draw();
            }),
            ("Tiling", false, () => {
                TileMaterial.Draw();
                TileRepeatX.Draw();
                TileRepeatY.Draw();
                TileSkew.Draw();
            }),
        ];

        // ===== PREVIEW =========

        public override int DyeChannel => Table.File.DyeTableEnabled && DyeRow.Template.Value > 0 ? 0 : -1;

        public override StmDyeData GetStainTemplate() => Standalone.Preview.DyePreview.Colours( true, DyeRow.Template.Value, Stain );

        public override void UpdateRender() {
            Plugin.DirectXManager.MaterialRenderer.SetColorRow( RenderId, File.Instance, this );
        }
    }
}
