using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Maths;

/// <summary>One frame's camera, in game space. Built by the game glue in the delegation (design 4.2) and read by the
///     backend and the API.</summary>
internal readonly record struct CameraSnapshot {
    /// <summary>The camera's view-projection as the game stores it (camera +0x74): render space (game x and y
    ///     negated) to OpenGL clip space, row vectors.</summary>
    public Matrix4x4 GameVp { get; init; }
    /// <summary>Game space to D3D clip space (z in 0..w): <see cref="CameraMath.D3dViewProjection"/>.</summary>
    public Matrix4x4 D3dVp { get; init; }
    public Vector3 Eye { get; init; }
    public Vector3 Forward { get; init; }
    public float Near { get; init; }
    public float Far { get; init; }
    public float FovY { get; init; }
    public float Aspect { get; init; }
    /// <summary>The bound scene target's size in pixels (the viewport of the 3D pass).</summary>
    public Vector2 TargetSize { get; init; }
    public SceneKind Kind { get; init; }
    public long Frame { get; init; }
    /// <summary><see cref="CameraCuts.Index"/> after this frame.</summary>
    public long CutIndex { get; init; }
    public bool IsValid { get; init; }

    /// <summary>A snapshot from a game view-projection: fills the derived fields.</summary>
    public static CameraSnapshot From(Matrix4x4 gameVp, Vector2 targetSize, SceneKind kind, long frame,
                                      float near, float far, float fovY, float aspect) {
        Matrix4x4 d3d = CameraMath.D3dViewProjection(gameVp);
        bool ok = CameraMath.TryEyeAndForward(d3d, out Vector3 eye, out Vector3 forward);
        return new CameraSnapshot {
            GameVp = gameVp, D3dVp = d3d, Eye = eye, Forward = forward, Near = near, Far = far, FovY = fovY,
            Aspect = aspect, TargetSize = targetSize, Kind = kind, Frame = frame,
            IsValid = ok && targetSize.X >= 1 && targetSize.Y >= 1,
        };
    }
}

/// <summary>Camera maths (design 4.3). Conventions: System.Numerics row vectors (<c>clip = p · M</c>); game space y
///     down; render space = game space with x and y negated (FFX.exe <c>PhyreScene_Project3DPointOntoScreen</c>
///     0x006526a0); the game's matrices produce OpenGL clip z (-w..w), D3D wants 0..w.</summary>
internal static class CameraMath {
    /// <summary>Behind-the-camera threshold on clip w.</summary>
    public const float MIN_W = 1e-5f;

    /// <summary>Negates x and y: game space to render space.</summary>
    public static readonly Matrix4x4 GameToRender = Matrix4x4.CreateScale(-1f, -1f, 1f);

    /// <summary>OpenGL clip z (-w..w) to D3D clip z (0..w): z' = 0.5 z + 0.5 w.</summary>
    public static readonly Matrix4x4 GlToD3dZ = new(1, 0, 0, 0,
                                                     0, 1, 0, 0,
                                                     0, 0, 0.5f, 0,
                                                     0, 0, 0.5f, 1);

    /// <summary>The backend's view-projection: game space to D3D clip space, <c>S · VP_cam · Z</c>.</summary>
    public static Matrix4x4 D3dViewProjection(Matrix4x4 gameVp) => GameToRender * gameVp * GlToD3dZ;

    /// <summary>Game space to D3D clip space; false when the point is behind the camera (w at most
    ///     <see cref="MIN_W"/>) or not finite.</summary>
    public static bool WorldToClip(in Matrix4x4 d3dVp, Vector3 game, out Vector4 clip) {
        clip = Vector4.Transform(new Vector4(game, 1f), d3dVp);
        return clip.W > MIN_W && float.IsFinite(clip.X) && float.IsFinite(clip.Y) && float.IsFinite(clip.Z);
    }

