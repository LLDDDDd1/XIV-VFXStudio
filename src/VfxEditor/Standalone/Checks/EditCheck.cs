using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VfxEditor.AvfxFormat;
using VfxEditor.Standalone.Core;
using VfxEditor.Standalone.Editor;
using VfxEditor.Standalone.Preview;
using VFXEditor.Formats.AvfxFormat.Curve;
using static VfxEditor.AvfxFormat.Enums;

namespace VfxEditor.Standalone.Checks {
    /// <summary>
    /// What went wrong for someone who made gear effects with this: models with their picture off by half, new shapes that
    /// show nothing, keys that could not be made, new nodes that end, two names for one setting.
    /// </summary>
    public static class EditCheck {
        /// <param name="blank">The effect with nothing in it.</param>
        /// <param name="read">Reads an effect from a file or the game.</param>
        public static int Run( string blank, Func<string, AvfxFile> read, IEnumerable<string> effects, string folder, Action<string> say, string blender = null ) {
            var problems = 0;
            void Wrong( string text ) { if( ++problems <= 40 ) say( $"FAIL {text}" ); }
            void Part( string name, Func<int> check ) {
                var before = problems;
                var looked = check();
                if( looked == 0 ) Wrong( $"{name}: looked at nothing" );
                say( $"{name}: {looked} looked at, {problems - before} problems" );
            }
            var others = effects.ToList();
            Part( "lasting", () => Lasting( blank, read, Wrong ) );
            Part( "made lasting", () => Changed( blank, read, Wrong ) );
            Part( "types", () => Types( blank, read, Wrong ) );
            Part( "keys", () => Keys( blank, read, Wrong ) );
            Part( "models", () => Models( others, read, folder, Wrong ) );
            if( blender != null ) Part( "through Blender", () => ThroughBlender( others, read, folder, blender, Wrong ) );
            Part( "names", () => Names( blank, others, read, Wrong ) );
            return problems;
        }

        private static bool Same( byte[] a, byte[] b ) => a.AsSpan().SequenceEqual( b );

        /// <summary>One particle, always there, following its wearer; one step to undo; a second set uses what the first made.</summary>
        private static int Lasting( string blank, Func<string, AvfxFile> read, Action<string> wrong ) {
            var file = read( blank );
            var before = file.ToBytes();
            var particle = ( AvfxParticle )new EffectLinks( file ).CreateLasting();
            var made = file.ToBytes();
            var runtime = new AvfxRuntime( file );
            for( var f = 0; f < 3000; f++ ) {
                runtime.Step();
                if( f >= 5 && runtime.Particles.Count != 1 ) { wrong( $"{runtime.Particles.Count} particles at frame {f}" ); break; }
            }
            var binder = file.Main.Binders.Single().PropStart;
            if( binder.BindPointType.Value != BindPoint.Caster || binder.BindTargetPointType.Value != BindTargetPoint.ByName || binder.BindPointId.Value != 71 ) wrong( "does not hang from the wearer's root bone" );
            var item = file.Main.Emitters.Single().Particles.Single();
            if( item.ParentInfluenceCoord.Value != ParentInfluenceCoordOptions.AllAlways || item.InfluenceCoordPos.Value != true || item.InfluenceCoordRot.Value != true ) wrong( "does not follow its emitter" );
            if( particle.TC1.Enabled.Value != true ) wrong( "has no picture" );
            Reread( file, wrong );
            new EffectLinks( file ).CreateLasting();
            if( file.Main.Timelines.Count != 1 || file.Main.Binders.Count != 1 || file.Main.Particles.Count != 2 ) wrong( "a second set does not share the timeline and the bind point" );
            Undo( file );
            if( !Same( file.ToBytes(), made ) ) wrong( "the second set does not undo" );
            Undo( file );
            if( !Same( file.ToBytes(), before ) ) wrong( "the set does not undo" );
            return 1;
        }

