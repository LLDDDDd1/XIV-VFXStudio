using Dalamud.Interface;
using Hexa.NET.ImGui;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using VfxEditor.Localization;
using VfxEditor.Parsing;
using VfxEditor.TmbFormat;
using VfxEditor.TmbFormat.Actor;
using VfxEditor.TmbFormat.Entries;
using VfxEditor.TmbFormat.Tmfcs;
using VfxEditor.TmbFormat.Utils;
using VfxEditor.Utils;
using ImGuiHelpers = global::Dalamud.Interface.Utility.ImGuiHelpers;

namespace VfxEditor.Standalone.Editor {
    /// <summary>A timeline without tabs: its settings, actors, tracks, entries and F-curves in one list. The .pap page shows the same rows under each animation.</summary>
    public static class TmbPage {
        private static float S => ImGuiHelpers.GlobalScale;

        /// <summary>A row of a timeline that is no part of its own: its settings, or a heading.</summary>
        public sealed record Part( TmbFile File, string Name );

        /// <summary>What a page remembers for one open file.</summary>
        public sealed class State {
            private static readonly ConditionalWeakTable<object, State> All = [];
            public static State Of( object file ) => All.GetValue( file, _ => new() );

            public readonly FlatList List = new( "timeline" );
            // The window that lists the types of entries: for a new one in a track, or to change one
            public Tmtr Into;
            public TmbEntry Instead;
            public bool Open;
            public string Words = "";

            public void Ask( Tmtr into, TmbEntry instead = null ) => (Into, Instead, Open, Words) = (into, instead, true, "");
        }

        // ===== The rows =====

        public static List<FlatRow> Rows( TmbFile file ) {
            var rows = new List<FlatRow>();
            Rows( rows, file, 0, State.Of( file ) );
            return rows;
        }

        /// <param name="before">Drawn over the settings of every row.</param>
        public static void Rows( List<FlatRow> rows, TmbFile file, int depth, State state, Action before = null, Action more = null ) {
            var first = rows.Count;
            rows.Add( new() {
                Item = new Part( file, "settings" ), Depth = depth, Name = "时间轴设置¦Timeline settings", About = $"{file.HeaderTmdh.Length.Value} 帧¦{file.HeaderTmdh.Length.Value} frames",
                Draw = () => { FileSettings( file ); more?.Invoke(); },
            } );
            for( var a = 0; a < file.Actors.Count; a++ ) {
                var actor = file.Actors[a];
                rows.Add( new() {
                    Item = actor, Depth = depth, Name = $"角色对象 {a}¦Actor {a}", About = actor.Tracks.Count == 0 ? "没有轨道¦no tracks" : "", Color = Danger( actor.MaxDanger ),
                    Draw = () => ActorSettings( actor, state ),
                    Delete = () => file.ActorsDropdown.OnDelete( actor ),
                    Take = part => part is Tmtr track && track.File == file ? () => { actor.MoveTrack( track, actor.Tracks.Count ); state.List.Choose( track ); } : null,
                } );
                for( var t = 0; t < actor.Tracks.Count; t++ ) Track( rows, actor.Tracks[t], actor, t, depth + 1, state );
            }
            if( file.Tmfcs.Count > 0 ) {
                rows.Add( new() { Item = new Part( file, "curves" ), Depth = depth, Name = "F 曲线¦F-curves", Draw = () => Gui.TextWrapped( "强制位移、强制镜头等条目按这里的曲线运动。¦Entries such as forced movement and camera control move along these curves." ) } );
                for( var c = 0; c < file.Tmfcs.Count; c++ ) {
                    var curve = file.Tmfcs[c];
                    rows.Add( new() {
                        Item = curve, Depth = depth + 1, Name = $"F 曲线 {c}¦F-curve {c}", About = $"ID {curve.Id}", Kind = "F 曲线¦F-curves", Words = "TMFC",
                        Draw = () => CurveSettings( curve ),
                        Delete = () => file.TmfcDropdown.OnDelete( curve ),
                    } );
                }
            }
            var used = file.Actors.SelectMany( x => x.Tracks ).ToHashSet();
            var unused = used.Count == file.AllTracks.Count ? [] : file.AllTracks.Where( x => !used.Contains( x ) ).ToList();
            if( unused.Count > 0 ) {
                rows.Add( new() { Item = new Part( file, "unused" ), Depth = depth, Name = "没有用到的轨道¦Unused tracks", Draw = UnusedNote } );
                for( var t = 0; t < unused.Count; t++ ) Track( rows, unused[t], null, t, depth + 1, state );
            }
            if( before == null ) return;
            foreach( var row in rows.Skip( first ) ) {
                var draw = row.Draw;
                row.Draw = () => { before(); draw(); };
            }
        }

