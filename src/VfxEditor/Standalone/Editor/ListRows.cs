using System;
using System.Collections.Generic;
using System.IO;
using VfxEditor.Data.Command.ListCommands;

namespace VfxEditor.Standalone.Editor {
    /// <summary>What a <see cref="FlatRow"/> of a plain list can do, each one undo step.</summary>
    public static class ListRows {
        public static FlatRow In<T>( this FlatRow row, List<T> list, int index, bool moves = true ) where T : class {
            var item = list[index];
            row.Item = item;
            row.Delete = () => CommandManager.Add( new ListRemoveCommand<T>( list, item ) );
            if( moves ) (row.List, row.Index, row.Move) = (list, index, ( from, to ) => CommandManager.Add( new ListMoveCommand<T>( list, list[from], list[to] ) ));
            return row;
        }

        /// <param name="at">Where to; at the end when left out.</param>
        public static T Add<T>( List<T> list, T item, int at = -1 ) where T : class {
            CommandManager.Add( new ListAddCommand<T>( list, item, at < 0 ? list.Count : at ) );
            return item;
        }

        /// <summary>A second one with the same values, by way of the bytes.</summary>
        public static T Copy<T>( Action<BinaryWriter> write, T made, Action<T, BinaryReader> read ) {
            using var stream = new MemoryStream();
            write( new BinaryWriter( stream ) );
            stream.Position = 0;
            read( made, new BinaryReader( stream ) );
            return made;
        }
    }
}
