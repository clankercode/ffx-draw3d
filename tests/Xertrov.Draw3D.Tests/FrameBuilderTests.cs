using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public class FrameBuilderTests {
    private static readonly IDraw3DCamera Cam = Recorder.NullCamera.Instance;

    private static FramePacket Build(FrameBuilder b, FrameInfo info = default) {
        var p = new FramePacket();
        b.Build(p, Cam, info);
        return p;
    }

    [Fact]
    public void equal_order_source_and_scene_keep_registration_order_every_frame() {
        // core review r1 finding 11: each retained object numbered its items from 0, the builder's recorder kept
        // counting, so from the second frame the scene's items sorted before the source's on an Order tie
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        c.AddFrameSource(f => f.Point(Vector3.Zero));
        c.CreateScene().Add(f => f.Line(Vector3.Zero, Vector3.UnitX));
        for (int frame = 0; frame < 3; frame++) {
            FramePacket p = Build(b);
            Assert.Equal(2, p.ItemCount);
            Assert.Equal(ShaderKind.Point, p.Items[0].Key.Shader);
            Assert.True(p.Items[0].Sequence < p.Items[1].Sequence, $"frame {frame}");
        }
    }

    [Fact]
    public void sources_run_in_order() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "/mods/t");
        var calls = new List<string>();
        c.AddFrameSource(_ => calls.Add("late"), 5);
        c.AddFrameSource(_ => calls.Add("early"), -1);
        c.AddFrameSource(_ => calls.Add("zero-a"));
        c.AddFrameSource(_ => calls.Add("zero-b"), 0);
        Build(b);
        Assert.Equal(["early", "zero-a", "zero-b", "late"], calls);
    }

    [Fact]
    public void has_work_sees_a_source_added_before_any_build() {
        // The module checks HasWork before it builds: a source must count before the first Build (M2 live bug: the
        // snapshot was only refreshed inside Build, so nothing was ever built).
        var b = new FrameBuilder();
        Assert.False(b.HasWork);
        IDisposable s = b.CreateContext("t", "").AddFrameSource(_ => { });
        Assert.True(b.HasWork);
        s.Dispose();
        Assert.False(b.HasWork);
        IDraw3DScene scene = b.CreateContext("u", "").CreateScene();
        Assert.True(b.HasWork);
        scene.Visible = false;
        Assert.False(b.HasWork);
    }

    [Fact]
    public void source_handle_reports_disabling() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        IDraw3DSourceHandle ok = c.AddFrameSource(_ => { });
        IDraw3DSourceHandle bad = c.AddFrameSource(_ => throw new InvalidOperationException("boom"));
        Build(b);
        Assert.False(ok.Disabled);
        Assert.Null(ok.DisabledReason);
        Assert.True(bad.Disabled);
        Assert.Contains("InvalidOperationException: boom", bad.DisabledReason);
        bad.Dispose();
        Assert.True(bad.Disabled);
        Assert.Contains("boom", bad.DisabledReason);                 // the first reason stays
        ok.Dispose();
        Assert.Equal("removed", ok.DisabledReason);
    }

    [Fact]
    public void source_orders_reach_the_items() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        c.AddFrameSource(f => f.Line(Vector3.Zero, Vector3.One), 7);
        FramePacket p = Build(b);
        Assert.Equal(7, p.Items[0].Order);
    }

    [Fact]
    public void throwing_source_is_rolled_back_and_disabled_alone() {
        var b = new FrameBuilder();
        var log = new List<string>();
        b.Log = log.Add;
        IDraw3DContext bad = b.CreateContext("bad-mod", "");
        IDraw3DContext good = b.CreateContext("good-mod", "");
        int badCalls = 0;
        bad.AddFrameSource(f => { badCalls++; f.Line(Vector3.Zero, Vector3.One); f.Text(Vector3.Zero, "x"); throw new InvalidOperationException("boom"); });
        good.AddFrameSource(f => f.Point(Vector3.UnitX));
        FramePacket p = Build(b);
        Assert.Equal(0, p.LineCount);
        Assert.Equal(4, p.QuadCount);
        Assert.Equal(1, p.ItemCount);
        Assert.Single(log);
        Assert.Contains("bad-mod", log[0]);
        Assert.Contains("boom", log[0]);
        Build(b);
        Assert.Equal(1, badCalls);
        Assert.Single(log);
        Assert.Contains(b.Stats, s => s.Owner == "bad-mod" && s.Disabled);
    }

    [Fact]
    public void a_throwing_source_never_leaves_an_earlier_sources_item_longer() {
        // core review r1 finding 1 (probe p37): two same-order sources; the second's first draw could extend the
        // first source's item, which its rollback then left covering vertices that no longer exist
        var b = new FrameBuilder();
        b.Log = _ => { };
        IDraw3DContext a = b.CreateContext("a", "");
        IDraw3DContext c = b.CreateContext("c", "");
        a.AddFrameSource(f => f.Line(Vector3.Zero, Vector3.UnitX));
        c.AddFrameSource(f => { f.Line(Vector3.UnitX, Vector3.Zero); f.Line(Vector3.Zero, Vector3.UnitY); throw new InvalidOperationException("boom"); });
        FramePacket p = Build(b);
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(p.LineCount / 4, p.Items[0].Count);   // items cover recorded segments only
        Assert.Equal(1, p.Items[0].Count);
    }

    [Fact]
    public void same_style_draws_of_two_sources_stay_separate_items() {
        var b = new FrameBuilder();
        b.CreateContext("a", "").AddFrameSource(f => f.Line(Vector3.Zero, Vector3.UnitX));
        b.CreateContext("c", "").AddFrameSource(f => f.Line(Vector3.UnitX, Vector3.UnitY));
        FramePacket p = Build(b);
        Assert.Equal(2, p.ItemCount);
        Assert.Equal(1, p.Items[0].Count);
        Assert.Equal(1, p.Items[1].Count);
    }

    [Fact]
    public void disposed_source_stops() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        int calls = 0;
        IDisposable s = c.AddFrameSource(_ => calls++);
        Build(b);
        s.Dispose();
        s.Dispose();
        Build(b);
        Assert.Equal(1, calls);
        Assert.False(b.HasWork);
    }

    [Fact]
    public void context_dispose_removes_its_sources_and_scenes() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        IDraw3DContext other = b.CreateContext("other", "");
        c.AddFrameSource(f => f.Line(Vector3.Zero, Vector3.One));
        c.CreateScene().Add(f => f.Point(Vector3.Zero));
        other.AddFrameSource(f => f.Sphere(Vector3.Zero, 1));
        Assert.True(Build(b).LineCount > 0);
        c.Dispose();
        FramePacket p = Build(b);
        Assert.Equal(0, p.LineCount);
        Assert.Equal(0, p.QuadCount);
        Assert.True(p.TriCount > 0);
        Assert.Throws<ObjectDisposedException>(() => c.AddFrameSource(_ => { }));
    }

    [Fact]
    public void retained_object_records_once_and_tracks_transform() {
        var b = new FrameBuilder();
        IDraw3DScene scene = b.CreateContext("t", "").CreateScene();
        int builds = 0;
        IDraw3DObject o = scene.Add(f => { builds++; f.Line(Vector3.Zero, Vector3.UnitX); });
        Assert.Equal(Vector3.Zero, Build(b).Lines[0].P);
        o.Transform = Matrix4x4.CreateTranslation(0, 0, 5);
        FramePacket p = Build(b);
        Assert.Equal(new Vector3(0, 0, 5), p.Lines[0].P);
        Assert.Equal(new Vector3(1, 0, 5), p.Lines[2].P);
        Assert.Equal(new Vector3(0.5f, 0, 5), p.Items[0].Centre);
        Build(b);
        Assert.Equal(1, builds);
    }

    [Fact]
    public void retained_tint_multiplies_item_tint() {
        var b = new FrameBuilder();
        IDraw3DObject o = b.CreateContext("t", "").CreateScene().Add(f => f.Line(Vector3.Zero, Vector3.UnitX));
        o.Tint = Color4.Rgba(1, 0.5f, 1, 0.5f);
        FramePacket p = Build(b);
        Assert.Equal(Color4.Rgba(1, 0.5f, 1, 0.5f), p.Items[0].Tint);
    }

    [Fact]
    public void retained_anchors_are_remapped_into_the_frame() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        c.AddFrameSource(f => f.Point(Anchor.Enemy(1, Vector3.Zero), default), -1);
        c.CreateScene().Add(f => { f.Point(Anchor.Player(), default); f.Point(Anchor.Enemy(1, Vector3.Zero), default); });
        FramePacket p = Build(b);
        Assert.Equal(2, p.AnchorCount);
        Assert.Equal(Anchor.Enemy(1, Vector3.Zero), p.Anchors[0]);
        Assert.Equal(Anchor.Player(), p.Anchors[1]);
        Assert.Equal([0f, 1f, 0f], new[] { p.Quads[0].Anchor, p.Quads[4].Anchor, p.Quads[8].Anchor });
    }

    [Fact]
    public void scene_visible_false_hides_all() {
        var b = new FrameBuilder();
        IDraw3DScene scene = b.CreateContext("t", "").CreateScene();
        scene.Add(f => f.Line(Vector3.Zero, Vector3.UnitX));
        IDraw3DObject hidden = scene.Add(f => f.Point(Vector3.Zero));
        hidden.Visible = false;
        FramePacket p = Build(b);
        Assert.Equal(4, p.LineCount);
        Assert.Equal(0, p.QuadCount);
        scene.Visible = false;
        Assert.Equal(0, Build(b).TotalVertices);
        Assert.False(b.HasWork);
    }

    [Fact]
    public void scene_dispose_frees_objects() {
        var b = new FrameBuilder();
        IDraw3DScene scene = b.CreateContext("t", "").CreateScene();
        IDraw3DObject o = scene.Add(f => f.Line(Vector3.Zero, Vector3.UnitX));
        scene.Dispose();
        Assert.Equal(0, Build(b).TotalVertices);
        Assert.Throws<ObjectDisposedException>(() => o.Rebuild(f => { }));
    }

    [Fact]
    public void rebuild_bumps_version_and_replaces_geometry() {
        var b = new FrameBuilder();
        var o = (FrameBuilder.RetainedObject)b.CreateContext("t", "").CreateScene().Add(f => f.Line(Vector3.Zero, Vector3.UnitX));
        int v = o.Version;
        o.Rebuild(f => f.Point(Vector3.Zero));
        Assert.Equal(v + 1, o.Version);
        FramePacket p = Build(b);
        Assert.Equal(0, p.LineCount);
        Assert.Equal(4, p.QuadCount);
    }

    [Fact]
    public void frame_info_reaches_sources() {
        var b = new FrameBuilder();
        FrameInfo seen = default;
        b.CreateContext("t", "").AddFrameSource(f => seen = new FrameInfo(f.IsTick, f.TicksSinceLastBuild, f.FrameSeconds, f.TimeMs));
        Build(b, new FrameInfo(true, 3, 0.0125f, 99));
        Assert.Equal(new FrameInfo(true, 3, 0.0125f, 99), seen);
    }

    [Fact]
    public void scene_order_sorts_with_sources() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        IDraw3DScene scene = c.CreateScene();
        scene.Add(f => f.Point(Vector3.Zero));
        c.AddFrameSource(f => f.Line(Vector3.Zero, Vector3.One), 1);
        scene.Order = 2;
        FramePacket p = Build(b);
        Assert.Equal(StreamKind.Lines, p.Items[0].Key.Stream);
        Assert.Equal(StreamKind.Quads, p.Items[1].Key.Stream);
        Assert.Equal(2, p.Items[1].Order);
    }

    [Fact]
    public void add_source_from_another_thread_is_safe() {
        var b = new FrameBuilder();
        IDraw3DContext c = b.CreateContext("t", "");
        c.AddFrameSource(f => f.Line(Vector3.Zero, Vector3.One));
        using var stop = new CancellationTokenSource();
        Exception? error = null;
        var writer = new Thread(() => {
            try {
                while (!stop.IsCancellationRequested) {
                    IDisposable s = c.AddFrameSource(f => f.Point(Vector3.Zero));
                    IDraw3DScene sc = c.CreateScene();
                    IDraw3DObject o = sc.Add(f => f.Line(Vector3.Zero, Vector3.UnitZ));
                    o.Transform = Matrix4x4.CreateTranslation(1, 2, 3);
                    s.Dispose();
                    sc.Dispose();
                }
            } catch (Exception ex) { error = ex; }
        });
        writer.Start();
        var p = new FramePacket();
        for (int i = 0; i < 1000; i++) {
            p.Reset();
            b.Build(p, Cam, default);
            Assert.True(p.LineCount >= 4);
        }
        stop.Cancel();
        writer.Join();
        Assert.Null(error);
    }

    [Fact]
    public void rollback_restores_the_dropped_and_rejected_counts() {
        // review r1 #7: a source that hit the limit and rejected input, then threw, left its counts behind
        var b = new FrameBuilder { Limits = new RecorderLimits(8) };
        b.CreateContext("bad", "").AddFrameSource(f => {
            for (int i = 0; i < 10; i++) { f.Line(Vector3.Zero, Vector3.One + new Vector3(i, 0, 0)); }
            f.Line(new Vector3(float.NaN), Vector3.One);
            throw new InvalidOperationException("x");
        });
        FramePacket p = Build(b);
        Assert.Equal(0, p.TotalVertices);
        Assert.Equal(0, p.Dropped);
        Assert.Equal(0, p.Rejected);
    }
}