        private static void UnusedNote() => Gui.TextWrapped( "文件里遗留的轨道，不会被触发，只供研究参考。¦Leftover tracks which are never triggered, only of use for research." );

        private static void Track( List<FlatRow> rows, Tmtr track, Tmac actor, int index, int depth, State state ) {
            var file = track.File;
            var condition = track.Condition;
            rows.Add( new() {
                Item = track, Depth = depth, Name = $"轨道 {index}¦Track {index}", Kind = "轨道¦Tracks", Color = Danger( track.MaxDanger ),
                About = condition.Length > 0 ? condition : track.Entries.Count == 0 ? "空¦empty" : "", Words = condition.Length > 0 ? "Lua" : "",
                Draw = () => TrackSettings( track, actor, state ),
                Delete = actor == null ? null : () => actor.DeleteTrack( track ),
                Duplicate = actor == null ? null : () => Copy( track, actor, state ),
                List = actor?.Tracks, Index = index,
                Move = actor == null ? null : ( _, to ) => actor.MoveTrack( track, to ),
                Take = part => part switch {
                    TmbEntry entry when entry.File == file => () => { track.MoveEntry( entry, track.Entries.Count ); state.List.Choose( entry ); },
                    Tmtr other when actor != null && other.File == file => () => { actor.MoveTrack( other, index + 1 ); state.List.Choose( other ); },
                    _ => null,
                },
            } );
            for( var e = 0; e < track.Entries.Count; e++ ) {
                var (entry, at) = (track.Entries[e], e);
                var path = PathOf( entry );
                rows.Add( new() {
                    Item = entry, Depth = depth + 1, Name = NameOf( entry ), Color = Danger( entry.Danger ), Kind = KindOf( entry ),
                    About = $"第 {entry.Time.Value} 帧{( path.Length > 0 ? $" · {Short( path )}" : "" )}¦frame {entry.Time.Value}{( path.Length > 0 ? $" · {Short( path )}" : "" )}",
                    Words = $"{entry.Magic} {entry.DisplayName} {path}",
                    Draw = () => EntrySettings( entry, track, state ),
                    Delete = () => track.DeleteEntry( entry ),
                    Duplicate = () => Copy( entry, track, state ),
                    List = track.Entries, Index = at,
                    Move = ( _, to ) => track.MoveEntry( entry, to ),
                    Take = part => part is TmbEntry other && other.File == file ? () => { track.MoveEntry( other, at + 1 ); state.List.Choose( other ); } : null,
                } );
            }
        }

        private static void Copy( TmbEntry entry, Tmtr track, State state ) {
            track.DuplicateEntry( entry );
            state.List.Choose( track.Entries[^1] );
        }

        private static void Copy( Tmtr track, Tmac actor, State state ) {
            actor.ImportTrack( track.ToBytes() );
            state.List.Choose( actor.Tracks[^1] );
        }

        private static Vector4? Danger( DangerLevel level ) => TmbEntry.DoColor( level, out var color ) ? color : null;
        private static string NameOf( TmbEntry entry ) => string.IsNullOrEmpty( entry.DisplayName ) ? entry.Magic : UiText.Text( entry.DisplayName );
        private static string PathOf( TmbEntry entry ) => entry.Settings.OfType<ParsedString>().FirstOrDefault()?.Value?.TrimEnd( '\0' ) ?? "";
        private static string Short( string path ) => path[( path.LastIndexOf( '/' ) + 1 )..];

