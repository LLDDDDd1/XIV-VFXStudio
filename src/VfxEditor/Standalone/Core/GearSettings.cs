using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// Gear only shows an effect when its entry in the game's .imc table names one. A mod that gives gear an effect has to change that
    /// entry too; this finds or makes the change, in Penumbra's form.
    /// </summary>
    public static class GearSettings {
        private static readonly Regex Effect = new( @"^chara/(equipment|accessory)/([ea]\d{4})/vfx/eff/v[ea](\d{4})\.avfx$" );
        private static readonly (string Suffix, string Slot)[] Equipment = [("met", "Head"), ("top", "Body"), ("glv", "Hands"), ("dwn", "Legs"), ("sho", "Feet")],
            Accessories = [("ear", "Ears"), ("nek", "Neck"), ("wrs", "Wrists"), ("rir", "RFinger"), ("ril", "LFinger")];

        /// <summary>What the effects among some files need, taken from a mod that has it or worked out from the game's tables.</summary>
        public static List<JObject> For( IEnumerable<string> gamePaths, ModPackage from, List<ModChecks.Issue> issues ) {
            var paths = gamePaths.ToList();
            // A model swap knows what it needs
            var result = ModelSwap.SettingsFor( paths ).Select( s => ( JObject )s.DeepClone() ).ToList();
            var swapped = ModelSwap.Swaps.SelectMany( s => s.Files.Keys ).ToHashSet();
            foreach( var path in paths ) {
                if( swapped.Contains( path ) ) continue;
                if( Effect.Match( path ) is not { Success: true } m ) continue;
                var (kind, set, number) = (m.Groups[1].Value, m.Groups[2].Value, int.Parse( m.Groups[3].Value ));
                var id = int.Parse( set[1..] );
                var known = from?.Manipulations.Where( x => x["Type"]?.ToString() == "Imc" && x["Manipulation"] is JObject c && ( int? )c["PrimaryId"] == id
                    && string.Equals( c["ObjectType"]?.ToString(), kind, StringComparison.OrdinalIgnoreCase ) ).ToList();
                if( known is { Count: > 0 } ) result.AddRange( known.Select( x => ( JObject )x.DeepClone() ) );
                else result.AddRange( Make( path, kind, set, id, number, issues ) );
            }
            return result;
        }

        private static IEnumerable<JObject> Make( string path, string kind, string set, int id, int effect, List<ModChecks.Issue> issues ) {
            if( Dalamud.DataManager?.GetFile( $"chara/{kind}/{set}/{set}.imc" )?.Data is not { Length: >= 34 } table ) yield break;
            // A count, a mask of the parts, then for the default and each variant one entry of six bytes a part.
            int count = BitConverter.ToUInt16( table, 0 ), mask = BitConverter.ToUInt16( table, 2 );
            var parts = Enumerable.Range( 0, 5 ).Where( p => ( mask & 1 << p ) != 0 ).ToList();
            int At( int variant, int part ) => 4 + ( variant * parts.Count + parts.IndexOf( part ) ) * 6;
            if( table.Length < At( count, parts[^1] ) + 6 ) yield break;
            if( Enumerable.Range( 0, count + 1 ).Any( v => parts.Any( p => table[At( v, p ) + 4] == effect ) ) ) yield break; // the game shows it already
            var slots = kind == "equipment" ? Equipment : Accessories;
            var worn = parts.Where( p => Dalamud.GameFileExists( $"chara/{kind}/{set}/model/c0101{set}_{slots[p].Suffix}.mdl" ) || Dalamud.GameFileExists( $"chara/{kind}/{set}/model/c0201{set}_{slots[p].Suffix}.mdl" ) ).ToList();
            if( worn.Count != 1 ) {
                issues.Add( new( false, path, $"这套装备默认不显示特效，要在 Penumbra 里把对应部位的 IMC 特效编号设为 {effect} / this gear shows no effect until its IMC VFX id is set to {effect} in Penumbra" ) );
                yield break;
            }
            for( var variant = 1; variant <= count; variant++ ) {
                var at = At( variant, worn[0] );
                var attributes = BitConverter.ToUInt16( table, at + 2 );
                yield return new JObject {
                    ["Type"] = "Imc", ["Manipulation"] = new JObject {
                        ["ObjectType"] = char.ToUpperInvariant( kind[0] ) + kind[1..], ["PrimaryId"] = id, ["Variant"] = variant, ["EquipSlot"] = slots[worn[0]].Slot,
                        ["Entry"] = new JObject {
                            ["MaterialId"] = table[at], ["DecalId"] = table[at + 1], ["VfxId"] = effect, ["MaterialAnimationId"] = table[at + 5], ["AttributeMask"] = attributes & 0x3FF, ["SoundId"] = attributes >> 10,
                        },
                    },
                };
            }
        }

        /// <summary>Whether settings already make the gear show this effect.</summary>
        public static bool Shown( string path, IEnumerable<JToken> settings ) => Effect.Match( path ) is { Success: true } m && settings.Any( s => s["Type"]?.ToString() == "Imc"
            && ( int? )s["Manipulation"]?["PrimaryId"] == int.Parse( m.Groups[2].Value[1..] ) && ( int? )s["Manipulation"]?["Entry"]?["VfxId"] == int.Parse( m.Groups[3].Value ) );

        public static string Describe( JObject setting ) => setting["Manipulation"] is not JObject c ? "" : setting["Type"]?.ToString() switch {
            "Imc" => $"{c["ObjectType"]} {c["PrimaryId"]} {c["EquipSlot"] ?? c["SecondaryId"]} #{c["Variant"]} → VFX {c["Entry"]?["VfxId"]}",
            var type => $"{type} {c["SetId"]} {c["Slot"]} {c["Race"]} {c["Gender"]}".TrimEnd(),
        };
    }
}
