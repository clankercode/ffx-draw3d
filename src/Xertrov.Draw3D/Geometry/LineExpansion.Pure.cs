using System.Numerics;

namespace Xertrov.Draw3D.Geometry;

/// <summary>The geometric core of <c>vs_line</c> (Shaders/draw3d.hlsl), mirrored in C# so the tests can check it: the
///     near-plane clip (w above <see cref="NEAR_W"/>, so a line passing the camera never flips), the corner's side
///     (<see cref="LexSign"/>, the same at both ends), the perpendicular screen offset and the in-plane widening of
///     ground bands. It does not mirror the shader's width rules (the 1080-line pixel scale, the 1 px minimum and
///     0.5 px fringe, world widths through the focal length, the Min/MaxPixels clamp): those are checked live. Change
///     both together.</summary>
internal static class LineExpansion {
    public const float NEAR_W = 1e-3f;

    /// <summary>Clips the segment p→o to <c>w ≥ NEAR_W</c>, moving p towards o when p is behind. False when both
    ///     ends are behind (the corner collapses: the shader outputs a degenerate position).</summary>
    public static bool ClipToNear(ref Vector4 p, Vector4 o) {
        if (p.W >= NEAR_W) { return true; }
        if (o.W < NEAR_W) { return false; }
        float t = (NEAR_W - p.W) / (o.W - p.W);
        p = Vector4.Lerp(p, o, t);
        return true;
    }

    /// <summary><c>lex_sign</c>: +1 at one end of a segment, -1 at the other.</summary>
    public static float LexSign(Vector3 p, Vector3 o) =>
        p.X != o.X ? (p.X < o.X ? 1f : -1f) : p.Y != o.Y ? (p.Y < o.Y ? 1f : -1f) : p.Z < o.Z ? 1f : -1f;

    /// <summary>The corner's geometric side (the sign of its edge coordinate): the recorder flips
    ///     <paramref name="side"/> with the end, so this is the same for both corners on one side of the segment.</summary>
    public static float GeometricSide(Vector3 p, Vector3 o, float side) => side * LexSign(p, o);

    /// <summary>A world-width line of a flat shape, widened within the plane with unit normal
    ///     <paramref name="plane"/>: the corner's game-space position (before projection). Null when the segment is
    ///     parallel to the normal (the shader falls back to screen-space widening).</summary>
    public static Vector3? ExpandInPlane(Vector3 p, Vector3 o, float side, float worldWidth, Vector3 plane) {
        float s = LexSign(p, o);
        Vector3 sv = Vector3.Cross((o - p) * s, plane);
        float len = sv.Length();
        if (len <= 1e-6f) { return null; }
        return p + sv * (side * s * worldWidth * 0.5f / len);
    }

    /// <summary>The corner's clip position for a pixel width: <paramref name="clipP"/> moved perpendicular to the
    ///     segment on screen by <c>side * widthPx / 2</c> pixels. <paramref name="viewport"/> is the target size.</summary>
    public static Vector4 ExpandPixels(Vector4 clipP, Vector4 clipOther, float side, float widthPx, Vector2 viewport) {
        Vector4 p = clipP, o = clipOther;
        if (!ClipToNear(ref p, o)) { return new Vector4(0, 0, 0, -1); }
        ClipToNear(ref o, p);
        var sp = new Vector2(p.X / p.W, p.Y / p.W) * viewport * 0.5f;   // pixels from the centre (y up)
        var so = new Vector2(o.X / o.W, o.Y / o.W) * viewport * 0.5f;
        Vector2 d = so - sp;
        float len = d.Length();
        Vector2 dir = len > 1e-6f ? d / len : Vector2.UnitX;
        var normal = new Vector2(-dir.Y, dir.X);
        Vector2 offsetPx = normal * side * widthPx * 0.5f;
        // back to clip units at this corner's w
        Vector2 offsetClip = offsetPx / (viewport * 0.5f) * p.W;
        return new Vector4(p.X + offsetClip.X, p.Y + offsetClip.Y, p.Z, p.W);
    }

    /// <summary>The depth-bias term the vertex shader adds to clip z: pulling a point towards the eye by the fraction
    ///     <paramref name="bias"/> of its distance leaves its screen position unchanged and, for any perspective
    ///     projection (clip z = A·w + B), changes clip z by exactly <c>B · f / (1 − f)</c> where <c>B</c> is the
    ///     projection's z offset (<see cref="ProjectionZOffset"/>). <c>B</c> is negative for standard depth, so the
    ///     result is negative (towards the camera). Clamped to f ≤ 0.5.</summary>
    public static float BiasZ(float projectionZOffset, float bias) {
        float f = Math.Clamp(bias, 0f, 0.5f);
        return projectionZOffset * f / (1f - f);
    }

    /// <summary>The <c>B</c> of clip z = A·w + B for a D3D view-projection (row vectors): from two points on the view
    ///     axis. Returns 0 for a non-perspective matrix.</summary>
    public static float ProjectionZOffset(in Matrix4x4 vp, Vector3 eye, Vector3 forward) {
        Vector4 a = Vector4.Transform(new Vector4(eye + forward * 1f, 1), vp);
        Vector4 b = Vector4.Transform(new Vector4(eye + forward * 2f, 1), vp);
        float dw = b.W - a.W;
        if (MathF.Abs(dw) < 1e-9f || !float.IsFinite(dw)) { return 0f; }
        float slope = (b.Z - a.Z) / dw;
        float offset = a.Z - slope * a.W;
        return float.IsFinite(offset) ? offset : 0f;
    }
}