        private static string KindOf( TmbEntry entry ) => entry.Magic switch {
            C012.MAGIC or C173.MAGIC or C075.MAGIC or C107.MAGIC => "特效¦Effects",
            C063.MAGIC or C053.MAGIC or C197.MAGIC or C042.MAGIC or C143.MAGIC or C230.MAGIC => "声音¦Sounds",
            C009.MAGIC or C010.MAGIC or C013.MAGIC or C031.MAGIC => "播放动作¦Animations",
            _ => "其他条目¦Other entries",
        };

        // ===== The page =====

        public static void Draw( TmbFile file ) {
            var state = State.Of( file );
            file.DrawDanger();
            state.List.Draw( file, () => Rows( file ), Adds( file, state ) );
            Types( state );
        }

        /// <summary>What can be added to a timeline, in or after the chosen part.</summary>
        public static (string, Action)[] Adds( TmbFile file, State state ) {
            var chosen = state.List.Chosen;
            var track = chosen as Tmtr ?? file.AllTracks.Find( t => chosen is TmbEntry entry && t.Entries.Contains( entry ) );
            var actor = chosen as Tmac ?? file.Actors.Find( a => track != null && a.Tracks.Contains( track ) ) ?? file.Actors.LastOrDefault();
            track ??= actor?.Tracks.LastOrDefault();
            var adds = new List<(string, Action)>();
            if( track != null ) {
                var (at, unused) = (actor?.Tracks.IndexOf( track ) ?? -1, "没有用到的轨道¦an unused track");
                adds.Add( (at < 0 ? $"条目…（到{unused.Split( '¦' )[0]}）¦Entry… (in {unused.Split( '¦' )[1]})" : $"条目…（到轨道 {at}）¦Entry… (in track {at})", () => state.Ask( track )) );
            }
            if( actor != null ) {
                var at = file.Actors.IndexOf( actor );
                adds.Add( ($"轨道（到角色对象 {at}）¦Track (in actor {at})", () => { actor.AddTrack(); state.List.Choose( actor.Tracks[^1] ); }) );
                adds.Add( ("导入轨道…¦Import a track…", actor.ImportTrackDialog) );
            }
            adds.Add( ("角色对象¦Actor", () => { file.ActorsDropdown.OnNew(); state.List.Choose( file.Actors[^1] ); }) );
            adds.Add( ("F 曲线¦F-curve", () => { file.TmfcDropdown.OnNew(); state.List.Choose( file.Tmfcs[^1] ); }) );
            return [.. adds];
        }

        // ===== Settings =====

        /// <summary>A line of buttons, on the next line where there is no room.</summary>
        public static void Buttons( params (FontAwesomeIcon Icon, string Text, Action Do)[] buttons ) {
            Action then = null;
            var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
            for( var i = 0; i < buttons.Length; i++ ) {
                var (icon, text, act) = buttons[i];
                var label = $"{icon.ToIconString()} {Gui.T( text )}";
                if( i > 0 && ImGui.GetItemRectMax().X + 4 * S + ImGui.CalcTextSize( label ).X + ImGui.GetStyle().FramePadding.X * 2 <= right ) ImGui.SameLine( 0, 4 * S );
                if( ImGui.Button( $"{label}###button{i}" ) ) then = act;
            }
            ImGui.Dummy( new Vector2( 0, 2 * S ) );
            then?.Invoke();
        }

        private static string NameOf( ParsedBase setting ) => setting.GetType().GetField( "Name" )?.GetValue( setting ) as string ?? "";

        /// <summary>The settings, and those nobody knows the use of closed below them.</summary>
        private static void Settings( IEnumerable<ParsedBase> settings, Func<ParsedBase, bool> off = null, Action<ParsedBase> after = null ) {
            var unknown = new List<ParsedBase>();
            foreach( var setting in settings ) {
                if( NameOf( setting ).StartsWith( "Unknown", StringComparison.Ordinal ) ) { unknown.Add( setting ); continue; }
                ImGui.BeginDisabled( off?.Invoke( setting ) == true );
                setting.Draw();
                ImGui.EndDisabled();
                after?.Invoke( setting );
            }
            if( unknown.Count == 0 ) return;
            ImGui.Dummy( new Vector2( 0, 2 * S ) );
            if( Gui.CollapsingHeader( $"用途不明的值（{unknown.Count}）¦Unknown values ({unknown.Count})###unknown" ) ) foreach( var setting in unknown ) setting.Draw();
        }

