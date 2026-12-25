using System.Collections.Generic;
using System.IO;
using VfxEditor.AvfxFormat;
using VfxEditor.Parsing;
using VfxEditor;

namespace VfxEditor.Formats.AvfxFormat.Components {
    public abstract class AvfxLiteral<T, S> : AvfxDrawable where T : ParsedSimpleBase<S> {
        public readonly T Parsed;
        /// <summary>standalone: the value it is made with, for the reset buttons.</summary>
        public readonly S Default;

        public AvfxLiteral( string avfxName, T parsed ) : base( avfxName ) {
            Parsed = parsed;
            Default = parsed.Value;
        }

        public override string DisplayName => Parsed.Name;
        public override bool AtDefault => EqualityComparer<S>.Default.Equals( Parsed.Value, Default );
        public override ICommand ResetCommand() => AtDefault ? null : new ParsedSimpleCommand<S>( Parsed, Default );
        public override object Held => Parsed.Value;
        public override System.Type HeldType => typeof( S );
        public override void Hold( object value ) {
            if( !IsAssigned() ) CommandManager.Add( new Assign.AvfxAssignCommand( this, true ) );
            Parsed.Update( ( S )value );
        }

        public S Value {
            get => Parsed.Value;
            set {
                SetAssigned( true );
                Parsed.Value = value;
            }
        }

        public override void ReadContents( BinaryReader reader, int size ) => Parsed.Read( reader, size );

        public override void WriteContents( BinaryWriter writer ) => Parsed.Write( writer );

        protected override IEnumerable<AvfxBase> GetChildren() {
            yield break;
        }

        public override void Draw() {
            using var one = Standalone.EffectNames.For( this, Parsed.Name ); // standalone: named as on the Properties page
            // Unassigned
            AssignedCopyPaste( Parsed.Name );
            if( DrawAssignButton( Parsed.Name ) ) return;

            Parsed.Draw();

            DrawUnassignPopup( Parsed.Name );
        }
    }
}
