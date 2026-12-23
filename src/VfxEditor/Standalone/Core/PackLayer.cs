using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VfxEditor.Standalone.Core {
    /// <summary>
    /// The files of the mod being packed, while one of them is open in an editor: the preview shows the mod's own models,
    /// materials and textures before the game's. Only for looking; nothing is written.
    /// </summary>
    public static class PackLayer {
        /// <summary>A model of the mod. Option is the id of the option it is in, Label what to call it.</summary>
        public sealed record Model( string GamePath, string Local, string Option, string Label );

        private static readonly Dictionary<string, string> Files = new( StringComparer.OrdinalIgnoreCase );
        private static readonly Dictionary<string, List<string>> Named = new( StringComparer.OrdinalIgnoreCase );
        public static bool Active => Files.Count > 0;
        /// <summary>Every model of the mod, those of options that are not chosen too.</summary>
        public static List<Model> Models { get; private set; } = [];
        /// <summary>An option shown on top of what the mod starts with, so that its model can be looked at.</summary>
        public static string Worn { get; set; } = "";
        /// <summary>What the mod calls the parts of a model with an attribute (its Imc groups), by the model's game path; "" when nothing.</summary>
        public static Func<string, string, string> PartName { get; set; } = ( _, _ ) => "";
        /// <summary>Goes up when other files stand in.</summary>
        public static int Version { get; private set; }

        public static IEnumerable<string> GamePaths => Files.Keys;
        public static string Resolve( string gamePath ) => string.IsNullOrEmpty( gamePath ) || Files.Count == 0 ? null : Files.GetValueOrDefault( gamePath.Replace( '\\', '/' ).TrimStart( '/' ) );

        public static void Set( IReadOnlyDictionary<string, string> files, List<Model> models ) {
            Models = models;
            if( files.Count == Files.Count && files.All( f => Files.TryGetValue( f.Key, out var local ) && local == f.Value ) ) return;
            var changed = files.Where( f => Files.GetValueOrDefault( f.Key ) != f.Value ).Select( f => f.Key ).Concat( Files.Keys.Where( k => !files.ContainsKey( k ) ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
            Files.Clear();
            foreach( var (path, local) in files ) Files[path] = local;
            Version++;
            Plugin.TextureManager?.Forget( changed.Contains );
            Preview.MdlMaterials.Forget();
        }

        public static void Clear() { Worn = ""; if( Active || Models.Count > 0 ) Set( new Dictionary<string, string>(), [] ); }

        /// <summary>The mod's models that use a material, those shown now first.</summary>
        public static List<Model> Using( string material ) {
            var name = Path.GetFileName( material.Replace( '\\', '/' ) );
            return [.. Models.Where( m => Materials( m.Local ).Any( n => Path.GetFileName( n ).Equals( name, StringComparison.OrdinalIgnoreCase ) ) )
                .OrderByDescending( m => Resolve( m.GamePath ) == m.Local )];
        }

        private static List<string> Materials( string local ) {
            if( Named.TryGetValue( local, out var known ) ) return known;
            try { known = [.. ModelSwap.Materials( File.ReadAllBytes( local ) )]; }
            catch( Exception e ) { Dalamud.Error( e, $"Could not read {local}" ); known = []; }
            return Named[local] = known; // stored files never change: their name is their contents
        }
    }
}
