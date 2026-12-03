using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Frame;

/// <summary>dev.demo resources; synthetic inputs only, never writes into the mod or game folder.</summary>
internal sealed class DemoResources(IDraw3DContext context) {
    private readonly IDraw3DTexture _checker = context.CreateTexture(new TextureData { Width = 32, Height = 32, Rgba8 = Checker() });
    private readonly IDraw3DTexture? _dds = LoadOptional(context, "draw3d-demo.dds");
    private readonly IDraw3DTexture? _png = LoadOptional(context, "draw3d-demo.png");
    private readonly IDraw3DTexture? _wic = LoadOptional(context, "draw3d-demo.bmp");
    private readonly IDraw3DMesh _torus = context.CreateMesh(Torus());

    public static void Add(IDraw3DContext context) {
        var sample = new DemoResources(context);
        context.AddFrameSource(sample.Draw, int.MaxValue);
    }

    private static IDraw3DTexture? LoadOptional(IDraw3DContext context, string file) =>
        context is FrameBuilder.Context c && File.Exists(Path.Combine(c.ModFolder, file)) ? context.LoadTexture(file) : null;

    private void Draw(IDraw3DFrame f) {
        f.PushAnchor(Anchor.Player());
        f.Billboard(new Vector3(-24, -24, 0), 36, new DrawStyle { Texture = _png ?? _checker, Depth = DepthMode.Always });
        if (_dds != null) {
            f.Quad(new Vector3(-12, -12, 18), new Vector3(12, -12, 18), new Vector3(12, -12, 38), new Vector3(-12, -12, 38),
                new DrawStyle { Texture = _dds, Depth = DepthMode.Always });
        }
        if (_wic != null) { f.Icon(new Vector3(0, -40, 0), _wic, 36, new DrawStyle { Depth = DepthMode.Always }); }
        float t = f.TimeMs * 0.0007f;
        f.Mesh(_torus, Matrix4x4.CreateRotationX(t) * Matrix4x4.CreateTranslation(24, -22, 0),
            new DrawStyle { Color = Color4.Orange, Lighting = Lighting.SimpleLit, Blend = BlendMode.Opaque, Depth = DepthMode.TestWrite });
        f.PopAnchor();
    }

    private static byte[] Checker() {
        var pixels = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++) {
            for (int x = 0; x < 32; x++) {
                int i = (y * 32 + x) * 4;
                pixels[i] = (byte)((x / 8 + y / 8) % 2 == 0 ? 240 : 15);
                pixels[i + 1] = (byte)(y * 8); pixels[i + 2] = (byte)(x * 8); pixels[i + 3] = 255;
            }
        }
        return pixels;
    }

    private static MeshData Torus() {
        const int major = 32, minor = 16;
        var p = new Vector3[major * minor];
        var n = new Vector3[p.Length];
        var indices = new int[p.Length * 6];
        for (int a = 0; a < major; ++a) {
            float u = MathF.Tau * a / major;
            var radial = new Vector3(MathF.Cos(u), MathF.Sin(u), 0);
            for (int b = 0; b < minor; ++b) {
                int i = a * minor + b;
                float v = MathF.Tau * b / minor;
                n[i] = radial * MathF.Cos(v) + Vector3.UnitZ * MathF.Sin(v);
                p[i] = radial * 8 + n[i] * 3;
                int right = ((a + 1) % major) * minor + b, below = a * minor + (b + 1) % minor;
                int diagonal = ((a + 1) % major) * minor + (b + 1) % minor;
                int j = i * 6;
                indices[j] = i; indices[j + 1] = below; indices[j + 2] = right;
                indices[j + 3] = right; indices[j + 4] = below; indices[j + 5] = diagonal;
            }
        }
        return new MeshData { Positions = p, Normals = n, Indices = indices };
    }
}