    /// <summary>Game space to target pixels (origin top left, y down) and D3D depth (0 near, 1 far). False when the
    ///     point is behind the camera; the pixel may be outside the target.</summary>
    public static bool WorldToScreen(in Matrix4x4 d3dVp, Vector2 target, Vector3 game, out Vector2 px, out float depth) {
        if (!WorldToClip(d3dVp, game, out Vector4 c)) { px = default; depth = 0; return false; }
        float iw = 1f / c.W;
        px = new Vector2((c.X * iw + 1f) * 0.5f * target.X, (1f - c.Y * iw) * 0.5f * target.Y);
        depth = c.Z * iw;
        return true;
    }

    /// <summary>The point that D3D clip coordinates (ndc x, ndc y, depth) come from, in game space.</summary>
    public static bool Unproject(in Matrix4x4 invD3dVp, float ndcX, float ndcY, float depth, out Vector3 game) {
        Vector4 h = Vector4.Transform(new Vector4(ndcX, ndcY, depth, 1f), invD3dVp);
        if (MathF.Abs(h.W) < 1e-12f || !float.IsFinite(h.W)) { game = default; return false; }
        game = new Vector3(h.X, h.Y, h.Z) / h.W;
        return float.IsFinite(game.X) && float.IsFinite(game.Y) && float.IsFinite(game.Z);
    }

    /// <summary>The ray through a target pixel: from the near plane, away from the camera.</summary>
    public static bool ScreenRay(in Matrix4x4 d3dVp, Vector2 target, Vector2 px, out Ray3 ray) {
        ray = default;
        if (target.X < 1 || target.Y < 1 || !Matrix4x4.Invert(d3dVp, out Matrix4x4 inv)) { return false; }
        float nx = px.X / target.X * 2f - 1f, ny = 1f - px.Y / target.Y * 2f;
        if (!Unproject(inv, nx, ny, 0f, out Vector3 near) || !Unproject(inv, nx, ny, 1f, out Vector3 far)) { return false; }
        Vector3 d = far - near;
        float len = d.Length();
        if (!(len > 0)) { return false; }
        ray = new Ray3 { Origin = near, Direction = d / len };
        return true;
    }

    /// <summary>The camera position and view direction from a perspective view-projection. The eye is the point
    ///     whose clip x, y and w are all 0: homogeneous clip (0, 0, 1, 0) mapped back.</summary>
    /// <summary>The NDC height of one world unit, perpendicular to the view, at clip w = 1: a length L at view depth w
    ///     spans <c>L · FocalY / w</c> in NDC (for the game's perspective camera, 1 / tan(fovY / 2)). 0 when the
    ///     matrix is degenerate.</summary>
    public static float FocalY(in Matrix4x4 d3dVp, Vector3 eye, Vector3 forward) {
        Vector3 p0 = eye + forward * 10f;
        Vector4 c0 = Vector4.Transform(new Vector4(p0, 1), d3dVp);
        if (!(c0.W > MIN_W) || !Matrix4x4.Invert(d3dVp, out Matrix4x4 inv)) { return 0f; }
        float ndcY = c0.Y / c0.W, ndcZ = c0.Z / c0.W;
        if (!Unproject(inv, c0.X / c0.W, ndcY + 0.1f, ndcZ, out Vector3 p1)) { return 0f; }
        float len = Vector3.Distance(p0, p1);
        float f = len > 1e-9f ? 0.1f * c0.W / len : 0f;
        return float.IsFinite(f) ? f : 0f;
    }

    public static bool TryEyeAndForward(in Matrix4x4 d3dVp, out Vector3 eye, out Vector3 forward) {
        eye = forward = default;
        if (!Matrix4x4.Invert(d3dVp, out Matrix4x4 inv)) { return false; }
        Vector4 e = Vector4.Transform(new Vector4(0, 0, 1, 0), inv);
        if (MathF.Abs(e.W) < 1e-12f) { return false; }
        eye = new Vector3(e.X, e.Y, e.Z) / e.W;
        if (!Unproject(inv, 0, 0, 0, out Vector3 nearCentre)) { return false; }
        Vector3 f = nearCentre - eye;
        float len = f.Length();
        if (!(len > 0) || !float.IsFinite(len)) { return false; }
        forward = f / len;
        return true;
    }
}
