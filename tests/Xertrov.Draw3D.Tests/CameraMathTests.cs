using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Maths;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>Camera maths (plan task 2) against the game's own projection (FFX.exe 0x006526a0).</summary>
public class CameraMathTests {
    /// <summary>A camera built the way the game builds one: a right-handed look-at in render space and
    ///     <c>PMatrix4_perspective</c> 0x00456b80 (OpenGL clip z), multiplied in row-vector order.</summary>
    internal static Matrix4x4 GameVp(Vector3 eyeGame, Vector3 targetGame, float fovYDeg = 50f, float aspect = 16f / 9f,
                                     float near = 1f, float far = 2000f) {
        Vector3 r(Vector3 g) => new(-g.X, -g.Y, g.Z);
        // render space is y up after the negation (game y is down)
        Matrix4x4 view = Matrix4x4.CreateLookAt(r(eyeGame), r(targetGame), Vector3.UnitY);
        float c = 1f / MathF.Tan(fovYDeg * MathF.PI / 360f);
        var proj = new Matrix4x4(c / aspect, 0, 0, 0,
                                 0, c, 0, 0,
                                 0, 0, (far + near) / (near - far), -1,
                                 0, 0, 2 * far * near / (near - far), 0);
        return view * proj;
    }

    private static readonly Vector3 EYE = new(-400f, -80f, 120f), TARGET = new(-467f, 0f, 0f);

