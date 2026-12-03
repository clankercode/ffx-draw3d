using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>A group of retained objects: geometry recorded once and drawn every frame until disposed. Disposing the
///     scene disposes its objects. Safe from any thread.</summary>
public interface IDraw3DScene : IDisposable {
    /// <summary>False hides every object of the scene.</summary>
    bool Visible { get; set; }
    /// <summary>Scenes and frame sources draw in ascending order (ties: creation order).</summary>
    int Order { get; set; }
    /// <summary>Records <paramref name="build"/> once (now, on this thread) into a new object. The callback uses the
    ///     same calls as a frame source. Anchored draws follow their anchor every frame.</summary>
    IDraw3DObject Add(Action<IDraw3DFrame> build);
}

/// <summary>A retained object. Safe from any thread.</summary>
public interface IDraw3DObject : IDisposable {
    /// <summary>Applied to the recorded geometry (game space). Changing it costs nothing extra per frame. Geometry
    ///     recorded relative to an anchor gets the transform's rotation and scale about the anchor (its translation
    ///     does not move anchored geometry).</summary>
    Matrix4x4 Transform { get; set; }
    /// <summary>False hides the object.</summary>
    bool Visible { get; set; }
    /// <summary>Multiplies the recorded colours (default white): highlight or fade without a rebuild.</summary>
    Color4 Tint { get; set; }
    /// <summary>Replaces the geometry by recording <paramref name="build"/> again.</summary>
    void Rebuild(Action<IDraw3DFrame> build);
}
