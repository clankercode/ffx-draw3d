using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Maths;

/// <summary>An immutable <see cref="IDraw3DCamera"/> over one <see cref="CameraSnapshot"/> (any thread).
///     <paramref name="stamp"/> is the <see cref="System.Diagnostics.Stopwatch"/> timestamp of the rendered frame that
///     made it, so a reader can tell a current camera from one left over after the game stopped rendering 3D.</summary>
internal sealed class SnapshotCamera(CameraSnapshot s, ScreenRect output, long stamp = 0) : IDraw3DCamera {
    public static readonly SnapshotCamera None = new(default, default);

    /// <summary>How long a camera stays current without a new rendered 3D frame: a full-screen menu (the sphere grid),
    ///     a movie or a load stops them, and the last field camera must not keep answering as valid.</summary>
    public const double STALE_SECONDS = 0.5;

    /// <summary>When the frame that made this camera ran (<see cref="System.Diagnostics.Stopwatch"/> ticks; 0 = never).</summary>
    public long Stamp => stamp;

    /// <summary>Seconds since <paramref name="stamp"/> at <paramref name="now"/> (both Stopwatch ticks); infinite for 0.</summary>
    public static double Age(long stamp, long now) =>
        stamp == 0 ? double.PositiveInfinity : (now - stamp) / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Whether a camera stamped <paramref name="stamp"/> is still current at <paramref name="now"/>.</summary>
    public static bool Current(long stamp, long now) => Age(stamp, now) < STALE_SECONDS;

    private SnapshotCamera? _stale;

    /// <summary>What <c>IDraw3D.Camera</c> hands a reader at <paramref name="now"/>: this camera while current, else
    ///     the same one with only <see cref="IsValid"/> false, so <see cref="OutputRect"/>, <see cref="TargetSize"/>,
    ///     <see cref="Kind"/> and <see cref="CutIndex"/> keep their last values (a menu panel sized from OutputRect
    ///     must not collapse, and CutIndex must not drop to 0). Built once per camera and published with a
    ///     compare-exchange, so every reader on any thread gets the same instance; no allocation per read (readers that
    ///     race on the first stale read may each build a copy, and all but one are dropped).</summary>
    public SnapshotCamera ForReader(long now) {
        if (Current(stamp, now) || !s.IsValid) { return this; }
        SnapshotCamera? stale = Volatile.Read(ref _stale);
        if (stale != null) { return stale; }
        stale = new SnapshotCamera(s with { IsValid = false }, output, stamp);
        return Interlocked.CompareExchange(ref _stale, stale, null) ?? stale;
    }

    public CameraSnapshot Snapshot => s;
    public bool IsValid => s.IsValid;
    public SceneKind Kind => s.Kind;
    public Matrix4x4 ViewProjection => s.D3dVp;
    public Vector3 Eye => s.Eye;
    public Vector3 Forward => s.Forward;
    public float Near => s.Near;
    public float Far => s.Far;
    public float FovY => s.FovY;
    public float Aspect => s.Aspect;
    public Vector2 TargetSize => s.TargetSize;
    public long Frame => s.Frame;
    public long CutIndex => s.CutIndex;
    public ScreenRect OutputRect => output;

    public bool WorldToScreen(Vector3 world, out Vector2 screenPx, out float depth) {
        if (!s.IsValid) { screenPx = default; depth = 0; return false; }
        return CameraMath.WorldToScreen(s.D3dVp, s.TargetSize, world, out screenPx, out depth);
    }

    public bool ScreenToWorldRay(Vector2 screenPx, out Ray3 ray) {
        if (!s.IsValid) { ray = default; return false; }
        return CameraMath.ScreenRay(s.D3dVp, s.TargetSize, screenPx, out ray);
    }

    /// <summary>The window rectangle a 16:9 (or wider, under Widerscreen) picture of <paramref name="outputAspect"/>
    ///     occupies in a <paramref name="window"/>-sized back buffer, letter- or pillar-boxed and centred, the way
    ///     <c>setNon16By9Viewport</c> 0x00698750 places it. A non-positive aspect means the whole window.</summary>
    public static ScreenRect Letterbox(Vector2 window, float outputAspect) {
        if (window.X < 1 || window.Y < 1) { return default; }
        if (!(outputAspect > 0) || !float.IsFinite(outputAspect)) { return new ScreenRect { Width = window.X, Height = window.Y }; }
        float windowAspect = window.X / window.Y;
        if (windowAspect > outputAspect) {
            float w = window.Y * outputAspect;
            return new ScreenRect { X = (window.X - w) * 0.5f, Width = w, Height = window.Y };
        }
        float h = window.X / outputAspect;
        return new ScreenRect { Y = (window.Y - h) * 0.5f, Width = window.X, Height = h };
    }
}
