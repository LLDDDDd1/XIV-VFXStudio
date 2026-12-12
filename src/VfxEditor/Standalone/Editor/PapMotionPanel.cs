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

        /// <summary>Sends the chosen animation to Blender through the live link.</summary>
        public static Action SendToBlender;

        /// <summary>At the top of the skeleton editor: the skeleton to Blender, as the animation editor has it.</summary>
        public static void SkeletonButton() {
            if( SendToBlender == null ) return;
            if( Gui.Button( "发送到 Blender¦Send to Blender" ) ) SendToBlender();
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把这个骨骼发到 Blender（需要 FFXIV VFX 插件）；在 Blender 里移动、添加骨骼后点“发送回编辑器”就会替换这里（Ctrl+B）¦Sends this skeleton to Blender (with the FFXIV VFX add-on); Send back there replaces it here (Ctrl+B)" );
        }

        /// <summary>Above a model: send it to Blender, with what can and cannot come back.</summary>
        public static void ModelButton() {
            if( SendToBlender == null ) return;
            ImGui.PushStyleColor( ImGuiCol.Button, new System.Numerics.Vector4( 0.91f, 0.48f, 0.13f, 1 ) );
            ImGui.PushStyleColor( ImGuiCol.ButtonHovered, new System.Numerics.Vector4( 1f, 0.58f, 0.22f, 1 ) );
            ImGui.PushStyleColor( ImGuiCol.Text, new System.Numerics.Vector4( 1, 1, 1, 1 ) );
            if( Gui.Button( "发送到 Blender 编辑形状¦Edit the shape in Blender" ) ) SendToBlender();
            ImGui.PopStyleColor( 3 );
            if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把模型发到 Blender（需要 FFXIV VFX 插件 1.3+，人物模型带骨架）。在那里移动、雕刻顶点或改 UV，点“发送回编辑器”就写回这里（Ctrl+B）。新增或删除的顶点不会写回。¦Sends the model to Blender (FFXIV VFX add-on 1.3+, with the skeleton for characters). Move or sculpt vertices or change UVs, then Send back writes them here (Ctrl+B). Added or deleted vertices do not come back." );
            ImGui.SameLine();
            Gui.TextDisabled( "改完在模组库里写回模组¦Then write it into a mod from the mod browser" );
        }

        /// <summary>Plays an animation in the editor's preview.</summary>
        public static Action<byte[], int, string> Preview;

        private static string Race( PapFile file ) => Standalone.Preview.Creature.CodeOf( ( int )file.ModelType.Value, file.ModelId.Value );

        /// <summary>Plays a whole skill (its timeline) in the preview: the animation with every effect.</summary>
        public static Action<string> PlaySkill;

        /// <summary>The animation to show the next time a .pap is drawn (asked for by name from elsewhere).</summary>
        public static string Want;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PapFile, object> Chosen = [];

        /// <summary>
        /// Before the animation list is drawn: shows the animation the file was opened for. A skill's animations often sit in a
        /// shared .pap (resident/action.pap) with hundreds of others; the first of them is rarely the one.
        /// </summary>
        public static void Choose( PapFile file ) {
            if( Want == null && Chosen.TryGetValue( file, out _ ) ) return;
            var names = new List<string>();
            if( Want != null ) names.Add( Want );
            else if( Opened( file ) is { Length: > 0 } skill ) {
                if( !SkillIndex.Ready ) { SkillIndex.Start(); return; } // asked again next frame
                names.AddRange( SkillCatalog.Search( skill ).Where( s => s.Name == skill ).SelectMany( s => SkillIndex.ClipsOf( s.Timeline ) ) );
            }
            var match = names.Select( n => file.Animations.FirstOrDefault( a => a.GetName().Equals( n, StringComparison.OrdinalIgnoreCase ) ) ).FirstOrDefault( a => a != null );
            match ??= file.AnimationsDropdown.GetSelected() == null ? file.Animations.FirstOrDefault() : null; // not an empty page
            if( match != null ) file.AnimationsDropdown.SetSelected( match );
            Chosen.AddOrUpdate( file, true );
            Want = null; // asked of the file opened for it, once
        }

        /// <summary>Whether the animations tab should open by itself: the file was opened for one of them.</summary>
        public static bool Front( PapFile file ) => !Chosen.TryGetValue( file, out _ ) && ( Want != null || Opened( file ) != null );

        /// <summary>The skill a .pap was picked for in the action list ("[ACTION] Name (Race)"), or null.</summary>
        private static string Opened( PapFile file ) {
            foreach( var manager in Plugin.PapManager?.Managers ?? [] ) foreach( var doc in manager.Documents ) {
                if( doc.File != file ) continue;
                var shown = doc.SourceDisplay;
                if( !shown.StartsWith( "[ACTION]" ) ) return null;
                shown = shown["[ACTION]".Length..].Trim();
                var race = shown.LastIndexOf( " (" );
                return race > 0 ? shown[..race] : shown;
            }
            return null;
        }

        public static void Draw( PapAnimation item ) {
            var file = item.File;
            var index = file.Animations.IndexOf( item );
            if( index < 0 || file.Havok.Length < 16 ) return;
            Gui.TextWrapped( "动作本身在 Blender 里改：导出、修改、再导入。¦Edit the movement in Blender: export, change, import." );
            if( Preview != null ) {
                if( Gui.Button( "重新预览¦Preview again" ) ) Try( () => Preview( file.ToBytes(), index, item.GetName() ), item.GetName() );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "选中的动作会自动在预览里播放；这里从头再放一次（只放这个动作和它自带的特效）¦The chosen animation plays in the preview by itself; this starts it again (just this animation and its own effects)" );
                ImGui.SameLine();
            }
            if( SendToBlender != null ) {
                if( Gui.Button( "发送到 Blender¦Send to Blender" ) ) SendToBlender();
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把这个动作连同角色发到 Blender（需要打开 Blender 并装好 FFXIV VFX 插件）；在 Blender 里改完点“发送回编辑器”就会替换这里（Ctrl+B）¦Sends this animation with its character to Blender (with the FFXIV VFX add-on); Send back there replaces it here (Ctrl+B)" );
                ImGui.SameLine();
            }
            // The skills that start this animation: the whole of one, every effect included
            if( PlaySkill != null ) {
                var skills = SkillIndex.ForClip( item.GetName() );
                if( !SkillIndex.Ready ) {
                    Gui.TextDisabled( "（正在查找用到它的技能）¦(finding the skills that use it)" );
                    ImGui.SameLine();
                }
                else if( skills.Count > 0 ) {
                    ImGui.SetNextItemWidth( 220 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale );
                    if( Gui.BeginCombo( "##skills", skills.Count == 1 ? $"播放技能 {skills[0].Name}¦Play {skills[0].Name}" : $"播放技能（{skills.Count}）¦Play a skill ({skills.Count})" ) ) {
                        foreach( var skill in skills.Take( 60 ) )
                            if( Gui.Selectable( $"{skill.Name}  {skill.Job}{( skill.Pvp ? " PvP" : "" )}##{skill.Id}" ) ) Try( () => PlaySkill( skill.Timeline ), skill.Name );
                        ImGui.EndCombo();
                    }
                    if( ImGui.IsItemHovered() ) Gui.SetTooltip( "整段技能：这个动作加全部特效；这里改过的动作也用上¦The whole skill: this animation and every effect, with the edits made here" );
                    ImGui.SameLine();
                }
            }
            // The pose window's changes, written into this animation
            if( Bake is { } want && want.Clip == item.GetName() ) {
                Bake = null;
                Try( () => Edit( file, pap => { Report( Standalone.Preview.PoseLayer.Bake( pap, index, Race( file ), want.Start, want.From, want.Speed ) ); return index; } ), "已写入姿势¦Pose written" );
            }
            if( Standalone.Preview.PoseLayer.Any ) {
                if( Gui.Button( "写入姿势窗口里的改动¦Write the pose window's changes" ) )
                    Try( () => Edit( file, pap => { Report( Standalone.Preview.PoseLayer.Bake( pap, index, Race( file ), BakeStart ) ); return index; } ), "已写入姿势¦Pose written" );
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( "把摆的姿势烘焙进这个动作的每一帧；只能改这个动作本来就动到的骨骼¦Bakes the posing into every frame of this animation; only bones it already moves can change" );
                ImGui.SameLine();
                ImGui.SetNextItemWidth( 90 * global::Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale );
                ImGui.DragFloat( Gui.Label( "姿势第几帧对齐动作开头¦Pose frame at the start" ), ref BakeStart, 0.2f, 0, 9999, "%.0f" );
                if( BakeNote.Length > 0 ) Gui.TextDisabled( BakeNote );
            }
            if( Gui.Button( "导出 glTF…¦Export glTF…" ) )
                FileBrowserManager.SaveFileDialog( "Select a Save Location", ".glb", item.GetName(), "glb", ( ok, path ) => {
                    if( ok ) Try( () => MotionGltf.Export( path, Race( file ), new PapEdit( file.ToBytes() ).Clips[index] ), "已导出¦Exported" );
                } );
            ImGui.SameLine();
            if( Gui.Button( "导入 glTF…¦Import glTF…" ) )
                FileBrowserManager.OpenFileDialog( "Select a File", "glTF{.glb,.gltf}", ( ok, path ) => {
                    if( ok ) Try( () => Edit( file, pap => { MotionGltf.Import( path, "", Race( file ), pap, index ); return index; } ), "已导入¦Imported" );
                } );
            MotionLayerPanel.Draw( item, index, Race( file ), Preview );
        }

        /// <summary>A bake asked for from the pose window: done once the animation is shown.</summary>
        public static (string Clip, float Start, float From, float Speed)? Bake;
        private static float BakeStart;
        private static string BakeNote = "";

        private static void Report( (int Frames, List<string> Skipped) result ) {
            // Now in the animation itself; laid over it again it would count twice
            Standalone.Preview.PoseLayer.Enabled = false;
            Standalone.Preview.PoseLayer.Touch();
            BakeNote = Gui.T( "（姿势窗口的改动已关闭，免得叠加两次）¦(the pose window's changes are switched off so they do not count twice)" ) + " " + Gui.T( result.Skipped.Count == 0 ? $"{result.Frames} 帧已写入¦{result.Frames} frames written"
                : $"{result.Frames} 帧已写入；这个动作不带这些骨骼，没有写进去：{string.Join( ", ", result.Skipped )}¦{result.Frames} frames written; the animation has no track for: {string.Join( ", ", result.Skipped )}" );
        }

        /// <summary>Adds a copy of an animation; its movement can then be replaced.</summary>
        public static void Add( PapFile file, PapAnimation like ) {
            var from = Math.Max( 0, file.Animations.IndexOf( like ) );
            Try( () => Edit( file, pap => pap.Duplicate( from, FreeName( pap, pap.Clips[from].Name ) ) ), "已复制一个动作¦Added a copy" );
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
            if( index >= 0 ) Try( () => Edit( item.File, pap => { pap.Remove( index ); return index; } ), "已删除¦Removed" );
        }
    }
}
