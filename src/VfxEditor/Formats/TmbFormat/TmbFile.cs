using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.FileManager;
using VfxEditor.Parsing;
using VfxEditor.TmbFormat.Actor;
using VfxEditor.TmbFormat.Entries;
using VfxEditor.TmbFormat.Tmfcs;
using VfxEditor.TmbFormat.Utils;
using VfxEditor.Ui.Components.SplitViews;
using VfxEditor.Utils;

// Rework based on https://github.com/AsgardXIV/XAT
namespace VfxEditor.TmbFormat {
    public class TmbFile : FileManagerFile {
        public readonly Tmdh HeaderTmdh;
        public readonly Tmpp HeaderTmpp;
        public readonly Tmal HeaderTmal;

        public readonly List<Tmfc> Tmfcs = [];
        public readonly List<Tmac> Actors = [];
        public readonly List<Tmtr> AllTracks = [];
        public readonly List<TmbEntry> AllEntries = [];

        public readonly TmbActorDropdown ActorsDropdown;
        public readonly TmfcDropdown TmfcDropdown;

        private TmbEntry DraggingEntry = null;

        private readonly List<Tmtr> UnusedTracks;
        private readonly UiSplitView<Tmtr> UnusedTrackView;

        public TmbFile( BinaryReader binaryReader, bool verify ) : this( binaryReader, null, verify ) { }

        public TmbFile( BinaryReader binaryReader, CommandManager manager, bool verify ) : base( manager ) {
            ActorsDropdown = new( this );
            TmfcDropdown = new( this );

            var startPos = binaryReader.BaseStream.Position;
            var reader = new TmbReader( binaryReader );

            reader.ReadInt32(); // TMLB
            var size = reader.ReadInt32();
            var numEntries = reader.ReadInt32(); // entry count (not including TMLB)

            HeaderTmdh = new Tmdh( this, reader );
            HeaderTmpp = new Tmpp( this, reader );
            HeaderTmal = new Tmal( this, reader );

            for( var i = 0; i < numEntries - ( HeaderTmpp.IsAssigned ? 3 : 2 ); i++ ) {
                reader.ParseItem( this, Actors, AllTracks, AllEntries, Tmfcs, ref Verified );
            }

            HeaderTmal.PickActors( reader );
            Actors.ForEach( x => x.PickTracks( reader ) );
            AllTracks.ForEach( x => x.PickEntries( reader ) );

            RefreshIds();

            if( verify ) Verified = FileUtils.Verify( binaryReader, ToBytes() );

            binaryReader.BaseStream.Position = startPos + size;

            UnusedTracks = [.. AllTracks.Where( x => !Actors.Where( a => a.Tracks.Contains( x ) ).Any() )];
            UnusedTrackView = new( "Track", UnusedTracks, false );
        }

        public override void Write( BinaryWriter writer ) {
            var startPos = writer.BaseStream.Position;
            FileUtils.WriteString( writer, "TMLB" );
            writer.Write( 0 ); // placeholder for size

            RefreshIds();

            var timelineCount = Actors.Count + Actors.Select( x => x.Tracks.Count ).Sum() + AllTracks.Select( x => x.Entries.Count ).Sum();

            var items = new List<TmbItem> { HeaderTmdh };
            if( HeaderTmpp.IsAssigned ) items.Add( HeaderTmpp );
            items.Add( HeaderTmal );
            items.AddRange( Actors );
            items.AddRange( AllTracks );
            items.AddRange( AllEntries );

            var itemLength = items.Sum( x => x.Size );
            var extraLength = items.Sum( x => x.ExtraSize );
            var timelineLength = timelineCount * sizeof( short );
            var tmbWriter = new TmbWriter( itemLength, extraLength, timelineLength );

            writer.Write( items.Count );
            foreach( var item in items ) {
                tmbWriter.StartPosition = tmbWriter.Position;
                item.Write( tmbWriter );
            }

            tmbWriter.WriteTo( writer );
            tmbWriter.Dispose();

            // Fill in size placeholder
            var endPos = writer.BaseStream.Position;
            writer.BaseStream.Position = startPos + 4;
            writer.Write( ( int )( endPos - startPos ) );
            writer.BaseStream.Position = endPos;
        }

        public override void Draw() {
            if( Standalone.Editor.Pages.New ) { Standalone.Editor.TmbPage.Draw( this ); return; } // standalone: one list with everything in it
            DrawDanger();

            using var tabBar = ImRaii.TabBar( "Tabs", ImGuiTabBarFlags.NoCloseWithMiddleMouseButton );
            if( !tabBar ) return;

            DrawParameters();

            using( var tab = ImRaii.TabItem( UiText.Label( "Actors" ) ) ) {
                if( tab ) ActorsDropdown.Draw();
            }

            using( var tab = ImRaii.TabItem( UiText.Label( "F-Curves" ) ) ) {
                if( tab ) TmfcDropdown.Draw();
            }

            DrawUnused();
        }

