using System.Numerics;
using Xertrov.Draw3D.Geometry;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The vertex shader's line expansion, mirrored in C# (plan task 4).</summary>
public class LineExpansionTests {
    private static readonly Vector2 VIEW = new(1920, 1080);

    private static Vector2 Px(Vector4 c) => new((c.X / c.W + 1) * 0.5f * VIEW.X, (1 - c.Y / c.W) * 0.5f * VIEW.Y);

    [Fact]
    public void expand_offsets_by_half_width_pixels_perpendicular() {
        var a = new Vector4(-0.5f, 0f, 0.5f, 2f);   // screen x = 960 - 240 = 720 at w 2: ndc -0.25
        var b = new Vector4(0.5f, 0f, 0.5f, 2f);
        Vector4 up = LineExpansion.ExpandPixels(a, b, +1, 4, VIEW);
        Vector4 dn = LineExpansion.ExpandPixels(a, b, -1, 4, VIEW);
        Vector2 pu = Px(up), pd = Px(dn), p0 = Px(a);
        Assert.InRange(MathF.Abs(pu.Y - p0.Y), 1.999f, 2.001f);
        Assert.InRange(MathF.Abs(pd.Y - p0.Y), 1.999f, 2.001f);
        Assert.InRange(pu.X - p0.X, -1e-3f, 1e-3f);          // perpendicular to a horizontal segment
        Assert.True(MathF.Sign(pu.Y - p0.Y) == -MathF.Sign(pd.Y - p0.Y));
        Assert.Equal(a.Z, up.Z);
        Assert.Equal(a.W, up.W);
    }

    [Fact]
    public void both_ends_agree_on_the_side() {
        // the recorder flips Side at the other end, so the quad is (p,+1) (p,-1) (o,-1) (o,+1) seen from p: check that
        // the corner (o, -side) from o lies on the same screen side as (p, +side) from p
        var a = new Vector4(-0.5f, -0.2f, 0.5f, 2f);
        var b = new Vector4(0.6f, 0.3f, 0.5f, 3f);
        Vector2 pa = Px(LineExpansion.ExpandPixels(a, b, +1, 10, VIEW)) - Px(a);
        Vector2 pb = Px(LineExpansion.ExpandPixels(b, a, -1, 10, VIEW)) - Px(b);
        Assert.True(Vector2.Dot(pa, pb) > 0, $"{pa} vs {pb}");
    }

    [Fact]
    public void edge_sign_is_constant_along_each_geometric_side() {
        // M2 live bug: the edge varying used the raw side, which flips at the far end, so the anti-aliasing ramp went
        // to zero along each quad's diagonal and thick lines showed hatching. The four corners as the recorder emits
        // them: (a,b,+1) (a,b,-1) (b,a,-1) (b,a,+1); the quad's triangles are 0,1,2 and 2,1,3.
        Vector3 a = new(1, 2, 3), b = new(-4, 2, 9);
        float g0 = LineExpansion.GeometricSide(a, b, +1), g1 = LineExpansion.GeometricSide(a, b, -1);
        float g2 = LineExpansion.GeometricSide(b, a, -1), g3 = LineExpansion.GeometricSide(b, a, +1);
        Assert.Equal(g0, g2);                     // corners 0 and 2: one side (the expansion puts them together)
        Assert.Equal(g1, g3);
        Assert.Equal(-g0, g1);
        // and the screen expansion agrees: corner 2 lies on corner 0's side
        var ca = new Vector4(-0.5f, -0.2f, 0.5f, 2f);
        var cb = new Vector4(0.6f, 0.3f, 0.5f, 3f);
        Vector2 d0 = Px(LineExpansion.ExpandPixels(ca, cb, +1, 10, VIEW)) - Px(ca);
        Vector2 d2 = Px(LineExpansion.ExpandPixels(cb, ca, -1, 10, VIEW)) - Px(cb);
        Assert.True(Vector2.Dot(d0, d2) > 0);
    }

    [Fact]
    public void in_plane_expansion_stays_in_the_plane_at_half_width() {
        Vector3 n = new(0, -1, 0);
        Vector3 a = new(10, 5, 0), b = new(10, 5, 20);
        Vector3 c0 = LineExpansion.ExpandInPlane(a, b, +1, 4, n)!.Value;
        Vector3 c1 = LineExpansion.ExpandInPlane(a, b, -1, 4, n)!.Value;
        Vector3 c2 = LineExpansion.ExpandInPlane(b, a, -1, 4, n)!.Value;
        Assert.Equal(0f, Vector3.Dot(c0 - a, n), 5);           // in the plane: depth follows the floor
        Assert.Equal(2f, Vector3.Distance(c0, a), 4);          // half the world width
        Assert.Equal(-(c0 - a), c1 - a);                       // the other side
        Assert.Equal(c0 - a, c2 - b);                          // the far end's matching corner is offset the same way
        Assert.Equal(0f, Vector3.Dot(c0 - a, b - a), 4);       // perpendicular to the segment
        Assert.Null(LineExpansion.ExpandInPlane(a, a + n, +1, 4, n));   // along the normal: no in-plane side
    }

    [Fact]
    public void endpoint_behind_camera_is_clipped_to_the_near_plane() {
        var front = new Vector4(0.1f, 0.1f, 0.5f, 5f);
        var behind = new Vector4(0.3f, -0.2f, -2f, -4f);
        Vector4 c = LineExpansion.ExpandPixels(behind, front, +1, 3, VIEW);
        Assert.True(c.W >= LineExpansion.NEAR_W * 0.999f);
        Vector4 both = LineExpansion.ExpandPixels(behind, behind with { W = -1 }, +1, 3, VIEW);
        Assert.True(both.W < 0);   // the corner is culled
    }

    [Theory]
    [InlineData(10f)]
    [InlineData(100f)]
    [InlineData(900f)]
    public void depth_bias_equals_pulling_the_point_towards_the_eye(float distance) {
        // a game camera: clip z = A·w + B; biasing clip z by BiasZ must give the depth of the pulled point
        Matrix4x4 vp = Maths.CameraMath.D3dViewProjection(CameraMathTests.GameVp(new Vector3(0, -20, -50), new Vector3(10, -5, 40)));
        Assert.True(Maths.CameraMath.TryEyeAndForward(vp, out Vector3 eye, out Vector3 fwd));
        float b = LineExpansion.ProjectionZOffset(vp, eye, fwd);
        Assert.True(b < 0);
        Vector3 dir = Vector3.Normalize(fwd + new Vector3(0.2f, -0.1f, 0));
        Vector3 p = eye + dir * distance;
        const float F = 0.002f;
        Vector4 clip = Vector4.Transform(new Vector4(p, 1), vp);
        Vector4 pulled = Vector4.Transform(new Vector4(eye + dir * distance * (1 - F), 1), vp);
        float biasedDepth = (clip.Z + LineExpansion.BiasZ(b, F)) / clip.W;
        Assert.Equal(pulled.Z / pulled.W, biasedDepth, 5);
        // and the screen position does not move
        Assert.Equal(pulled.X / pulled.W, clip.X / clip.W, 4);
    }

    [Fact]
    public void depth_bias_is_zero_without_bias_and_clamped() {
        Assert.Equal(0f, LineExpansion.BiasZ(-2f, 0f));
        Assert.Equal(LineExpansion.BiasZ(-2f, 0.5f), LineExpansion.BiasZ(-2f, 0.9f));
        Assert.Equal(0f, LineExpansion.BiasZ(-2f, -1f));
    }
}
