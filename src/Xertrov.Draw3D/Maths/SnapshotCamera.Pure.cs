using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Maths;

/// <summary>An immutable <see cref="IDraw3DCamera"/> over one <see cref="CameraSnapshot"/> (any thread).</summary>
internal sealed class SnapshotCamera(CameraSnapshot s, ScreenRect output) : IDraw3DCamera {
    public static readonly SnapshotCamera None = new(default, default);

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
