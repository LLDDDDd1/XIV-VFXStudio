using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System.Collections.Generic;
using System.Linq;
using VfxEditor.Parsing;
using VfxEditor.Parsing.Int;
using VfxEditor.Ui.NodeGraphViewer.Nodes;

namespace VfxEditor.Formats.KdbFormat.Nodes {
    public class KdbSlot : Slot {
        public readonly ConnectionType Type;
        public readonly Dictionary<Slot, KdbSlotData> Data = [];

        public KdbSlot( ConnectionType type, bool acceptMultiple = false ) : base( $"{type}", acceptMultiple ) {
            Type = type;
        }

        /// <summary>standalone: which input of an expression each connection is. The game's own files leave numbers out, and the expression
        /// asks for them by number, so they are kept and not counted anew.</summary>
        private readonly Dictionary<Slot, ParsedInt> Numbers = [];

        public int NumberOf( Slot target ) => Numbers.TryGetValue( target, out var number ) ? number.Value : 0;

        private bool Taken( int number, Slot except ) => GetConnections().Any( x => x != except && NumberOf( x ) == number );

        /// <summary>A new connection takes the first number that is free, so that another in place of one cut has its number.</summary>
        public override void Connect( Slot target ) {
            base.Connect( target );
            if( Numbers.TryGetValue( target, out var had ) && !Taken( had.Value, target ) ) return;
            var free = 0;
            while( Taken( free, target ) ) free++;
            Numbers[target] = new( "Input Number", value: free );
        }

        public override object Remember() => Numbers.ToDictionary( x => x.Key, x => x.Value.Value );

        public override void Recall( object state ) {
            Numbers.Clear();
            foreach( var (slot, number) in ( Dictionary<Slot, int> )state ) Numbers[slot] = new( "Input Number", value: number );
        }

        public override void DrawPopup( Slot target ) {
            if( AcceptMultiple && Numbers.TryGetValue( target, out var order ) ) {
                using var _ = ImRaii.PushId( "Number" );
                order.Draw();
                if( Standalone.Gui.Modern && ImGui.IsItemHovered() ) Standalone.Gui.SetTooltip( "公式按这个编号取值，从 0 开始¦The expression asks for its inputs by this number, from 0" );
                if( Taken( order.Value, target ) ) Standalone.Gui.TextDisabled( "和另一条连线的编号重复了¦Another connection has this number too" );
            }
            if( Data.TryGetValue( target, out var data ) ) {
                data.Draw();
                return;
            }

            var newData = new KdbSlotData();
            Data[target] = newData;
            newData.Draw();
        }

        public void Connect( Slot target, ParsedFnvHash name, double coeff, uint unknown, int number ) {
            Connect( target );
            Numbers[target] = new( "Input Number", value: number );
            Data[target] = new( name, coeff, unknown );
        }
    }

    public class KdbSlotData {
        public readonly ParsedFnvHash Name = new( "Name" );
        public readonly ParsedDouble Coeff = new( "Coefficient", 1 );
        public readonly ParsedUInt Unknown = new( "Unknown", 0 );

        public KdbSlotData() { }

        public KdbSlotData( ParsedFnvHash name, double coeff, uint unknown ) {
            Name = name;
            Coeff.Value = coeff;
            Unknown.Value = unknown;
        }

        public void Draw() {
            using var _ = ImRaii.PushId( "SlotData" );
            Name.Draw();
            Coeff.Draw();
            Unknown.Draw();
        }
    }
}
