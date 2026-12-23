using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace VfxEditor.Standalone.Preview {
    /// <summary>A model put into the preview scene by hand (a mod's .mdl, a glTF): to check an effect against it.</summary>
    public sealed class SceneProp {
        public string Name = "";
        public string Source = "";
        public CharacterModel Model;
        public Vector3 Position;
        /// <summary>Degrees, around X, Y, Z.</summary>
        public Vector3 Rotation;
        public float Scale = 1;
        public bool Visible = true;
        /// <summary>Follows the character (moves with the caster) rather than standing in the world.</summary>
        public bool OnCharacter;
        public Matrix4x4[] Bones;
        /// <summary>Which pieces are shown, when it is looked at on its own.</summary>
        public MeshView View;

        public Matrix4x4 World => Matrix4x4.CreateScale( Scale )
            * Matrix4x4.CreateFromYawPitchRoll( Rotation.Y * MathF.PI / 180, Rotation.X * MathF.PI / 180, Rotation.Z * MathF.PI / 180 )
            * Matrix4x4.CreateTranslation( Position );
    }

    public static class SceneProps {
        public static readonly List<SceneProp> All = [];

        /// <summary>A model file (.mdl, glTF, FBX, OBJ) or a game path, or a .mdl's bytes with the name it goes by.</summary>
        public static SceneProp Add( string path, byte[] data = null, MeshView view = null ) {
            var model = data != null || path.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase )
                ? MdlGeometry.FromBytes( data ?? ( File.Exists( path ) ? File.ReadAllBytes( path ) : Dalamud.GameFileExists( path ) ? Dalamud.DataManager.GetFile( path ).Data : throw new FileNotFoundException( $"找不到模型 / model not found: {path}" ) ), path, null, view )
                : CharacterModel.Load( path );
            if( model.Triangles.Count == 0 ) throw new InvalidDataException( "模型是空的 / the model is empty" );
            var prop = new SceneProp {
                Name = Path.GetFileName( path ), Source = path, Model = model, View = view,
                Bones = [.. Enumerable.Repeat( Matrix4x4.Identity, Math.Max( 1, model.SkinBones.Count ) )],
                // Beside the character, so both are seen
                Position = All.Count == 0 ? new Vector3( 1.2f, 0, 0 ) : All[^1].Position + new Vector3( 1.2f, 0, 0 ),
            };
            All.Add( prop );
            return prop;
        }
    }
}
