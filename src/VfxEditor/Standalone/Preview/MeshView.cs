using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace VfxEditor.Standalone.Preview {
    /// <summary>
    /// Which pieces of the model on its own in the preview are shown. The list beside the picture and the model editor's page
    /// work on the same one, so what is hidden in one is hidden in the other.
    /// </summary>
    public sealed class MeshView {
        /// <summary>A mesh, or with Sub 0 and up one of its submeshes.</summary>
        public readonly record struct Id( int Mesh, int Sub );
        /// <summary>What can be shown and hidden: a submesh, or a mesh that has none.</summary>
        public sealed record Piece( Id Id, string Material, List<string> Attributes, int Triangles );

        public List<Piece> Pieces = [];
        public readonly HashSet<Id> Hidden = [];
        public int Lod;
        /// <summary>The one whose settings are shown.</summary>
        public Id? Chosen;
        /// <summary>The one under the mouse in a list (a mesh with Sub -1), marked in the picture, and the frame it was.</summary>
        public Id? Pointed;
        public int PointedAt;
        /// <summary>The model's game path, for what the mod calls its parts.</summary>
        public string Path = "";
        /// <summary>Which places' dyes its materials follow: 1 the first, 2 the second, 3 both, 0 none.</summary>
        public int Dyes;

        /// <summary>The model shown now, or null.</summary>
        public static MeshView Shown;

        private static readonly ConditionalWeakTable<object, MeshView> Known = [];
        /// <summary>The state kept for an open model.</summary>
        public static MeshView Of( object file ) => Known.GetOrCreateValue( file );

        public IEnumerable<Id> Of( int mesh ) => Pieces.Where( p => p.Id.Mesh == mesh ).Select( p => p.Id );
        public bool Has( Id id ) => id.Sub >= 0 ? !Hidden.Contains( id ) : Of( id.Mesh ).Any( p => !Hidden.Contains( p ) );
        private IEnumerable<Id> Within( Id id ) => id.Sub >= 0 ? [id] : Of( id.Mesh );

        public void All() => Hidden.Clear();
        public void None() { foreach( var p in Pieces ) Hidden.Add( p.Id ); }
        public void Toggle( Id id ) {
            var on = Has( id );
            foreach( var p in Within( id ).ToList() ) if( on ) Hidden.Add( p ); else Hidden.Remove( p );
        }
        public bool IsOnly( Id id ) => Pieces.Count > 1 && Pieces.All( p => Hidden.Contains( p.Id ) != ( id.Sub >= 0 ? p.Id == id : p.Id.Mesh == id.Mesh ) );
        /// <summary>Shows only this one; again shows all.</summary>
        public void Only( Id id ) {
            if( IsOnly( id ) ) { All(); return; }
            None();
            foreach( var p in Within( id ).ToList() ) Hidden.Remove( p );
        }

        public bool Marked( Id id, int frame ) => Pointed is { } p && frame - PointedAt <= 1 && ( p.Sub >= 0 ? p == id : p.Mesh == id.Mesh );

        /// <summary>The parts of a mesh by name: what the mod calls them, else their attributes.</summary>
        public string NameOf( Piece piece ) => string.Join( " + ", piece.Attributes.Select( a => Core.PackLayer.PartName( Path, a ) is { Length: > 0 } name ? name : null ).Where( n => n != null ).Distinct() );
    }
}
