using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Interop;
using Xertrov.Draw3D.Maths;
using Xertrov.Draw3D.Render;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The debug readout's GPU timing ring and depth probe (plan task 18; the M3 HUD readback).</summary>
public class DebugReadoutTests {
    private static ulong[] Ticks(ulong world = 0, ulong late = 0, ulong after = 0, ulong overlay = 0) => [world, late, after, overlay];

    [Fact]
    public void timing_reads_a_finished_slot_and_converts_ticks_to_microseconds() {
        var r = new GpuTimingRing();
        Assert.True(double.IsNaN(r.Microseconds(GpuPass.World)));
        Assert.True(r.BeginFrame());
        int first = r.Current;
        r.Used(GpuPass.World);
        r.Used(GpuPass.Late);
        r.EndFrame();
        Span<int> pending = stackalloc int[GpuTimingRing.SLOTS];
        Assert.Equal(0, r.Pending(pending));   // the frame being recorded is never read
        Assert.True(r.BeginFrame());
        Assert.Equal(1, r.Pending(pending));
        Assert.Equal(first, pending[0]);
        r.Complete(first, Ticks(world: 250, late: 40), 1_000_000, disjoint: false);
        Assert.Equal(250, r.Microseconds(GpuPass.World), 6);
        Assert.Equal(40, r.Microseconds(GpuPass.Late), 6);
        Assert.True(double.IsNaN(r.Microseconds(GpuPass.AfterPost)));   // not used in that frame
        Assert.Equal(0, r.Pending(pending));
        Assert.Equal(1, r.Read);
    }

    [Fact]
    public void timing_shows_no_result_for_a_pass_that_stopped_running_or_whose_stamps_were_reversed() {
        var r = new GpuTimingRing();
        r.BeginFrame();
        r.Used(GpuPass.World);
        r.Used(GpuPass.AfterPost);
        r.EndFrame();
        r.BeginFrame();
        r.Complete(0, Ticks(world: 10, after: 11), 1_000_000, disjoint: false);
        Assert.Equal(11, r.Microseconds(GpuPass.AfterPost), 6);
        r.Used(GpuPass.World);                                            // AfterPost gave up (MSAA): World only
        r.EndFrame();
        r.BeginFrame();
        r.Complete(1, Ticks(world: GpuTimingRing.REVERSED), 1_000_000, disjoint: false);
        Assert.True(double.IsNaN(r.Microseconds(GpuPass.AfterPost)));    // not its last time any more
        Assert.True(double.IsNaN(r.Microseconds(GpuPass.World)));        // reversed: no result, not 0 µs
        Assert.Equal(1, r.Reversed);
        Assert.Equal(2, r.Read);
    }

    [Fact]
    public void timing_drops_a_slot_the_ring_comes_back_to_unread_and_never_reads_an_unended_one() {
        var r = new GpuTimingRing();
        for (int i = 0; i < GpuTimingRing.SLOTS; i++) {
            Assert.True(r.BeginFrame());
            if (i != 1) { r.EndFrame(); }   // slot 1 never ends (the frame's last pass did not run)
        }
        Span<int> pending = stackalloc int[GpuTimingRing.SLOTS];
        int n = r.Pending(pending);
        // oldest first, the current slot (the last) and the unended one (1) skipped
        int[] expected = [0, .. Enumerable.Range(2, GpuTimingRing.SLOTS - 3)];
        Assert.Equal(expected, pending[..n].ToArray());
        Assert.False(r.BeginFrame());   // back at slot 0, still unread: dropped and reused
        Assert.Equal(1, r.Dropped);
    }

    [Fact]
    public void timing_counts_a_disjoint_slot_without_using_its_numbers() {
        var r = new GpuTimingRing();
        r.BeginFrame();
        r.Used(GpuPass.World);
        r.EndFrame();
        r.BeginFrame();
        r.Complete(0, Ticks(world: 999), 1_000_000, disjoint: true);
        Assert.Equal(1, r.Disjoint);
        Assert.True(double.IsNaN(r.Microseconds(GpuPass.World)));
        r.Complete(0, Ticks(world: 999), 0, disjoint: false);   // a zero frequency is unusable too
        Assert.Equal(2, r.Disjoint);
    }

    [Theory]
    [InlineData(0x00000000u, 0f)]
    [InlineData(0x00FFFFFFu, 1f)]
    [InlineData(0xAB800000u, 0.5f)]   // the stencil byte is ignored
    public void d24_texels_read_as_unit_depth(uint texel, float depth) =>
        Assert.Equal(depth, DepthProbe.D24(texel), 4);

    [Fact]
    public void probe_texels_stay_inside_the_texture() {
        Assert.True(DepthProbe.Texel(new Vector2(10.7f, 3.2f), 20, 10, out uint x, out uint y));
        Assert.Equal((10u, 3u), (x, y));
        Assert.False(DepthProbe.Texel(new Vector2(20f, 3f), 20, 10, out _, out _));
        Assert.False(DepthProbe.Texel(new Vector2(-1f, 3f), 20, 10, out _, out _));
        Assert.False(DepthProbe.Texel(new Vector2(float.NaN, 3f), 20, 10, out _, out _));
    }

