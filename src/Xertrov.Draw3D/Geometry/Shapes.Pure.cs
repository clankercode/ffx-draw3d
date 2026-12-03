using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Geometry;

/// <summary>Receives line segments from <see cref="Shapes"/>.</summary>
internal interface ILineSink {
    void Segment(Vector3 a, Vector3 b);
}

/// <summary>Receives triangle vertices from <see cref="Shapes"/>: every three calls are one triangle.</summary>
internal interface ITriSink {
    void Vertex(Vector3 p, Vector3 n, Vector2 uv);
}

/// <summary>Tessellation in game space (design 4.1). Winding: a triangle whose <c>(b - a) × (c - a)</c> points out of
///     the shape is a front face. Game space is render space turned 180° about z (FFX.exe 0x006526a0 negates x and
///     y, determinant +1) and the game's view is right-handed (OpenGL convention), so such a triangle appears
///     counter-clockwise on screen (ShapesTests.outward_triangles_are_counter_clockwise_on_screen). draw3d's
///     rasterizer states therefore set <c>FrontCounterClockwise = TRUE</c>; consumer meshes use the same
///     right-hand-rule convention. All functions draw nothing for non-finite or non-positive sizes.</summary>
internal static class Shapes {
    public const int MIN_SEGMENTS = 12, MAX_SEGMENTS = 96;

    private static readonly Vector2[]?[] _rings = new Vector2[MAX_SEGMENTS + 1][];

