using System.Numerics;
using System.Runtime.InteropServices;

namespace Xertrov.Draw3D.Geometry;

/// <summary>A corner of a line segment's quad (design 5.4: lines are expanded in the vertex shader). A segment is four
///     of these (sides -1/+1 at each end) and six indices. All positions are game space; anchored geometry stores the
///     offset and an anchor slot, which the shader adds.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct LineVert {
    /// <summary>This end of the segment.</summary>
    public Vector3 P;
    /// <summary>The other end of the segment.</summary>
    public Vector3 Other;
    /// <summary>-1 or +1: which side of the segment this corner lies on. The sign flips with the end so that both
    ///     ends agree on the side.</summary>
    public float Side;
    /// <summary>Width: positive = pixels, negative = world units.</summary>
    public float Width;
    /// <summary>R, G, B, A bytes (R in the low byte).</summary>
    public uint Rgba;
    /// <summary>Fraction of the clip w the depth is pulled towards the camera.</summary>
    public float DepthBias;
    /// <summary>Anchor slot whose position is added to <see cref="P"/> and <see cref="Other"/>; -1 none.</summary>
    public float Anchor;
    /// <summary>Distance along a dashed path at this end (world units), and the dash length (0 = solid).</summary>
    public Vector2 Dash;

    public const int SIZE = 52;
}

/// <summary>A vertex of a solid shape or mesh.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct MeshVert {
    public Vector3 P;
    public Vector3 N;
    public Vector2 Uv;
    public uint Rgba;
    /// <summary>Anchor slot (-1 none) and depth bias.</summary>
    public float Anchor;
    public float DepthBias;

    public const int SIZE = 44;
}

/// <summary>A corner of a camera-facing quad: billboards, icons, points, text glyphs. The shader projects
///     <see cref="Centre"/>, then moves the corner by <see cref="Offset"/> (pixels, or world units when
///     <see cref="Mode"/> says so) in screen space.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct QuadVert {
    public Vector3 Centre;
    /// <summary>The corner's offset from the centre: x right, y down on screen.</summary>
    public Vector2 Offset;
    public Vector2 Uv;
    public uint Rgba;
    public float DepthBias;
    public float Anchor;
    /// <summary>0 = pixel offset, 1 = world-unit offset (scaled by the projection), 2 = round point (the pixel
    ///     shader discards outside the unit circle of <see cref="Uv"/>).</summary>
    public float Mode;

    public const int SIZE = 44;
}

/// <summary>Packing helpers.</summary>
internal static class Pack {
    public const float NO_ANCHOR = -1f;

    public static uint Rgba(Api.Color4 c) => c.ToRgba8();

    /// <summary>Multiplies two packed colours channel by channel.</summary>
    public static uint Mul(uint a, uint b) {
        uint r = 0;
        for (int i = 0; i < 32; i += 8) {
            uint x = (a >> i) & 0xFF, y = (b >> i) & 0xFF;
            r |= ((x * y + 127) / 255) << i;
        }
        return r;
    }
}