    [Fact]
    public void d3d_vp_negates_x_y_and_maps_z_to_0_w() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(GameVp(EYE, TARGET, near: 1f, far: 2000f));
        Vector3 dir = Vector3.Normalize(TARGET - EYE);
        Assert.True(CameraMath.WorldToClip(vp, EYE + dir * 1f, out Vector4 atNear));
        Assert.True(CameraMath.WorldToClip(vp, EYE + dir * 2000f, out Vector4 atFar));
        Assert.Equal(0f, atNear.Z / atNear.W, 3);
        Assert.Equal(1f, atFar.Z / atFar.W, 3);
        // the target is in the middle of the screen
        Assert.True(CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), TARGET, out Vector2 px, out _));
        Assert.InRange(px.X - 960f, -0.01f, 0.01f);
        Assert.InRange(px.Y - 540f, -0.01f, 0.01f);
    }

    [Fact]
    public void world_to_screen_matches_game_projection() {
        Matrix4x4 game = GameVp(EYE, TARGET);
        Matrix4x4 vp = CameraMath.D3dViewProjection(game);
        var rng = new Random(33);
        int checkedPoints = 0;
        for (int i = 0; i < 200; i++) {
            Vector3 p = TARGET + new Vector3(rng.NextSingle() * 200 - 100, rng.NextSingle() * 60 - 30, rng.NextSingle() * 200 - 100);
            if (!CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), p, out Vector2 px, out _)) { continue; }
            Vector2 g = GameProjection.Project3D(game, p, out _);
            Assert.InRange(px.X - (g.X + 960f), -0.01f, 0.01f);
            Assert.InRange(px.Y - (g.Y + 540f), -0.01f, 0.01f);
            checkedPoints++;
        }
        Assert.True(checkedPoints > 150);
    }

    [Fact]
    public void world_to_screen_matches_the_live_m1_matrix() {
        // camera +0x74 logged live in Luca (room 123), 2026-12-03, rows 0, 2, 3; row 1 from the same frame was not
        // logged, so this checks the x, depth and w columns only through the game's formula
        var game = new Matrix4x4(0.2974f, 0.6332f, -0.9682f, -0.9681f,
                                 0f, 1.6f, 0.1f, 0.1f,
                                 -1.7991f, 0.1047f, -0.1601f, -0.1601f,
                                 -139.76f, -371.26f, 528.97f, 530.95f);
        Matrix4x4 vp = CameraMath.D3dViewProjection(game);
        var p = new Vector3(-467.577f, 0f, -0.377f);   // the player's position in that frame
        Assert.True(CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), p, out Vector2 px, out float depth));
        Vector2 g = GameProjection.Project3D(game, p, out _);
        Assert.InRange(px.X - (g.X + 960f), -0.05f, 0.05f);
        Assert.InRange(depth, 0f, 1f);
    }

    [Fact]
    public void world_to_screen_rejects_points_behind() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(GameVp(EYE, TARGET));
        Vector3 behind = EYE - Vector3.Normalize(TARGET - EYE) * 50f;
        Assert.False(CameraMath.WorldToScreen(vp, new Vector2(1920, 1080), behind, out _, out _));
        Assert.False(CameraMath.WorldToClip(vp, new Vector3(float.NaN, 0, 0), out _));
    }

    [Fact]
    public void screen_ray_round_trips() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(GameVp(EYE, TARGET));
        var size = new Vector2(2560, 1080);
        var p = TARGET + new Vector3(30, -10, 25);
        Assert.True(CameraMath.WorldToScreen(vp, size, p, out Vector2 px, out _));
        Assert.True(CameraMath.ScreenRay(vp, size, px, out Ray3 ray));
        Vector3 toP = p - ray.Origin;
        float t = Vector3.Dot(toP, ray.Direction);
        Assert.True(Vector3.Distance(ray.At(t), p) < 0.05f, $"miss by {Vector3.Distance(ray.At(t), p)}");
    }

    [Fact]
    public void eye_and_forward_are_recovered() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(GameVp(EYE, TARGET));
        Assert.True(CameraMath.TryEyeAndForward(vp, out Vector3 eye, out Vector3 fwd));
        Assert.True(Vector3.Distance(eye, EYE) < 0.01f, $"eye {eye}");
        Assert.True(Vector3.Dot(fwd, Vector3.Normalize(TARGET - EYE)) > 0.9999f, $"forward {fwd}");
    }

    [Fact]
    public void snapshot_is_invalid_without_a_target() {
        var s = CameraSnapshot.From(GameVp(EYE, TARGET), Vector2.Zero, SceneKind.Field3D, 1, 1, 2000, 0.8f, 1.7f);
        Assert.False(s.IsValid);
        var t = CameraSnapshot.From(GameVp(EYE, TARGET), new Vector2(1920, 1080), SceneKind.Field3D, 1, 1, 2000, 0.8f, 1.7f);
        Assert.True(t.IsValid);
    }

    [Theory]
    [InlineData(50f)]
    [InlineData(30f)]
    [InlineData(70f)]
    public void focal_y_is_the_projection_scale(float fovYDeg) {
        Matrix4x4 vp = CameraMath.D3dViewProjection(GameVp(new Vector3(5, -30, -80), new Vector3(-20, -10, 30), fovYDeg));
        Assert.True(CameraMath.TryEyeAndForward(vp, out Vector3 eye, out Vector3 fwd));
        Assert.Equal(1f / MathF.Tan(fovYDeg * MathF.PI / 360f), CameraMath.FocalY(vp, eye, fwd), 3);
    }

    private static CameraSnapshot Snap(Vector3 eye, Vector3 target, SceneKind kind = SceneKind.Field3D, float fov = 50f, bool valid = true) {
        CameraSnapshot s = CameraSnapshot.From(GameVp(eye, target, fov), new Vector2(1920, 1080), kind, 1, 1, 2000,
                                               fov * MathF.PI / 180f, 16f / 9f);
        return valid ? s : s with { IsValid = false };
    }

    [Fact]
    public void camera_cuts_count_jumps_not_smooth_moves() {
        var cuts = new CameraCuts();
        Vector3 target = new(0, -10, 0);
        Assert.Equal(0, cuts.Update(Snap(new Vector3(0, -40, -100), target), 104));           // the first camera is not a cut
        // a smooth pan: a few units and a degree or two per frame
        for (int i = 1; i <= 60; i++) {
            float a = i * 0.02f;
            Assert.Equal(0, cuts.Update(Snap(new Vector3(MathF.Sin(a) * 100, -40, -MathF.Cos(a) * 100), target), 104));
        }
        // a jump to the other side of the room
        Assert.Equal(1, cuts.Update(Snap(new Vector3(300, -60, 200), new Vector3(0, -10, 50)), 340));
        Assert.Equal(1, cuts.Update(Snap(new Vector3(301, -60, 200), new Vector3(0, -10, 50)), 340));   // and on from there
        // a sharp turn in place (same eye, 90 degrees)
        Assert.Equal(2, cuts.Update(Snap(new Vector3(301, -60, 200), new Vector3(400, -60, 200)), 99));
        // a zoom cut (field of view 50 -> 25 in one frame)
        Assert.Equal(3, cuts.Update(Snap(new Vector3(301, -60, 200), new Vector3(400, -60, 200), fov: 25f), 99));
    }

    [Fact]
    public void camera_cuts_count_scene_changes_and_returning_cameras() {
        var cuts = new CameraCuts();
        Vector3 eye = new(0, -40, -100), target = new(0, -10, 0);
        cuts.Update(Snap(eye, target), 0);
        Assert.Equal(1, cuts.Update(Snap(eye, target, SceneKind.Battle), 0));               // same view, new scene kind
        Assert.Equal(1, cuts.Update(Snap(eye, target, SceneKind.Battle, valid: false), 0));  // no camera: not counted yet
        Assert.Equal(2, cuts.Update(Snap(eye, target, SceneKind.Battle), 0));                // the camera comes back
        Assert.Equal(2, cuts.Update(Snap(eye, target, SceneKind.Battle), 0));
        // unknown focus: a 100-unit default (a 20-unit move is not a cut, a 50-unit one is)
        Assert.Equal(2, cuts.Update(Snap(eye + new Vector3(20, 0, 0), target + new Vector3(20, 0, 0), SceneKind.Battle), 0));
        Assert.Equal(3, cuts.Update(Snap(eye + new Vector3(70, 0, 0), target + new Vector3(70, 0, 0), SceneKind.Battle), float.NaN));
    }

    [Fact]
    public void camera_cut_thresholds_scale_with_the_view() {
        // a move of 30 units is a cut close up (eye 40 units from what it looks at) but not when the camera is far
        Assert.True(CameraCuts.IsCut(Snap(new Vector3(0, -20, -40), new Vector3(0, -10, 0)), Snap(new Vector3(30, -20, -40), new Vector3(30, -10, 0)), 41));
        Assert.False(CameraCuts.IsCut(Snap(new Vector3(0, -200, -900), new Vector3(0, -10, 0)), Snap(new Vector3(30, -200, -900), new Vector3(30, -10, 0)), 920));
    }
}
