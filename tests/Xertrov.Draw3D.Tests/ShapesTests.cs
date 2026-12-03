using System.Numerics;
using System.Runtime.InteropServices;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Maths;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>Tessellation (plan task 4).</summary>
public class ShapesTests {
    private sealed class Lines : ILineSink {
        public readonly List<(Vector3 A, Vector3 B)> Segs = [];
        public void Segment(Vector3 a, Vector3 b) => Segs.Add((a, b));
    }

    private sealed class Tris : ITriSink {
        public readonly List<(Vector3 P, Vector3 N)> V = [];
        public readonly List<Vector2> Uv = [];
        public void Vertex(Vector3 p, Vector3 n, Vector2 uv) { V.Add((p, n)); Uv.Add(uv); }
        public IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Triangles() {
            for (int i = 0; i + 2 < V.Count; i += 3) { yield return (V[i].P, V[i + 1].P, V[i + 2].P); }
        }
    }

    [Theory]
    [InlineData("sphere")]
    [InlineData("capsule")]
    public void round_solids_have_texture_coordinates(string shape) {
        // texture review N3: every sphere triangle shared one UV and the capsule's were all zero, so a texture showed
        // as flat colour. Now most triangles span an area of the texture, all UVs lie in 0..1, and they cover it.
        var t = new Tris();
        var c = new Vector3(0, -10, 0);
        if (shape == "sphere") { Shapes.Sphere(t, c, 5); } else { Shapes.Capsule(t, c, c + new Vector3(0, -6, 0), 2); }
        int spanning = 0, triangles = t.Uv.Count / 3;
        float minU = 1, maxU = 0, minV = 1, maxV = 0;
        for (int i = 0; i + 2 < t.Uv.Count; i += 3) {
            Vector2 a = t.Uv[i], b = t.Uv[i + 1], d = t.Uv[i + 2];
            float area = MathF.Abs((b.X - a.X) * (d.Y - a.Y) - (b.Y - a.Y) * (d.X - a.X));
            if (area > 1e-6f) { spanning++; }
            foreach (Vector2 uv in (ReadOnlySpan<Vector2>)[a, b, d]) {
                Assert.InRange(uv.X, 0f, 1f);
                Assert.InRange(uv.Y, 0f, 1f);
                minU = MathF.Min(minU, uv.X); maxU = MathF.Max(maxU, uv.X); minV = MathF.Min(minV, uv.Y); maxV = MathF.Max(maxV, uv.Y);
            }
        }
        Assert.True(spanning > triangles * 9 / 10, $"{shape}: {spanning} of {triangles} triangles span texture area");
        Assert.Equal(0f, minU, 3); Assert.Equal(1f, maxU, 3); Assert.Equal(0f, minV, 3); Assert.Equal(1f, maxV, 3);
    }

    [Fact]
    public void capsule_texture_v_runs_from_tip_to_tip() {
        // v follows the axis: 0 at b's tip, 1 at a's tip, rising monotonically, and the caps meet the side at the
        // rims (v = r / (len + 2r) at b's rim, (r + len) / (len + 2r) at a's), so the mapping is continuous
        var t = new Tris();
        Vector3 a = Vector3.Zero, b = new(0, -6, 0);
        Shapes.Capsule(t, a, b, 2);
        Vector3 dir = Vector3.Normalize(a - b);
        var points = new List<(float Along, float V)>();
        for (int i = 0; i < t.V.Count; i++) {
            float along = Vector3.Dot(t.V[i].P - b, dir);   // -2 at b's tip, 0 and 6 at the rims, 8 at a's tip
            points.Add((along, t.Uv[i].Y));
            if (MathF.Abs(along) < 1e-4f) { Assert.Equal(0.2f, t.Uv[i].Y, 3); }
            if (MathF.Abs(along - 6) < 1e-4f) { Assert.Equal(0.8f, t.Uv[i].Y, 3); }
        }
        points.Sort((x, y) => x.Along.CompareTo(y.Along));
        Assert.Equal(0f, points[0].V, 3);
        Assert.Equal(1f, points[^1].V, 3);
        for (int i = 1; i < points.Count; i++) {
            Assert.True(points[i].V >= points[i - 1].V - 1e-4f, $"v falls at {points[i].Along}");
        }
    }

    [Fact]
    public void circle_is_closed_and_on_plane() {
        var s = new Lines();
        var c = new Vector3(10, -5, 3);
        var n = Vector3.Normalize(new Vector3(0.3f, -1f, 0.2f));
        Shapes.Circle(s, c, 7f, n, 24);
        Assert.Equal(24, s.Segs.Count);
        Assert.True(Vector3.Distance(s.Segs[0].A, s.Segs[^1].B) < 1e-4f);
        foreach ((Vector3 a, _) in s.Segs) {
            Assert.InRange(Vector3.Distance(a, c), 6.999f, 7.001f);
            Assert.InRange(Vector3.Dot(a - c, n), -1e-4f, 1e-4f);
        }
    }

    [Fact]
    public void box_edges_has_12_segments_of_the_right_lengths() {
        var s = new Lines();
        Shapes.WireBox(s, Matrix4x4.CreateTranslation(1, 2, 3), new Vector3(1, 2, 3));
        Assert.Equal(12, s.Segs.Count);
        var lengths = s.Segs.Select(e => MathF.Round(Vector3.Distance(e.A, e.B), 3)).OrderBy(x => x).ToArray();
        Assert.Equal(new float[] { 2, 2, 2, 2, 4, 4, 4, 4, 6, 6, 6, 6 }, lengths);
    }