        /// <summary>Single new nodes, joined and made lasting by the particle alone; then what comes out again and again.</summary>
        private static int Changed( string blank, Func<string, AvfxFile> read, Action<string> wrong ) {
            var looked = 0;
            foreach( var again in new[] { false, true } ) {
                looked++;
                var file = read( blank );
                var links = new EffectLinks( file );
                var particle = ( AvfxParticle )links.CreateSet();
                var emitter = file.Main.Emitters.Single();
                if( again ) emitter.Particles.Single().CreateTime.Value = 0;
                file.Main.Binders[0].PropStart.BindPointType.Value = BindPoint.Target;
                file.Main.ClipBoxenabled.Value = false;
                var before = file.ToBytes();
                if( !links.MakeLasting( [particle] ) ) wrong( "nothing was made lasting" );
                var made = file.ToBytes();
                var runtime = new AvfxRuntime( file );
                var many = 0;
                for( var f = 0; f < 3000; f++ ) {
                    runtime.Step();
                    if( f == 5 ) many = runtime.Particles.Count;
                    if( f >= 5 && ( many == 0 || runtime.Particles.Count != many ) ) { wrong( $"made lasting: {runtime.Particles.Count} particles at frame {f}, {many} at first" ); break; }
                }
                if( file.Main.Binders[0].PropStart is not { BindPointType.Value: BindPoint.Caster, BindPointId.Value: 71 } ) wrong( "made lasting it is still on the target" );
                Reread( file, wrong );
                if( links.MakeLasting( [particle] ) ) wrong( "made lasting twice it changes again" );
                if( !Same( file.ToBytes(), made ) ) wrong( "the second time did something" );
                var beside = links.Create( "emitter", file.Main.Timelines[0] );
                if( file.Main.Timelines[0].Items.Last().EndTime.Value != -1 ) wrong( "a new entry beside lasting ones ends" );
                Undo( file );
                while( !Same( file.ToBytes(), before ) && file.Command.CanUndo ) Undo( file );
                if( !Same( file.ToBytes(), before ) ) wrong( "making lasting does not undo" );
            }
            return looked;
        }

        private static void Reread( AvfxFile file, Action<string> wrong ) {
            var bytes = file.ToBytes();
            var again = new AvfxFile( new BinaryReader( new MemoryStream( bytes ) ), false );
            if( !Same( again.ToBytes(), bytes ) ) wrong( "saved and read again it is another" );
            again.Dispose();
        }

        private static void Undo( AvfxFile file ) { CommandManager.Push( file.Command ); CommandManager.Undo(); CommandManager.Pop(); }
        private static void Redo( AvfxFile file ) { CommandManager.Push( file.Command ); CommandManager.Redo(); CommandManager.Pop(); }

        /// <summary>A particle changed to every type has sizes other than nothing, and the change undoes.</summary>
        private static int Types( string blank, Func<string, AvfxFile> read, Action<string> wrong ) {
            var file = read( blank );
            var particle = ( AvfxParticle )new EffectLinks( file ).CreateLasting();
            var looked = 0;
            foreach( var type in Enum.GetValues<ParticleType>() ) {
                var kind = EffectFields.Of( [particle] ).First( f => f.Path == "PrVT" ).Items[0];
                if( Equals( kind.Held, type ) ) continue;
                var before = file.ToBytes();
                file.Command.ExecuteAutomation( () => EffectFields.Set( kind, ( int )type ) );
                var after = file.ToBytes();
                looked++;
                if( particle.GetData() is { } data ) foreach( var part in EffectBatch.Children( data ) ) {
                    var tag = part.GetAvfxName();
                    if( tag is not ("SS" or "RF" or "WID" or "Ang" or "Len" or "Wdt" or "Wd" or "WB" or "RB" or "RE" or "Cnt" or "PnC") || data is AvfxParticleDataQuad or AvfxParticleDataDisc && tag == "SS" ) continue;
                    var value = part is AvfxCurveData curve ? curve.IsAssigned() && curve.Keys.Count > 0 ? curve.Keys[0].Data.Value.Z : 0 : EffectFields.Number( part.Held );
                    if( value <= 0 || !part.IsAssigned() ) wrong( $"{type}: {tag} is {value}" );
                }
                Reread( file, t => wrong( $"{type}: {t}" ) );
                Undo( file );
                if( !Same( file.ToBytes(), before ) ) wrong( $"{type}: does not undo" );
                Redo( file );
                if( !Same( file.ToBytes(), after ) ) wrong( $"{type}: does not redo" );
                Undo( file );
            }
            return looked;
        }

