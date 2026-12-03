using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>The game's main camera as draw3d last saw it (one rendered frame old at most). Safe from any thread.</summary>
public interface IDraw3DCamera {
    /// <summary>False when there is no camera to draw against (title, loading, an FMV), and once the game has rendered
    ///     no 3D frame for half a second (a full-screen menu such as the sphere grid): draw3d draws nothing then, so
    ///     screen-space helpers built on this camera should hide too. A camera that went stale keeps its last
    ///     <see cref="OutputRect"/>, <see cref="TargetSize"/>, <see cref="Kind"/> and <see cref="CutIndex"/>; only
    ///     <see cref="WorldToScreen"/> and <see cref="ScreenToWorldRay"/> stop answering.</summary>
    bool IsValid { get; }
    /// <summary>What kind of scene is showing.</summary>
    SceneKind Kind { get; }
    /// <summary>Game space to D3D clip space (z 0..w), row vectors: <c>clip = Vector4.Transform(new(p, 1), M)</c>.</summary>
    Matrix4x4 ViewProjection { get; }
    /// <summary>The camera position in game space.</summary>
    Vector3 Eye { get; }
    /// <summary>The unit view direction in game space.</summary>
    Vector3 Forward { get; }
    /// <summary>Near clip distance in world units.</summary>
    float Near { get; }
    /// <summary>Far clip distance in world units.</summary>
    float Far { get; }
    /// <summary>Vertical field of view in radians.</summary>
    float FovY { get; }
    /// <summary>Width over height of the projection.</summary>
    float Aspect { get; }
    /// <summary>The game's 3D render target size in pixels (the screen draw3d's pixel sizes refer to).</summary>
    Vector2 TargetSize { get; }
    /// <summary>The rendered frame this camera belongs to.</summary>
    long Frame { get; }
    /// <summary>Counts camera cuts since draw3d started: it grows by one when the view jumps between two rendered
    ///     frames (the eye moves more than about a third of the distance to the player, the view turns more than about
    ///     20°, the field of view changes by more than 12 %, the scene kind changes, or a camera comes back after
    ///     frames without one). Smooth pans and follow cameras do not count. Compare it with the value you saw last to
    ///     snap smoothed things (eased tags, trails) instead of sliding them across the screen.</summary>
    long CutIndex { get; }
    /// <summary>Where the 3D target appears in the game window, in window pixels (the 16:9 picture, or the wider one
    ///     under Widerscreen). A target pixel <c>p</c> is at <c>OutputRect.Position + p * OutputRect.Size /
    ///     TargetSize</c> in the window (ImGui's coordinates).</summary>
    ScreenRect OutputRect { get; }

    /// <summary>Projects a game-space point to 3D-target pixels (origin top left, <see cref="TargetSize"/>; see
    ///     <see cref="OutputRect"/> for window pixels) and depth (0 near, 1 far).
    ///     False when the point is behind the camera or the camera is not valid; the pixel can lie outside the
    ///     target.</summary>
    bool WorldToScreen(Vector3 world, out Vector2 screenPx, out float depth);

    /// <summary>The ray from the camera through a 3D-target pixel. False when the camera is not valid.</summary>
    bool ScreenToWorldRay(Vector2 screenPx, out Ray3 ray);
}
