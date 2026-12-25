using System;
using System.Collections.Generic;
using System.Linq;
using VfxEditor.AvfxFormat;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;
using VFXEditor.Formats.AvfxFormat.Curve;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// An effect as a graph: what each node can point at, by named slot. Connecting and cutting go through the editor's
    /// commands, one undo step each.
    /// </summary>
    public sealed class EffectLinks( AvfxFile file ) {
        /// <param name="Single">A new connection takes the place of the old one.</param>
        public sealed record Slot( string Name, Func<AvfxNode, bool> Accepts, List<(AvfxNode To, Action Cut)> Links, Action<AvfxNode> Connect, bool Single );

        private void Do( ICommand command ) => file.Command.AddAndExecute( command );

        private void Select<T>( AvfxNodeSelect<T> select, AvfxNode node ) where T : AvfxNode {
            if( !select.Literal.IsAssigned() ) Do( new AvfxAssignCommand( select.Literal, true ) );
            Do( new AvfxNodeSelectCommand<T>( select, ( T )node ) );
        }

        private Slot Pick<T>( string name, AvfxNodeSelect<T> select, AvfxBase part = null, AvfxBool enabled = null ) where T : AvfxNode =>
            new( name, n => n is T, select.Selected != null && part?.IsAssigned() != false && enabled?.Value != false ? [(select.Selected, () => Select( select, null ))] : [], n => { Switch( part, enabled ); Select( select, n ); }, true );

        private Slot PickFirst<T>( string name, AvfxNodeSelectList<T> select, AvfxBase part = null, AvfxBool enabled = null ) where T : AvfxNode {
            void Set( int i, AvfxNode node ) {
                if( !select.Literal.IsAssigned() ) Do( new AvfxAssignCommand( select.Literal, true ) );
                if( select.Selected.Count == 0 ) Do( new AvfxNodeSelectListAddCommand<T>( select ) );
                Do( new AvfxNodeSelectListCommand<T>( select, ( T )node, i ) );
            }
            var links = part?.IsAssigned() != false && enabled?.Value != false ? select.Selected.Select( ( n, i ) => (To: ( AvfxNode )n, Cut: ( Action )( () => Set( i, null ) )) ).Where( l => l.To != null ).ToList() : [];
            return new( name, n => n is T, links, n => { Switch( part, enabled ); Set( 0, n ); }, true );
        }

        private void Switch( AvfxBase part, AvfxBool enabled ) {
            if( part?.IsAssigned() == false ) Do( new AvfxAssignCommand( part, true, recurse: part is AvfxParticleAttribute ) );
            if( enabled != null && enabled.Value != true ) Do( new ParsedSimpleCommand<bool?>( enabled.Parsed, true ) );
        }

        private IEnumerable<AvfxTimelineItem> PlayedBy( AvfxEmitter emitter ) => file.Main.Timelines.SelectMany( t => t.Items ).Where( i => i.EmitterSelect.Selected == emitter );

        public IEnumerable<Slot> Slots( AvfxNode node ) {
            switch( node ) {
                case AvfxScheduler s: {
                    static void Link( AvfxSchedulerItem item, bool add ) { if( add ) item.TimelineSelect.Enable(); else item.TimelineSelect.Disable(); }
                    yield return new( "时间线 Timeline", n => n is AvfxTimeline, [.. s.Items.Where( i => i.TimelineSelect.Selected != null ).Select( i => (( AvfxNode )i.TimelineSelect.Selected, ( Action )( () => Do( new ListRemoveCommand<AvfxSchedulerItem>( s.Items, i, Link ) ) )) )], n => {
                        var item = new AvfxSchedulerItem( s, "Item", true );
                        Do( new ListAddCommand<AvfxSchedulerItem>( s.Items, item, Link ) );
                        Select( item.TimelineSelect, n );
                    }, false );
                    break;
                }
                case AvfxTimeline t:
                    yield return Pick( "绑定点 Binder", t.BinderSelect );
                    yield return new( "发射器 Emitter", n => n is AvfxEmitter, [.. t.Items.Where( i => i.EmitterSelect.Selected != null ).Select( i => (( AvfxNode )i.EmitterSelect.Selected, ( Action )( () => Do( new UiTimelineItemRemoveCommand( t.ItemSplit, i ) ) )) )], n => AddItem( t, i => Select( i.EmitterSelect, n ) ), false );
                    yield return new( "效果器 Effector", n => n is AvfxEffector, [.. t.Items.Where( i => i.EffectorSelect.Selected != null ).Select( i => (( AvfxNode )i.EffectorSelect.Selected, ( Action )( () => Do( new UiTimelineItemRemoveCommand( t.ItemSplit, i ) ) )) )], n => AddItem( t, i => Select( i.EffectorSelect, n ) ), false );
                    break;
                case AvfxEmitter e:
                    yield return new( "绑定点 Binder", n => n is AvfxBinder, [.. PlayedBy( e ).Where( i => i.BinderSelect.Selected != null ).GroupBy( i => i.BinderSelect.Selected ).Select( g => (( AvfxNode )g.Key, ( Action )( () => { foreach( var i in g ) Select( i.BinderSelect, null ); } )) )],
                        n => { foreach( var i in PlayedBy( e ).ToList() ) Select( i.BinderSelect, n ); }, true );
                    yield return Children( "粒子 Particle", e.Particles, e.ParticleSplit, i => i.ParticleSelect );
                    yield return Children( "子发射器 Emitter", e.Emitters, e.EmitterSplit, i => i.EmitterSelect, e );
                    yield return Pick( "效果器 Effector", e.EffectorSelect );
                    if( e.GetData() is AvfxEmitterDataModel model ) yield return Pick( "形状 Shape", model.ModelSelect );
                    break;
                case AvfxParticle p:
                    if( p.GetData() is AvfxParticleDataModel data ) yield return PickFirst( "模型 Model", data.ModelSelect );
                    if( p.GetData() is AvfxParticleDataLightModel light ) yield return Pick( "模型 Model", light.ModelSelect );
                    if( p.TC1.NodeSelects.OfType<AvfxNodeSelectList<AvfxTexture>>().FirstOrDefault() is { } first ) yield return PickFirst( "贴图 1 Texture", first, p.TC1, p.TC1.Enabled );
                    foreach( var (name, part, enabled) in new (string, AvfxParticleAttribute, AvfxBool)[] { ("贴图 2 Texture", p.TC2, p.TC2.Enabled), ("贴图 3 Texture", p.TC3, p.TC3.Enabled), ("贴图 4 Texture", p.TC4, p.TC4.Enabled), ("法线 Normal", p.TN, p.TN.Enabled), ("扭曲 Distortion", p.TD, p.TD.Enabled), ("反射 Reflection", p.TR, p.TR.Enabled), ("调色板 Palette", p.TP, p.TP.Enabled) } )
                        if( part.NodeSelects.OfType<AvfxNodeSelect<AvfxTexture>>().FirstOrDefault() is { } select ) yield return Pick( name, select, part, enabled );
                    break;
            }
        }

        private Slot Children<T>( string name, List<AvfxEmitterItem> items, UiEmitterSplitView split, Func<AvfxEmitterItem, AvfxNodeSelect<T>> select, AvfxNode not = null ) where T : AvfxNode =>
            new( name, n => n is T && n != not && ( not == null || !not.IsChildOf( n ) ), [.. items.Where( i => select( i ).Selected != null ).Select( i => (( AvfxNode )select( i ).Selected, ( Action )( () => Do( new AvfxItemSplitViewRemoveCommand<AvfxEmitterItem>( split, items, i ) ) )) )], n => {
                Do( new AvfxItemSplitViewAddCommand<AvfxEmitterItem>( split, items ) );
                var item = items[^1];
                Select( select( item ), n );
                Do( new ParsedSimpleCommand<bool?>( item.Enabled.Parsed, true ) );
            }, false );

        private void AddItem( AvfxTimeline timeline, Action<AvfxTimelineItem> fill ) {
            Do( new UiTimelineItemAddCommand( timeline.ItemSplit ) );
            var item = timeline.Items[^1];
            foreach( var part in new AvfxBase[] { item.Enabled, item.StartTime, item.EndTime, item.BinderIdx, item.EffectorIdx, item.EmitterIdx, item.Platform } ) if( !part.IsAssigned() ) Do( new AvfxAssignCommand( part, true ) );
            Do( new ParsedSimpleCommand<bool?>( item.Enabled.Parsed, true ) );
            // Beside others that never end it does not either
            var others = timeline.Items.Where( i => i != item && i.Enabled.Value == true ).ToList();
            Do( new ParsedSimpleCommand<int>( item.EndTime.Parsed, others.Count > 0 && others.All( i => i.EndTime.Value == -1 ) ? -1 : Math.Max( 60, timeline.Items.Max( i => i.EndTime.Value ) ) ) );
            // New parts hang where the others do.
            if( ( timeline.Items.Select( i => i.BinderSelect.Selected ).FirstOrDefault( b => b != null ) ?? file.Main.Binders.FirstOrDefault() ) is { } binder ) Select( item.BinderSelect, binder );
            fill( item );
        }

        /// <summary>Connects two nodes by a slot, or the first that fits.</summary>
        public bool Connect( AvfxNode from, AvfxNode to, string slot = null ) {
            var fits = Slots( from ).Where( s => s.Accepts( to ) && ( slot == null || s.Name == slot ) ).ToList();
            var chosen = fits.FirstOrDefault( s => s.Links.Count == 0 ) ?? fits.FirstOrDefault();
            if( from == to || chosen == null || chosen.Links.Any( l => l.To == to ) ) return false;
            file.Command.ExecuteAutomation( () => chosen.Connect( to ) );
            return true;
        }

        public void Cut( IEnumerable<Action> links ) {
            var all = links.ToList();
            if( all.Count > 0 ) file.Command.ExecuteAutomation( () => all.ForEach( cut => cut() ) );
        }

        /// <summary>Adds a node like the editor's "New", connected to another one when given.</summary>
        public AvfxNode Create( string kind, AvfxNode from = null, string slot = null ) {
            AvfxNode made = null;
            file.Command.ExecuteAutomation( () => {
                var before = EffectBatch.All( file ).ToHashSet();
                file.Import( kind switch {
                    "timeline" => file.TimelineView.GetDefaultPath(), "emitter" => file.EmitterView.GetDefaultPath(), "particle" => file.ParticleView.GetDefaultPath(), "effector" => file.EffectorView.GetDefaultPath(),
                    "binder" => file.BinderView.GetDefaultPath(), "texture" => file.TextureView.GetDefaultPath(), "model" => file.ModelView.GetDefaultPath(), _ => throw new ArgumentException( kind ),
                } );
                made = EffectBatch.All( file ).First( n => !before.Contains( n ) );
                if( from != null && Slots( from ).FirstOrDefault( s => s.Accepts( made ) && ( slot == null || s.Name == slot ) ) is { } fits ) fits.Connect( made );
            } );
            return made;
        }

        /// <summary>
        /// A set for gear: shown as long as the gear is worn, moving and turning with who wears it. New nodes end after 40 to 60
        /// frames, hang from the target and do not turn along, each a setting of its own that is easily missed.
        /// </summary>
        public AvfxNode CreateLasting() {
            AvfxNode particle = null;
            file.Command.ExecuteAutomation( () => {
                AvfxNode New( string path ) {
                    var before = EffectBatch.All( file ).ToHashSet();
                    file.Import( path );
                    return EffectBatch.All( file ).First( n => !before.Contains( n ) );
                }
                void Link( AvfxNode from, AvfxNode to ) => Slots( from ).First( s => s.Accepts( to ) ).Connect( to );
                static void Put( AvfxBase item, object value ) => item.Hold( value );
                void One( AvfxCurveData curve, float value ) {
                    if( !curve.IsAssigned() ) Do( new AvfxAssignCommand( curve, true, recurse: true ) );
                    Do( new ListSetCommand<AvfxCurveKey>( curve.Keys, [new AvfxCurveKey( curve, AvfxFormat.Enums.KeyType.Linear, 0, 1, 1, value )], curve.Cleanup ) );
                }
                var blank = file.Main.Particles.Count == 0;
                if( blank ) Put( file.Main.ClipBoxenabled, ( bool? )false ); // the new effect's box is half a metre: outside it all would vanish

                var timeline = file.Main.Timelines.FirstOrDefault();
                if( timeline == null ) {
                    timeline = ( AvfxTimeline )New( file.TimelineView.GetDefaultPath() );
                    Put( timeline.LoopStart, 0 );
                    if( file.Main.Schedulers.FirstOrDefault() is { } scheduler ) Link( scheduler, timeline );
                }
                // The wearer's root bone: it turns with them, which their place on the ground does not
                static bool Fits( AvfxBinder b ) => b.Life.Value == -1 && b.PropStart.IsAssigned() && b.PropStart.BindPointType.Value == AvfxFormat.Enums.BindPoint.Caster && b.PropStart.BindTargetPointType.Value == AvfxFormat.Enums.BindTargetPoint.ByName && b.PropStart.BindPointId.Value == 71;
                var binder = file.Main.Binders.FirstOrDefault( Fits );
                if( binder == null ) {
                    binder = ( AvfxBinder )New( file.BinderView.GetDefaultPath() );
                    if( !binder.PropStart.IsAssigned() ) Do( new AvfxAssignCommand( binder.PropStart, true, recurse: true ) );
                    Put( binder.Life, -1 );
                    Put( binder.PropStart.BindPointType, AvfxFormat.Enums.BindPoint.Caster );
                    Put( binder.PropStart.BindTargetPointType, AvfxFormat.Enums.BindTargetPoint.ByName );
                    Put( binder.PropStart.BindPointId, 71 );
                }
                var emitter = ( AvfxEmitter )New( file.EmitterView.GetDefaultPath() );
                Link( timeline, emitter );
                Put( timeline.Items[^1].EndTime, -1 );
                Select( timeline.Items[^1].BinderSelect, binder );
                if( !emitter.Life.IsAssigned() ) Do( new AvfxAssignCommand( emitter.Life, true ) );
                Put( emitter.Life.Value, -1f );
                Put( emitter.RotationDirectionBaseType, AvfxFormat.Enums.RotationDirectionBase.Z );
                One( emitter.CreateInterval, 10000 ); // one that stays, not one after another

                var made = ( AvfxParticle )New( file.ParticleView.GetDefaultPath() );
                particle = made;
                Link( emitter, made );
                var item = emitter.Particles[^1];
                Put( item.ParentInfluenceCoord, AvfxFormat.Enums.ParentInfluenceCoordOptions.AllAlways );
                Put( item.ParentInfluenceColor, AvfxFormat.Enums.ParentInfluenceColorOptions.None );
                foreach( var follow in new[] { item.InfluenceCoordPos, item.InfluenceCoordRot, item.InfluenceCoordScale } ) Put( follow, ( bool? )true );
                new EffectBatch( file, [made] ).Introduce();
                if( !made.Life.IsAssigned() ) Do( new AvfxAssignCommand( made.Life, true ) );
                Put( made.Life.Value, -1f );
                var texture = ( AvfxTexture )New( file.TextureView.GetDefaultPath() );
                Do( new ParsedSimpleCommand<string>( texture.Path.Parsed, "vfx/monster/m0640/texture/zmn_tm4t.atex" ) );
                Slots( made ).First( s => s.Name.StartsWith( "贴图 1" ) ).Connect( texture );
            } );
            return particle;
        }

        /// <summary>
        /// Makes nodes stay for good and go along with the character, with what shows them: a particle is gone with its emitter, and that
        /// with its place in the timeline. A bind point on the target goes to the wearer; one that is on the character already stays where it is.
        /// </summary>
        /// <returns>Whether anything had to change.</returns>
        public bool MakeLasting( IEnumerable<AvfxNode> nodes ) {
            var chosen = nodes.ToList();
            var all = new List<AvfxNode>( chosen );
            void With( AvfxNode node ) { if( node != null && !all.Contains( node ) ) all.Add( node ); }
            for( var i = 0; i < all.Count; i++ ) {
                foreach( var e in file.Main.Emitters ) if( e.Particles.Any( p => p.ParticleSelect.Selected == all[i] ) || e.Emitters.Any( c => c.EmitterSelect.Selected == all[i] ) ) With( e );
                if( all[i] is AvfxEmitter played ) foreach( var item in PlayedBy( played ) ) With( item.BinderSelect.Selected );
            }
            var before = file.ToBytes();
            file.Command.ExecuteAutomation( () => {
                static void Put( AvfxBase item, object value ) { if( !item.IsAssigned() || !Equals( item.Held, value ) ) item.Hold( value ); }
                void Forever( AvfxBase life, AvfxBase value ) { if( !life.IsAssigned() ) Do( new AvfxAssignCommand( life, true ) ); Put( value, -1f ); }
                foreach( var node in all ) {
                    switch( node ) {
                        case AvfxTimeline t: foreach( var item in t.Items ) Put( item.EndTime, -1 ); break;
                        case AvfxBinder b: {
                            Put( b.Life, -1 );
                            if( !b.PropStart.IsAssigned() ) Do( new AvfxAssignCommand( b.PropStart, true, recurse: true ) );
                            if( b.PropStart.BindPointType.Value == AvfxFormat.Enums.BindPoint.Caster ) break;
                            Put( b.PropStart.BindPointType, AvfxFormat.Enums.BindPoint.Caster );
                            Put( b.PropStart.BindTargetPointType, AvfxFormat.Enums.BindTargetPoint.ByName );
                            Put( b.PropStart.BindPointId, 71 );
                            break;
                        }
                        case AvfxEmitter e: {
                            Forever( e.Life, e.Life.Value );
                            foreach( var item in PlayedBy( e ) ) Put( item.EndTime, -1 );
                            foreach( var item in e.Particles.Concat( e.Emitters ) ) {
                                if( !all.Contains( item.IsParticle ? item.ParticleSelect.Selected : item.EmitterSelect.Selected ) ) continue;
                                // What stays must not be made again and again: once, as many as came out at a time
                                if( item.CreateTime.Value == 0 ) {
                                    if( e.CreateCount.IsAssigned() && e.CreateCount.Keys.Count > 0 ) Put( item.CreateCount, Math.Max( 1, ( int )e.CreateCount.Keys[0].Data.Value.Z ) );
                                    Put( item.CreateTime, 1 );
                                }
                                Put( item.ParentInfluenceCoord, AvfxFormat.Enums.ParentInfluenceCoordOptions.AllAlways );
                                foreach( var follow in new[] { item.InfluenceCoordPos, item.InfluenceCoordRot } ) Put( follow, ( bool? )true );
                            }
                            break;
                        }
                        case AvfxParticle p: Forever( p.Life, p.Life.Value ); break;
                    }
                }
            } );
            return !file.ToBytes().AsSpan().SequenceEqual( before );
        }

        /// <summary>A working chain: timeline, emitter and particle, using what is there already.</summary>
        public AvfxNode CreateSet() {
            AvfxNode particle = null;
            file.Command.ExecuteAutomation( () => {
                AvfxNode New( string path ) {
                    var before = EffectBatch.All( file ).ToHashSet();
                    file.Import( path );
                    return EffectBatch.All( file ).First( n => !before.Contains( n ) );
                }
                void Link( AvfxNode from, AvfxNode to ) => Slots( from ).First( s => s.Accepts( to ) ).Connect( to );
                var timeline = file.Main.Timelines.FirstOrDefault();
                if( timeline == null ) {
                    timeline = ( AvfxTimeline )New( file.TimelineView.GetDefaultPath() );
                    if( file.Main.Schedulers.FirstOrDefault() is { } scheduler ) Link( scheduler, timeline );
                }
                if( file.Main.Binders.Count == 0 ) {
                    // At the caster's feet.
                    var start = ( ( AvfxBinder )New( file.BinderView.GetDefaultPath() ) ).PropStart;
                    if( !start.IsAssigned() ) Do( new AvfxAssignCommand( start, true, recurse: true ) );
                    Do( new ParsedSimpleCommand<AvfxFormat.Enums.BindPoint>( start.BindPointType.Parsed, AvfxFormat.Enums.BindPoint.Caster ) );
                    Do( new ParsedSimpleCommand<AvfxFormat.Enums.BindTargetPoint>( start.BindTargetPointType.Parsed, AvfxFormat.Enums.BindTargetPoint.Origin ) );
                }
                var emitter = New( file.EmitterView.GetDefaultPath() );
                Link( timeline, emitter );
                particle = New( file.ParticleView.GetDefaultPath() );
                Link( emitter, particle );
                new EffectBatch( file, [particle] ).Introduce();
                var texture = ( AvfxTexture )New( file.TextureView.GetDefaultPath() );
                Do( new ParsedSimpleCommand<string>( texture.Path.Parsed, "vfx/monster/m0640/texture/zmn_tm4t.atex" ) );
                Slots( particle ).First( s => s.Name.StartsWith( "贴图 1" ) ).Connect( texture );
            } );
            return particle;
        }
    }
}
