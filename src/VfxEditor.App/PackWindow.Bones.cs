using System.Numerics;
using Dalamud.Interface;
using Hexa.NET.ImGui;
using Newtonsoft.Json.Linq;
using VfxEditor.Standalone.Core;
using Place = VfxEditor.Standalone.Core.ExtraBones.Place;

namespace VfxEditor.App;

// The extra skeletons of an option's gear: what the game gives each race, what the option makes of it, and what its models need
internal sealed partial class PackWindow {
    private static readonly string[] Peoples = ["中原人族¦Midlander", "高地人族¦Highlander", "精灵族¦Elezen", "猫魅族¦Miqo'te", "鲁加族¦Roegadyn", "拉拉菲尔族¦Lalafell", "敖龙族¦Au Ra", "硌狮族¦Hrothgar", "维埃拉族¦Viera"];

    private sealed record BoneView( List<(Place Place, string Name)> Places, ExtraBones.Answer Answer, Dictionary<(string, int), string> Names );
    private Task<BoneView>? BoneReading;
    private BoneView? Bones;
    private string BonesOf = "", BonesNow = "\0";
    /// <summary>Gear looked at though the option has nothing for it yet.</summary>
    private readonly List<Place> BoneLooked = [];
    private readonly LocalFiles.Search BoneSearch = new();
    private string BoneTyped = "";
    private bool BoneAll;

    /// <summary>What an option's models need of extra skeletons, beyond its settings and those that are always on.</summary>
    private static ExtraBones.Answer BoneNeeds( IEnumerable<(string Path, string Stored, string From)> files, IEnumerable<JToken> settings ) {
        var all = files.ToList();
        var own = all.Where( f => f.Path.EndsWith( ".sklb" ) ).DistinctBy( f => f.Path ).ToDictionary( f => f.Path, f => f.Stored );
        return ExtraBones.For( all.Where( f => f.Path.EndsWith( ".mdl" ) && ModPack.Size( f.Stored ) > 0 ).Select( f => (f.Path, ModPack.Read( f.Stored ), f.From) ), settings, p => own.TryGetValue( p, out var stored ) ? ModPack.Read( stored ) : null );
    }

    private static List<(string, string, string)> BoneFiles( ModPack pack, ModPack.Option option ) => [.. option.Files.Concat( pack.Always.Files.Where( f => f.GamePath.EndsWith( ".sklb" ) ) ).Where( f => f.Stored.Length > 0 ).Select( f => (f.GamePath, f.Stored, f.From) )];

    /// <summary>What models about to go into an option need; those they replace no longer count.</summary>
    private static ExtraBones.Answer NewBones( List<(string Path, string Stored, string From)> kept, JArray settings, List<(string Path, string Stored, string From)> added ) {
        var places = added.Where( f => f.Path.EndsWith( ".mdl" ) ).Select( f => ExtraBones.Of( f.Path )?.Place ).OfType<Place>().ToHashSet();
        if( places.Count == 0 ) return new( [], [], [] );
        var now = added.Select( f => f.Path ).ToHashSet();
        return BoneNeeds( added.Concat( kept.Where( f => !now.Contains( f.Path ) && ( f.Path.EndsWith( ".sklb" ) || ExtraBones.Of( f.Path ) is { } at && places.Contains( at.Place ) ) ) ), settings );
    }

    /// <summary>After models were put into an option: the settings they need, as part of the same change. Says how many.</summary>
    private static string PutBones( ModPack.Option to, ExtraBones.Answer answer ) {
        foreach( var setting in answer.Settings ) ModPack.Set( to.Settings, setting );
        return answer.Settings.Count == 0 ? "" : $"，并补上了 {answer.Settings.Count} 条额外骨骼设置¦; {answer.Settings.Count} extra skeleton settings were added for them";
    }