    [Fact]
    public void probe_depth_round_trips_to_the_world_point_drawn_there() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(CameraMathTests.GameVp(new Vector3(-400f, -80f, 120f), new Vector3(-467f, 0f, 0f)));
        var target = new Vector2(1920, 1080);
        var point = new Vector3(-450f, -10f, 30f);
        Assert.True(CameraMath.WorldToScreen(vp, target, point, out Vector2 px, out float depth));
        // the probe reads the texel the point falls in and unprojects that texel's centre: within a pixel's footprint
        Vector2 texel = new(MathF.Floor(px.X), MathF.Floor(px.Y));
        Assert.True(DepthProbe.ToWorld(vp, target, texel, depth, out Vector3 world));
        Assert.True(Vector3.Distance(point, world) < 0.5f, $"{world} vs {point}");
        DepthSample s = DepthProbe.Sample(vp, target, px, (uint)MathF.Round(depth * 16777215f));
        Assert.True(s.Valid && s.HasWorld);
        Assert.True(Vector3.Distance(point, s.World) < 0.5f, $"{s.World} vs {point}");
    }

    [Fact]
    public void probe_far_plane_has_no_world_point() {
        Matrix4x4 vp = CameraMath.D3dViewProjection(CameraMathTests.GameVp(new Vector3(-400f, -80f, 120f), new Vector3(-467f, 0f, 0f)));
        DepthSample s = DepthProbe.Sample(vp, new Vector2(1920, 1080), new Vector2(960, 540), 0x00FFFFFF);
        Assert.True(s.Valid);
        Assert.False(s.HasWorld);
        Assert.Equal(1f, s.Depth);
    }

    [Fact]
    public void a_camera_goes_stale_half_a_second_after_the_last_3d_frame() {
        long f = System.Diagnostics.Stopwatch.Frequency, t0 = 1_000 * f;
        Assert.True(SnapshotCamera.Current(t0, t0));
        Assert.True(SnapshotCamera.Current(t0, t0 + f * 4 / 10));
        Assert.False(SnapshotCamera.Current(t0, t0 + f / 2));   // the sphere grid: no 3D frame for 0.5 s
        Assert.False(SnapshotCamera.Current(0, t0));            // never rendered
        Assert.True(double.IsPositiveInfinity(SnapshotCamera.Age(0, t0)));
        Assert.False(SnapshotCamera.None.IsValid);
    }

    [Fact]
    public void a_stale_camera_keeps_its_output_rect_target_kind_and_cuts_and_stops_projecting() {
        long f = System.Diagnostics.Stopwatch.Frequency, t0 = 1_000 * f;
        Matrix4x4 vp = Matrix4x4.CreatePerspectiveFieldOfView(1f, 16f / 9f, 1f, 1000f);
        CameraSnapshot s = CameraSnapshot.From(vp, new Vector2(1920, 1080), SceneKind.Battle, 7, 1, 1000, 1, 16f / 9f)
                           with { CutIndex = 6 };
        Assert.True(s.IsValid);
        var rect = new ScreenRect { X = 10, Width = 1900, Height = 1080 };
        var cam = new SnapshotCamera(s, rect, t0);
        Assert.Same(cam, cam.ForReader(t0 + f / 10));            // current: the camera itself
        SnapshotCamera stale = cam.ForReader(t0 + f);            // a menu: no 3D frame for 1 s
        Assert.False(stale.IsValid);
        Assert.Equal(rect, stale.OutputRect);
        Assert.Equal(new Vector2(1920, 1080), stale.TargetSize);
        Assert.Equal(SceneKind.Battle, stale.Kind);
        Assert.Equal(6, stale.CutIndex);
        Assert.False(stale.WorldToScreen(Vector3.Zero, out _, out _));
        Assert.False(stale.ScreenToWorldRay(new Vector2(960, 540), out _));
        Assert.Same(stale, cam.ForReader(t0 + 2 * f));           // built once, no allocation per read
        Assert.Same(SnapshotCamera.None, SnapshotCamera.None.ForReader(t0));
    }

    // review r1 N1: a field dropped from StateDiff.First would make dev.state_check pass falsely. Every field of the
    // saved state (found by reflection, so a new field is covered or this test fails on its type) and every word of the
    // viewports, scissors and blend factor in use must be compared.
    [Fact]
    public unsafe void the_state_check_compares_every_saved_field_and_target() {
        static SavedState Base() {
            SavedState a = default;
            a.ViewportCount = a.ScissorCount = (uint)D3D.VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;
            return a;
        }
        SavedState a = Base();
        var inline = new List<string>();
        foreach (var f in typeof(SavedState).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) {
            if (f.FieldType.IsDefined(typeof(System.Runtime.CompilerServices.InlineArrayAttribute), false)) {
                inline.Add(f.Name);   // word by word below
                continue;
            }
            object box = Base();
            if (f.FieldType.IsPointer) { f.SetValue(box, System.Reflection.Pointer.Box((void*)0x1234, f.FieldType)); }
            else if (f.FieldType == typeof(uint)) { f.SetValue(box, (uint)f.GetValue(box)! ^ 0x5Au); }
            else { Assert.Fail($"SavedState.{f.Name}: a {f.FieldType} field; extend this test and StateDiff.First"); }
            SavedState b = (SavedState)box;
            Assert.True(StateDiff.First(&a, &b) != null, $"SavedState.{f.Name} is not compared");
        }
        (string name, int offset, int size)[] arrays = [
            ("Viewport", (int)((byte*)&a.Viewport - (byte*)&a), sizeof(SavedState.Viewports)),
            ("Scissor", (int)((byte*)&a.Scissor - (byte*)&a), sizeof(SavedState.Rects)),
            ("BlendFactor", (int)((byte*)&a.BlendFactor - (byte*)&a), sizeof(SavedState.Floats4)),
        ];
        // every inline-array field is one of the word-by-word cases (a new one fails here until it is listed)
        Assert.Equal(arrays.Select(x => x.name).Order(), inline.Order());
        foreach ((string name, int offset, int size) in arrays) {
            for (int k = 0; k < size; k += 4) {
                SavedState b = Base();
                *(uint*)((byte*)&b + offset + k) ^= 0x5A5A5A5Au;
                Assert.True(StateDiff.First(&a, &b) != null, $"SavedState.{name} byte {k} is not compared");
            }
        }
        for (int w = 0; w < sizeof(SavedTargets) / 4; w++) {
            SavedTargets ta = default, tb = default;
            ((uint*)&tb)[w] ^= 0x5A5A5A5Au;
            Assert.NotNull(StateDiff.First(&a, &a, &ta, &tb));
        }
    }

    [Fact]
    public void timing_counts_a_failed_slot_and_frees_it() {
        var r = new GpuTimingRing();
        r.BeginFrame();
        r.EndFrame();
        r.BeginFrame();
        r.Fail(0);
        Assert.Equal(1, r.Failed);
        Span<int> pending = stackalloc int[GpuTimingRing.SLOTS];
        Assert.Equal(0, r.Pending(pending));
    }

    [Fact]
    public unsafe void the_disjoint_query_data_is_16_bytes_as_getdata_requires() =>
        Assert.Equal(16, sizeof(Xertrov.Draw3D.Interop.D3D11_QUERY_DATA_TIMESTAMP_DISJOINT));

    [Fact]
    public void query_kinds_are_d3d11_h_values() {
        // D3D11_QUERY: EVENT, OCCLUSION, TIMESTAMP, TIMESTAMP_DISJOINT (live: 1 made occlusion queries, whose 8-byte
        // data made every 16-byte disjoint read fail with E_INVALIDARG)
        Assert.Equal(0u, Xertrov.Draw3D.Interop.D3D.QUERY_EVENT);
        Assert.Equal(1u, Xertrov.Draw3D.Interop.D3D.QUERY_OCCLUSION);
        Assert.Equal(2u, Xertrov.Draw3D.Interop.D3D.QUERY_TIMESTAMP);
        Assert.Equal(3u, Xertrov.Draw3D.Interop.D3D.QUERY_TIMESTAMP_DISJOINT);
    }

    [Fact]
    public unsafe void state_diff_names_the_first_changed_state() {
        Xertrov.Draw3D.Render.SavedState a = default, b = default;
        Assert.Null(StateDiff.First(&a, &b));
        b.Ps = (void*)0x1234;
        Assert.Equal("pixel shader", StateDiff.First(&a, &b));
        b = a;
        a.ViewportCount = b.ViewportCount = 1;
        ((Xertrov.Draw3D.Interop.D3D11_VIEWPORT*)&b.Viewport)[0].Width = 1920;
        Assert.Equal("viewport 0", StateDiff.First(&a, &b));
        b = a;
        b.BlendFactor[2] = 0.5f;
        Assert.Equal("blend factor", StateDiff.First(&a, &b));
        b = a;
        b.StencilRef = 1;
        Assert.Equal("depth-stencil state", StateDiff.First(&a, &b));
        SavedTargets ta = default, tb = default;
        tb.Dsv = (void*)0x10;
        Assert.Equal("render targets", StateDiff.First(&a, &a, &ta, &tb));
        Assert.Null(StateDiff.First(&a, &a, &ta, &ta));
    }

    [Fact]
    public unsafe void state_diff_ignores_viewports_past_the_count() {
        Xertrov.Draw3D.Render.SavedState a = default, b = default;
        a.ViewportCount = b.ViewportCount = 1;
        ((Xertrov.Draw3D.Interop.D3D11_VIEWPORT*)&b.Viewport)[3].Width = 99;   // unbound slot: whatever the Get left
        Assert.Null(StateDiff.First(&a, &b));
    }
}
