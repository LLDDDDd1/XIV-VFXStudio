using Hexa.NET.ImGui;
using System;
using System.Numerics;

namespace Dalamud.Interface.Textures.TextureWraps {
    public interface IDalamudTextureWrap : IDisposable {
        ImTextureID Handle { get; }
        int Width { get; }
        int Height { get; }
        Vector2 Size => new( Width, Height );
    }
}

namespace Dalamud.Interface.Textures {
    using Dalamud.Interface.Textures.TextureWraps;

    public interface ISharedImmediateTexture {
        IDalamudTextureWrap GetWrapOrEmpty();
        IDalamudTextureWrap GetWrapOrDefault( IDalamudTextureWrap defaultWrap = null );
        bool TryGetWrap( out IDalamudTextureWrap texture, out Exception exception );
        System.Threading.Tasks.Task<IDalamudTextureWrap> RentAsync() => System.Threading.Tasks.Task.FromResult( GetWrapOrDefault() );
    }

    public enum RawImageFormat { R8G8B8A8Unorm = 28, B8G8R8A8Unorm = 87 }

    public readonly record struct RawImageSpecification( int Width, int Height, int Pitch, int DxgiFormat ) {
        public static RawImageSpecification Rgba32( int width, int height ) => new( width, height, width * 4, 28 );
        public static RawImageSpecification Bgra32( int width, int height ) => new( width, height, width * 4, 87 );
    }

    public readonly record struct GameIconLookup( uint iconId, bool itemHq = false, bool hiRes = true, string language = null ) {
        public uint IconId => iconId;
        public bool ItemHq => itemHq;
        public bool HiRes => hiRes;
        public static implicit operator GameIconLookup( uint iconId ) => new( iconId );
    }
}