        /// <summary>A value that was not in the file gets keys, also of nothing; a change is for one key, or for all.</summary>
        private static int Keys( string blank, Func<string, AvfxFile> read, Action<string> wrong ) {
            var file = read( blank );
            var particle = ( AvfxParticle )new EffectLinks( file ).CreateLasting();
            var looked = 0;
            foreach( var field in EffectFields.Of( [particle] ).Where( f => f.Kind == EffectFields.Kind.Curve && EffectFields.RestKnown( f ) ).ToList() ) {
                if( EffectFields.Axes( field.Items[0] ) is not [{ } curve, ..] ) continue;
                if( EffectFields.Keyed( curve ) || EffectFields.DriverOf( field.Items[0], 0 ) != 0 ) continue;
                looked++;
                var before = file.ToBytes();
                var rest = EffectFields.RestOf( field, curve );
                var property = field.Items[0];
                (AvfxNode, AvfxBase, AvfxCurveData, float)[] one = [(particle, property, curve, rest)];
                string Now() => string.Join( " ", curve.Keys.Select( k => $"{( int )k.Time.Value}:{k.Data.Value.Z:0.##}" ) );
                void Want( string text, string what ) { if( Now() != text ) wrong( $"{field.Path}: {what}: {Now()}, not {text}" ); }
                new EffectBatch( file, [] ).AddKeys( one, 0 );
                Want( $"0:{rest}", "a key at the start" );
                new EffectBatch( file, [] ).AddToCurves( one, 2, ( _, _ ) => 30 );
                Want( $"0:{rest} 30:{rest + 2}", "changed at frame 30" );
                new EffectBatch( file, [] ).AddToCurves( one, 1, ( _, _ ) => 30 );
                Want( $"0:{rest} 30:{rest + 3}", "changed there again" );
                new EffectBatch( file, [] ).AddToCurves( one, 1, ( _, _ ) => 30, whole: true );
                Want( $"0:{rest + 1} 30:{rest + 4}", "all of it" );
                for( var i = 0; i < 4; i++ ) Undo( file );
                if( !Same( file.ToBytes(), before ) ) wrong( $"{field.Path}: does not undo" );
                new EffectBatch( file, [] ).AddKeys( one, 150 );
                Want( $"0:{rest} 150:{rest}", "a first key at frame 150" );
                Undo( file );
            }
            return looked;
        }

        /// <summary>A model out and in again: this program's own as it is, one from Blender moved by half, and what is missing is said.</summary>
        private static int Models( List<string> effects, Func<string, AvfxFile> read, string folder, Action<string> wrong ) {
            Directory.CreateDirectory( folder );
            var looked = 0;
            foreach( var path in effects ) {
                if( looked >= 12 ) break;
                var file = read( path );
                if( file?.Main.Models.FirstOrDefault( m => m.Indexes.Indexes.Count > 0 ) is not { } model ) continue;
                looked++;
                // In the order of the triangles: a file may store the corners in another
                List<Vector2> Corners() => [.. model.Indexes.Indexes.SelectMany( t => new[] { t.I1, t.I2, t.I3 } ).Select( i => model.Vertexes.Vertexes[i].Uv1 )];
                bool Alike( List<Vector2> a, List<Vector2> b, float by ) => a.Count == b.Count && a.Zip( b ).All( p => Near( p.First, p.Second + new Vector2( by ) ) );
                static bool Near( Vector2 x, Vector2 y ) => Vector2.Distance( x, y ) < 0.002f;
                var start = Corners();
                var bytes = file.ToBytes();
                var name = Path.Combine( folder, $"model{looked}.gltf" );
                VfxEditor.Utils.Gltf.GltfModel.ExportModel( model, name );
                var found = ModelImport.Look( name );
                if( found.Problem.Length > 0 ) { wrong( $"{path}: {found.Problem}" ); continue; }
                if( !found.Sure || found.Ordinary ) wrong( $"{path}: its own export is not known" );
                file.Command.ExecuteAutomation( () => ModelImport.Put( model, name, false ) );
                if( !Alike( Corners(), start, 0 ) ) wrong( $"{path}: its own export came back with other UVs ({start.Count} corners, {Corners().Count} after)" );
                Undo( file );
                if( !Same( file.ToBytes(), bytes ) ) wrong( $"{path}: importing does not undo" );
                // As Blender would have it: another material
                var other = Path.Combine( folder, $"blender{looked}.gltf" );
                File.WriteAllText( other, File.ReadAllText( name ).Replace( ModelImport.GameUvMark, "Material" ) );
                if( ModelImport.Look( other ).Sure ) wrong( $"{path}: another program's file is taken for its own" );
                file.Command.ExecuteAutomation( () => ModelImport.Put( model, other, true ) );
                if( !Alike( Corners(), start, -0.5f ) ) wrong( $"{path}: ordinary UVs are not moved by half" );
                Undo( file );
                var bare = Path.Combine( folder, $"bare{looked}.gltf" );
                File.WriteAllText( bare, File.ReadAllText( other ).Replace( "\"TANGENT\"", "\"_TANGENT\"" ) );
                if( !ModelImport.Look( bare ).Problem.Contains( "切线" ) ) wrong( $"{path}: missing tangents are not said: {ModelImport.Look( bare ).Problem}" );
            }
            return looked;
        }

