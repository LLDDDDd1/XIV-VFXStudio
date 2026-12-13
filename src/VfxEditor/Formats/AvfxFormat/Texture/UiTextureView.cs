using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Data.Command;
using VfxEditor.Parsing;

namespace VfxEditor.AvfxFormat {
    public class UiTextureView : AvfxNodeSplitView<AvfxTexture> {
        private string BatchPrefix = "vfx/test";
        private string BatchName = "simple";
        private int BatchStart = 1;
        private readonly HashSet<AvfxTexture> BatchSkipped = new( ReferenceEqualityComparer.Instance );

        public UiTextureView( AvfxFile file, NodeGroup<AvfxTexture> group ) : base( file, group, "Texture", true, true, "default_texture.vfxedit2" ) { }

        public override void OnSelect( AvfxTexture item ) { }

        public override AvfxTexture Read( BinaryReader reader, int size ) {
            var item = new AvfxTexture( File );
            item.Read( reader, size );
            return item;
        }

        protected override bool IsDanger( AvfxTexture item ) => !item.FileExists();

        protected override void DrawControls() {
            base.DrawControls();
            if( Group.Items.Count > 0 ) {
                if( ImGui.SmallButton( Standalone.Gui.T( "批量改路径…¦Batch rename…" ) ) ) {
                    BatchSkipped.Clear();
                    ImGui.OpenPopup( Standalone.Gui.T( "批量修改贴图路径¦Batch rename texture paths" ) + "###BatchRenameTextures" );
                }
                if( ImGui.IsItemHovered() ) Standalone.Gui.SetTooltip( "按自定义路径前缀、名称和编号批量修改所有贴图路径（保留原图不丢失）¦Batch rename texture paths with prefix, name and index" );
            }
            DrawBatchRenamePopup();
        }

        private string MakeBatchPath( string oldPath, int number ) {
            var prefix = BatchPrefix.Trim().Replace( '\\', '/' ).Trim( '/' );
            var name = BatchName.Trim();
            var ext = Path.GetExtension( oldPath );
            if( string.IsNullOrEmpty( ext ) || ( !ext.Equals( ".atex", StringComparison.OrdinalIgnoreCase ) && !ext.Equals( ".tex", StringComparison.OrdinalIgnoreCase ) ) ) ext = ".atex";
            var fileName = string.IsNullOrEmpty( name ) ? $"{number}{ext}" : $"{name}_{number}{ext}";
            return string.IsNullOrEmpty( prefix ) ? fileName : $"{prefix}/{fileName}";
        }

        private void DrawBatchRenamePopup() {
            var scale = global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            ImGui.SetNextWindowSize( new Vector2( 540, 420 ) * scale, ImGuiCond.Appearing );
            var open = true;
            if( !ImGui.BeginPopupModal( Standalone.Gui.T( "批量修改贴图路径¦Batch rename texture paths" ) + "###BatchRenameTextures", ref open ) ) return;

            ImGui.TextDisabled( Standalone.Gui.T( "示例：前缀 vfx/test + 名称 simple → vfx/test/simple_1.atex、simple_2.atex…¦Example: prefix vfx/test + name simple → vfx/test/simple_1.atex…" ) );
            ImGui.SetNextItemWidth( -120 * scale );
            ImGui.InputText( Standalone.Gui.T( "路径前缀¦Path prefix" ) + "##bp", ref BatchPrefix, 192 );
            ImGui.SetNextItemWidth( -120 * scale );
            ImGui.InputText( Standalone.Gui.T( "名称¦Name" ) + "##bn", ref BatchName, 64 );
            ImGui.SetNextItemWidth( 120 * scale );
            if( ImGui.InputInt( Standalone.Gui.T( "起始编号¦Start index" ) + "##bs", ref BatchStart ) && BatchStart < 0 ) BatchStart = 0;

            ImGui.Separator();
            ImGui.TextDisabled( Standalone.Gui.T( "预览（勾选要修改的贴图）¦Preview (checked textures will be renamed)" ) );

            var plan = new List<(AvfxTexture Tex, string OldPath, string NewPath)>();
            var num = BatchStart;
            using( var child = ImRaii.Child( "##BatchList", new Vector2( 0, -ImGui.GetFrameHeightWithSpacing() * 1.4f ), true ) ) {
                for( var i = 0; i < Group.Items.Count; i++ ) {
                    var tex = Group.Items[i];
                    var included = !BatchSkipped.Contains( tex );
                    if( ImGui.Checkbox( $"##inc{i}", ref included ) ) {
                        if( included ) BatchSkipped.Remove( tex );
                        else BatchSkipped.Add( tex );
                    }
                    ImGui.SameLine();
                    var oldPath = tex.PathTrimmed;
                    if( included ) {
                        var nextPath = MakeBatchPath( oldPath, num++ );
                        plan.Add( (tex, oldPath, nextPath) );
                        ImGui.TextUnformatted( $"{tex.GetText()}:  {nextPath}" );
                    }
                    else {
                        ImGui.TextDisabled( $"{tex.GetText()}:  {oldPath}" );
                    }
                }
            }

            if( ImGui.Button( Standalone.Gui.T( $"应用 ({plan.Count})¦Apply ({plan.Count})" ) ) && plan.Count > 0 ) {
                var commands = new List<ICommand>();
                foreach( var (tex, oldPath, nextPath) in plan ) {
                    Plugin.TextureManager.MigratePath( oldPath, nextPath );
                    commands.Add( new ParsedSimpleCommand<string>( tex.Path.Parsed, nextPath ) );
                }
                File.Command.AddAndExecute( new CompoundCommand( commands ) );
                Standalone.Playback.Say( $"已批量修改 {plan.Count} 张贴图路径¦Renamed {plan.Count} texture paths" );
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if( ImGui.Button( Standalone.Gui.T( "取消¦Cancel" ) ) ) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }
}
