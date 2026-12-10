using Lumina.Excel.Sheets;
using System.Collections.Generic;
using System.Linq;
using VfxEditor.Select.Tabs.Items;

namespace VfxEditor.Select.Tabs.Skeleton {
    public class SkeletonTabArmor : SelectTab<ItemRowArmor, Dictionary<string, string>> {
        private readonly string Prefix;
        private readonly string Extension;

        public SkeletonTabArmor( SelectDialog dialog, string name, string prefix, string extension ) : base( dialog, name, "Skeleton-Armor" ) {
            Prefix = prefix;
            Extension = extension;
        }

        // ===== LOADING =====

        public override void LoadData() {
            foreach( var row in Dalamud.DataManager.GetExcelSheet<Item>() ) {
                if( row.EquipSlotCategory.ValueNullable?.Head == 1 || row.EquipSlotCategory.ValueNullable?.Body == 1 ) {
                    var armor = new ItemRowArmor( row );
                    // standalone: only gear that has the file for some race; most have none and showed an empty list
                    if( armor.HasModel && Paths( armor ).Values.Any( Dalamud.DataManager.FileExists ) ) Items.Add( armor );
                }
            }
        }

        private Dictionary<string, string> Paths( ItemRowArmor item ) {
            var suffix = item.Suffix;
            var itemString = $"{suffix[0]}{item.Ids.Id:D4}";
            return SelectDataUtils.CharacterRaces.ToDictionary( x => x.Name, x => $"chara/human/{x.Id}/skeleton/{suffix}/{itemString}/{Prefix}_{x.Id}{itemString}.{Extension}" );
        }

        public override void LoadSelection( ItemRowArmor item, out Dictionary<string, string> loaded ) {
            loaded = SelectDataUtils.FileExistsFilter( Paths( item ) );
        }

        // ===== DRAWING ======

        protected override void DrawSelected() {
            Dialog.DrawPaths( Loaded, Selected.Name, SelectResultType.GameItem );
        }

        protected override bool CheckMatch( ItemRowArmor item, string searchInput ) => item.CheckMatch( searchInput );
    }
}