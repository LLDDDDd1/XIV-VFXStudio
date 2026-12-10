using System.Collections.Generic;
using System.Runtime.CompilerServices;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;

namespace VfxEditor.Standalone.Editor {
    /// <summary>
    /// A particle's simple animation is turned on in two places: the "use simple animation" switch and the block itself on the
    /// animation page. Either one now brings the other along.
    /// </summary>
    public static class SimpleAnimSync {
        private static readonly ConditionalWeakTable<AvfxParticle, StrongBox<(bool On, bool There)>> Seen = [];

        public static void Check( AvfxParticle particle ) {
            var on = particle.SimpleAnimEnable.IsAssigned() && particle.SimpleAnimEnable.Value == true;
            var there = particle.Simple.IsAssigned();
            var box = Seen.GetValue( particle, _ => new( (on, there) ) );
            var (wasOn, wasThere) = box.Value;
            box.Value = (on, there);
            if( on && !wasOn && !there ) {
                CommandManager.Add( new AvfxAssignCommand( particle.Simple, true ) );
                box.Value = (on, true);
            }
            else if( there && !wasThere && !on ) {
                var commands = new List<ICommand>();
                if( !particle.SimpleAnimEnable.IsAssigned() ) commands.Add( new AvfxAssignCommand( particle.SimpleAnimEnable, true ) );
                commands.Add( new ParsedSimpleCommand<bool?>( particle.SimpleAnimEnable.Parsed, true ) );
                CommandManager.Add( new CompoundCommand( commands ) );
                box.Value = (true, there);
            }
        }
    }
}
