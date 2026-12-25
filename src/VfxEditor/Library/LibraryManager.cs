using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.Library.Components;
using VfxEditor.Library.Node;
using VfxEditor.Library.Texture;
using VfxEditor.Ui;
using VfxEditor.Utils;

namespace VfxEditor.Library {
    public class LibraryManager : DalamudWindow {
        public readonly NodeRoot NodeRoot;
        public readonly TextureRoot TextureRoot;
        private readonly string RootPath;

        private string SearchInput = string.Empty;
        private LibraryGeneric DraggingItem = null;
        private LibraryRoot LastDrawnRoot;

        private string ComboSearchInput = string.Empty;

        public LibraryManager() : base( "Library", false, new( 500, 750 ), Plugin.WindowSystem ) {
            NodeRoot = new( Plugin.Configuration.VFXNodeLibraryItems );
            TextureRoot = new( Plugin.Configuration.VfxTextureLibraryItems );
            RootPath = Plugin.Configuration.WriteLocation;

            if( !Plugin.Configuration.VfxTextureDefaultLoaded ) {
                ImportTextures( Path.Combine( Plugin.RootLocation, "Files", "useful_textures.txt" ) );
                Plugin.Configuration.VfxTextureDefaultLoaded = true;
                Save();
            }
        }

        public override void DrawBody() {
            using var _ = ImRaii.PushId( "Library" );

            using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                if( ImGui.Button( UiText.Label( FontAwesomeIcon.FolderPlus.ToIconString() ) ) ) {
                    LastDrawnRoot.Add( new LibraryFolder( NodeRoot, "New Folder", UiUtils.RandomString( 12 ), [] ) );
                    Save();
                }
            }

            ImGui.SameLine();
            ImGui.InputTextWithHint( UiText.Label( "##Search" ), "Search", ref SearchInput, 255 );

            // Info circle

            using( var font = ImRaii.PushFont( UiBuilder.IconFont ) ) {
                ImGui.SameLine();
                ImGui.TextDisabled( UiText.Text( FontAwesomeIcon.InfoCircle.ToIconString() ) );
            }
            UiUtils.Tooltip( "Import and edit items by right-clicking them" );

            ImGui.SetCursorPosY( ImGui.GetCursorPosY() + 2 );

            using var tabBar = ImRaii.TabBar( "TabBar" );
            if( !tabBar ) return;

            NodeRoot.Draw( this, SearchInput, ref LastDrawnRoot );
            TextureRoot.Draw( this, SearchInput, ref LastDrawnRoot );
        }

        public void Save() {
            NodeRoot.Save();
            TextureRoot.Save();
            Plugin.Configuration.Save();
        }

        public void StartDragging( LibraryGeneric item ) {
            unsafe { ImGui.SetDragDropPayload( "NODE_LIBRARY", null, 0 ); } // standalone: Hexa pointer overload
            DraggingItem = item;
        }

        public unsafe bool StopDragging( LibraryGeneric destination, bool overridePosition = false ) {
            if( DraggingItem == null ) return false;
            var payload = ImGui.AcceptDragDropPayload( "NODE_LIBRARY" );
            if( payload.Handle == null ) return false;

            // Move them here
            if( DraggingItem != destination ) {
                if( DraggingItem is LibraryFolder folderCheck && folderCheck.Contains( destination ) ) {
                    Dalamud.Log( "Tried to put folder into itself" );
                }
                else {
                    if( destination is LibraryFolder folder && !overridePosition ) { // Just add it at the end
                        DraggingItem.Parent?.Remove( DraggingItem );
                        folder.Add( DraggingItem );
                    }
                    else {
                        var idx = destination.Parent.Children.IndexOf( destination );
                        DraggingItem.Parent?.Remove( DraggingItem );
                        DraggingItem.Parent = destination.Parent;
                        destination.Parent.Children.Insert( idx, DraggingItem );
                    }
                    Save();
                }
            }

            DraggingItem = null;
            return true;
        }

        // ========= NODES ===============

        public unsafe void AddNode( string name, string id, string description, string path ) {
            NodeRoot.Add( new NodeLeaf( NodeRoot, name, id, path, description, *ImGui.GetStyleColorVec4( ImGuiCol.Header ) ) );
            Save();
        }

        public string GetNodePath( string id ) => Path.Combine( RootPath, $"VFX_NodeLibrary_{id}.vfxedit2" );

        // ======== TEXTURES ==============

        public void DrawTextureCombo( string currentPath, Action<TextureLeaf> perTexture ) {
            using var combo = ImRaii.Combo( UiText.Label( "##Library" ), UiText.Text( string.Empty ), ImGuiComboFlags.NoPreview | ImGuiComboFlags.PopupAlignLeft | ImGuiComboFlags.HeightLargest );
            if( !combo ) return;

            var resetScroll = ImGui.InputTextWithHint( UiText.Label( "##Search" ), "Search", ref ComboSearchInput, 255 );

            using( var style = ImRaii.PushStyle( ImGuiStyleVar.ItemSpacing, new Vector2( 4, 4 ) ) ) {
                ImGui.SameLine();
                using var font = ImRaii.PushFont( UiBuilder.IconFont );
                if( ImGui.Button( UiText.Label( FontAwesomeIcon.Save.ToIconString() ) ) ) {
                    TextureRoot.AddTexture( currentPath, currentPath );
                    Save();
                }
            }

            using var child = ImRaii.Child( "Child", new Vector2( ImGui.GetWindowContentRegionMax().X - ImGui.GetWindowContentRegionMin().X, 300 ), true );

            if( resetScroll ) ImGui.SetScrollHereY();

            IterateTextures( TextureRoot, texture => {
                if( string.IsNullOrEmpty( ComboSearchInput ) || texture.Matches( ComboSearchInput ) ) perTexture( texture );
            } );
        }

        private static void IterateTextures( LibraryFolder folder, Action<TextureLeaf> perTexture ) {
            foreach( var child in folder.Children ) {
                if( child is LibraryFolder f ) {
                    IterateTextures( f, perTexture );
                }
                else if( child is TextureLeaf texture ) {
                    perTexture( texture );
                }
            }
        }

        public void ImportTextures( string localPath ) {
            // standalone: a path and a name on each line; all of it is read before any is added
            var lines = File.ReadAllLines( localPath ).Where( l => l.Trim().Length > 0 ).Select( l => l.Trim().Split( ' ', 2 ) ).ToList();
            if( lines.Count == 0 || lines.Exists( p => !p[0].Contains( '/' ) || !p[0].EndsWith( "tex", StringComparison.OrdinalIgnoreCase ) ) )
                throw new InvalidDataException( Standalone.Gui.T( "这不是贴图列表：每行应是贴图的游戏路径和名字¦This is not a list of textures: each line has a game path and a name" ) );
            foreach( var parts in lines ) TextureRoot.AddTexture( parts.Length > 1 ? parts[1] : Path.GetFileNameWithoutExtension( parts[0] ), parts[0] );
            Save();
        }

        public void ExportTextures( string localPath ) {
            var lines = new List<string>();
            IterateTextures( TextureRoot, texture => {
                lines.Add( $"{texture.GetPath()} {texture.GetName()}" );
            } );
            File.WriteAllLines( localPath, lines );
        }
    }
}
