using System.Numerics;
using System.Runtime.InteropServices;

namespace Xertrov.Draw3D.Render;

/// <summary>Byte offsets of the vertex formats' fields (the input layouts use these; tests check them against the
///     structs with <see cref="Marshal.OffsetOf(Type, string)"/>), and the constant buffer layouts the HLSL declares.</summary>
internal static class VertexLayouts {
    // LineVert: P, Other, Side, Width, Rgba, DepthBias, Anchor, Dash
    public const uint LINE_P = 0, LINE_OTHER = 12, LINE_SIDE = 24, LINE_WIDTH = 28, LINE_RGBA = 32, LINE_BIAS = 36,
        LINE_ANCHOR = 40, LINE_DASH = 44;
    // QuadVert: Centre, Offset, Uv, Rgba, DepthBias, Anchor, Mode
    public const uint QUAD_CENTRE = 0, QUAD_OFFSET = 12, QUAD_UV = 20, QUAD_RGBA = 28, QUAD_BIAS = 32, QUAD_ANCHOR = 36,
        QUAD_MODE = 40;
    // MeshVert: P, N, Uv, Rgba, Anchor, DepthBias
    public const uint MESH_P = 0, MESH_N = 12, MESH_UV = 24, MESH_RGBA = 32, MESH_ANCHOR = 36, MESH_BIAS = 40;
}

/// <summary>cbuffer Frame (b0) in draw3d.hlsl.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct FrameConstants {
    public Matrix4x4 VP;
    public Vector2 Viewport;
    public Vector2 InvViewport;
    public float Time;
    public float BiasB;
    public float PixelScale;
    public float FocalY;
    public Vector3 Eye;
    public float Pad1;

    public const int SIZE = 112;
}

/// <summary>cbuffer Item (b2) in draw3d.hlsl.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct ItemConstants {
    public Matrix4x4 World;
    public Vector4 Tint;
    public Vector4 Outline;
    public float Pulse;
    /// <summary>World-width lines of a flat shape: the plane's unit normal (DrawItem.Plane), else zero.</summary>
    public Vector3 Plane;
    /// <summary>x: lines: the dash gap (DrawItem.Param as a float); y, z: world-size items: min and max pixels
    ///     (DrawItem.PixelClamp); w: lines and points: softness (DrawItem.Softness).</summary>
    public Vector4 Extra;
    /// <summary>Plates: the stripe colour (DrawItem.Accent).</summary>
    public Vector4 Accent;
    /// <summary>Plates: corner radius, border width, stripe width in draw3d pixels (DrawItem.Shape).</summary>
    public Vector4 Shape;

    public const int SIZE = 160;
}

/// <summary>cbuffer Anchors (b1): 256 float4.</summary>
internal static class AnchorConstants {
    public const int COUNT = 256, SIZE = COUNT * 16;
}