        private static void FileSettings( TmbFile file ) {
            var head = file.HeaderTmdh;
            head.Length.Draw();
            file.HeaderTmpp.Draw();
            Settings( [head.Unk1, head.Unk3] );
        }

        private static void ActorSettings( Tmac actor, State state ) {
            Buttons(
                (FontAwesomeIcon.Plus, "新轨道¦New track", () => { actor.AddTrack(); state.List.Choose( actor.Tracks[^1] ); }),
                (FontAwesomeIcon.Upload, "导入轨道…¦Import a track…", actor.ImportTrackDialog) );
            Settings( [actor.Time, actor.AbilityDelay, actor.Unk2] );
            ImGui.TextDisabled( $"TMAC · ID {actor.Id}" );
        }

        private static void TrackSettings( Tmtr track, Tmac actor, State state ) {
            (FontAwesomeIcon, string, Action) add = (FontAwesomeIcon.Plus, "添加条目…¦Add an entry…", () => state.Ask( track )), save = (FontAwesomeIcon.Save, "导出…¦Export…", track.SaveDialog);
            if( actor == null ) {
                UnusedNote();
                Buttons( add, save );
            }
            else Buttons( add, (FontAwesomeIcon.Copy, "复制一份¦Duplicate", () => Copy( track, actor, state )), save, (FontAwesomeIcon.Trash, "删除¦Delete", () => actor.DeleteTrack( track )) );
            track.Time.Draw();
            track.DrawLua();
            ImGui.TextDisabled( $"TMTR · ID {track.Id}" );
        }

        private static void EntrySettings( TmbEntry entry, Tmtr track, State state ) {
            Buttons(
                (FontAwesomeIcon.Copy, "复制一份¦Duplicate", () => Copy( entry, track, state )),
                (FontAwesomeIcon.ExchangeAlt, "换成其他类型…¦Change type…", () => state.Ask( track, entry )),
                (FontAwesomeIcon.Save, "导出…¦Export…", entry.SaveDialog),
                (FontAwesomeIcon.Trash, "删除¦Delete", () => track.DeleteEntry( entry )) );
            entry.Time.Draw();
            Settings( entry.Settings, entry.Unused, setting => {
                if( setting != entry.CurveId || entry.File.Tmfcs.FindIndex( c => c.Id == entry.CurveId.Value ) is not ( >= 0 and var at ) ) return;
                Buttons( (FontAwesomeIcon.ArrowRight, $"到 F 曲线 {at}¦To F-curve {at}", () => state.List.Choose( entry.File.Tmfcs[at] )) );
            } );
            ImGui.TextDisabled( $"{entry.Magic} · ID {entry.Id}" );
        }

        private static void CurveSettings( Tmfc curve ) {
            Buttons( (FontAwesomeIcon.Trash, "删除…¦Delete…", () => curve.File.TmfcDropdown.OnDelete( curve )) );
            curve.Time.Draw();
            Gui.TextDisabled( $"条目用这个 ID 指到它：{curve.Id}¦Entries point to it by this ID: {curve.Id}" );
            for( var i = 0; i < curve.Data.Count; i++ ) {
                var data = curve.Data[i];
                ImGui.PushID( i );
                Gui.SeparatorText( $"数据 {i}（{data.Rows.Count} 个点）¦Data {i} ({data.Rows.Count} points)" );
                Points( data, "known", r => [r.Time, r.Unk2, r.Unk3] );
                ImGui.PopID();
            }
            if( curve.Data.Count == 0 ) Gui.TextDisabled( "这条曲线没有数据¦This curve has no data" );
            if( !Gui.CollapsingHeader( "用途不明的值¦Unknown values###unknown" ) ) return;
            curve.Unk1.Draw();
            curve.Unk2.Draw();
            for( var i = 0; i < curve.Data.Count; i++ ) {
                var data = curve.Data[i];
                ImGui.PushID( i );
                Gui.SeparatorText( $"数据 {i}¦Data {i}" );
                Points( data, "unknown", r => [r.Unk1, r.Unk4, r.Unk5] );
                foreach( var setting in data.Parsed ) setting.Draw();
                ImGui.PopID();
            }
        }

