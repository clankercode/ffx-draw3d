using System.Numerics;
using Xertrov.Draw3D.Maths;

namespace Xertrov.Draw3D.Render;

/// <summary>What the debug readout's depth probe found at one pixel of the scene depth (D24 in [0, 1], 1 = the far
///     plane / nothing drawn), and the game-space point it is when something was drawn there.</summary>
internal readonly record struct DepthSample(bool Valid, Vector2 Pixel, float Depth, bool HasWorld, Vector3 World);

/// <summary>Pure half of the depth probe (plan task 18; the M3 HUD readback): which pixels to read and what they mean.
///     The backend copies the whole scene depth to a staging texture (D3D11 copies a depth-stencil resource only
///     whole) and reads these pixels a few frames later without waiting.</summary>
internal static class DepthProbe {
    /// <summary>A D24_UNORM_S8_UINT texel's depth (the low 24 bits) as [0, 1].</summary>
    public static float D24(uint texel) => (texel & 0xFFFFFF) / 16777215f;

    /// <summary>The pixel's texel inside a mapped D24S8 texture (row pitch in bytes); false outside the size.</summary>
    public static bool Texel(Vector2 px, uint width, uint height, out uint x, out uint y) {
        x = y = 0;
        if (!float.IsFinite(px.X) || !float.IsFinite(px.Y) || px.X < 0 || px.Y < 0) { return false; }
        x = (uint)px.X;
        y = (uint)px.Y;
        return x < width && y < height;
    }

    /// <summary>The game-space point a depth at a target pixel comes from (false for the far plane: nothing drawn
    ///     there, or a matrix that does not invert).</summary>
    public static bool ToWorld(in Matrix4x4 d3dVp, Vector2 target, Vector2 px, float depth, out Vector3 world) {
        world = default;
        if (depth >= 1f || target.X < 1 || target.Y < 1 || !Matrix4x4.Invert(d3dVp, out Matrix4x4 inv)) { return false; }
        // the pixel's centre, as the rasteriser samples it
        float nx = (px.X + 0.5f) / target.X * 2f - 1f, ny = 1f - (px.Y + 0.5f) / target.Y * 2f;
        return CameraMath.Unproject(inv, nx, ny, depth, out world);
    }

    /// <summary>A sample from a texel read at <paramref name="px"/>.</summary>
    public static DepthSample Sample(in Matrix4x4 d3dVp, Vector2 target, Vector2 px, uint texel) {
        float d = D24(texel);
        bool hasWorld = ToWorld(d3dVp, target, new Vector2(MathF.Floor(px.X), MathF.Floor(px.Y)), d, out Vector3 w);
        return new DepthSample(true, px, d, hasWorld, w);
    }
}
