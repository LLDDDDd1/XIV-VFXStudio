using Dalamud.Interface;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using VfxEditor.PapFormat;
using VfxEditor.TmbFormat;

namespace VfxEditor.Standalone.Editor {
    /// <summary>An animation file without tabs: the file's settings, each animation, and under each the rows of its timeline (TmbPage).</summary>
    public static class PapPage {
        private const int Few = 6; // with more animations than this each starts closed

        public static List<FlatRow> Rows( PapFile file ) {
            var state = TmbPage.State.Of( file );
            var rows = new List<FlatRow> {
                new() { Item = file, Name = "文件设置¦File settings", About = $"{file.Animations.Count} 个动作¦{file.Animations.Count} animations", Draw = file.DrawSettings },
            };
            foreach( var item in file.Animations ) {
                rows.Add( new() {
                    Item = item, Name = item.GetName(), Kind = "动作¦Animations", StartsClosed = file.Animations.Count > Few,
                    Draw = () => Settings( item ),
                    Delete = () => PapMotionPanel.Remove( item ),
                    Duplicate = () => PapMotionPanel.Add( file, item ),
                } );
                var timeline = item.Tmb;
                if( timeline != null ) TmbPage.Rows( rows, timeline, 1, state, timeline.DrawDanger, item.DrawTmbButtons );
            }
            return rows;
        }

        private sealed class Shown { public PapAnimation Item; }
        private static readonly ConditionalWeakTable<PapFile, Shown> Last = [];

        public static void Draw( PapFile file ) {
            var state = TmbPage.State.Of( file );
            var last = Last.GetOrCreateValue( file );
            // The preview, Blender and undo go by the animation chosen in the old list, so the two follow each other
            PapMotionPanel.Choose( file );
            var picked = file.AnimationsDropdown.GetSelected();
            if( picked != null && picked != last.Item && Of( file, state.List.Chosen ) != picked ) state.List.Choose( picked );

            var chosen = Of( file, state.List.Chosen ) ?? picked;
            var adds = new List<(string, Action)>();
            if( chosen != null ) {
                if( state.List.Chosen is not PapFile && chosen.Tmb != null ) adds.AddRange( TmbPage.Adds( chosen.Tmb, state ) );
                adds.Add( ("动作：复制选中的¦Animation: copy the chosen one", () => PapMotionPanel.Add( file, chosen )) );
                adds.Add( ("动作：空白¦Animation: blank", () => PapMotionPanel.AddBlank( file, chosen, PapMotionPanel.BlankFrames )) );
            }
            state.List.Draw( file, () => Rows( file ), [.. adds] );
            TmbPage.Types( state );

            var now = file.AnimationsDropdown.GetSelected();
            if( now == picked && Of( file, state.List.Chosen ) is { } shown && shown != now ) file.AnimationsDropdown.SetSelected( now = shown );
            last.Item = now == picked || Of( file, state.List.Chosen ) == now ? now : picked; // changed while drawing (a copy made): the list goes to it next frame
        }

        /// <summary>The animation a row belongs to.</summary>
        private static PapAnimation Of( PapFile file, object item ) => item switch {
            PapAnimation animation => file.Animations.Contains( animation ) ? animation : null,
            TmbItem part => file.Animations.Find( a => a.Tmb == part.File ),
            TmbPage.Part part => file.Animations.Find( a => a.Tmb == part.File ),
            _ => null,
        };

        private static void Settings( PapAnimation item ) {
            TmbPage.Buttons(
                (FontAwesomeIcon.Copy, "复制一份¦Duplicate", () => PapMotionPanel.Add( item.File, item )),
                (FontAwesomeIcon.Trash, "删除¦Delete", () => PapMotionPanel.Remove( item )) );
            item.DrawSettings();
            Gui.SeparatorText( "动作¦Motion" );
            if( item.File.Havok.Length <= 8 ) Gui.TextDisabled( "没有 Havok 动作数据¦No Havok data" );
            else PapMotionPanel.Draw( item );
            Gui.SeparatorText( "时间轴¦Timeline" );
            item.DrawTmbButtons();
        }
    }
}