        /// <summary>A line for each point of a curve, a column for each value.</summary>
        private static void Points( TmfcData data, string id, Func<TmfcRow, ParsedBase[]> values ) {
            if( data.Rows.Count == 0 || !ImGui.BeginTable( id, 4, ImGuiTableFlags.RowBg ) ) return;
            ImGui.TableSetupColumn( "#", ImGuiTableColumnFlags.WidthFixed, 26 * S );
            foreach( var value in values( data.Rows[0] ) ) ImGui.TableSetupColumn( UiText.Label( NameOf( value ) ) );
            ImGui.TableHeadersRow();
            for( var i = 0; i < data.Rows.Count; i++ ) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled( $"{i}" );
                ImGui.PushID( i );
                foreach( var value in values( data.Rows[i] ) ) {
                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth( -1 );
                    using( Pages.Mute( NameOf( value ) ) ) value.Draw();
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }

        // ===== The types of entries =====

        private static readonly string[] Often = [C012.MAGIC, C063.MAGIC, C010.MAGIC, C173.MAGIC];
        private static readonly Dictionary<string, Vector4?> TypeDanger = [];

        /// <summary>The window that lists them, when it was asked for. Drawn after the list, so both a button and the menu can open it.</summary>
        public static void Types( State state ) {
            if( state.Open ) ImGui.OpenPopup( "##types" );
            var asked = state.Open;
            state.Open = false;
            var room = ImGui.GetMainViewport().WorkSize;
            var size = new Vector2( 330 * S, MathF.Min( 460 * S, room.Y * 0.7f ) );
            if( asked ) ImGui.SetNextWindowPos( Vector2.Clamp( ImGui.GetMousePos(), Vector2.Zero, ImGui.GetMainViewport().WorkPos + room - size - new Vector2( 10 * S ) ) );
            ImGui.SetNextWindowSize( size );
            if( !ImGui.BeginPopup( "##types" ) ) return;
            var (track, instead) = (state.Into, state.Instead);
            if( instead != null ) Gui.TextWrapped( "换成哪种条目？只保留时间，其他设置重新开始。¦Which type? Only the time is kept, the other settings start anew." );
            else if( Gui.Button( "从文件导入…¦Import from a file…" ) ) {
                track.ImportDialog();
                ImGui.CloseCurrentPopup();
            }
            if( asked ) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth( -1 );
            Gui.InputTextWithHint( "##find", "搜索¦Search", ref state.Words, 64 );
            if( ImGui.BeginChild( "##all" ) ) {
                var words = state.Words.Trim();
                if( words.Length == 0 ) {
                    foreach( var magic in Often ) Type( magic );
                    ImGui.Separator();
                }
                foreach( var (magic, type) in TmbUtils.ItemTypes ) {
                    if( words.Length == 0 ? !Often.Contains( magic ) : $"{magic} {type.DisplayName} {UiText.Text( type.DisplayName )}".Contains( words, StringComparison.OrdinalIgnoreCase ) ) Type( magic );
                }
            }
            ImGui.EndChild();
            ImGui.EndPopup();

            void Type( string magic ) {
                var type = TmbUtils.ItemTypes[magic];
                if( !TypeDanger.TryGetValue( magic, out var color ) ) TypeDanger[magic] = color = Danger( ( ( TmbEntry )type.Type.GetConstructor( [typeof( TmbFile )] ).Invoke( [null] ) ).Danger );
                if( color is { } marked ) ImGui.PushStyleColor( ImGuiCol.Text, marked );
                var hit = ImGui.Selectable( $"{( string.IsNullOrEmpty( type.DisplayName ) ? Gui.T( "用途不明¦Unknown" ) : UiText.Text( type.DisplayName ) )}###{magic}" );
                if( color != null ) ImGui.PopStyleColor();
                ImGui.SameLine( ImGui.GetWindowSize().X - 58 * S );
                ImGui.TextDisabled( magic );
                if( !hit ) return;
                if( instead != null ) state.List.Choose( track.ChangeType( instead, type.Type ) ?? ( object )track );
                else {
                    track.AddEntry( type.Type );
                    state.List.Choose( track.Entries[^1] );
                }
                ImGui.CloseCurrentPopup();
            }
        }
    }
}
