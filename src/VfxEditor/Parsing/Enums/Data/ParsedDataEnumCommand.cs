namespace VfxEditor.Parsing.Data {
    public class ParsedDataEnumCommand<T, S> : ICommand where S : class, IData {
        private readonly ParsedSimpleCommand<T> Command;
        private readonly IItemWithData<S> Item;
        private readonly S OldData;
        private readonly S NewData;

        public ParsedDataEnumCommand( ParsedSimpleCommand<T> command, IItemWithData<S> item ) {
            Command = command;
            Item = item;

            OldData = Item.GetData();
            OldData?.Disable();

            Item.UpdateData(); // Actually updates the data
            NewData = Item.GetData();
            if( NewData is AvfxFormat.AvfxData fresh && !ReferenceEquals( OldData, NewData ) ) Standalone.Core.DataDefaults.Fill( fresh ); // standalone: something to see
            // standalone: what the old and new types have in common keeps its values
            if( OldData is AvfxFormat.AvfxData before && NewData is AvfxFormat.AvfxData after ) Standalone.Core.DataCarry.Carry( before, after );
        }

        public void Redo() {
            OldData?.Disable();
            Command.Redo();
            Item.SetData( NewData );
            NewData?.Enable();
        }

        public void Undo() {
            NewData?.Disable();
            Command.Undo();
            Item.SetData( OldData );
            OldData?.Enable();
        }
    }
}
