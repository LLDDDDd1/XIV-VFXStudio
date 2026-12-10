using System.Collections.Generic;
using VfxEditor.Parsing;

namespace VfxEditor.AvfxFormat {
    public class UiTimelineItemSequencer : ImGuiSequencer<AvfxTimelineItem> {
        public AvfxTimeline Timeline;

        public UiTimelineItemSequencer( List<AvfxTimelineItem> items, AvfxTimeline timeline ) : base( items ) {
            Timeline = timeline;
        }

        public override int GetEnd( AvfxTimelineItem item ) => item.EndTime.Value;

        public override int GetStart( AvfxTimelineItem item ) => item.StartTime.Value;

        public override void OnNew() => CommandManager.Add( new UiTimelineItemAddCommand( this ) );

        public override void OnDelete( AvfxTimelineItem item ) => CommandManager.Add( new UiTimelineItemRemoveCommand( this, item ) );

        public override bool IsEnabled( AvfxTimelineItem item ) => item.Enabled.Value == true;

        public override void Toggle( AvfxTimelineItem item ) => CommandManager.Add( new ParsedSimpleCommand<bool?>( item.Enabled.Parsed, !IsEnabled( item ) ) );

        public override void SetPos( AvfxTimelineItem item, int start, int end ) {
            item.StartTime.Value = start;
            item.EndTime.Value = end;
        }

        public override void OnDragEnd( AvfxTimelineItem item, int prevStart, int start, int prevEnd, int end ) {
            if( prevStart == start && prevEnd == end ) return;
            CommandManager.Add( new UiTimelineItemDragCommand( item, prevStart, start, prevEnd, end ) );
        }

        // standalone: the preview's time, and a colour for each bar
        protected override AvfxTimeline Clock => Timeline;
        protected override int? StopsAt( AvfxTimelineItem item ) => item.EndTime.Value >= 0 && item.EmitterSelect.Selected is { } e && e.Life.Value.IsAssigned() && e.Life.Value.Value >= 0 ? item.StartTime.Value + ( int )e.Life.Value.Value : null;
        protected override System.Numerics.Vector3? ColorOf( AvfxTimelineItem item ) {
            var particle = item.EmitterSelect.Selected?.Particles.Find( p => p.ParticleSelect.Selected != null )?.ParticleSelect.Selected;
            return particle?.Color.RGB is { } rgb && rgb.IsAssigned() && rgb.Keys.Count > 0 ? rgb.Keys[rgb.Keys.Count / 2].Color : null;
        }

        // standalone: copying with Shift+D
        protected override ICommand CopyCommand( AvfxTimelineItem item, System.Action<AvfxTimelineItem> made ) {
            var copy = item.Copy();
            made( copy );
            return Standalone.Core.EffectBatch.AddItem( Timeline, copy );
        }

        // standalone: copying between timelines
        protected override object Pack( AvfxTimelineItem item ) => (item.Timeline.File, item.ToBytes(), item.Renamed);

        protected override ICommand PasteCommand( object packed, System.Action<AvfxTimelineItem> made ) {
            var (file, data, name) = ((AvfxFile, byte[], string))packed;
            var item = AvfxTimelineItem.FromBytes( Timeline, data, file == Timeline.File );
            item.Renamed = name;
            made( item );
            return Standalone.Core.EffectBatch.AddItem( Timeline, item );
        }

        public override void OnDoubleClick( AvfxTimelineItem item ) {
            AvfxFile.SelectItem( Timeline.File.EmitterView, item.Emitter );
        }
    }
}
