using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Editor;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// What a particle's shape starts with when its type changes. Made with nothing in it a decal has size 0 and a ring no width, so
    /// nothing is seen and nothing says why. These are the values the game's own effects have (counted from a quarter of them);
    /// where theirs would hide a new particle (a ring as wide as its radius, a ribbon tied to a target) the plain one is taken.
    /// </summary>
    public static class DataDefaults {
        private static readonly Dictionary<Type, Dictionary<string, float>> Values = new() {
            [typeof( AvfxParticleDataDecal )] = Read( "SS=1" ),
            [typeof( AvfxParticleDataDecalRing )] = Read( "SS=1 RF=1 WID=0.1" ),
            [typeof( AvfxParticleDataDisc )] = Read( "PrtC=1 PCnU=3 PCnV=25 PIFU=0 Ang=6.2831855 RB=1 RE=1 WB=0.5 WE=0.5" ),
            [typeof( AvfxParticleDataLaser )] = Read( "Len=5 Wdt=0.3" ),
            [typeof( AvfxParticleDataLine )] = Read( "LnCT=0 Len=1" ),
            [typeof( AvfxParticleDataPolygon )] = Read( "Cnt=6" ),
            [typeof( AvfxParticleDataPolyline )] = Read( "LnCT=0 NBBA=2 BWpT=0 PnC=16 PnCC=8 PnED=0 bEdg=0 bNtB=0 BdWp=0 bCtg=0 bCtr=0 TagN=0 bSpl=0 bLcl=0 Len=1 Wd=0.3 WdB=1 WdC=1 WdE=1" ),
            [typeof( AvfxParticleDataPowder )] = Read( "bLgt=0 LgtT=1 CnOf=0.5" ),
            [typeof( AvfxParticleDataQuad )] = Read( "SS=0 bMP=0" ),
            [typeof( AvfxParticleDataWindmill )] = Read( "WUvT=0" ),
            [typeof( AvfxParticleDataModel )] = Read( "MNRv=0 MNRt=0 MNRi=0 FrsT=0 DLT=0 PLT=0 bLgt=0 bShp=0 FrC=1" ),
            [typeof( AvfxParticleDataModelSkin )] = Read( "FrC=1 SEM=1 EEM=1" ),
        };

        private static Dictionary<string, float> Read( string text ) => text.Split( ' ' ).Select( x => x.Split( '=' ) ).ToDictionary( x => x[0], x => float.Parse( x[1], CultureInfo.InvariantCulture ) );

        /// <summary>Fills in a shape just made. Not an edit of its own: it is part of the change of type.</summary>
        public static void Fill( AvfxBase data ) {
            if( !Values.TryGetValue( data.GetType(), out var values ) ) return;
            foreach( var part in EffectBatch.Children( data ) ) {
                if( !values.TryGetValue( part.GetAvfxName(), out var value ) ) continue;
                switch( part ) {
                    case AvfxCurveData curve:
                        curve.SetAssigned( true );
                        foreach( var one in new AvfxBase[] { curve.PreBehavior, curve.PostBehavior, curve.Random, curve.KeyList } ) one.SetAssigned( true );
                        curve.Keys.Clear();
                        curve.Keys.Add( new AvfxCurveKey( curve, KeyType.Linear, 0, 1, 1, value ) );
                        break;
                    case AvfxBool flag: flag.Value = value != 0; break;
                    case AvfxInt number: number.Value = ( int )value; break;
                    case AvfxFloat number: number.Value = value; break;
                    default: Choose( part, ( int )value ); break;
                }
            }
        }

        private static void Choose( AvfxBase part, int value ) {
            if( part.HeldType is not { IsEnum: true } type ) return;
            part.GetType().GetProperty( "Value" )!.SetValue( part, Enum.ToObject( type, value ) ); // writes it as there too
        }
    }
}