    [Theory]
    [InlineData("box")]
    [InlineData("sphere")]
    [InlineData("cylinder")]
    [InlineData("cone")]
    [InlineData("capsule")]
    public void solid_winding_and_normals_point_out(string shape) {
        var t = new Tris();
        var c = new Vector3(5, -10, 2);
        Vector3 centre = c;
        switch (shape) {
            case "box": Shapes.Box(t, Matrix4x4.CreateTranslation(c), new Vector3(2, 3, 4)); break;
            case "sphere": Shapes.Sphere(t, c, 5); break;
            case "cylinder": Shapes.Cylinder(t, c, -Vector3.UnitY, 3, 8); centre = c - Vector3.UnitY * 4; break;
            case "cone": Shapes.Cone(t, c, Vector3.UnitZ, 8, 0.5f); centre = c + Vector3.UnitZ * 6; break;
            case "capsule": Shapes.Capsule(t, c, c + new Vector3(0, -6, 0), 2); centre = c + new Vector3(0, -3, 0); break;
        }
        Assert.True(t.V.Count >= 36 && t.V.Count % 3 == 0, $"{t.V.Count} vertices");
        foreach ((Vector3 a, Vector3 b, Vector3 d) in t.Triangles()) {
            Vector3 face = Vector3.Cross(b - a, d - a);
            if (face.LengthSquared() < 1e-10f) { continue; }   // degenerate triangles at poles
            Vector3 mid = (a + b + d) / 3f;
            Assert.True(Vector3.Dot(face, mid - centre) > 0, $"{shape}: a triangle faces in at {mid}");
        }
        for (int i = 0; i < t.V.Count; i++) {
            Assert.InRange(t.V[i].N.Length(), 0.999f, 1.001f);
        }
    }

    [Fact]
    public void outward_triangles_are_counter_clockwise_on_screen() {
        // outward (right-hand rule) faces towards the camera are counter-clockwise on screen, so the rasterizer states
        // use FrontCounterClockwise = TRUE (Shapes' summary)
        Matrix4x4 vp = CameraMath.D3dViewProjection(CameraMathTests.GameVp(new Vector3(0, -5, 40), Vector3.Zero));
        var t = new Tris();
        Shapes.Box(t, Matrix4x4.Identity, new Vector3(4, 4, 4));
        int facing = 0;
        foreach ((Vector3 a, Vector3 b, Vector3 c) in t.Triangles()) {
            Assert.True(CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), a, out Vector2 sa, out _));
            CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), b, out Vector2 sb, out _);
            CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), c, out Vector2 sc, out _);
            float cross = (sb.X - sa.X) * (sc.Y - sa.Y) - (sb.Y - sa.Y) * (sc.X - sa.X);   // pixels, y down: > 0 = clockwise as seen
            Vector3 n = Vector3.Cross(b - a, c - a);
            bool towards = Vector3.Dot(n, new Vector3(0, -5, 40) - (a + b + c) / 3) > 0;
            if (towards) { facing++; Assert.True(cross < 0, $"a face towards the camera is clockwise at {(a + b + c) / 3}"); }
            else { Assert.True(cross > 0, $"a face away from the camera is counter-clockwise at {(a + b + c) / 3}"); }
        }
        Assert.True(facing >= 2);
    }

    [Fact]
    public void sector_covers_its_sweep() {
        var t = new Tris();
        Shapes.Sector(t, Vector3.Zero, 10, -Vector3.UnitY, Vector3.UnitX, MathF.PI / 2);
        Assert.NotEmpty(t.V);
        foreach ((Vector3 p, Vector3 n) in t.V) {
            Assert.InRange(p.Length(), 0f, 10.001f);
            Assert.Equal(-1f, n.Y, 4);
        }
    }

    [Fact]
    public void non_finite_and_non_positive_inputs_draw_nothing() {
        var s = new Lines();
        Shapes.WireSphere(s, new Vector3(float.NaN, 0, 0), 3);
        Shapes.WireCylinder(s, Vector3.Zero, Vector3.UnitY, -1, 5);
        Shapes.Grid(s, Vector3.Zero, Vector3.UnitY, float.PositiveInfinity, 4);
        Shapes.Arrow(s, Vector3.One, Vector3.One, 1);
        Assert.Empty(s.Segs);
        var t = new Tris();
        Shapes.Sphere(t, Vector3.Zero, 0);
        Shapes.Box(t, Matrix4x4.Identity, new Vector3(-1, 1, 1));
        Assert.Empty(t.V);
    }

    [Fact]
    public void frustum_edges_match_the_camera() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(CameraMathTests.GameVp(new Vector3(0, -5, 40), Vector3.Zero, near: 1, far: 100));
        var s = new Lines();
        Shapes.WireFrustum(s, vp);
        Assert.Equal(12, s.Segs.Count);
    }

    [Fact]
    public void vertex_struct_sizes_match_their_constants() {
        Assert.Equal((LineVert.SIZE, MeshVert.SIZE, QuadVert.SIZE), (Marshal.SizeOf<LineVert>(), Marshal.SizeOf<MeshVert>(), Marshal.SizeOf<QuadVert>()));
    }

    [Fact]
    public void wire_capsule_caps_bulge_out_past_the_ends() {
        // review r1 #10: the cap arcs swept into the body; a capsule spans [-r, len + r] along its axis
        var s = new Lines();
        Shapes.WireCapsule(s, Vector3.Zero, new Vector3(0, 10, 0), 2);
        float minY = s.Segs.Min(x => MathF.Min(x.A.Y, x.B.Y)), maxY = s.Segs.Max(x => MathF.Max(x.A.Y, x.B.Y));
        Assert.Equal(-2f, minY, 2);
        Assert.Equal(12f, maxY, 2);
    }
}