    /// <summary>Reads the bones when something changed, and says above the files when some are missing: the section itself is below them, maybe far.</summary>
    private void LackingBones( ModPack.Option option ) {
        if( BonesOf != option.Id ) { (BonesOf, Bones, BonesNow) = (option.Id, null, "\0"); BoneLooked.Clear(); }
        if( BoneReading is { IsCompleted: true } done ) {
            BoneReading = null;
            Bones = done.IsCompletedSuccessfully ? done.Result : new( [], new( [], [Gui.T( $"没有读到模型的骨骼：{done.Exception!.InnerException!.Message}¦The models' bones could not be read: {done.Exception.InnerException.Message}" )], [] ), [] );
        }
        if( BoneReading == null && !ReferenceEquals( BonesNow, Now ) ) {
            BonesNow = Now;
            var (files, settings, looked) = (BoneFiles( Pack, option ), ( JArray )option.Settings.DeepClone(), BoneLooked.ToList());
            BoneReading = Task.Run( () => ReadBones( files, settings, looked ) );
        }

        if( Bones is not { Answer.Needs.Count: > 0 } found ) return;
        Modern.Card( "##lackingbones", () => {
            Modern.Hint( FontAwesomeIcon.ExclamationTriangle, found.Answer.Settings.Count > 0 ? "模型用到的额外骨骼，这件装备没有。不补的话，披风、裙摆这类会僵住或飞开。¦The models use extra bones this gear does not have. Without them capes, skirts and the like stand still or fly off."
                : "模型用到的额外骨骼，这件装备没有，也没认出是哪一套。请在下面的“额外骨骼”里选。¦The models use extra bones this gear does not have, and which set they are from was not recognised. Choose it under \"Extra bones\" below.", Modern.Amber );
            if( found.Answer.Settings.Count > 0 && Modern.Primary( FontAwesomeIcon.Magic, "自动补上###fixall¦Set them for me###fixall", Modern.Blue ) ) Change( () => { foreach( var s in found.Answer.Settings ) ModPack.Set( option.Settings, s ); } );
        }, 0, Modern.Amber );
        ImGui.Spacing();
    }

    private void ExtraBoneSection( ModPack.Option option ) {
        ImGui.Spacing();
        var lacking = Bones?.Answer is { } a && ( a.Needs.Count > 0 || a.Notes.Count > 0 );
        if( lacking ) ImGui.SetNextItemOpen( true, ImGuiCond.Appearing );
        var changed = option.Settings.Count( s => ExtraBones.From( s ) != null );
        if( !Gui.CollapsingHeader( ( changed > 0 ? $"额外骨骼 · 改了 {changed} 项¦Extra bones · {changed} changed" : "额外骨骼¦Extra bones" ) + "###bones" ) ) return;
        Modern.Hint( "披风、裙摆、帽饰、头发自己的骨骼。游戏按装备和种族规定用哪一套，模型换了，这里也要跟着换。¦The bones capes, skirts, hats and hair have of their own. The game says which set of them goes with which gear and race; another model may need another." );
        ImGui.Spacing();
        if( Bones is not { } view ) { Modern.Hint( FontAwesomeIcon.HourglassHalf, "正在读取骨骼…¦Reading the bones…" ); return; }
        foreach( var note in view.Answer.Notes ) Modern.Hint( FontAwesomeIcon.ExclamationTriangle, note, Modern.Amber );
        foreach( var (place, name) in view.Places ) { BoneCard( option, view, place, name ); ImGui.Spacing(); }
        if( view.Places.Count == 0 ) Modern.Hint( FontAwesomeIcon.InfoCircle, "这个选项里没有头部、身体、头发或脸的模型。¦The option has no model for a head, body, hair or face." );
        if( Modern.Secondary( FontAwesomeIcon.Search, "看别的装备…¦Look at other gear…" ) ) ImGui.OpenPopup( "##bonegear" );
        ImGui.SetNextWindowSize( new Vector2( 380, 0 ) * S );
        if( ImGui.BeginPopup( "##bonegear" ) ) {
            if( BoneSearch.Draw( "搜头部或身体装备的名字¦Name of headgear or a top", ImGui.IsWindowAppearing() ) is { } picked ) {
                if( picked.Kind is "head" or "body" ) {
                    var place = new Place( picked.Kind == "head" ? "Head" : "Body", picked.Model );
                    if( view.Places.All( p => p.Place != place ) ) { BoneLooked.Add( place ); BonesNow = "\0"; }
                    ImGui.CloseCurrentPopup();
                }
                else Toasts.Show( Gui.T( "只有头部和身体装备有额外骨骼¦Only headgear and tops have extra bones" ) );
            }
            ImGui.EndPopup();
        }
    }

    private static BoneView ReadBones( List<(string Path, string Stored, string From)> files, JArray settings, List<Place> looked ) {
        var answer = BoneNeeds( files, settings );
        var names = new Dictionary<(string, int), string>();
        foreach( var t in ModelSwap.All().Where( t => t.Kind is "head" or "body" ) ) names.TryAdd( (t.Kind == "head" ? "Head" : "Body", t.Model), t.Name );
        var places = files.Select( f => ExtraBones.Of( f.Path )?.Place ).Concat( settings.Select( s => ExtraBones.From( s )?.Place ) ).OfType<Place>().Concat( looked ).Distinct()
            .Select( p => (p, p.Slot switch { "Hair" => $"发型 {p.Set}¦Hair {p.Set}", "Face" => $"脸型 {p.Set}¦Face {p.Set}", _ => names.GetValueOrDefault( (p.Slot, p.Set), p.Code ) }) ).ToList();
        return new( places, answer, names );
    }