        public void DrawDanger() { // standalone: apart from Draw, for the page without tabs
            var maxDanger = AllEntries.Count == 0 ? DangerLevel.None : AllEntries.Select( x => x.Danger ).Max();
            if( maxDanger == DangerLevel.DontAddRemove ) DontAddRemoveWarning();
            else if( maxDanger == DangerLevel.Detectable || Tmfcs.Count > 0 ) DetectableWarning();
        }

        private void DrawParameters() {
            using var tabItem = ImRaii.TabItem( UiText.Label( "Parameters" ) );
            if( !tabItem ) return;

            HeaderTmdh.Draw();
            HeaderTmpp.Draw();
        }

        private void DrawUnused() {
            if( UnusedTracks.Count == 0 ) return;

            using var tabItem = ImRaii.TabItem( UiText.Label( "Unused" ) );
            if( !tabItem ) return;

            ImGui.TextDisabled( UiText.Text( "These are leftover tracks which are never actually triggered, and are only useful for research purposes" ) );
            ImGui.Separator();
            UnusedTrackView.Draw();
        }

        // standalone: which curve an entry names, and the number it was given for it
        private readonly Dictionary<ParsedInt, (Tmfc Curve, int Id)> CurveLinks = [];

        public void RefreshIds() {
            // standalone: entries name their F-curve by its id, which moves with every part added or removed before it
            var links = Tmfcs.Count == 0 && CurveLinks.Count == 0 ? [] : AllEntries.Select( x => x.CurveId ).Where( x => x != null ).ToList();
            foreach( var link in links ) {
                if( CurveLinks.TryGetValue( link, out var known ) && known.Id == link.Value ) continue;
                if( link.Value != 0 && Tmfcs.Find( x => x.Id == link.Value ) is { } curve ) CurveLinks[link] = (curve, link.Value);
                else CurveLinks.Remove( link );
            }

            short id = 2;
            foreach( var actor in Actors ) actor.Id = id++;
            foreach( var track in AllTracks ) track.Id = id++;
            foreach( var entry in AllEntries ) entry.Id = id++;

            foreach( var link in links ) { // standalone: 0 while its curve is deleted; undo brings both back
                if( !CurveLinks.TryGetValue( link, out var known ) ) continue;
                link.Value = Tmfcs.Contains( known.Curve ) ? known.Curve.Id : 0;
                CurveLinks[link] = (known.Curve, link.Value);
            }
        }

        public void StartDragging( TmbEntry entry ) {
            unsafe { ImGui.SetDragDropPayload( "TMB_ENTRY", null, 0 ); } // standalone: Hexa pointer overload
            DraggingEntry = entry;
        }

        public unsafe void StopDragging( Tmtr destination ) {
            if( DraggingEntry == null ) return;
            var payload = ImGui.AcceptDragDropPayload( "TMB_ENTRY" );
            if( payload.Handle == null ) return;

            var commands = new List<ICommand>();
            foreach( var track in AllTracks ) {
                track.DeleteEntry( commands, DraggingEntry ); // will add to command
            }
            destination.AddEntry( commands, DraggingEntry );
            CommandManager.Add( new CompoundCommand( commands, RefreshIds ) );

            DraggingEntry = null;
        }

        // ===============

        public static TmbFile FromPapEmbedded( string path, CommandManager manager ) {
            using BinaryReader br = new( new MemoryStream( File.ReadAllBytes( path ) ) ); // standalone: also one that is read-only
            if( br.BaseStream.Length < 12 || br.ReadInt32() != 0x424C4D54 ) throw new InvalidDataException( Standalone.Gui.T( "这不是 .tmb 时间轴文件¦This is not a .tmb timeline" ) );
            br.BaseStream.Position = 0;
            return new TmbFile( br, manager, true );
        }

        public static void DetectableWarning() {
            ImGui.PushStyleColor( ImGuiCol.Text, UiUtils.RED_COLOR );
            ImGui.TextWrapped( Standalone.Gui.T( "改动这个文件有可能被检测到¦Changes to this file are potentially detectable" ) /* standalone */ );
            ImGui.PopStyleColor();
            ImGui.SameLine();
            if( ImGui.SmallButton( UiText.Label( "Guide" ) ) ) UiUtils.OpenUrl( "https://github.com/0ceal0t/Dalamud-VFXEditor/wiki/Notes-on-TMFC" );
        }

        public static void GenericWarning() {
            ImGui.PushStyleColor( ImGuiCol.Text, UiUtils.RED_COLOR );
            ImGui.TextWrapped( UiText.Text( "Please don't do anything stupid with this" ) );
            ImGui.PopStyleColor();
        }

        public static void DontAddRemoveWarning() {
            ImGui.PushStyleColor( ImGuiCol.Text, UiUtils.RED_COLOR );
            ImGui.TextWrapped( Standalone.Gui.T( "不要在这个文件里添加或删除条目¦Don't add or remove entries in this file" ) /* standalone */ );
            ImGui.PopStyleColor();
        }
    }
}