    /// <summary>(cos, sin) of <c>MathF.Tau * i / segments</c> for i = 0..segments, cached per segment count (the same
    ///     float expression as the loops that used to compute it, so the points are unchanged). Empty outside
    ///     1..<see cref="MAX_SEGMENTS"/>: the caller computes them itself. A race only builds an identical table twice.</summary>
    internal static ReadOnlySpan<Vector2> Ring(int segments) {
        if (segments < 1 || segments > MAX_SEGMENTS) { return default; }
        Vector2[]? ring = _rings[segments];
        if (ring == null) {
            ring = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++) {
                float a = MathF.Tau * i / segments;
                ring[i] = new Vector2(MathF.Cos(a), MathF.Sin(a));
            }
            _rings[segments] = ring;
        }
        return ring;
    }

    /// <summary>(cos, sin) of <c>sweep * i / segments</c>, from the cached ring when the sweep is a full turn.</summary>
    private static Vector2 CosSin(ReadOnlySpan<Vector2> ring, float sweep, int i, int segments) {
        if (!ring.IsEmpty) { return ring[i]; }
        float a = sweep * i / segments;
        return new Vector2(MathF.Cos(a), MathF.Sin(a));
    }

    /// <summary>Segments for a circle of <paramref name="radius"/> world units: about one per 2 units of
    ///     circumference, clamped to 12..96.</summary>
    public static int Segments(float radius) =>
        !(radius > 0) || !float.IsFinite(radius) ? MIN_SEGMENTS
        : Math.Clamp((int)MathF.Ceiling(MathF.Tau * radius / 2f), MIN_SEGMENTS, MAX_SEGMENTS);

    /// <summary>Two unit vectors perpendicular to <paramref name="normal"/> and each other, with
    ///     <c>u × v = normal</c> (normalised).</summary>
    public static void Basis(Vector3 normal, out Vector3 u, out Vector3 v) {
        Vector3 n = SafeNormal(normal, GameSpace.Up);
        Vector3 helper = MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        u = Vector3.Normalize(Vector3.Cross(helper, n));
        v = Vector3.Cross(n, u);
    }

    public static Vector3 SafeNormal(Vector3 v, Vector3 fallback) {
        float len = v.Length();
        return len > 1e-12f && float.IsFinite(len) ? v / len : fallback;
    }

    public static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    public static bool Positive(float f) => f > 0 && float.IsFinite(f);

    // ---------------- lines ----------------

    /// <summary>An arc of <paramref name="segments"/> segments around <paramref name="normal"/>, from
    ///     <paramref name="start"/> (projected onto the plane) sweeping <paramref name="sweep"/> radians,
    ///     counter-clockwise seen from the normal's tip.</summary>
    public static void Arc(ILineSink sink, Vector3 c, float r, Vector3 normal, Vector3 start, float sweep, int segments) {
        if (!Finite(c) || !Positive(r) || !float.IsFinite(sweep) || segments < 1) { return; }
        SectorBasis(normal, start, out _, out Vector3 u, out Vector3 v);
        Vector3 prev = c + u * r;
        ReadOnlySpan<Vector2> ring = sweep == MathF.Tau ? Ring(segments) : default;
        for (int i = 1; i <= segments; i++) {
            Vector3 p = RimPoint(c, r, u, v, CosSin(ring, sweep, i, segments));
            sink.Segment(prev, p);
            prev = p;
        }
    }

    internal static void ArcPoints(Span<Vector3> points, Vector3 c, float r, Vector3 normal, Vector3 start, float sweep) {
        int segments = points.Length - 1;
        SectorBasis(normal, start, out _, out Vector3 u, out Vector3 v);
        points[0] = c + u * r;
        ReadOnlySpan<Vector2> ring = sweep == MathF.Tau ? Ring(segments) : default;
        for (int i = 1; i <= segments; i++) {
            points[i] = RimPoint(c, r, u, v, CosSin(ring, sweep, i, segments));
        }
    }

    public static void Circle(ILineSink sink, Vector3 c, float r, Vector3 normal, int segments) {
        Basis(normal, out Vector3 u, out _);
        Arc(sink, c, r, normal, u, MathF.Tau, segments);
    }

    /// <summary>The 8 corners of a box: bit 0 = +x, bit 1 = +y, bit 2 = +z (local), placed by
    ///     <paramref name="t"/>.</summary>
    public static void BoxCorners(Span<Vector3> dst, Matrix4x4 t, Vector3 half) {
        for (int i = 0; i < 8; i++) {
            var local = new Vector3((i & 1) != 0 ? half.X : -half.X, (i & 2) != 0 ? half.Y : -half.Y, (i & 4) != 0 ? half.Z : -half.Z);
            dst[i] = Vector3.Transform(local, t);
        }
    }

    /// <summary>Corner pairs of the 12 box edges (indices into <see cref="BoxCorners"/>).</summary>
    public static ReadOnlySpan<byte> BoxEdges => [0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7];

    public static void WireBox(ILineSink sink, Matrix4x4 t, Vector3 half) {
        if (!Finite(half) || half.X < 0 || half.Y < 0 || half.Z < 0) { return; }
        Span<Vector3> k = stackalloc Vector3[8];
        BoxCorners(k, t, half);
        ReadOnlySpan<byte> e = BoxEdges;
        for (int i = 0; i < e.Length; i += 2) { sink.Segment(k[e[i]], k[e[i + 1]]); }
    }

    public static void WireSphere(ILineSink sink, Vector3 c, float r) {
        int s = Segments(r);
        Circle(sink, c, r, Vector3.UnitX, s);
        Circle(sink, c, r, Vector3.UnitY, s);
        Circle(sink, c, r, Vector3.UnitZ, s);
    }

    /// <summary>A cylinder standing on <paramref name="baseCentre"/> along <paramref name="axis"/> (unit) for
    ///     <paramref name="height"/>: two rims and four side lines.</summary>
    public static void WireCylinder(ILineSink sink, Vector3 baseCentre, Vector3 axis, float r, float height) {
        if (!Finite(baseCentre) || !Positive(r) || !Positive(height)) { return; }
        Vector3 n = SafeNormal(axis, GameSpace.Up);
        Vector3 top = baseCentre + n * height;
        int s = Segments(r);
        Circle(sink, baseCentre, r, n, s);
        Circle(sink, top, r, n, s);
        Basis(n, out Vector3 u, out Vector3 v);
        foreach (Vector3 d in (ReadOnlySpan<Vector3>)[u, v, -u, -v]) { sink.Segment(baseCentre + d * r, top + d * r); }
    }

    /// <summary>A cone from <paramref name="apex"/> along <paramref name="dir"/>: the base rim and four lines.</summary>
    public static void WireCone(ILineSink sink, Vector3 apex, Vector3 dir, float length, float halfAngle) {
        if (!Finite(apex) || !Positive(length) || !(halfAngle > 0 && halfAngle < MathF.PI / 2)) { return; }
        Vector3 n = SafeNormal(dir, Vector3.UnitZ);
        Vector3 b = apex + n * length;
        float r = length * MathF.Tan(halfAngle);
        Circle(sink, b, r, n, Segments(r));
        Basis(n, out Vector3 u, out Vector3 v);
        foreach (Vector3 d in (ReadOnlySpan<Vector3>)[u, v, -u, -v]) { sink.Segment(apex, b + d * r); }
    }

    public static void WireCapsule(ILineSink sink, Vector3 a, Vector3 b, float r) {
        if (!Finite(a) || !Finite(b) || !Positive(r)) { return; }
        Vector3 axis = b - a;
        Vector3 n = SafeNormal(axis, GameSpace.Up);
        Basis(n, out Vector3 u, out Vector3 v);
        int s = Segments(r);
        Circle(sink, a, r, n, s);
        Circle(sink, b, r, n, s);
        foreach (Vector3 d in (ReadOnlySpan<Vector3>)[u, v, -u, -v]) { sink.Segment(a + d * r, b + d * r); }
        int half = Math.Max(6, s / 2);
        foreach (Vector3 side in (ReadOnlySpan<Vector3>)[u, v]) {
            Vector3 plane = Vector3.Cross(side, n);
            // the arc's second axis is plane × side = n (towards b), so +pi at b sweeps beyond b and -pi at a beyond a
            Arc(sink, b, r, plane, side, MathF.PI, half);
            Arc(sink, a, r, plane, side, -MathF.PI, half);
        }
    }

    /// <summary>A grid of <paramref name="cells"/> × <paramref name="cells"/> in the plane of
    ///     <paramref name="normal"/>.</summary>
    public static void Grid(ILineSink sink, Vector3 centre, Vector3 normal, float cell, int cells) {
        if (!Finite(centre) || !Positive(cell) || cells < 1 || cells > 1000) { return; }
        Basis(normal, out Vector3 u, out Vector3 v);
        float half = cell * cells / 2f;
        for (int i = 0; i <= cells; i++) {
            float o = -half + i * cell;
            sink.Segment(centre + u * o - v * half, centre + u * o + v * half);
            sink.Segment(centre + v * o - u * half, centre + v * o + u * half);
        }
    }

    /// <summary>The 12 edges of a frustum: the inverse of a game-to-D3D-clip view-projection maps the clip cube
    ///     (x, y in -1..1, z in 0..1) back.</summary>
    public static void WireFrustum(ILineSink sink, Matrix4x4 viewProjection) {
        if (!Matrix4x4.Invert(viewProjection, out Matrix4x4 inv)) { return; }
        Span<Vector3> k = stackalloc Vector3[8];
        for (int i = 0; i < 8; i++) {
            var h = Vector4.Transform(new Vector4((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : 0, 1), inv);
            if (MathF.Abs(h.W) < 1e-12f) { return; }
            k[i] = new Vector3(h.X, h.Y, h.Z) / h.W;
            if (!Finite(k[i])) { return; }
        }
        ReadOnlySpan<byte> e = BoxEdges;
        for (int i = 0; i < e.Length; i += 2) { sink.Segment(k[e[i]], k[e[i + 1]]); }
    }

    public static void Arrow(ILineSink sink, Vector3 from, Vector3 to, float head) {
        if (!Finite(from) || !Finite(to)) { return; }
        Vector3 d = to - from;
        float len = d.Length();
        if (!(len > 0)) { return; }
        sink.Segment(from, to);
        if (!Positive(head)) { return; }
        Vector3 n = d / len;
        Basis(n, out Vector3 u, out Vector3 v);
        float h = MathF.Min(head, len);
        Vector3 back = to - n * h;
        foreach (Vector3 s in (ReadOnlySpan<Vector3>)[u, -u, v, -v]) { sink.Segment(to, back + s * h * 0.4f); }
    }

    // ---------------- solids ----------------

    private static void Tri(ITriSink sink, Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc) {
        Vector3 n = SafeNormal(Vector3.Cross(b - a, c - a), GameSpace.Up);
        sink.Vertex(a, n, ua); sink.Vertex(b, n, ub); sink.Vertex(c, n, uc);
    }

    /// <summary>A flat triangle as given (front face when <c>(b-a)×(c-a)</c> points at the viewer: counter-clockwise
    ///     on screen).</summary>
    public static void Triangle(ITriSink sink, Vector3 a, Vector3 b, Vector3 c) {
        if (!Finite(a) || !Finite(b) || !Finite(c)) { return; }
        Tri(sink, a, b, c, Vector2.Zero, Vector2.UnitX, Vector2.One);
    }

    /// <summary>A quad a, b, c, d (two triangles; uv (0,0), (1,0), (1,1), (0,1)).</summary>
    public static void Quad(ITriSink sink, Vector3 a, Vector3 b, Vector3 c, Vector3 d) {
        if (!Finite(a) || !Finite(b) || !Finite(c) || !Finite(d)) { return; }
        Tri(sink, a, b, c, new(0, 0), new(1, 0), new(1, 1));
        Tri(sink, a, c, d, new(0, 0), new(1, 1), new(0, 1));
    }

    /// <summary>A solid box: 12 triangles facing out.</summary>
    public static void Box(ITriSink sink, Matrix4x4 t, Vector3 half) {
        if (!Finite(half) || half.X < 0 || half.Y < 0 || half.Z < 0) { return; }
        Span<Vector3> k = stackalloc Vector3[8];
        BoxCorners(k, t, half);
        // faces as corner indices wound so the normal points out in local space; a mirroring transform is fixed below
        ReadOnlySpan<byte> f = [1, 3, 7, 5,   0, 4, 6, 2,   2, 6, 7, 3,   0, 1, 5, 4,   4, 5, 7, 6,   0, 2, 3, 1];
        bool mirror = t.GetDeterminant() < 0;
        for (int i = 0; i < f.Length; i += 4) {
            if (mirror) { Quad(sink, k[f[i]], k[f[i + 3]], k[f[i + 2]], k[f[i + 1]]); }
            else { Quad(sink, k[f[i]], k[f[i + 1]], k[f[i + 2]], k[f[i + 3]]); }
        }
    }

    /// <summary>A UV sphere with smooth normals.</summary>
    public static void Sphere(ITriSink sink, Vector3 c, float r) {
        if (!Finite(c) || !Positive(r)) { return; }
        int lon = Segments(r), lat = Math.Max(6, lon / 2);
        ReadOnlySpan<Vector2> ring = Ring(lon);   // (cos, sin) of phi = Tau * j / lon
        for (int i = 0; i < lat; i++) {
            float t0 = MathF.PI * i / lat, t1 = MathF.PI * (i + 1) / lat;
            Vector2 cs0 = new(MathF.Cos(t0), MathF.Sin(t0)), cs1 = new(MathF.Cos(t1), MathF.Sin(t1));
            for (int j = 0; j < lon; j++) {
                Vector3 a = Dir(cs0, ring[j]), b = Dir(cs1, ring[j]), d = Dir(cs0, ring[j + 1]), e = Dir(cs1, ring[j + 1]);
                // (b-a)x(e-a) points out for this parametrisation (checked by the winding test)
                // per-corner texture coordinates: u around (phi), v from the top pole (theta)
                Vector2 ua = new((float)j / lon, (float)i / lat), ub = new((float)j / lon, (float)(i + 1) / lat);
                Vector2 ud = new((float)(j + 1) / lon, (float)i / lat), ue = new((float)(j + 1) / lon, (float)(i + 1) / lat);
                if (i > 0) { SmoothTri(sink, c, r, a, d, b, ua, ud, ub); }
                if (i < lat - 1) { SmoothTri(sink, c, r, b, d, e, ub, ud, ue); }
            }
        }
        // theta and phi as (cos, sin)
        static Vector3 Dir(Vector2 theta, Vector2 phi) => new(theta.Y * phi.X, -theta.X, theta.Y * phi.Y);
    }

    private static void SmoothTri(ITriSink sink, Vector3 c, float r, Vector3 a, Vector3 b, Vector3 d, Vector2 ua, Vector2 ub, Vector2 ud) {
        Vector3 pa = c + a * r, pb = c + b * r, pd = c + d * r;
        if (Vector3.Dot(Vector3.Cross(pb - pa, pd - pa), a + b + d) < 0) { (b, d) = (d, b); (pb, pd) = (pd, pb); (ub, ud) = (ud, ub); }
        sink.Vertex(pa, a, ua);
        sink.Vertex(pb, b, ub);
        sink.Vertex(pd, d, ud);
    }

    /// <summary>A flat disc (both faces drawn when culling is off; the front faces along <paramref name="normal"/>).</summary>
    public static void Disc(ITriSink sink, Vector3 c, float r, Vector3 normal) =>
        Sector(sink, c, r, normal, Vector3.Zero, MathF.Tau);

    internal static Vector3 RimPoint(Vector3 c, float r, Vector3 u, Vector3 v, Vector2 cs) =>
        c + (u * cs.X + v * cs.Y) * r;

    // Keep the original float arithmetic: for some radii a full turn counts one extra triangle.
    internal static int SectorSegments(float radius, float sweep) =>
        Math.Max(3, (int)MathF.Ceiling(Segments(radius) * MathF.Abs(sweep) / MathF.Tau));

    internal static Vector2 DiscUv(Vector2 cs) => new(0.5f + 0.5f * cs.X, 0.5f + 0.5f * cs.Y);

    /// <summary>A pie slice from <paramref name="start"/> sweeping <paramref name="sweep"/> around
    ///     <paramref name="normal"/>.</summary>
    public static void Sector(ITriSink sink, Vector3 c, float r, Vector3 normal, Vector3 start, float sweep) {
        if (!Finite(c) || !Positive(r) || !float.IsFinite(sweep) || sweep == 0) { return; }
        SectorBasis(normal, start, out Vector3 n, out Vector3 u, out Vector3 v);
        int segs = SectorSegments(r, sweep);
        ReadOnlySpan<Vector2> ring = sweep == MathF.Tau ? Ring(segs) : default;
        Vector2 cs1 = CosSin(ring, sweep, 0, segs);
        for (int i = 0; i < segs; i++) {
            Vector2 cs0 = cs1;
            cs1 = CosSin(ring, sweep, i + 1, segs);
            Vector3 p0 = RimPoint(c, r, u, v, cs0), p1 = RimPoint(c, r, u, v, cs1);
            // front along n: (p0-c)x(p1-c) is along n for a positive sweep
            if (sweep > 0) { sink.Vertex(c, n, new(0.5f, 0.5f)); sink.Vertex(p0, n, DiscUv(cs0)); sink.Vertex(p1, n, DiscUv(cs1)); }
            else { sink.Vertex(c, n, new(0.5f, 0.5f)); sink.Vertex(p1, n, DiscUv(cs1)); sink.Vertex(p0, n, DiscUv(cs0)); }
        }
    }

    internal static void SectorBasis(Vector3 normal, Vector3 start, out Vector3 n, out Vector3 u, out Vector3 v) {
        n = SafeNormal(normal, GameSpace.Up);
        Basis(n, out Vector3 u0, out _);
        u = SafeNormal(start - Vector3.Dot(start, n) * n, u0);
        v = Vector3.Cross(n, u);
    }

    /// <summary>A closed cylinder along <paramref name="axis"/>.</summary>
    public static void Cylinder(ITriSink sink, Vector3 baseCentre, Vector3 axis, float r, float height) {
        if (!Finite(baseCentre) || !Positive(r) || !Positive(height)) { return; }
        Vector3 n = SafeNormal(axis, GameSpace.Up);
        Basis(n, out Vector3 u, out Vector3 v);
        Vector3 top = baseCentre + n * height;
        int s = Segments(r);
        ReadOnlySpan<Vector2> ring = Ring(s);
        for (int i = 0; i < s; i++) {
            Vector3 d0 = u * ring[i].X + v * ring[i].Y, d1 = u * ring[i + 1].X + v * ring[i + 1].Y;
            Vector3 b0 = baseCentre + d0 * r, b1 = baseCentre + d1 * r, t0 = top + d0 * r, t1 = top + d1 * r;
            // side: the tangent T = d1 - d0 is along n × d, so (b1 - b0) × (t0 - b0) = T × n = d: outward
            sink.Vertex(b0, d0, new((float)i / s, 1)); sink.Vertex(b1, d1, new((float)(i + 1) / s, 1)); sink.Vertex(t0, d0, new((float)i / s, 0));
            sink.Vertex(b1, d1, new((float)(i + 1) / s, 1)); sink.Vertex(t1, d1, new((float)(i + 1) / s, 0)); sink.Vertex(t0, d0, new((float)i / s, 0));
        }
        Sector(sink, top, r, n, u, MathF.Tau);
        Sector(sink, baseCentre, r, -n, u, MathF.Tau);
    }

    /// <summary>A closed cone from <paramref name="apex"/> along <paramref name="dir"/>.</summary>
    public static void Cone(ITriSink sink, Vector3 apex, Vector3 dir, float length, float halfAngle) {
        if (!Finite(apex) || !Positive(length) || !(halfAngle > 0 && halfAngle < MathF.PI / 2)) { return; }
        Vector3 n = SafeNormal(dir, Vector3.UnitZ);
        Basis(n, out Vector3 u, out Vector3 v);
        Vector3 b = apex + n * length;
        float r = length * MathF.Tan(halfAngle);
        int s = Segments(r);
        ReadOnlySpan<Vector2> ring = Ring(s);
        for (int i = 0; i < s; i++) {
            Vector3 d0 = u * ring[i].X + v * ring[i].Y, d1 = u * ring[i + 1].X + v * ring[i + 1].Y;
            Vector3 p0 = b + d0 * r, p1 = b + d1 * r;
            Vector3 n0 = Vector3.Normalize(d0 * MathF.Cos(halfAngle) - n * MathF.Sin(halfAngle));
            Vector3 n1 = Vector3.Normalize(d1 * MathF.Cos(halfAngle) - n * MathF.Sin(halfAngle));
            Vector3 na = Vector3.Normalize(n0 + n1);
            sink.Vertex(apex, na, new(0.5f, 0)); sink.Vertex(p1, n1, new((float)(i + 1) / s, 1)); sink.Vertex(p0, n0, new((float)i / s, 1));
        }
        Sector(sink, b, r, n, u, MathF.Tau);
    }

    /// <summary>A closed capsule: a cylinder and two hemispheres.</summary>
    public static void Capsule(ITriSink sink, Vector3 a, Vector3 b, float r) {
        if (!Finite(a) || !Finite(b) || !Positive(r)) { return; }
        Vector3 axis = b - a;
        float len = axis.Length();
        Vector3 n = SafeNormal(axis, GameSpace.Up);
        Basis(n, out Vector3 u, out Vector3 v);
        int s = Segments(r), rings = Math.Max(3, s / 4);
        ReadOnlySpan<Vector2> ring = Ring(s);
        // texture coordinates: u around the axis, v along the whole capsule from b's tip (0) to a's tip (1)
        float total = len + 2 * r, vb = r / total, va = (r + len) / total;
        // side
        if (len > 0) {
            for (int i = 0; i < s; i++) {
                Vector3 d0 = u * ring[i].X + v * ring[i].Y, d1 = u * ring[i + 1].X + v * ring[i + 1].Y;
                Vector3 b0 = a + d0 * r, b1 = a + d1 * r, t0 = b + d0 * r, t1 = b + d1 * r;
                float u0 = (float)i / s, u1 = (float)(i + 1) / s;
                sink.Vertex(b0, d0, new(u0, va)); sink.Vertex(b1, d1, new(u1, va)); sink.Vertex(t0, d0, new(u0, vb));
                sink.Vertex(b1, d1, new(u1, va)); sink.Vertex(t1, d1, new(u1, vb)); sink.Vertex(t0, d0, new(u0, vb));
            }
        }
        Hemisphere(sink, b, r, n, u, v, s, rings, vb, 0f);
        Hemisphere(sink, a, r, -n, u, -v, s, rings, va, 1f);
    }

    /// <summary>A hemisphere around <paramref name="n"/>; texture v runs from <paramref name="vRim"/> at the rim to
    ///     <paramref name="vTip"/> at the tip (so a capsule's caps continue its side), u around the axis.</summary>
    private static void Hemisphere(ITriSink sink, Vector3 c, float r, Vector3 n, Vector3 u, Vector3 v, int s, int rings, float vRim, float vTip) {
        ReadOnlySpan<Vector2> ring = Ring(s);   // (cos, sin) of the azimuth Tau * i / s
        for (int k = 0; k < rings; k++) {
            float e0 = MathF.PI / 2 * k / rings, e1 = MathF.PI / 2 * (k + 1) / rings;
            Vector2 ce0 = new(MathF.Cos(e0), MathF.Sin(e0)), ce1 = new(MathF.Cos(e1), MathF.Sin(e1));
            float v0 = vRim + (vTip - vRim) * k / rings, v1 = vRim + (vTip - vRim) * (k + 1) / rings;
            for (int i = 0; i < s; i++) {
                Vector3 p00 = D(ce0, ring[i]), p01 = D(ce0, ring[i + 1]), p10 = D(ce1, ring[i]), p11 = D(ce1, ring[i + 1]);
                float u0 = (float)i / s, u1 = (float)(i + 1) / s;
                Out(sink, c, r, p00, p10, p01, new(u0, v0), new(u0, v1), new(u1, v0));
                if (k < rings - 1) { Out(sink, c, r, p01, p10, p11, new(u1, v0), new(u0, v1), new(u1, v1)); }
            }
        }
        // elevation and azimuth as (cos, sin)
        Vector3 D(Vector2 elev, Vector2 az) => (u * az.X + v * az.Y) * elev.X + n * elev.Y;
    }

    private static void Out(ITriSink sink, Vector3 c, float r, Vector3 a, Vector3 b, Vector3 d, Vector2 ua, Vector2 ub, Vector2 ud) {
        Vector3 pa = c + a * r, pb = c + b * r, pd = c + d * r;
        if (Vector3.Dot(Vector3.Cross(pb - pa, pd - pa), a + b + d) < 0) { (b, d) = (d, b); (pb, pd) = (pd, pb); (ub, ud) = (ud, ub); }
        sink.Vertex(pa, a, ua); sink.Vertex(pb, b, ub); sink.Vertex(pd, d, ud);
    }
}
