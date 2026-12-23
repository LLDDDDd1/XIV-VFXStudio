using System;
using System.Collections.Generic;

namespace VfxEditor.Standalone.Checks {
    /// <summary>
    /// The pages without tabs (Editor/FlatList) against the files they show: each part of a file has one row, a part added, moved
    /// or deleted from the page is one undo step, and after the undo the file is written the same to the byte.
    /// </summary>
    public static partial class FlatCheck {
        /// <summary>Each looks at game files, calls <c>wrong</c> for every problem and returns how many parts it looked at.</summary>
        public static readonly Dictionary<string, Func<Action<string>, int>> All = new() {
            ["phyb"] = Phyb, ["tmb"] = Tmb, ["shpk"] = Shpk, ["uld"] = Uld, ["small"] = Small,
        };

        /// <param name="names">Which ones; none for all.</param>
        public static int Run( IReadOnlyCollection<string> names, Action<string> say ) {
            var problems = 0;
            foreach( var (name, check) in All ) {
                if( names.Count > 0 && !System.Linq.Enumerable.Contains( names, name ) ) continue;
                var before = problems;
                var parts = check( text => { if( ++problems - before <= 20 ) say( $"FAIL {name}: {text}" ); } );
                say( $"{name}: {parts} parts, {problems - before} problems" );
            }
            return problems;
        }
    }
}
