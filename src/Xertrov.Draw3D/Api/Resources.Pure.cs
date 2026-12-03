using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>A texture draw3d owns on the GPU. Loading happens in the background: until <see cref="IsReady"/> draws
///     using it are skipped. Dispose it when done; draws already recorded keep it alive until
///     they are drawn.</summary>
public interface IDraw3DTexture : IDisposable {
    /// <summary>Width in pixels (0 until known).</summary>
    int Width { get; }
    /// <summary>Height in pixels (0 until known).</summary>
    int Height { get; }
    /// <summary>The texture is on the GPU and draws use it.</summary>
    bool IsReady { get; }
    /// <summary>Why loading failed; null while loading or when ready.</summary>
    string? Error { get; }
}

/// <summary>A mesh draw3d owns on the GPU (immutable). Dispose it when done.</summary>
public interface IDraw3DMesh : IDisposable {
    /// <summary>The mesh is on the GPU and draws use it.</summary>
    bool IsReady { get; }
    /// <summary>Why creating it failed; null otherwise.</summary>
    string? Error { get; }
}

/// <summary>Options for <see cref="IDraw3DContext.LoadTexture(string, TextureOptions)"/>. Zero values are defaults.</summary>
public readonly record struct TextureOptions {
    /// <summary>True: no mipmaps (a texture always shown at its own size).</summary>
    public bool NoMips { get; init; }
    /// <summary>True: nearest-pixel sampling (pixel art); default bilinear.</summary>
    public bool PointFilter { get; init; }
    /// <summary>True: texture coordinates repeat; default clamp to the edge.</summary>
    public bool Wrap { get; init; }
    /// <summary>True: the pixels' colour is already multiplied by alpha.</summary>
    public bool Premultiplied { get; init; }
}

/// <summary>Pixels for <see cref="IDraw3DContext.CreateTexture(TextureData)"/>.</summary>
public readonly record struct TextureData {
    /// <summary>Width in pixels (1 to 8192; at most 4096² pixels total).</summary>
    public int Width { get; init; }
    /// <summary>Height in pixels (1 to 8192; at most 4096² pixels total).</summary>
    public int Height { get; init; }
    /// <summary>Rows top to bottom, 4 bytes per pixel in the order R, G, B, A (straight alpha):
    ///     <c>Width * Height * 4</c> bytes.</summary>
    public ReadOnlyMemory<byte> Rgba8 { get; init; }
    /// <summary>Sampling options.</summary>
    public TextureOptions Options { get; init; }
}

/// <summary>Whether a mesh is triangles or lines.</summary>
public enum MeshTopology {
    /// <summary>Every three indices (or positions) are a triangle.</summary>
    Triangles = 0,
    /// <summary>Every two indices (or positions) are a line, drawn with the style's thickness.</summary>
    Lines = 1,
}

/// <summary>Geometry for <see cref="IDraw3DContext.CreateMesh(MeshData)"/>, in the mesh's own space (a draw's transform
///     places it in game space, y down).</summary>
public sealed class MeshData {
    /// <summary>Vertex positions (at most 1 048 576).</summary>
    public required ReadOnlyMemory<Vector3> Positions { get; init; }
    /// <summary>Normals, one per position; empty = flat normals computed per triangle.</summary>
    public ReadOnlyMemory<Vector3> Normals { get; init; }
    /// <summary>Texture coordinates, one per position; empty = (0, 0).</summary>
    public ReadOnlyMemory<Vector2> Uvs { get; init; }
    /// <summary>Colours, one per position; empty = white.</summary>
    public ReadOnlyMemory<Color4> Colors { get; init; }
    /// <summary>Indices into the vertex arrays; empty = the positions in order.</summary>
    public ReadOnlyMemory<int> Indices { get; init; }
    /// <summary>Triangles or lines.</summary>
    public MeshTopology Topology { get; init; }
}
