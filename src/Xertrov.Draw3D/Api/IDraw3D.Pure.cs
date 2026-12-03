using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>draw3d's entry point, implemented by <c>Xertrov.Draw3D.Draw3DModule</c>. Get it with
///     <c>FhModuleHandle&lt;Draw3DModule&gt;</c>; keep every use of draw3d's types in methods that run only after
///     the handle resolved, so your mod still loads when draw3d is not installed (docs/api.md, "Referencing
///     draw3d"). Consumers never implement draw3d's interfaces: members may be added to them within API major 1.</summary>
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
    /// <summary>Where <paramref name="anchor"/> is now, in game space (its offset included), read from the game the
    ///     same way draws resolve it. False when the anchor's target is absent. Game's main thread only (frame
    ///     sources, game updates, ImGui rendering).</summary>
    bool TryResolve(Anchor anchor, out Vector3 position);
    /// <summary>The size of <paramref name="text"/> drawn at <paramref name="sizePx"/> (line height; 0 or less = 18),
    ///     in draw3d pixels: pixels of a 1080-line target, so the same numbers at any resolution. Multiply by
    ///     <c>Camera.OutputRect.Size.Y / 1080</c> for window pixels. Newlines start new lines. Any thread.</summary>
    Vector2 MeasureText(string text, float sizePx);
    /// <summary>The size of the plate <see cref="IDraw3DFrame.Label(Vector3, string, LabelStyle)"/> draws for
    ///     <paramref name="text"/> and <paramref name="style"/> (padding, stripe and second line included), in draw3d
    ///     pixels like <see cref="MeasureText"/>. The plate's centre sits <see cref="LabelStyle.LiftPx"/> above the
    ///     anchor. Any thread.</summary>
    Vector2 MeasureLabel(string text, LabelStyle style);

    /// <summary>Creates your mod's context (any thread; once per mod is enough). Frame sources, scenes, textures and
    ///     meshes are made through it; disposing it removes and frees all of them.</summary>
    /// <param name="owner">Your mod's name, for logs and the debug readout (e.g. the manifest id).</param>
    /// <param name="modFolder">Your mod's folder (<c>FhModContext.Paths.ModDir.FullName</c>); relative texture
    ///     paths are resolved against it.</param>
    IDraw3DContext CreateContext(string owner, string modFolder);
}

/// <summary>One consumer's handle on draw3d: everything made through it belongs to it. Safe from any thread.</summary>
public interface IDraw3DContext : IDisposable {
    /// <summary>The owner name given to <see cref="IDraw3D.CreateContext(string, string)"/>.</summary>
    string Owner { get; }

    /// <summary>Registers a frame source: <paramref name="draw"/> is called once per rendered frame on the game's
    ///     main thread to record that frame's draws (<see cref="IDraw3DFrame.IsTick"/> says whether the game updated
    ///     since the last call). Keep it quick: it runs inside the game's frame. Dispose the result to stop. An
    ///     exception from <paramref name="draw"/> disables that source (logged once) and drops what it recorded in
    ///     that frame.</summary>
    /// <param name="draw">Records the draws; must not keep the frame it is given.</param>
    IDraw3DSourceHandle AddFrameSource(Action<IDraw3DFrame> draw);
    /// <inheritdoc cref="AddFrameSource(Action{IDraw3DFrame})"/>
    /// <param name="draw">Records the draws.</param>
    /// <param name="order">Sources and scenes draw in ascending order (ties: registration order).</param>
    IDraw3DSourceHandle AddFrameSource(Action<IDraw3DFrame> draw, int order);

    /// <summary>Creates a scene for retained objects.</summary>
    IDraw3DScene CreateScene();

    /// <summary>Loads a texture in the background: DDS (BC1-BC7, RGBA, with mips), PNG, TGA, JPEG or BMP. A
    ///     relative path is relative to the context's mod folder.</summary>
    IDraw3DTexture LoadTexture(string path);
    /// <inheritdoc cref="LoadTexture(string)"/>
    IDraw3DTexture LoadTexture(string path, TextureOptions options);
    /// <summary>Creates a texture from pixels (the pixels are copied).</summary>
    IDraw3DTexture CreateTexture(TextureData data);
    /// <summary>Creates a mesh (the data is copied).</summary>
    IDraw3DMesh CreateMesh(MeshData data);
}

/// <summary>A registered frame source (<see cref="IDraw3DContext.AddFrameSource(Action{IDraw3DFrame})"/>). Dispose
///     it to stop the source. Implemented by draw3d only.</summary>
public interface IDraw3DSourceHandle : IDisposable {
    /// <summary>True once the source no longer runs: it threw (draw3d disabled it) or it was disposed.</summary>
    bool Disabled { get; }
    /// <summary>Why the source stopped: the exception (type and message) that disabled it, or "removed" after
    ///     <see cref="IDisposable.Dispose"/>; null while it runs.</summary>
    string? DisabledReason { get; }
}
