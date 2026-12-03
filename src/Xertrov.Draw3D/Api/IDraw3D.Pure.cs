using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>draw3d's entry point, implemented by <c>Xertrov.Draw3D.Draw3DModule</c>. Get it with
///     <c>FhModuleHandle&lt;Draw3DModule&gt;</c>; keep every use of draw3d's types in methods that run only after
///     the handle resolved, so your mod still loads when draw3d is not installed (docs/api.md, "Referencing
///     draw3d").</summary>
public interface IDraw3D {
    /// <summary><see cref="ApiVersion.Major"/> of the loaded draw3d.</summary>
    int ApiMajor { get; }
    /// <summary><see cref="ApiVersion.Minor"/> of the loaded draw3d.</summary>
    int ApiMinor { get; }
    /// <summary>Whether draw3d is drawing.</summary>
    Draw3DStatus Status { get; }
    /// <summary>Why <see cref="Status"/> is <see cref="Draw3DStatus.Unavailable"/>; null otherwise.</summary>
    string? StatusReason { get; }
    /// <summary>The camera of the last rendered frame (any thread).</summary>
    IDraw3DCamera Camera { get; }

    /// <summary>Registers a frame source: <paramref name="draw"/> is called once per game update on the game
    ///     thread to record that update's draws, which stay on screen until the next update (also between ticks at
    ///     high frame rates). Dispose the result to stop. An exception from <paramref name="draw"/> disables that
    ///     source (logged once with <paramref name="owner"/>).</summary>
    /// <param name="owner">Your mod's name, for logs and the debug readout.</param>
    /// <param name="draw">Records the draws; must not keep the frame it is given.</param>
    IDisposable AddFrameSource(string owner, Action<IDraw3DFrame> draw);
    /// <inheritdoc cref="AddFrameSource(string, Action{IDraw3DFrame})"/>
    /// <param name="owner">Your mod's name, for logs and the debug readout.</param>
    /// <param name="draw">Records the draws.</param>
    /// <param name="order">Sources and scenes draw in ascending order (ties: registration order).</param>
    IDisposable AddFrameSource(string owner, Action<IDraw3DFrame> draw, int order);

    /// <summary>Creates a scene for retained objects (any thread).</summary>
    IDraw3DScene CreateScene(string owner);

    /// <summary>Loads a texture in the background (any thread): DDS (BC1-BC7, RGBA, with mips), PNG, JPEG, BMP or
    ///     TGA. A relative path is relative to the calling mod's folder.</summary>
    IDraw3DTexture LoadTexture(string path);
    /// <inheritdoc cref="LoadTexture(string)"/>
    IDraw3DTexture LoadTexture(string path, TextureOptions options);
    /// <summary>Creates a texture from pixels (any thread; the pixels are copied).</summary>
    IDraw3DTexture CreateTexture(TextureData data);
    /// <summary>Creates a mesh (any thread; the data is copied).</summary>
    IDraw3DMesh CreateMesh(MeshData data);
}