    private void BoneCard( ModPack.Option option, BoneView view, Place place, string name ) {
        var needs = view.Answer.Needs.Where( n => n.Place == place ).ToList();
        var fixes = view.Answer.Settings.Where( s => ExtraBones.From( s )?.Place == place ).ToList();
        var mine = option.Settings.Where( s => ExtraBones.From( s )?.Place == place ).ToList();
        var worn = option.Files.Any( f => ExtraBones.Of( f.GamePath )?.Place == place );
        Modern.Card( $"##bones{place.Code}{place.Slot}", () => {
            ImGui.AlignTextToFramePadding();
            Gui.TextUnformatted( name );
            ImGui.SameLine();
            Gui.TextDisabled( place.Slot switch { "Head" => $"头部 · {place.Code}¦Head · {place.Code}", "Body" => $"身体 · {place.Code}¦Body · {place.Code}", _ => place.Code } );
            if( needs.Count > 0 ) { ImGui.SameLine(); Modern.Chip( $"{needs.Count} 个种族缺骨骼¦{needs.Count} races lack bones", Modern.Amber, FontAwesomeIcon.ExclamationTriangle ); }
            else if( worn ) { ImGui.SameLine(); Modern.Chip( "骨骼齐全¦All bones there", Modern.Green, FontAwesomeIcon.Check ); }
            if( needs.Count > 0 ) {
                var missing = needs.SelectMany( n => n.Missing ).Distinct().ToList();
                Modern.Hint( $"缺：{string.Join( "、", missing.Take( 6 ) )}{( missing.Count > 6 ? $" 等 {missing.Count} 根" : "" )}¦Missing: {string.Join( ", ", missing.Take( 6 ) )}{( missing.Count > 6 ? $" and more, {missing.Count} in all" : "" )}" );
            }
            if( fixes.Count > 0 && Modern.Primary( FontAwesomeIcon.Magic, $"自动补上¦Set them for me", Modern.Blue ) ) Change( () => { foreach( var s in fixes ) ModPack.Set( option.Settings, s ); } );
            if( mine.Count > 0 ) {
                if( fixes.Count > 0 ) Modern.Flow( "恢复成游戏的¦As in the game", true );
                if( Modern.Secondary( FontAwesomeIcon.Undo, "恢复成游戏的¦As in the game" ) ) Change( () => { foreach( var s in mine ) s.Remove(); } );
            }
            ImGui.Spacing();
            if( !ImGui.BeginTable( "##races", 3, ImGuiTableFlags.RowBg ) ) return;
            Gui.TableSetupColumn( "种族¦Race", ImGuiTableColumnFlags.WidthFixed, 96 * S );
            Gui.TableSetupColumn( "男¦Male", ImGuiTableColumnFlags.WidthStretch, 1 );
            Gui.TableSetupColumn( "女¦Female", ImGuiTableColumnFlags.WidthStretch, 1 );
            ImGui.TableHeadersRow();
            for( var i = 0; i < Peoples.Length; i++ ) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                Gui.TextUnformatted( Peoples[i] );
                for( var g = 0; g < 2; g++ ) { ImGui.TableNextColumn(); BoneBox( option, view, place, GameTables.Races[i * 2 + g].Code, needs ); }
            }
            ImGui.EndTable();
        }, 0, needs.Count > 0 ? Modern.Amber : null );
    }

    private static string BoneName( BoneView view, Place place, string race, int number ) {
        if( number == 0 ) return "没有¦None";
        var named = ExtraBones.SetsOf( place.Slot, race, number ).Select( s => view.Names.GetValueOrDefault( (place.Slot, s) ) ).FirstOrDefault( n => n != null );
        return named == null ? $"{number}" : $"{number} · {named}";
    }

    /// <summary>One race's skeleton, with the game's others to choose from.</summary>
    private void BoneBox( ModPack.Option option, BoneView view, Place place, string race, List<ExtraBones.Need> needs ) {
        var game = ExtraBones.Game( place, race );
        var given = ExtraBones.Given( option.Settings, place, race );
        var now = given ?? game;
        var need = needs.Find( n => n.Race == race );
        ImGui.PushID( race );
        ImGui.SetNextItemWidth( -1 );
        ImGui.PushStyleColor( ImGuiCol.Text, need != null ? Modern.Amber : given != null && given != game ? new Vector4( 0.45f, 0.72f, 1, 1 ) : now == 0 ? ImGui.GetStyle().Colors[( int )ImGuiCol.TextDisabled] : ImGui.GetStyle().Colors[( int )ImGuiCol.Text] );
        ImGui.SetNextWindowSizeConstraints( new Vector2( 330, 0 ) * S, new Vector2( 600, 420 ) * S );
        var open = Gui.BeginCombo( "##number", BoneName( view, place, race, now ) );
        ImGui.PopStyleColor();
        if( !open && ImGui.IsItemHovered() ) {
            var bones = ExtraBones.Adds( place.Slot, race, now );
            Gui.SetTooltip( $"游戏原来：{BoneName( view, place, race, game ).Split( '¦' )[0]}\n{( bones.Count > 0 ? $"{bones.Count} 根骨骼：{string.Join( "、", bones.Take( 12 ) )}{( bones.Count > 12 ? "…" : "" )}" : now > 0 ? "游戏里没有这一套，模组要自带 .sklb" : "没有额外骨骼" )}"
                + $"¦In the game: {BoneName( view, place, race, game ).Split( '¦' )[^1]}\n{( bones.Count > 0 ? $"{bones.Count} bones: {string.Join( ", ", bones.Take( 12 ) )}{( bones.Count > 12 ? "…" : "" )}" : now > 0 ? "The game has no such skeleton; the mod has to bring the .sklb" : "No extra bones" )}" );
        }
        if( open ) {
            int? chosen = null;
            if( ImGui.IsWindowAppearing() ) { BoneTyped = ""; ImGui.SetKeyboardFocusHere(); }
            ImGui.SetNextItemWidth( 300 * S );
            var enter = Gui.InputTextWithHint( "##typed", "搜装备名字，或直接填编号¦Gear, or a number", ref BoneTyped, 48, ImGuiInputTextFlags.EnterReturnsTrue );
            if( place.Gear ) Gui.Checkbox( "所有种族一起改¦For every race", ref BoneAll );
            var words = BoneTyped.Trim();
            if( words.Length == 0 && Gui.Selectable( "没有额外骨骼¦None", now == 0 ) ) chosen = 0;
            var list = ExtraBones.Numbers( place.Slot, race ).Where( n => words.Length == 0 || $"{n}".StartsWith( words ) || ExtraBones.SetsOf( place.Slot, race, n ).Any( s => view.Names.GetValueOrDefault( (place.Slot, s) )?.Contains( words, StringComparison.OrdinalIgnoreCase ) == true ) ).ToList();
            foreach( var n in list ) {
                // Under the searched name, not another's that has the same skeleton
                var sets = ExtraBones.SetsOf( place.Slot, race, n ).Select( s => view.Names.GetValueOrDefault( (place.Slot, s) ) ).OfType<string>().ToList();
                var shown = words.Length > 0 && sets.Find( s => s.Contains( words, StringComparison.OrdinalIgnoreCase ) ) is { } hit ? $"{n} · {hit}" : BoneName( view, place, race, n );
                if( Gui.Selectable( $"{shown}{( n == game ? "（游戏原来的）¦" + shown + " (as in the game)" : "" )}###{n}", n == now ) ) chosen = n;
                if( ImGui.IsItemHovered() ) Gui.SetTooltip( string.Join( "\n", ExtraBones.Adds( place.Slot, race, n ).Take( 20 ) ) );
            }
            if( list.Count == 0 ) Modern.Hint( int.TryParse( words, out var own ) && own is > 0 and < 65536 ? $"游戏里没有 {own} 号。模组自带骨架时，按回车就用它¦The game has no {own}. Press Enter to use it if the mod brings that skeleton" : "没有找到¦Nothing found" );
            if( enter ) chosen = int.TryParse( words, out var typed ) && typed is >= 0 and < 65536 ? typed : list.Count > 0 ? list[0] : null;
            if( chosen is { } number ) {
                var every = place.Gear && BoneAll;
                Change( () => {
                    foreach( var (code, _, _) in every ? GameTables.Races : GameTables.Races.Where( r => r.Code == race ) ) {
                        // Not every race has every skeleton; a number the game does not know at all is the mod's own
                        if( number > 0 && code != race && list.Contains( number ) && ExtraBones.Skeleton( place.Slot, code, number ) == null ) continue;
                        foreach( var old in option.Settings.Where( s => ExtraBones.From( s ) is { } at && at.Place == place && at.Race == code ).ToList() ) old.Remove();
                        if( ExtraBones.Game( place, code ) != number ) option.Settings.Add( ExtraBones.Setting( place, code, number ) );
                    }
                } );
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndCombo();
        }
        ImGui.PopID();
    }
}
