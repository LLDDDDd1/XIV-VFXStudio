using System.Numerics;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using VfxEditor.Standalone.Core;

namespace VfxEditor.App;

/// <summary>What the preview shows while a file of the pack is open: the mod's own files, the way it looks with that option.</summary>
internal sealed partial class PackWindow {
    /// <summary>Game path → stored file, with this option chosen and the others as first installed. Worn: another option to look at instead of its group's.</summary>
    private Dictionary<string, string> Look( ModPack.Option option, string worn = "" ) {
        var mine = Pack.GroupOf( option );
        var other = worn.Length > 0 && Pack.Find( worn ) is { } w && w != Pack.Always && Pack.GroupOf( w ) != mine ? w : null;
        Dictionary<string, string> files = [];
        void Put( ModPack.Option from ) { foreach( var f in from.Files.Where( f => f.GamePath.Length > 0 && f.Stored.Length > 0 ) ) files[f.GamePath] = f.Stored; }
        Put( Pack.Always );
        foreach( var group in Pack.Groups.Where( g => g.Kept == null && g != mine ).OrderBy( g => g.Priority ) ) {
            if( other != null && group.Options.Contains( other ) ) {
                if( group.Multi ) foreach( var on in group.Options.Where( o => o.On ).OrderBy( o => o.Priority ) ) Put( on );
                Put( other );
                continue;
            }
            foreach( var on in group.Multi ? group.Options.Where( o => o.On ).OrderBy( o => o.Priority ) : group.Options.Where( o => o == ModPack.Chosen( group ) ) ) Put( on );
        }
        Put( option );
        return files;
    }

    private (string Source, string Pack, string Worn) Looked;

    /// <summary>The file in front in the editors; when it was opened from the pack, the pack's files stand in for the game's in the preview.</summary>
    public void StandIn( string source ) {
        if( Looked == (source, Now, PackLayer.Worn) ) return;
        if( Looked.Pack != Now ) PartNames.Clear();
        var from = At( source );
        if( from == null ) { PackLayer.Clear(); Looked = (source, Now, ""); return; }
        var (option, own) = from.Value;
        Looked = (source, Now, PackLayer.Worn);
        var files = Look( option, PackLayer.Worn );
        if( own.GamePath.Length > 0 ) files[own.GamePath] = own.Stored;
        PackLayer.PartName = PartName;
        PackLayer.Set( files.Where( f => ModPack.Size( f.Value ) >= 0 ).ToDictionary( f => f.Key, f => ModPack.PathOf( f.Value ), StringComparer.OrdinalIgnoreCase ),
            [.. Pack.Options.SelectMany( o => o.Option.Files.Where( f => f.GamePath.EndsWith( ".mdl" ) && ModPack.Size( f.Stored ) >= 0 ).Select( f =>
                new PackLayer.Model( f.GamePath, ModPack.PathOf( f.Stored ), o.Option.Id, $"{( o.Option == Pack.Always ? Pack.Label( o.Option ) : o.Option.Name )} · {Path.GetFileNameWithoutExtension( f.GamePath )}" ) ) )] );
    }

    /// <summary>Which file of the pack a copy in the editors is; after a restart by its folder, which is named after its contents.</summary>
    private (ModPack.Option Option, ModPack.PackFile File)? At( string source ) {
        if( source.Length == 0 ) return null;
        if( Opened.TryGetValue( source, out var from ) ) {
            if( Pack.Find( from.Option ) is { } option && Home( from ) is { } home ) return (option, home);
            if( Pack.FindGroup( from.Option ) is { Kept: not null } ) return (Pack.Always, new() { GamePath = from.GamePath, Stored = from.Stored });
        }
        if( !source.Replace( '\\', '/' ).Contains( "/pack/open/" ) ) return null;
        var (hash, name) = (Path.GetFileName( Path.GetDirectoryName( source ) ) ?? "", Path.GetFileName( source ));
        if( hash.Length < 12 ) return null;
        foreach( var (_, option) in Pack.Options ) if( option.Files.Find( f => f.Stored.StartsWith( hash ) && Path.GetFileName( f.GamePath ).Equals( name, StringComparison.OrdinalIgnoreCase ) ) is { } file ) {
            Opened[source] = (option.Id, file.GamePath, file.Stored); // so that its changes find their way back too
            return (option, file);
        }
        return null;
    }

    // ===== What the mod calls the parts of its models =====

    private readonly Dictionary<(string, string), string> PartNames = [];
    private static readonly Dictionary<string, string> Slots = new() {
        ["met"] = "Head", ["top"] = "Body", ["glv"] = "Hands", ["dwn"] = "Legs", ["sho"] = "Feet", ["ear"] = "Ears", ["nek"] = "Neck", ["wrs"] = "Wrists", ["rir"] = "RFinger", ["ril"] = "LFinger",
    };

    /// <summary>The option of an Imc group that switches an attribute (atr_tv_a … j are its ten bits), as "scarf".</summary>
    private string PartName( string model, string attribute ) {
        if( PartNames.TryGetValue( (model, attribute), out var known ) ) return known;
        var name = "";
        if( Regex.Match( attribute, @"^atr_[a-z]v_([a-j])$" ) is { Success: true } letter && Regex.Match( model, @"/([ea])(\d{4})/model/[^/]*_([a-z]{3})\.mdl$" ) is { Success: true } gear && Slots.TryGetValue( gear.Groups[3].Value, out var slot ) ) {
            var bit = 1 << letter.Groups[1].Value[0] - 'a';
            foreach( var group in Pack.Groups.Where( g => g.Kept != null && g.Type == "Imc" ) ) {
                var about = group.Kept!["Identifier"];
                if( ( int? )about?["PrimaryId"] != int.Parse( gear.Groups[2].Value ) || about["EquipSlot"]?.ToString() != slot ) continue;
                var best = ( group.Kept["Options"] as JArray ?? [] ).OfType<JObject>().Select( o => (Name: o["Name"]?.ToString() ?? "", Mask: ( int? )o["AttributeMask"] ?? 0) ).Where( o => ( o.Mask & bit ) != 0 ).OrderBy( o => BitOperations.PopCount( ( uint )o.Mask ) ).FirstOrDefault();
                if( best.Name?.Length > 0 ) { name = best.Name; break; }
            }
        }
        return PartNames[(model, attribute)] = name;
    }
}
