using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public class RecorderPacketTests {
    // SHA-256 baselines from 2533ce7 (the recorder before the batched shape writes). The stress workload is fixed so
    // scene animation cannot change the oracle. Pinned on x64 Linux (glibc 2.39-2.43): the hashes include libm
    // sin/cos/tan results, so another platform or libm may differ with nothing wrong. Re-pin from the parent of a
    // change, never from the change itself.
    [Theory]
    [InlineData(false, 262_144, false, "EBDD8203115258C44457B57D54C7E9E50F51D7B1101697F1C8C1048DAB2F9428")]
    [InlineData(true, 262_144, false, "608B536892C810CBCC63EE98720DD66E57B737D60D4104D613FA21C6C8396BCA")]
    [InlineData(false, 40_077, false, "50DB0F8FB481E265465C623C18A5521CD609B68D44DA600B5DB30119587A637F")]
    [InlineData(true, 40_077, false, "C2BCE5421F68D4E2680AAD7C0EF183D1744B9BD68F0B7345087BD8A6C53DA4A4")]
    [InlineData(false, 40_077, true, "02E5F17B79B5FBF834C75E6F834A21F7BB2DB4335B531639F2ECC2DCEA47FF27")]
    public void stress_mix_matches_original_packet(bool bulk, int limit, bool full, string expected) {
        var (r, p) = Start(limit, full);
        r.PushAnchor(Anchor.Player());
        var line = DrawStyle.Of(Color4.Cyan.WithAlpha(0.6f), 1);
        var wire = DrawStyle.Of(Color4.Orange, 1.5f);
        var fill = new DrawStyle { Color = Color4.Magenta.WithAlpha(0.3f) };
        var lines = new LineVertex[20_000];
        for (int i = 0; i < 10_000; i++) {
            var a = new Vector3(i % 100 * 2 - 100, -1, i / 100 * 2 - 100);
            var b = a + new Vector3(1, 0, 0.5f);
            if (!bulk) { r.Line(a, b, line); }
            else { lines[2 * i] = new LineVertex { Position = a }; lines[2 * i + 1] = new LineVertex { Position = b }; }
        }
        if (bulk) { r.Lines(lines, line); }
        for (int i = 0; i < 1_000; i++) {
            var c = new Vector3((i % 32) * 7 - 112, -3, (i / 32) * 7 - 112);
            switch (i % 3) {
                case 0: r.WireBox(c - Vector3.One, c + Vector3.One, wire); break;
                case 1: r.WireSphere(c, 1.5f, wire); break;
                default: r.Disc(c, 1.5f, GameSpace.Up, fill); break;
            }
        }
        r.PopAnchor();
        Assert.Equal(expected, Hash(p));
    }

    [Theory]
    [InlineData(262_144, false, "D53A298FB6967B5CC5247BDB737B67B70A35E7B5E5506E7B93BB876DAF7F355C")]
    [InlineData(2_001, false, "73E19A7DA8D2B688C32AB568605028A84E1FE40DE072CC49D0C5D516AC540007")]
    [InlineData(23, false, "6F987C24F02C38F4AD164FC32E05C4D672059A2CFA4FB3615E876E4B5B6EA563")]
    [InlineData(23, true, "AABE5AC98CF2D478B907A4CCC2ADF4E2123756A4A4B90FEE31297923F13F98F1")]
    public void shapes_match_original_packet(int limit, bool full, string expected) {
        var (r, p) = Start(limit, full);
        var a = new Vector3(1, -2, 3);
        var b = new Vector3(3, 0, 5);
        var c = new Vector3(1, 0, 5);
        var s = DrawStyle.Of(Color4.Orange, 0.5f) with { Depth = DepthMode.XRay, Size = SizeMode.World, Lighting = Lighting.SimpleLit };
        r.PushAnchor(Anchor.Player(new Vector3(5, -7, 3)));
        var t = Matrix4x4.CreateScale(2, 1, 0.5f) * Matrix4x4.CreateTranslation(4, 8, 4);
        r.PushTransform(t);
        r.WireCircle(a, 2, GameSpace.Up, s); // 23 vertices cuts the circle at five segments
        r.WireArc(b, 4, GameSpace.Up, Vector3.UnitX, -MathF.PI, s);
        r.WireBox(a, b, s);
        r.WireBox(t, Vector3.One, s);
        r.WireSphere(b, 4, s);
        r.WireCylinder(a, 2, 4, s);
        r.WireCone(b, GameSpace.Up, 4, 0.5f, s);
        r.WireCapsule(a, b, 2, s);
        r.WireFrustum(Matrix4x4.Identity, s);
        r.Grid(a, GameSpace.Up, 2, 4, s);
        r.Arrow(a, b, 1, s);
        r.Axes(Matrix4x4.Identity, 2);
        r.Box(a, b, s);
        r.Box(t, Vector3.One, s);
        r.Sphere(b, 4, s);
        r.Cylinder(a, 2, 4, s);
        r.Cone(b, GameSpace.Up, 4, 0.5f, s);
        r.Capsule(a, b, 2, s);
        r.Disc(a, 4, new Vector3(1, 2, 0), s);
        r.Sector(b, 4, Vector3.UnitX, -MathF.PI, s);
        r.Quad(a, b, c, new Vector3(-1, -2, 3), s);
        r.Triangle(a, b, c, s);
        r.Triangles([a, b, c], s);
        r.Ring(b, 2, s);
        r.Beacon(a, 3, s);
        r.Marker(a);
        r.VolumeBox(a, b, s);
        r.VolumeSphere(a, 3, s);
        r.VolumeCylinder(a, 2, 3, s);
        r.Point(a, s);
        r.Billboard(b, 2, s);
        r.WireSphere(b, float.NaN, s);
        r.WireBox(a, a, s); // degenerate: no valid segments to consume space or increment Dropped
        r.WireSphere(new Vector3(float.MaxValue), 1, s);
        r.PopTransform();
        r.PopAnchor();
        r.Disc(a, 2, GameSpace.Up, s);
        Assert.Equal(expected, Hash(p));
    }

    // A disc fan cut part way (rcost review N1): the last disc (Segments 22, so 23 triangles) is whole at the default
    // limit and cut after 20 and after 17 triangles below it. Also covers a mirroring transform, an Anchor.At shift
    // scope, a positive partial arc, a texture that is not ready (_skip) and WireMesh through ILineSink.
    [Theory]
    [InlineData(262_144, "0F38A3C2C086DFC0872BBDE530DC77F58AB031C5DD4A233E2166CFD7F5888040")]
    [InlineData(160, "4FE3E78BB0320C3EBD34A6972D6528E0B713840367C0CA5DE8E78A29041C2962")]
    [InlineData(150, "53D8996FE1D22313F9155042DDF71CC96A87068606BF477BE87804FA251E8C73")]
    public void disc_fan_cut_part_way_matches_original_packet(int limit, string expected) {
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, new RecorderLimits(limit), new EdgeIds(), 3);
        var s = DrawStyle.Of(Color4.Cyan, 0.25f) with { Size = SizeMode.World };
        r.PushAnchor(Anchor.At(new Vector3(2, 0, -1)));
        r.PushTransform(Matrix4x4.CreateScale(-1.5f, 1, 2) * Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(10, 0, -4));
        r.WireArc(Vector3.One, 5, Vector3.UnitY, Vector3.UnitX, 2.5f, s);
        r.WireCircle(Vector3.Zero, 3.4f, new Vector3(0.2f, 1, 0.1f), s);
        r.Disc(Vector3.Zero, 1, Vector3.UnitY, s with { Texture = new LoadingTexture() });
        r.WireMesh(new AnyMesh(), Matrix4x4.CreateTranslation(1, 2, 3), s);
        r.Sector(Vector3.Zero, 4, Vector3.UnitX, 2f, s);
        r.Disc(new Vector3(1, 2, 3), 22 * 2f / MathF.Tau, new Vector3(0.2f, 1, 0.1f), s);
        Assert.Equal(expected, Hash(p));
    }

    /// <summary>No texture or mesh ids; three mesh edges, the last of zero length.</summary>
    private sealed class EdgeIds : IResourceIds {
        public int TextureId(FramePacket packet, IDraw3DTexture? texture) => -1;
        public int MeshId(FramePacket packet, IDraw3DMesh mesh) => -1;
        public bool MeshEdges(IDraw3DMesh mesh, Geometry.ILineSink sink) {
            sink.Segment(new Vector3(0, 0, 0), new Vector3(1, 0, 0));
            sink.Segment(new Vector3(1, 0, 0), new Vector3(1, 1, 0));
            sink.Segment(new Vector3(1, 1, 0), new Vector3(1, 1, 0));
            return true;
        }
    }

    private sealed class LoadingTexture : IDraw3DTexture {
        public int Width => 0;
        public int Height => 0;
        public bool IsReady => false;
        public string? Error => null;
        public void Dispose() { }
    }

    private sealed class AnyMesh : IDraw3DMesh {
        public bool IsReady => true;
        public string? Error => null;
        public void Dispose() { }
    }

    private static (Recorder, FramePacket) Start(int limit, bool full) {
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, new RecorderLimits(limit), null, 13);
        if (full) {
            for (int i = 0; i < Recorder.MAX_ANCHORS; i++) {
                // Anchor slots are allocated before checking the vertex budget. No vertices are needed to fill them.
                r.PushAnchor(Anchor.Actor(i, Vector3.Zero));
                r.WireBox(Vector3.Zero, Vector3.Zero);
                r.PopAnchor();
            }
        }
        return (r, p);
    }

    private static string Hash(FramePacket p) {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(p.Lines.AsSpan(0, p.LineCount)));
        hash.AppendData(MemoryMarshal.AsBytes(p.Quads.AsSpan(0, p.QuadCount)));
        hash.AppendData(MemoryMarshal.AsBytes(p.Tris.AsSpan(0, p.TriCount)));
        // Vertex formats above are packed. Items and anchors aren't: hash their fields, not ABI padding.
        using var data = new MemoryStream();
        using var w = new BinaryWriter(data);
        void V2(Vector2 v) { w.Write(v.X); w.Write(v.Y); }
        void V3(Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        void V4(Vector4 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }
        w.Write(p.LineCount); w.Write(p.QuadCount); w.Write(p.TriCount);
        w.Write(p.ItemCount); w.Write(p.NextSequence); w.Write(p.AnchorCount);
        w.Write(p.Dropped); w.Write(p.Rejected); w.Write(p.Textures.Count); w.Write(p.Meshes.Count);
        foreach (ref readonly var item in p.Items.AsSpan(0, p.ItemCount)) {
            w.Write((byte)item.Key.Layer); w.Write((byte)item.Key.Depth); w.Write((byte)item.Key.Pass);
            w.Write((byte)item.Key.Blend); w.Write((byte)item.Key.Cull); w.Write((byte)item.Key.Stream); w.Write((byte)item.Key.Shader);
            w.Write(item.First); w.Write(item.Count); w.Write(item.Texture); w.Write(item.Mesh); w.Write(item.Anchor);
            var m = item.Transform;
            V4(new(m.M11, m.M12, m.M13, m.M14)); V4(new(m.M21, m.M22, m.M23, m.M24));
            V4(new(m.M31, m.M32, m.M33, m.M34)); V4(new(m.M41, m.M42, m.M43, m.M44));
            w.Write(item.Tint.R); w.Write(item.Tint.G); w.Write(item.Tint.B); w.Write(item.Tint.A);
            V3(item.Centre); w.Write(item.Param); w.Write((byte)item.Flags); w.Write(item.Order); w.Write(item.Sequence);
            V3(item.Plane); V2(item.PixelClamp); w.Write(item.Softness); w.Write(item.Accent); V4(item.Shape);
        }
        foreach (ref readonly var anchor in p.Anchors.AsSpan(0, p.AnchorCount)) {
            w.Write((int)anchor.Kind); w.Write(anchor.Index); V3(anchor.Offset); w.Write((long)anchor.Address);
        }
        hash.AppendData(data.GetBuffer().AsSpan(0, (int)data.Length));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
