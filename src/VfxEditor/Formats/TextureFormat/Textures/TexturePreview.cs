using System;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;
using System.Numerics;
using VfxEditor.Utils;

namespace VfxEditor.Formats.TextureFormat.Textures {
    public class TexturePreview : TextureDrawable {
        public readonly ushort Height;
        public readonly ushort Width;
        public readonly ushort MipLevels;
        public readonly ushort Depth;
        public readonly TextureFormat Format;
        public readonly IDalamudTextureWrap Wrap;

        /// <summary>standalone: where the picture is seen, MaskSize × MaskSize (the most opaque pixel of each cell), for outlining it.</summary>
        public readonly byte[] AlphaMask;
        public const int MaskSize = 64;

        private static byte[] MaskOf( byte[] rgba, int width, int height ) {
            if( rgba == null || width <= 0 || height <= 0 || rgba.Length < width * height * 4 ) return null;
            var mask = new byte[MaskSize * MaskSize];
            var stepX = Math.Max( 1, width / ( MaskSize * 4 ) );
            var stepY = Math.Max( 1, height / ( MaskSize * 4 ) );
            for( var y = 0; y < height; y += stepY ) {
                var row = y * MaskSize / height * MaskSize;
                for( var x = 0; x < width; x += stepX ) {
                    var a = rgba[( y * width + x ) * 4 + 3];
                    ref var cell = ref mask[row + x * MaskSize / width];
                    if( a > cell ) cell = a;
                }
            }
            return mask;
        }

        public readonly bool Penumbra;

        public TexturePreview( TextureDataFile file, bool penumbra, string gamePath ) : base( gamePath ) {
            Format = file.Header.Format;
            MipLevels = file.Header.MipLevelsCount;
            Width = file.Header.Width;
            Height = file.Header.Height;
            Depth = file.Header.Depth;
            Wrap = Dalamud.TextureProvider.CreateFromRaw( RawImageSpecification.Rgba32( file.Header.Width, file.Header.Height ), file.ImageData );
            AlphaMask = MaskOf( file.ImageData, Width, Height ); // standalone
            Penumbra = penumbra;

            if( Wrap != null ) Plugin.TextureManager.Wraps.Add( Wrap );
        }

        public override void DrawFullImage() {
            if( Wrap == null ) return;
            ImGui.Image( Wrap.Handle, new Vector2( Width, Height ) );
        }

        public override void DrawImage() {
            if( Wrap == null ) return;
            var maxWidth = ImGui.GetContentRegionAvail().X;
            if( Width > maxWidth ) {
                ImGui.Image( Wrap.Handle, new Vector2( maxWidth, ( ( float )Height / Width ) * maxWidth ) );
                return;
            }
            ImGui.Image( Wrap.Handle, new Vector2( Width, Height ) );
        }

        public override void DrawImage( uint u, uint v, uint w, uint h ) {
            if( Wrap == null ) return;
            var size = new Vector2( Width, Height );
            var uv0 = new Vector2( u, v ) / size;
            var uv1 = uv0 + new Vector2( w, h ) / size;
            var shown = new Vector2( w, h );
            if( Standalone.Editor.Pages.New && w > ImGui.GetContentRegionAvail().X ) shown *= MathF.Max( 1, ImGui.GetContentRegionAvail().X ) / w; // standalone: not wider than the page
            ImGui.Image( Wrap.Handle, shown, uv0, uv1 );
        }

        public override void DrawImage( float height ) {
            if( Wrap == null ) return;
            if( Height < height ) {
                DrawImage();
                return;
            }

            ImGui.Image( Wrap.Handle, new Vector2( ( ( float )Width / Height ) * height, height ) );
        }

        public void DrawParams() {
            using var color = ImRaii.PushColor( ImGuiCol.Text, ImGui.GetStyle().Colors[( int )ImGuiCol.TextDisabled] );
            ImGui.TextWrapped( UiText.Text( $"{Format} / {MipLevels} MIPs / {Depth} Layers / {Width}x{Height}" ) );
        }

        protected override void DrawControls() {
            DrawParams();

            if( Penumbra ) {
                ImGui.SameLine();
                using var color = ImRaii.PushColor( ImGuiCol.Text, UiUtils.DALAMUD_ORANGE );
                ImGui.Text( UiText.Text( "[Penumbra]" ) );
            }

            DrawExportReplaceButtons();
        }

        protected override void OnReplace( string importPath ) => Plugin.TextureManager.ReplaceTexture( importPath, GamePath );

        protected override TextureDataFile GetRawData() => Dalamud.DataManager.GetFile<TextureDataFile>( GamePath );

        protected override TexturePreview GetPreview() => this;
    }
}