        /// <summary>Exported, opened in Blender, exported there with its tangents, and put in again without a change to the UVs or the number of faces.</summary>
        private static int ThroughBlender( List<string> effects, Func<string, AvfxFile> read, string folder, string blender, Action<string> wrong ) {
            Directory.CreateDirectory( folder );
            var models = new List<(string Path, AvfxFile File, AvfxModel Model)>();
            foreach( var path in effects ) {
                if( models.Count >= 12 ) break;
                if( read( path ) is { } file && file.Main.Models.FirstOrDefault( m => m.Indexes.Indexes.Count > 0 ) is { } model ) models.Add( (path, file, model) );
            }
            for( var i = 0; i < models.Count; i++ ) VfxEditor.Utils.Gltf.GltfModel.ExportModel( models[i].Model, Path.Combine( folder, $"out{i}.gltf" ) );
            var script = Path.Combine( folder, "through.py" );
            File.WriteAllText( script, """
                import bpy, sys
                folder, count = sys.argv[-2], int(sys.argv[-1])
                for i in range(count):
                    bpy.ops.wm.read_factory_settings(use_empty=True)
                    bpy.ops.import_scene.gltf(filepath=f"{folder}/out{i}.gltf")
                    bpy.ops.export_scene.gltf(filepath=f"{folder}/back{i}.glb", export_format="GLB", export_tangents=True)
                """ );
            var start = new System.Diagnostics.ProcessStartInfo( blender ) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach( var argument in new[] { "--background", "--factory-startup", "--python", script, "--", folder, $"{models.Count}" } ) start.ArgumentList.Add( argument );
            using var run = System.Diagnostics.Process.Start( start );
            var errors = run.StandardError.ReadToEndAsync();
            var output = run.StandardOutput.ReadToEnd();
            run.WaitForExit();
            for( var i = 0; i < models.Count; i++ ) {
                var (path, file, model) = models[i];
                var back = Path.Combine( folder, $"back{i}.glb" );
                if( !File.Exists( back ) ) { wrong( $"{path}: Blender gave nothing back: {( output + errors.Result )[^Math.Min( 600, ( output + errors.Result ).Length )..]}" ); break; }
                var found = ModelImport.Look( back );
                if( found.Problem.Length > 0 ) { wrong( $"{path}: {found.Problem}" ); continue; }
                if( !found.Sure || found.Ordinary ) wrong( $"{path}: after Blender it is not known as this program's" );
                HashSet<(int, int)> Uvs() => [.. model.Indexes.Indexes.SelectMany( t => new[] { t.I1, t.I2, t.I3 } ).Select( n => model.Vertexes.Vertexes[n].Uv1 ).Select( v => (( int )MathF.Round( v.X * 200 ), ( int )MathF.Round( v.Y * 200 )) )];
                var (faces, uvs) = (model.Indexes.Indexes.Count, Uvs());
                file.Command.ExecuteAutomation( () => ModelImport.Put( model, back, found.Ordinary ) );
                var after = Uvs();
                if( after.Any( a => !uvs.Any( b => Math.Abs( a.Item1 - b.Item1 ) <= 1 && Math.Abs( a.Item2 - b.Item2 ) <= 1 ) ) ) wrong( $"{path}: other UVs after Blender" );
                if( model.Indexes.Indexes.Count != faces ) wrong( $"{path}: {faces} faces, {model.Indexes.Indexes.Count} after Blender" );
            }
            return models.Count;
        }

        /// <summary>The old pages' labels against the Properties page's, for every plain setting.</summary>
        private static int Names( string blank, List<string> effects, Func<string, AvfxFile> read, Action<string> wrong ) {
            var seen = new Dictionary<string, string>();
            foreach( var path in effects.Prepend( blank ) ) {
                var file = read( path );
                if( file == null ) continue;
                List<AvfxBase> parts = [file.Main, .. EffectBatch.All( file ).Where( n => n is not (AvfxTexture or AvfxModel) )];
                foreach( var part in parts ) {
                    var fields = EffectFields.Of( [part] ).Concat( EffectFields.Entries( part ).SelectMany( e => EffectFields.OfEntry( ( AvfxNode )part, e.Entry, "" ) ) );
                    foreach( var field in fields.Where( f => f.Kind == EffectFields.Kind.Curve || f.Items.Length == 1 && f.Kind is EffectFields.Kind.Numbers or EffectFields.Kind.Choice or EffectFields.Kind.Switch or EffectFields.Kind.Named ) ) {
                        // Of a colour the part: the old page has it under the colour. A place, and the size and turn of a UV set, say where they are here and by their heading there
                        if( field.Path.EndsWith( "Pos" ) || field.Path.StartsWith( "UvSt" ) && field.Path[^3..] is "Scl" or "Rot" ) continue;
                        var item = field.Items[0] is AvfxCurveColor && field.Items.Length > 1 ? field.Items[1] : field.Items[0];
                        var english = item.DisplayName;
                        if( string.IsNullOrEmpty( english ) || english.StartsWith( "##" ) || field.Together is { Length: > 0 } || !seen.TryAdd( $"{part.GetType().Name} {field.Path} {english}", "" ) ) continue;
                        var old = EffectNames.Of( item, english );
                        if( old != field.Name && !field.Name.EndsWith( " · " + old ) ) wrong( $"{part.GetType().Name} {field.Path}: “{old}” on the old page, “{field.Name}” in Properties" );
                    }
                }
            }
            return seen.Count;
        }
    }
}
