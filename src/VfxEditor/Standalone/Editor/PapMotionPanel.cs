using Dalamud.Bindings.ImGui;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.FileBrowser;
using VfxEditor.PapFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.TmbFormat;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// The movement half of the .pap editor: to Blender and back, and adding or removing animations. Upstream does this with the
    /// game's Havok runtime; here the file's own bytes are edited. Every change is one undo step.
    /// </summary>
    public static class PapMotionPanel {
        /// <summary>What a file's animations are at one moment.</summary>
        private sealed record State( byte[] Havok, List<(PapAnimation Item, short Index, TmbFile Timeline)> Animations ) {
            public static State Of( PapFile file ) => new( file.Havok, [.. file.Animations.Select( a => (a, a.HavokIndex, a.Tmb) )] );

            public void Apply( PapFile file ) {
                file.Havok = Havok;
                file.Animations.Clear();
                foreach( var (item, index, timeline) in Animations ) {
                    (item.HavokIndex, item.Tmb) = (index, timeline);
                    file.Animations.Add( item );
                }
                file.AnimationsDropdown.ClearSelected();
                if( Selected != null ) file.AnimationsDropdown.SetSelected( Selected );
            }

            public PapAnimation Selected { get; init; }
        }

        private sealed class Change( PapFile file, State before, State after ) : ICommand {
            public void Redo() => after.Apply( file );
            public void Undo() => before.Apply( file );
        }

        /// <summary>Changes the file's bytes and takes the result back as an undoable step.</summary>
        /// <param name="edit">Returns the clip to select.</param>
        public static void Edit( PapFile file, Func<PapEdit, int> edit ) {
            var pap = new PapEdit( file.ToBytes() );
            var items = pap.Clips.Select( ( c, i ) => (c, file.Animations[i], c.TimelineData) ).ToDictionary( x => x.c, x => (x.Item2, x.TimelineData) );
            var chosen = edit( pap );
            var bytes = pap.ToBytes();
            var after = new List<(PapAnimation, short, TmbFile)>();
            var info = BitConverter.ToInt32( bytes, 14 );
            for( var i = 0; i < pap.Clips.Count; i++ ) {
                var clip = pap.Clips[i];
                TmbFile Timeline() => new( new BinaryReader( new MemoryStream( clip.TimelineData ) ), file.Command, false );
                if( items.TryGetValue( clip, out var old ) ) after.Add( (old.Item1, ( short )clip.Binding, ReferenceEquals( old.TimelineData, clip.TimelineData ) ? old.Item1.Tmb : Timeline()) );
                else after.Add( (new PapAnimation( file, new BinaryReader( new MemoryStream( bytes, info + i * 40, 40 ) ), file.HkxTempLocation ), ( short )clip.Binding, Timeline()) );
            }
            var before = State.Of( file ) with { Selected = file.AnimationsDropdown.GetSelected() };
            var change = new Change( file, before, new State( pap.HavokBytes, after ) { Selected = after[Math.Clamp( chosen, 0, after.Count - 1 )].Item1 } );
            change.Redo();
            file.Command.AddAndExecute( change );
        }

        private static void Try( Action action, string done ) {
            try {
                action();
                Dalamud.OkNotification( done );
            }
            catch( Exception e ) {
                Dalamud.Error( e, "Animation" );
                Dalamud.ErrorNotification( e.Message );
            }
        }

        /// <summary>Plays an animation in the editor's preview.</summary>
        public static Action<byte[], int, string> Preview;

        private static string Race( PapFile file ) => Standalone.Preview.Creature.CodeOf( ( int )file.ModelType.Value, file.ModelId.Value );

        public static void Draw( PapAnimation item ) {
            var file = item.File;
            var index = file.Animations.IndexOf( item );
            if( index < 0 || file.Havok.Length < 16 ) return;
            ImGui.TextWrapped( "动作本身在 Blender 里改：导出、修改、再导入。/ Edit the movement in Blender: export, change, import." );
            if( Preview != null ) {
                if( ImGui.Button( "预览 Preview" ) ) Try( () => Preview( file.ToBytes(), index, item.GetName() ), item.GetName() );
                ImGui.SameLine();
            }
            if( ImGui.Button( "导出 glTF… Export" ) )
                FileBrowserManager.SaveFileDialog( "Select a Save Location", ".glb", item.GetName(), "glb", ( ok, path ) => {
                    if( ok ) Try( () => MotionGltf.Export( path, Race( file ), new PapEdit( file.ToBytes() ).Clips[index] ), "已导出 Exported" );
                } );
            ImGui.SameLine();
            if( ImGui.Button( "导入 glTF… Import" ) )
                FileBrowserManager.OpenFileDialog( "Select a File", "glTF{.glb,.gltf}", ( ok, path ) => {
                    if( ok ) Try( () => Edit( file, pap => { MotionGltf.Import( path, "", Race( file ), pap, index ); return index; } ), "已导入 Imported" );
                } );
        }

        /// <summary>Adds a copy of an animation; its movement can then be replaced.</summary>
        public static void Add( PapFile file, PapAnimation like ) {
            var from = Math.Max( 0, file.Animations.IndexOf( like ) );
            Try( () => Edit( file, pap => pap.Duplicate( from, FreeName( pap, pap.Clips[from].Name ) ) ), "已复制一个动作 Added a copy" );
        }

        private static string FreeName( PapEdit pap, string name ) {
            for( var n = 2; ; n++ ) {
                var end = $"_{n}";
                var result = name[..Math.Min( name.Length, 31 - end.Length )] + end;
                if( pap.Clips.All( c => c.Name != result ) ) return result;
            }
        }

        public static void Remove( PapAnimation item ) {
            var index = item.File.Animations.IndexOf( item );
            if( index >= 0 ) Try( () => Edit( item.File, pap => { pap.Remove( index ); return index; } ), "已删除 Removed" );
        }
    }
}
