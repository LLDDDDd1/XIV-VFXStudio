using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using VfxEditor.Standalone.Preview;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// The skeletons headgear, tops, hair and faces bring on top of the race's own (capes, skirts, feathers). The game's .est tables say
    /// which one goes with which model for each race; a mod changes that with Penumbra's "Est" settings.
    /// </summary>
    public static class ExtraBones {
        /// <summary>What an entry of the tables is about. <paramref name="Slot"/>: Head, Body, Hair or Face, as Penumbra calls them.</summary>
        public sealed record Place( string Slot, int Set ) {
            public bool Gear => Slot is "Head" or "Body";
            public string Code => $"{Slot switch { "Hair" => 'h', "Face" => 'f', _ => 'e' }}{Set:0000}";
        }

        private static readonly Dictionary<string, (string Table, string Folder, char Prefix)> Kinds = new() {
            ["Head"] = ("extra_met", "met", 'm'), ["Body"] = ("extra_top", "top", 't'), ["Hair"] = ("hairskeletontemplate", "hair", 'h'), ["Face"] = ("faceskeletontemplate", "face", 'f'),
        };
        public static readonly string[] Slots = [.. Kinds.Keys];
        private static readonly Regex Model = new( @"(c\d{4})(?:e(\d{4})_(met|top)|h(\d{4})_hir|f(\d{4})_fac)\.mdl$", RegexOptions.IgnoreCase );

        /// <summary>What a model's file or game path is about, and the race it is for; null for models that never have such bones.</summary>
        public static (Place Place, string Race)? Of( string path ) {
            if( Model.Match( path ?? "" ) is not { Success: true } m ) return null;
            var place = m.Groups[2].Success ? new Place( m.Groups[3].Value.Equals( "met", StringComparison.OrdinalIgnoreCase ) ? "Head" : "Body", int.Parse( m.Groups[2].Value ) )
                : m.Groups[4].Success ? new Place( "Hair", int.Parse( m.Groups[4].Value ) ) : new Place( "Face", int.Parse( m.Groups[5].Value ) );
            return (place, m.Groups[1].Value.ToLowerInvariant());
        }

        // ===== The game's tables =====

        private static readonly ConcurrentDictionary<string, Dictionary<(string Race, int Set), int>> Tables = [];
        private static Dictionary<(string Race, int Set), int> Table( string slot ) => Tables.GetOrAdd( slot, s => {
            var table = new Dictionary<(string, int), int>();
            foreach( var (set, race, skeleton) in CharacterSetup.Extra( Kinds[s].Table ) ) table[(race, set)] = skeleton;
            return table;
        } );

        /// <summary>The skeleton the game itself gives a model; 0 for none.</summary>
        public static int Game( Place place, string race ) => Table( place.Slot ).GetValueOrDefault( (race, place.Set) );

        /// <summary>The numbers of the skeletons a race has for a slot.</summary>
        public static List<int> Numbers( string slot, string race ) => [.. Table( slot ).Where( e => e.Key.Race == race && e.Value > 0 ).Select( e => e.Value ).Distinct().Where( n => Dalamud.GameFileExists( PathOf( slot, race, n ) ) ).Order()];

        /// <summary>The sets a skeleton goes with in the game.</summary>
        public static IEnumerable<int> SetsOf( string slot, string race, int number ) => Table( slot ).Where( e => e.Key.Race == race && e.Value == number ).Select( e => e.Key.Set ).OrderBy( s => s != number ).ThenBy( s => s );

        public static string PathOf( string slot, string race, int number ) {
            var (_, folder, prefix) = Kinds[slot];
            return $"chara/human/{race}/skeleton/{folder}/{prefix}{number:0000}/skl_{race}{prefix}{number:0000}.sklb";
        }

        private static readonly ConcurrentDictionary<string, HavokSkeleton> Read = new( StringComparer.OrdinalIgnoreCase );

        /// <summary>One of the skeletons; null when there is none. <paramref name="files"/> has the mod's own files.</summary>
        public static HavokSkeleton Skeleton( string slot, string race, int number, Func<string, byte[]> files = null ) {
            if( number <= 0 ) return null;
            var path = PathOf( slot, race, number );
            if( files?.Invoke( path ) is { } own ) return HavokSkeleton.FromSklb( own, path );
            return Read.GetOrAdd( path, p => Dalamud.GameFileExists( p ) ? HavokSkeleton.FromSklb( Dalamud.DataManager.GetFile( p ).Data, p ) : null );
        }

        private static readonly ConcurrentDictionary<string, HavokSkeleton> Races = [];
        private static HavokSkeleton Base( string race ) => Races.GetOrAdd( race, r => CharacterSetup.LoadSkeleton( r, vanilla: true ) );

        /// <summary>The bones a skeleton adds to the race's.</summary>
        public static List<string> Adds( string slot, string race, int number, Func<string, byte[]> files = null ) =>
            Skeleton( slot, race, number, files ) is { } s && Base( race ) is { } own ? [.. s.Names.Where( n => own.IndexOf( n ) < 0 )] : [];

        // ===== A mod's settings =====

        public static JObject Setting( Place place, string race, int number ) {
            var (_, name, gender) = GameTables.Races.First( r => r.Code == race );
            return new() { ["Type"] = "Est", ["Manipulation"] = new JObject { ["Gender"] = gender, ["Race"] = name, ["SetId"] = place.Set, ["Slot"] = place.Slot, ["Entry"] = number } };
        }

        /// <summary>What a setting says, when it is about these skeletons and a playable race.</summary>
        public static (Place Place, string Race, int Number)? From( JToken setting ) {
            if( setting["Type"]?.ToString() != "Est" || setting["Manipulation"] is not JObject what || !Kinds.ContainsKey( what["Slot"]?.ToString() ?? "" ) ) return null;
            var race = GameTables.Races.FirstOrDefault( r => r.Race == what["Race"]?.ToString() && r.Gender == what["Gender"]?.ToString() ).Code;
            return race != null && int.TryParse( what["SetId"]?.ToString(), out var set ) && int.TryParse( what["Entry"]?.ToString(), out var number ) ? (new( what["Slot"].ToString(), set ), race, number) : null;
        }

        /// <summary>What some settings give a model; null when they do not say.</summary>
        public static int? Given( IEnumerable<JToken> settings, Place place, string race ) {
            foreach( var setting in settings ) if( From( setting ) is { } s && s.Place == place && s.Race == race ) return s.Number;
            return null;
        }

        // ===== What a model needs =====

        public sealed record Need( Place Place, string Race, string ModelRace, int Now, List<string> Missing );
        public sealed record Answer( List<JObject> Settings, List<string> Notes, List<Need> Needs );

        /// <summary>The settings models need for the bones they use, beyond what the game and <paramref name="have"/> give them.</summary>
        /// <param name="models">Game path, contents, and the name the file had, which may tell what it was made from.</param>
        /// <param name="files">The mod's own files; null for a path it has none for.</param>
        public static Answer For( IEnumerable<(string Path, byte[] Data, string Name)> models, IEnumerable<JToken> have, Func<string, byte[]> files = null ) {
            var answer = new Answer( [], [], [] );
            var settings = have.ToList();
            foreach( var group in models.Select( m => (At: Of( m.Path ), m.Data, m.Name) ).Where( m => m.At != null ).GroupBy( m => m.At!.Value.Place ) ) {
                var place = group.Key;
                var own = group.GroupBy( m => m.At!.Value.Race ).ToDictionary( g => g.Key, g => g.Last() );
                Dictionary<string, (Held Held, int Number, bool Changed)> chosen = [];
                foreach( var (race, model) in own ) if( Base( race ) != null ) {
                    var held = new Held( model.Data, Base( race ) );
                    var now = Given( settings, place, race ) ?? Game( place, race );
                    var number = held.Bones.Count == 0 ? now : Choose( place, race, held, now, model.Name, files, answer.Notes );
                    chosen[race] = (held, number, number != now);
                }
                foreach( var (wearer, _, _) in GameTables.Races ) {
                    var from = !place.Gear ? wearer : CharacterSetup.Ancestry( wearer ).FirstOrDefault( r => HasModel( place, r, settings ) );
                    if( from == null || !chosen.TryGetValue( from, out var made ) || made.Held.Bones.Count == 0 ) continue;
                    var now = Given( settings, place, wearer ) ?? Game( place, wearer );
                    var known = made.Held.Bones.Where( b => Anywhere( place.Slot, from ).Contains( b ) || Adds( place.Slot, from, made.Number, files ).Contains( b ) ).ToList();
                    bool Covers( int number ) => Adds( place.Slot, wearer, number, files ) is var adds && known.All( adds.Contains );
                    var then = wearer == from ? made.Number : !made.Changed && Covers( now ) ? now : Counterpart( place.Slot, from, wearer, made.Number, Covers );
                    if( then != now && then > 0 ) answer.Settings.Add( Setting( place, wearer, then ) );
                    if( wearer != from && then == 0 ) continue; // the game leaves this race out with the gear itself too
                    if( made.Held.Bones.Except( Adds( place.Slot, wearer, now, files ) ).ToList() is { Count: > 0 } missing ) answer.Needs.Add( new( place, wearer, from, now, missing ) );
                }
            }
            return answer with { Notes = [.. answer.Notes.Distinct()] };
        }

        private static bool HasModel( Place place, string race, List<JToken> settings ) {
            var part = place.Slot == "Head" ? 0 : 1;
            foreach( var s in settings ) if( s["Type"]?.ToString() == "Eqdp" && s["Manipulation"] is JObject what && ( int? )what["SetId"] == place.Set && what["Slot"]?.ToString() == place.Slot
                && GameTables.Races.Any( r => r.Code == race && r.Race == what["Race"]?.ToString() && r.Gender == what["Gender"]?.ToString() ) ) return ( ( int )what["Entry"] >> part * 2 & 2 ) != 0;
            return ( GameTables.Models( race, false, place.Set ) >> part * 2 & 2 ) != 0;
        }

        private static readonly ConcurrentDictionary<(string, string), HashSet<string>> Everywhere = [];
        private static HashSet<string> Anywhere( string slot, string race ) => Everywhere.GetOrAdd( (slot, race), k => [.. Numbers( slot, race ).SelectMany( n => Adds( slot, race, n ) )] );

        /// <summary>The same skeleton as another race has it: the same number, or that of a set both wear.</summary>
        private static int Counterpart( string slot, string from, string wearer, int number, Func<int, bool> covers ) {
            if( number <= 0 ) return 0;
            return SetsOf( slot, from, number ).Select( set => Game( new( slot, set ), wearer ) ).Prepend( number ).Distinct().Where( n => n > 0 ).FirstOrDefault( covers );
        }

        /// <summary>The bones of a model that the race's skeleton lacks, with what each holds and the box the file gives it.</summary>
        private sealed class Held {
            public readonly List<string> Bones;
            private readonly Dictionary<string, (List<Vector3> Points, Vector3 Low, Vector3 High)> Spaces;
            private readonly HavokSkeleton Own;
            public readonly string Material;

            public Held( byte[] mdl, HavokSkeleton own ) {
                Own = own;
                Spaces = ModelGltf.BoneSpaces( mdl, b => own.IndexOf( b ) < 0 );
                Bones = [.. Spaces.Keys];
                Material = Bones.Count == 0 ? "" : string.Join( "|", ModelSwap.Materials( mdl ) );
            }

            /// <summary>How far a skeleton puts the bones from where the file's boxes say they are, in metres; null when the boxes say nothing.</summary>
            public float? Off( HavokSkeleton extra ) {
                var all = Own.Merge( extra );
                var world = all.WorldMatrices();
                List<float> off = [];
                foreach( var (bone, (points, low, high)) in Spaces ) {
                    if( all.IndexOf( bone ) is var i && i < 0 || low == high || !Matrix4x4.Invert( world[i], out var into ) ) continue;
                    var (least, most) = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ));
                    foreach( var p in points ) { var q = Vector3.Transform( p, into ); (least, most) = (Vector3.Min( least, q ), Vector3.Max( most, q )); }
                    off.Add( Math.Max( Vector3.Distance( least, low ), Vector3.Distance( most, high ) ) );
                }
                return off.Count == 0 ? null : off.Order().ElementAt( off.Count / 2 );
            }
        }

        private const float Exact = 0.004f, Wrong = 0.015f;

        /// <summary>
        /// Many skeletons have bones of the same names in other places, so names alone do not do: the boxes in the file tell where the bones
        /// were for whoever made it; failing that, the gear its name or materials speak of. What fits already stays.
        /// </summary>
        private static int Choose( Place place, string race, Held held, int now, string name, Func<string, byte[]> files, List<string> notes ) {
            string Few( IEnumerable<string> bones ) => string.Join( ", ", bones.Take( 5 ) ) + ( bones.Count() > 5 ? "…" : "" );
            var has = Adds( place.Slot, race, now, files );
            var known = held.Bones.Where( b => has.Contains( b ) || Anywhere( place.Slot, race ).Contains( b ) ).ToList();
            if( held.Bones.Except( known ).ToList() is { Count: > 0 } strange )
                notes.Add( $"模型用到 {strange.Count} 根游戏骨架里没有的骨骼：{Few( strange )}。要在模组里带上有这些骨骼的 .sklb，否则那些部分不会动¦The model uses {strange.Count} bones no skeleton of the game has: {Few( strange )}. Without a .sklb of the mod's own those parts stay still" );
            if( known.Count == 0 ) return now;
            var fits = known.All( has.Contains );
            var off = fits ? held.Off( Skeleton( place.Slot, race, now, files ) ) : null;
            if( fits && ( off == null || off < Wrong ) ) return now;

            var able = Numbers( place.Slot, race ).Where( n => Adds( place.Slot, race, n ) is var adds && known.All( adds.Contains ) ).ToList();
            var near = able.Select( n => (Number: n, Off: held.Off( Skeleton( place.Slot, race, n ) )) ).Where( n => n.Off < Exact ).OrderBy( n => n.Off ).ToList();
            var hints = Regex.Matches( $"{name}|{held.Material}", place.Slot switch { "Hair" => @"c\d{4}h(\d{4})", "Face" => @"c\d{4}f(\d{4})", "Head" => @"e(\d{4})_met", _ => @"e(\d{4})_top" }, RegexOptions.IgnoreCase )
                .Select( m => Game( place with { Set = int.Parse( m.Groups[1].Value ) }, race ) ).Where( able.Contains ).ToList();
            if( near.Count > 0 ) return near.Where( n => n.Off < near[0].Off + 0.0005f ).Select( n => n.Number ).OrderBy( n => !hints.Contains( n ) ).First();
            if( fits ) return now; // nothing tells better
            if( hints.Count > 0 ) return hints[0];
            if( able.Count == 1 ) return able[0];
            notes.Add( able.Count == 0 ? $"没有哪一套额外骨骼包含模型用到的全部骨骼：{Few( known )}。在“额外骨骼”里选最接近的一套¦No extra skeleton has all the bones the model uses: {Few( known )}. Choose the closest under \"Extra bones\""
                : $"有 {able.Count} 套额外骨骼都带有模型用到的骨骼（{Few( known )}），看不出是照哪件装备做的。请在“额外骨骼”里选那件装备¦{able.Count} extra skeletons have the bones the model uses ({Few( known )}); nothing tells which gear it was made for. Choose that gear under \"Extra bones\"" );
            return now;
        }

        // ===== Check =====

        /// <summary>
        /// Puts the game's own models on a set without such bones and sees whether the skeleton they were made for is found again, by the
        /// boxes alone. Returns what went wrong.
        /// </summary>
        public static List<string> Check( int every, out int tried ) {
            List<string> bad = [];
            var count = 0;
            foreach( var slot in new[] { "Head", "Body" } ) {
                var bare = new Place( slot, slot == "Head" ? 7 : 1 );
                foreach( var race in new[] { "c0101", "c0201", "c1101" } ) foreach( var ((_, set), number) in Table( slot ).Where( e => e.Key.Race == race && e.Value > 0 ).Where( ( _, i ) => i % every == 0 ) ) {
                    string Path( int s ) => $"chara/equipment/e{s:0000}/model/{race}e{s:0000}_{( slot == "Head" ? "met" : "top" )}.mdl";
                    if( Game( bare, race ) != 0 || !Dalamud.GameFileExists( Path( set ) ) || Skeleton( slot, race, number ) == null ) continue;
                    var data = Dalamud.DataManager.GetFile( Path( set ) ).Data;
                    var held = new Held( data, Base( race ) );
                    if( held.Bones.Count == 0 || held.Bones.Except( Adds( slot, race, number ) ).Any() ) continue; // brings bones it does not use, or uses some it lacks
                    count++;
                    List<string> notes = [];
                    var found = Choose( bare, race, held, 0, "", null, notes );
                    // Another number will do when the bones the model uses are in the same places there
                    if( found != number && ( found == 0 || !SamePlaces( slot, race, found, number, held.Bones ) ) ) bad.Add( $"{Path( set )}: {number}, found {found}, off {( found > 0 ? held.Off( Skeleton( slot, race, found ) ) : -1 ):0.0000}, its own {held.Off( Skeleton( slot, race, number ) ):0.0000}" );
                    if( Choose( bare with { Set = set }, race, held, number, "", null, notes ) is var kept && kept != number && !SamePlaces( slot, race, kept, number, held.Bones ) ) bad.Add( $"{Path( set )}: its own {number} was changed to {kept}" );
                }
            }
            // A whole mod: the models of sets with such bones, for the two races most borrow from, on a bare set. Once the settings are in, no
            // race lacks anything, and each has what it has with the gear itself
            foreach( var slot in new[] { "Head", "Body" } ) foreach( var set in Table( slot ).Where( e => e.Value > 0 ).Select( e => e.Key.Set ).Distinct().Where( ( _, i ) => i % ( every * 2 ) == 0 ) ) {
                var bare = new Place( slot, slot == "Head" ? 7 : 1 );
                string At( string race, int s ) => $"chara/equipment/e{s:0000}/model/{race}e{s:0000}_{( slot == "Head" ? "met" : "top" )}.mdl";
                var races = GameTables.Races.Select( r => r.Code ).Where( r => Dalamud.GameFileExists( At( r, set ) ) && ( GameTables.Models( r, false, set ) >> ( slot == "Head" ? 0 : 2 ) & 2 ) != 0 ).ToList();
                List<JToken> given = [.. GameTables.Races.Select( r => new JObject { ["Type"] = "Eqdp", ["Manipulation"] = new JObject { ["Gender"] = r.Gender, ["Race"] = r.Race, ["SetId"] = bare.Set, ["Slot"] = slot, ["Entry"] = ( races.Contains( r.Code ) ? 3 : 0 ) << ( slot == "Head" ? 0 : 2 ) } } )];
                var models = races.Select( r => (At( r, bare.Set ), Dalamud.DataManager.GetFile( At( r, set ) ).Data, "") ).ToList();
                var first = For( models, given );
                if( first.Needs.Count == 0 ) continue; // uses none of them
                count++;
                var second = For( models, given.Concat( first.Settings ) );
                // What the game itself leaves out is not a fault of the settings
                var own = For( races.Select( r => (At( r, set ), Dalamud.DataManager.GetFile( At( r, set ) ).Data, "") ), [] );
                foreach( var need in second.Needs ) if( !own.Needs.Any( n => n.Race == need.Race ) ) bad.Add( $"{slot} {set}: {need.Race} still lacks {string.Join( ", ", need.Missing.Take( 4 ) )}; {string.Join( " ", first.Notes )}" );
                if( second.Settings.Count > 0 ) bad.Add( $"{slot} {set}: asked twice, the answer changes" );
            }
            tried = count;
            return bad;
        }

        private static bool SamePlaces( string slot, string race, int a, int b, List<string> bones ) {
            HavokSkeleton x = Base( race ).Merge( Skeleton( slot, race, a ) ), y = Base( race ).Merge( Skeleton( slot, race, b ) );
            Matrix4x4[] p = x.WorldMatrices(), q = y.WorldMatrices();
            return bones.All( n => x.IndexOf( n ) >= 0 && y.IndexOf( n ) >= 0 && Vector3.Distance( p[x.IndexOf( n )].Translation, q[y.IndexOf( n )].Translation ) < 0.002f );
        }
    }
}
