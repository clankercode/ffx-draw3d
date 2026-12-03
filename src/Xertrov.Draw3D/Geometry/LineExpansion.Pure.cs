using System.Numerics;

namespace Xertrov.Draw3D.Geometry;

/// <summary>The maths of <c>vs_line</c> (Shaders/line.hlsl), mirrored in C# so the tests can check it. A segment's
///     corner is expanded in clip space: both ends are projected, the segment is clipped to the near plane (w above
///     <see cref="NEAR_W"/>) so a line passing the camera never flips, and the corner moves perpendicular to the
///     segment's screen direction by half the width. Keep this and the HLSL in step: a test compares them on the
///     shader's own numbers (ShaderMirrorTests).</summary>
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

    /// <summary>Applies a depth bias: pulls clip z towards the camera by <paramref name="bias"/> × w (D3D depth units
    ///     of 0..1 per unit w), keeping z ≥ 0.</summary>
    public static float BiasZ(float z, float w, float bias) => MathF.Max(z - bias * w, 0f);
}
