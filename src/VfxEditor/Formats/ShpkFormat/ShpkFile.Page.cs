using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VfxEditor.Data.Command.ListCommands;
using VfxEditor.Formats.ShpkFormat.Keys;
using VfxEditor.Formats.ShpkFormat.Materials;
using VfxEditor.Formats.ShpkFormat.Nodes;
using VfxEditor.Formats.ShpkFormat.Shaders;
using static VfxEditor.Utils.ShaderUtils;

namespace VfxEditor.Formats.ShpkFormat {
    // What the page without tabs makes and changes
    public partial class ShpkFile {
        public bool HasMoreStages => Version >= HULL_DOMAIN_GEO_SHADERS_VERSION;
        public bool HasClusters => Version >= NODE_ALIAS_CLUSTER_VERSION;

        public ShpkShader NewShader( ShaderStage stage ) => new( stage, Version, DxVersion, true, ShaderFileType.Shpk, IsLegacy );

        /// <summary>After the others, so it takes no other's place.</summary>
        public ShpkMaterialParmeter NewParameter() {
            var made = new ShpkMaterialParmeter( this );
            made.Offset.Value = MaterialParameters.Count == 0 ? 0 : MaterialParameters.Max( p => p.EndSlot ) * 4;
            return made;
        }

        /// <summary>The package's keys and, in the same order, a node's values for them.</summary>
        public (List<ShpkKey> Keys, Func<ShpkNode, List<ShpkNodeKey>> Values)[] KeyGroups => [
            (SystemKeys, n => n.SystemKeys), (SceneKeys, n => n.SceneKeys), (MaterialKeys, n => n.MaterialKeys), (SubViewKeys, n => n.SubViewKeys) ];

        /// <summary>A node has as many values as the package has keys, or the file cannot be read again.</summary>
        public bool Fits( ShpkNode node ) => KeyGroups.All( g => g.Keys.Count == g.Values( node ).Count );

        /// <summary>
        /// The selector the game looks a node up by, made from its values. So it is for every node of the game's 50 packages:
        /// each kind of keys summed up with powers of 31, then the four sums the same way.
        /// </summary>
        public uint SelectorOf( ShpkNode node ) {
            var (all, power) = (0u, 1u);
            foreach( var (_, values) in KeyGroups ) {
                var (sum, step) = (0u, 1u);
                foreach( var value in values( node ) ) {
                    sum = unchecked( sum + value.Id.Value * step );
                    step = unchecked( step * 31 );
                }
                all = unchecked( all + sum * power );
                power = unchecked( power * 31 );
            }
            return all;
        }

        public ShpkNode NewNode() {
            var made = new ShpkNode();
            Fit( made );
            return made;
        }

        /// <summary>Gives a node the values it lacks, each the key's default, and takes away those too many.</summary>
        public ICommand Fit( ShpkNode node ) {
            var steps = new List<ICommand>();
            foreach( var (keys, values) in KeyGroups ) {
                var has = values( node );
                while( has.Count < keys.Count ) steps.Add( new ListAddCommand<ShpkNodeKey>( has, Value( keys[has.Count] ) ) );
                while( has.Count > keys.Count ) steps.Add( new ListRemoveCommand<ShpkNodeKey>( has, has[^1] ) );
            }
            return new CompoundCommand( steps );
        }

        public ShpkNode Copy( ShpkNode node ) {
            using var stream = new MemoryStream();
            node.Write( new BinaryWriter( stream ) );
            stream.Position = 0;
            return new( new BinaryReader( stream ), node.SystemKeys.Count, node.SceneKeys.Count, node.MaterialKeys.Count, node.SubViewKeys.Count );
        }

        private static ShpkNodeKey Value( ShpkKey key ) {
            var made = new ShpkNodeKey();
            made.Id.Value = key.DefaultValue.Value;
            return made;
        }

        /// <summary>A key of the package, and its default as the value of every node.</summary>
        public ICommand AddKey( List<ShpkKey> keys, ShpkKey key ) {
            var values = KeyGroups.First( g => g.Keys == keys ).Values;
            var at = keys.Count;
            var steps = new List<ICommand> { new ListAddCommand<ShpkKey>( keys, key ) };
            foreach( var node in Nodes ) if( values( node ).Count == at ) steps.Add( new ListAddCommand<ShpkNodeKey>( values( node ), Value( key ) ) );
            return new CompoundCommand( steps );
        }

        /// <summary>A key of the package, and every node's value for it.</summary>
        public ICommand DeleteKey( List<ShpkKey> keys, ShpkKey key ) {
            var values = KeyGroups.First( g => g.Keys == keys ).Values;
            var at = keys.IndexOf( key );
            var steps = new List<ICommand> { new ListRemoveCommand<ShpkKey>( keys, key ) };
            foreach( var node in Nodes ) if( at < values( node ).Count ) steps.Add( new ListRemoveCommand<ShpkNodeKey>( values( node ), values( node )[at] ) );
            return new CompoundCommand( steps );
        }
    }
}
