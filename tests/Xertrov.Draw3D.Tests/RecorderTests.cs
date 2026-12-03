using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Text;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public class RecorderTests {
    private static (Recorder r, FramePacket p) New(int maxVertices = 262_144) {
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, new FrameInfo(true, 1, 1 / 60f, 0), new RecorderLimits(maxVertices), null, 0);
        return (r, p);
    }

    private static readonly Vector3 A = new(1, 2, 3), B = new(4, 5, 6);

    [Fact]
    public void afterpost_items_never_write_depth() {
        // after post-processing nothing may change the scene depth: TestWrite on the AfterPost layer becomes Test
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, null, 0);
        r.Box(Vector3.Zero, Vector3.One, new DrawStyle { Depth = DepthMode.TestWrite, Layer = Layer.AfterPost });
        r.Box(Vector3.Zero, Vector3.One, new DrawStyle { Depth = DepthMode.TestWrite });
        Assert.Equal(2, p.ItemCount);
        Assert.Equal(Layer.AfterPost, p.Items[0].Key.Layer);
        Assert.Equal(DepthMode.Test, p.Items[0].Key.Depth);
        Assert.Equal(DepthMode.TestWrite, p.Items[1].Key.Depth);   // the World layer keeps it
    }

    [Fact]
    public void world_width_ground_lines_carry_their_plane() {
        // a ground band is widened in its plane (shader), so its depth follows the floor (M2 live: screen-space
        // widening sank half of each segment into the floor at grazing angles)
        (Recorder r, FramePacket p) = New();
        r.Ring(A, 10);                                                        // automatic world-width band
        Assert.Equal(GameSpace.Up, p.Items[0].Plane);
        r.WireCircle(B, 5, new Vector3(0, 2, 0), DrawStyle.Of(Color4.Red, 0.5f) with { Size = SizeMode.World });
        Assert.Equal(new Vector3(0, 1, 0), p.Items[1].Plane);                  // normalised
        r.WireCircle(B, 5, Vector3.UnitY, DrawStyle.Of(Color4.Red, 2));       // pixel width: screen-space line
        Assert.Equal(Vector3.Zero, p.Items[2].Plane);
        r.Line(A, B, DrawStyle.Of(Color4.Red, 0.5f) with { Size = SizeMode.World });   // not a ground shape
        Assert.Equal(Vector3.Zero, p.Items[3].Plane);
    }

    [Fact]
    public void ground_plane_follows_the_transform_and_splits_items() {
        (Recorder r, FramePacket p) = New();
        r.Ring(A, 10);
        r.PushTransform(Matrix4x4.CreateRotationX(MathF.PI / 2));
        r.Ring(A, 10);
        r.PopTransform();
        Assert.Equal(2, p.ItemCount);
        Assert.True(MathF.Abs(p.Items[1].Plane.Z) > 0.99f, p.Items[1].Plane.ToString());
    }

    [Fact]
    public void anchor_scope_makes_positions_relative() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.Player());
        r.Line(A, B);
        r.PushAnchor(Anchor.Enemy(2, Vector3.Zero));
        r.Line(A, B);
        r.PopAnchor();
        r.Line(A, B);
        r.PopAnchor();
        r.Line(A, B);
        Assert.Equal(2, p.AnchorCount);
        Assert.Equal([0, 1, 0, -1], p.Items[..p.ItemCount].Select(i => i.Anchor));
        Assert.All(p.Lines[..12], v => Assert.True(v.P == A || v.P == B));    // offsets, unchanged
    }

    [Fact]
    public void anchor_scope_offset_adds_to_positions() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.Player(new Vector3(0, -10, 0)));
        r.Line(A, B);
        r.PopAnchor();
        Assert.Equal(A + new Vector3(0, -10, 0), p.Lines[0].P);
        Assert.Equal(Anchor.Player(), p.Anchors[0]);                           // the slot key has no offset
    }

    [Fact]
    public void explicit_anchor_overload_wins_inside_a_scope() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.Player());
        r.Ring(Anchor.Enemy(0, Vector3.Zero), 5, DrawStyle.Of(Color4.Red, 2));
        r.PopAnchor();
        Assert.Equal(Anchor.Enemy(0, Vector3.Zero), p.Anchors[p.Items[0].Anchor]);
    }

    [Fact]
    public void position_anchor_scope_is_a_plain_offset() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.At(new Vector3(100, 0, 0)));
        r.Line(A, B);
        r.PopAnchor();
        Assert.Equal(-1, p.Items[0].Anchor);
        Assert.Equal(A + new Vector3(100, 0, 0), p.Lines[0].P);
    }

    [Fact]
    public void unbalanced_pop_anchor_is_ignored() {
        (Recorder r, FramePacket p) = New();
        r.PopAnchor();
        r.Line(A, B);
        Assert.Equal(-1, p.Items[0].Anchor);
    }

    [Fact]
    public void begin_clears_the_anchor_scope() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.Player());
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, null, 0);
        r.Line(A, B);
        Assert.Equal(-1, p.Items[p.ItemCount - 1].Anchor);
    }

    [Fact]
    public void label_plate_draws_before_its_text_after_sorting() {
        // M2 live bug: a later Text call merged into the label's text item, moved its sort centre, and the sort then
        // drew the plate over its text. Screen-space strings never merge across calls.
        (Recorder r, FramePacket p) = New();
        r.Label(Anchor.Player(new Vector3(0, -22, 0)), "draw3d", new LabelStyle());
        r.Text(Anchor.Player(new Vector3(0, -2, -35)), "behind", new TextStyle());
        Assert.Equal(4, p.ItemCount);                                         // leader, plate, text, text
        var order = new int[p.ItemCount];
        var dist = new float[p.ItemCount];
        // the eye looks past the label towards "behind" (which is further away)
        int n = Batching.Order(p, Layer.AfterPost, new Vector3(0, -20, 60), [Vector3.Zero], order, dist);
        int plate = Array.FindIndex(order[..n], i => p.Items[i].Key.Shader == ShaderKind.Plate);
        int labelText = Array.FindIndex(order[..n], i => p.Items[i].Key.Shader == ShaderKind.Text && p.Items[i].Centre.Y < -10);
        Assert.True(plate < labelText, string.Join(",", order[..n]));
    }

    [Fact]
    public void line_records_four_verts_one_item() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B);
        Assert.Equal(4, p.LineCount);
        Assert.Equal(1, p.ItemCount);
        DrawItem item = p.Items[0];
        Assert.Equal(StreamKind.Lines, item.Key.Stream);
        Assert.Equal(0, item.First);
        Assert.Equal(1, item.Count);                       // one segment = 6 indices of the shared quad pattern
        Assert.Equal(Layer.World, item.Key.Layer);
        Assert.Equal(-1, item.Anchor);
        Assert.Equal((A + B) / 2, item.Centre);
        // both ends, both sides; the side flips with the end so the two ends agree
        LineVert[] v = p.Lines[..4];
        Assert.Equal([A, A, B, B], v.Select(x => x.P));
        Assert.Equal([B, B, A, A], v.Select(x => x.Other));
        Assert.Equal([1f, -1f, -1f, 1f], v.Select(x => x.Side));
        Assert.All(v, x => Assert.Equal(Recorder.DEFAULT_PX, x.Width));
        Assert.All(v, x => Assert.Equal(Color4.White.ToRgba8(), x.Rgba));
        Assert.All(v, x => Assert.Equal(0f, x.DepthBias));
    }

    [Fact]
    public void world_size_lines_store_negative_width() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B, new DrawStyle { Thickness = 0.5f, Size = SizeMode.World });
        Assert.All(p.Lines[..4], x => Assert.Equal(-0.5f, x.Width));
    }

    [Fact]
    public void style_stack_push_pop() {
        (Recorder r, FramePacket p) = New();
        Assert.Equal(default, r.Style);
        r.PushStyle(DrawStyle.Of(Color4.Red));
        r.PushStyle(DrawStyle.Of(Color4.Blue, 5));
        Assert.Equal(DrawStyle.Of(Color4.Blue, 5), r.Style);
        r.Line(A, B);
        r.PopStyle();
        r.Line(A + Vector3.One, B);
        r.PopStyle();
        r.PopStyle();                                       // extra pops are ignored
        Assert.Equal(default, r.Style);
        Assert.Equal(Color4.Blue.ToRgba8(), p.Lines[0].Rgba);
        Assert.Equal(5f, p.Lines[0].Width);
        Assert.Equal(Color4.Red.ToRgba8(), p.Lines[4].Rgba);
    }

    [Fact]
    public void transform_stack_applies_to_positions() {
        (Recorder r, FramePacket p) = New();
        r.PushTransform(Matrix4x4.CreateTranslation(10, 0, 0));
        r.PushTransform(Matrix4x4.CreateScale(2));
        Assert.Equal(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(10, 0, 0), r.Transform);
        r.Line(Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(new Vector3(10, 0, 1), p.Items[0].Centre);
        r.PopTransform();
        r.PopTransform();
        r.Line(Vector3.Zero, Vector3.UnitZ);
        Assert.Equal(new Vector3(10, 0, 0), p.Lines[0].P);
        Assert.Equal(new Vector3(10, 0, 2), p.Lines[2].P);  // scaled then translated
        Assert.Equal(Vector3.Zero, p.Lines[4].P);
        Assert.Equal(new Vector3(5, 0, 0.75f), p.Items[0].Centre);   // merged: the centres' weighted mean
        Assert.Equal(Matrix4x4.Identity, r.Transform);
    }

    [Fact]
    public void non_finite_transform_is_rejected_and_keeps_pairing() {
        (Recorder r, FramePacket p) = New();
        r.PushTransform(Matrix4x4.CreateTranslation(float.NaN, 0, 0));
        Assert.Equal(1, p.Rejected);
        Assert.Equal(Matrix4x4.Identity, r.Transform);
        r.PushTransform(Matrix4x4.CreateTranslation(1, 0, 0));
        r.PopTransform();
        r.PopTransform();
        Assert.Equal(Matrix4x4.Identity, r.Transform);
    }

    [Fact]
    public void same_key_consecutive_draws_merge_into_one_item() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B);
        r.WireBox(Vector3.Zero, Vector3.One);
        r.Line(B, A);
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(1 + 12 + 1, p.Items[0].Count);
        r.Line(A, B, DrawStyle.Of(Color4.Red));            // colour is per vertex: still the same item
        Assert.Equal(1, p.ItemCount);
        r.Line(A, B, new DrawStyle { Depth = DepthMode.Always });
        Assert.Equal(2, p.ItemCount);
        r.Sphere(A, 1);
        Assert.Equal(3, p.ItemCount);
        Assert.Equal(StreamKind.Triangles, p.Items[2].Key.Stream);
    }

    [Fact]
    public void different_order_does_not_merge() {
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, null, 0);
        r.Line(A, B);
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, null, 1);
        r.Line(A, B);
        Assert.Equal(2, p.ItemCount);
        Assert.Equal([0, 1], p.Items[..2].Select(i => i.Order));
        Assert.True(p.Items[0].Sequence < p.Items[1].Sequence);
    }

    [Fact]
    public void ring_default_style_has_depth_bias() {
        (Recorder r, FramePacket p) = New();
        r.Ring(A, 10);
        Assert.True(p.LineCount > 0);
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(GameSpace.GroundDepthBias, v.DepthBias));
        // a ground ring is a world-width band of 12 % of its radius
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(-10 * Recorder.RING_WIDTH_FRACTION, v.Width, 5));
        int before = p.LineCount;
        r.Ring(A, 10, new DrawStyle { DepthBias = 0 });
        Assert.All(p.Lines[before..p.LineCount], v => Assert.Equal(0f, v.DepthBias));
        before = p.LineCount;
        r.Line(A, B);
        Assert.All(p.Lines[before..p.LineCount], v => Assert.Equal(0f, v.DepthBias));
    }

    [Fact]
    public void flat_grid_and_disc_get_ground_bias_vertical_ones_do_not() {
        (Recorder r, FramePacket p) = New();
        r.Grid(A, GameSpace.Up, 1, 2);
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(GameSpace.GroundDepthBias, v.DepthBias));
        int before = p.LineCount;
        r.Grid(A, Vector3.UnitX, 1, 2);
        Assert.All(p.Lines[before..p.LineCount], v => Assert.Equal(0f, v.DepthBias));
        r.Disc(A, 3, GameSpace.Down);
        Assert.All(p.Tris[..p.TriCount], v => Assert.Equal(GameSpace.GroundDepthBias, v.DepthBias));
    }

    [Fact]
    public void anchor_overload_records_offset_and_anchor_slot() {
        (Recorder r, FramePacket p) = New();
        r.Ring(Anchor.Player(new Vector3(0, -1, 0)), 5, default);
        r.Point(Anchor.Player(), default);
        r.Point(Anchor.Enemy(2, Vector3.Zero), default);
        Assert.Equal(2, p.AnchorCount);                      // the player anchor is shared
        Assert.Equal(Anchor.Player(), p.Anchors[0]);
        Assert.Equal(Anchor.Enemy(2, Vector3.Zero), p.Anchors[1]);
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(0f, v.Anchor));
        // ring vertices sit at the offset (relative to the anchor), radius 5 around (0, -1, 0)
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(5f, new Vector2(v.P.X, v.P.Z).Length(), 3));
        Assert.All(p.Lines[..p.LineCount], v => Assert.Equal(-1f, v.P.Y, 5));
        Assert.Equal(0f, p.Quads[0].Anchor);
        Assert.Equal(1f, p.Quads[4].Anchor);
        Assert.Equal([0, 0, 1], p.Items[..p.ItemCount].Select(i => i.Anchor));
        // a fixed-position anchor is just a position
        r.Point(Anchor.At(B), default);
        Assert.Equal(2, p.AnchorCount);
        Assert.Equal(B, p.Quads[8].Centre);
        Assert.Equal(Pack.NO_ANCHOR, p.Quads[8].Anchor);
    }

    [Fact]
    public void anchored_draws_take_only_rotation_and_scale_from_the_transform() {
        (Recorder r, FramePacket p) = New();
        r.PushTransform(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(100, 0, 0));
        r.Point(Anchor.Player(new Vector3(1, 0, 0)), default);
        r.Point(new Vector3(1, 0, 0), default);
        Assert.Equal(new Vector3(2, 0, 0), p.Quads[0].Centre);
        Assert.Equal(new Vector3(102, 0, 0), p.Quads[4].Centre);
    }

    [Fact]
    public void anchor_table_full_rejects_the_draw() {
        (Recorder r, FramePacket p) = New();
        for (int i = 0; i < Recorder.MAX_ANCHORS; i++) { r.Point(Anchor.Actor(i, Vector3.Zero), default); }
        int quads = p.QuadCount;
        r.Point(Anchor.Actor(Recorder.MAX_ANCHORS, Vector3.Zero), default);
        Assert.Equal(quads, p.QuadCount);
        Assert.Equal(1, p.Rejected);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void non_finite_input_is_dropped(float bad) {
        (Recorder r, FramePacket p) = New();
        var v = new Vector3(bad, 0, 0);
        r.Line(v, B);
        r.Line(A, v);
        r.WireSphere(v, 1);
        r.WireSphere(A, bad);
        r.Sphere(A, bad);
        r.Ring(v, 3);
        r.Marker(v);
        r.Text(v, "x");
        r.Point(v);
        Assert.Equal(0, p.TotalVertices);
        Assert.Equal(0, p.ItemCount);
        Assert.Equal(9, p.Rejected);
        Assert.Equal(0, p.Dropped);
    }

    [Fact]
    public void zero_length_and_degenerate_input_is_rejected() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, A);
        r.WireSphere(A, 0);
        r.WireSphere(A, -1);
        r.Ring(A, 0);
        Assert.Equal(0, p.TotalVertices);
        Assert.Equal(4, p.Rejected);
    }

    [Fact]
    public void bad_points_in_a_span_are_skipped_alone() {
        (Recorder r, FramePacket p) = New();
        r.Polyline([A, B, new Vector3(float.NaN, 0, 0), A], false);
        Assert.Equal(4, p.LineCount);                        // only A-B survives
        Assert.Equal(2, p.Rejected);
    }

    [Fact]
    public void vertex_limit_clips_and_reports() {
        (Recorder r, FramePacket p) = New(maxVertices: 100);
        for (int i = 0; i < 50; i++) { r.Line(A, B + new Vector3(i, 0, 0)); }
        Assert.True(p.TotalVertices <= 100);
        Assert.Equal(100, p.LineCount);                      // 25 whole segments
        Assert.Equal(25 * 4, p.Dropped);
        Assert.Equal(25, p.Items[0].Count);
        Assert.Equal(0, p.Rejected);
        // triangles are dropped whole, never split
        (Recorder r2, FramePacket p2) = New(maxVertices: 100);
        r2.Sphere(A, 50);
        Assert.Equal(0, p2.TriCount % 3);
        Assert.True(p2.TriCount <= 100);
        Assert.True(p2.Dropped > 0);
    }

    [Fact]
    public void text_records_quads_on_after_post_by_default() {
        (Recorder r, FramePacket p) = New();
        r.Text(A, "Hi");
        Assert.Equal(1, p.ItemCount);
        DrawItem item = p.Items[0];
        Assert.Equal(Layer.AfterPost, item.Key.Layer);
        Assert.Equal(ShaderKind.Text, item.Key.Shader);
        Assert.Equal(StreamKind.Quads, item.Key.Stream);
        Assert.Equal(2, item.Count);
        Assert.Equal(8, p.QuadCount);
        Assert.NotEqual(0u, item.Param);                     // the default dark outline
        Assert.All(p.Quads[..8], q => Assert.Equal(A, q.Centre));
        // glyph quads sit left to right around the anchor
        Assert.True(p.Quads[0].Offset.X < p.Quads[4].Offset.X);
        r.Text(A, "Hi", new TextStyle { Outline = Color4.Transparent });
        Assert.Equal(0u, p.Items[1].Param);
        r.Text(A, "Hi", new TextStyle { Background = Color4.Black });
        Assert.Equal(ShaderKind.Plate, p.Items[2].Key.Shader);
        Assert.Equal(ShaderKind.Text, p.Items[3].Key.Shader);
    }

    [Fact]
    public void explicit_layer_overrides_the_text_default() {
        (Recorder r, FramePacket p) = New();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, new FakeIds(), 0);
        r.PushStyle(new DrawStyle { Layer = Layer.Overlay });
        r.Line(A, B);
        Assert.Equal(Layer.Overlay, p.Items[0].Key.Layer);
        r.Icon(A, new FakeTexture(), 16, new DrawStyle { Layer = Layer.World });
        Assert.Equal(Layer.World, p.Items[1].Key.Layer);
        r.Icon(A, new FakeTexture(), 16, default);
        Assert.Equal(Layer.AfterPost, p.Items[2].Key.Layer);
    }

    [Fact]
    public void overlay_draws_never_depth_test_and_have_no_xray_pass() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B, new DrawStyle { Layer = Layer.Overlay, Depth = DepthMode.XRay });
        Assert.Equal(1, p.ItemCount);   // no hidden pass
        Assert.Equal(DepthMode.Always, p.Items[0].Key.Depth);
        r.Line(A, B, new DrawStyle { Layer = Layer.Overlay, Depth = DepthMode.TestWrite });
        Assert.Equal(1, p.ItemCount);   // same state as the first: merged into it
        Assert.Equal(2, p.Items[0].Count);
        Assert.Equal(DepthMode.Always, p.Items[0].Key.Depth);
    }

    [Fact]
    public void text_and_labels_take_the_text_style_layer() {
        (Recorder r, FramePacket p) = New();
        r.Text(A, "hi", new TextStyle { Layer = Layer.Overlay, Background = Color4.Black });
        Assert.All(p.Items.AsSpan(0, p.ItemCount).ToArray(), i => Assert.Equal(Layer.Overlay, i.Key.Layer));
        int before = p.ItemCount;
        r.Label(A, "tag", new LabelStyle { Text = new TextStyle { Layer = Layer.Overlay }, SecondLine = "two" });
        Assert.True(p.ItemCount - before >= 4);   // leader, plate, two lines
        for (int i = before; i < p.ItemCount; i++) { Assert.Equal(Layer.Overlay, p.Items[i].Key.Layer); }
        r.Text(A, "default");
        Assert.Equal(Layer.AfterPost, p.Items[p.ItemCount - 1].Key.Layer);
    }

    [Fact]
    public void label_records_leader_plate_and_text_above_the_anchor() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus");
        Assert.Equal(3, p.ItemCount);
        Assert.Equal([ShaderKind.Color, ShaderKind.Plate, ShaderKind.Text], p.Items[..3].Select(i => i.Key.Shader));
        Assert.All(p.Quads[..p.QuadCount], q => Assert.True(q.Offset.Y <= 0.001f));   // everything above the point
        r.Label(A, "Tidus", new LabelStyle { NoLeader = true });
        Assert.Equal(5, p.ItemCount);
    }

    private static (Vector2 min, Vector2 max) Bounds(ReadOnlySpan<QuadVert> q) {
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (QuadVert v in q) { min = Vector2.Min(min, v.Offset); max = Vector2.Max(max, v.Offset); }
        return (min, max);
    }

    private static int ItemOf(FramePacket p, ShaderKind shader, int nth = 0) {
        for (int i = 0; i < p.ItemCount; i++) { if (p.Items[i].Key.Shader == shader && nth-- == 0) { return i; } }
        return -1;
    }

    [Fact]
    public void label_plate_fields_shape_the_plate() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus", new LabelStyle {
            PlateTop = Color4.Red, PlateBottom = Color4.Blue, Border = Color4.Green, BorderPx = 2, CornerPx = 0,
            Stripe = Color4.Yellow, StripePx = 4,
        });
        int plate = ItemOf(p, ShaderKind.Plate);
        DrawItem item = p.Items[plate];
        ReadOnlySpan<QuadVert> q = p.Quads.AsSpan(item.First * 4, 4);
        float top = Bounds(q).min.Y;
        foreach (QuadVert v in q) { Assert.Equal(v.Offset.Y == top ? Color4.Red.ToRgba8() : Color4.Blue.ToRgba8(), v.Rgba); }
        Assert.Equal(Color4.Green.ToRgba8(), item.Param);                  // the border colour
        Assert.Equal(Color4.Yellow.ToRgba8(), item.Accent);                // the stripe colour
        Assert.Equal(new Vector4(0, 2, 4, 0), item.Shape);                 // corner, border, stripe (px)
    }

    [Fact]
    public void label_defaults_keep_the_dark_rounded_plate() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus");
        DrawItem item = p.Items[ItemOf(p, ShaderKind.Plate)];
        Assert.Equal(0u, item.Param);                                       // no border
        Assert.Equal(0u, item.Accent);                                      // no stripe
        Assert.Equal(new Vector4(LabelLayout.CORNER_PX, 0, 0, 0), item.Shape);
        Assert.All(p.Quads.AsSpan(item.First * 4, 4).ToArray(), v => Assert.Equal(p.Quads[item.First * 4].Rgba, v.Rgba));
        r.Text(A, "plain", new TextStyle { Background = Color4.Black });  // a text background is a rounded plate too
        Assert.Equal(new Vector4(LabelLayout.CORNER_PX, 0, 0, 0), p.Items[ItemOf(p, ShaderKind.Plate, 1)].Shape);
    }

    [Fact]
    public void label_second_line_sits_under_the_first_and_smaller() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus", new LabelStyle { SecondLine = "Lv 12" });
        int first = ItemOf(p, ShaderKind.Text), second = ItemOf(p, ShaderKind.Text, 1);
        Assert.True(second > first);
        (Vector2 min1, Vector2 max1) = Bounds(p.Quads.AsSpan(p.Items[first].First * 4, p.Items[first].Count * 4));
        (Vector2 min2, Vector2 max2) = Bounds(p.Quads.AsSpan(p.Items[second].First * 4, p.Items[second].Count * 4));
        Assert.True(min2.Y >= max1.Y - 4, $"{min2.Y} under {max1.Y}");
        Assert.True(max2.Y - min2.Y < max1.Y - min1.Y);                    // 0.8 x the size by default
        // the plate holds both lines
        (Vector2 pmin, Vector2 pmax) = Bounds(p.Quads.AsSpan(p.Items[ItemOf(p, ShaderKind.Plate)].First * 4, 4));
        Assert.True(pmin.Y <= min1.Y && pmax.Y >= max2.Y);
        // its colour defaults to the first line's, dimmed
        Color4 c = Color4.Rgba(1, 1, 1, 0.75f);
        Assert.Equal(c.ToRgba8(), p.Quads[p.Items[second].First * 4].Rgba);
    }

    [Fact]
    public void label_measure_matches_the_drawn_plate() {
        var styles = new[] {
            new LabelStyle(),
            new LabelStyle { SecondLine = "second line, longer", Stripe = Color4.Cyan, PaddingPx = new Vector2(10, 4) },
            new LabelStyle { Text = new TextStyle { SizePx = 11, Align = TextAlign.Left }, PaddingPx = Vector2.Zero },
        };
        foreach (LabelStyle st in styles) {
            (Recorder r, FramePacket p) = New();
            r.Label(A, "Tidus", st);
            (Vector2 min, Vector2 max) = Bounds(p.Quads.AsSpan(p.Items[ItemOf(p, ShaderKind.Plate)].First * 4, 4));
            Vector2 measured = LabelLayout.Compute(BitmapFont.Default, "Tidus", st).PlateSize;
            Assert.Equal(max.X - min.X, measured.X, 3);
            Assert.Equal(max.Y - min.Y, measured.Y, 3);
        }
        // no padding: the plate is the text block (plus the stripe)
        Vector2 block = TextLayout.Measure(BitmapFont.Default, "Tidus", 18);
        Assert.Equal(block, LabelLayout.Compute(BitmapFont.Default, "Tidus", new LabelStyle { PaddingPx = Vector2.Zero }).PlateSize);
        Assert.Equal(block + new Vector2(5, 0),
            LabelLayout.Compute(BitmapFont.Default, "Tidus", new LabelStyle { PaddingPx = Vector2.Zero, Stripe = Color4.Red, StripePx = 5 }).PlateSize);
    }

    [Fact]
    public void label_align_left_starts_the_plate_at_the_anchor_and_the_leader_reaches_it() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus", new LabelStyle { Text = new TextStyle { Align = TextAlign.Left } });
        DrawItem plate = p.Items[ItemOf(p, ShaderKind.Plate)];
        (Vector2 min, Vector2 max) = Bounds(p.Quads.AsSpan(plate.First * 4, 4));
        Assert.Equal(0f, min.X, 3);
        (Vector2 lmin, _) = Bounds(p.Quads.AsSpan(p.Items[0].First * 4, 4));   // the leader, first
        Assert.Equal(max.Y, lmin.Y, 3);
    }

    [Fact]
    public void label_with_a_clear_plate_and_no_frame_draws_no_plate() {
        (Recorder r, FramePacket p) = New();
        r.Label(A, "Tidus", new LabelStyle { PlateTop = Color4.Transparent, NoLeader = true });
        Assert.Equal(-1, ItemOf(p, ShaderKind.Plate));
        r.Label(A, "Tidus", new LabelStyle { PlateTop = Color4.Transparent, Border = Color4.White, NoLeader = true });
        Assert.NotEqual(-1, ItemOf(p, ShaderKind.Plate));                   // a border alone is a plate
    }

    [Fact]
    public void label_bad_numbers_fall_back_to_defaults() {
        LabelGeometry g = LabelLayout.Compute(BitmapFont.Default, "x", new LabelStyle {
            CornerPx = float.NaN, BorderPx = float.PositiveInfinity, Border = Color4.White, StripePx = -3, Stripe = Color4.Red,
            PaddingPx = new Vector2(float.NaN, -2), LiftPx = float.NaN,
        });
        Assert.Equal(LabelLayout.CORNER_PX, g.Corner);
        Assert.Equal(LabelLayout.BORDER_PX, g.Border);
        Assert.Equal(LabelLayout.STRIPE_PX, g.Stripe);
        Assert.True(float.IsFinite(g.PlateSize.X) && float.IsFinite(g.PlateSize.Y) && g.PlateSize.Y > 0);
        Assert.True(float.IsFinite(g.LeaderLength));
    }

    [Fact]
    public void xray_records_two_items() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B, new DrawStyle { Depth = DepthMode.XRay });
        Assert.Equal(2, p.ItemCount);
        DrawItem hidden = p.Items[0], normal = p.Items[1];
        Assert.Equal(DepthPass.Hidden, hidden.Key.Pass);
        Assert.Equal(DepthPass.Normal, normal.Key.Pass);
        Assert.Equal(DepthMode.XRay, normal.Key.Depth);
        Assert.Equal(Recorder.XRAY_DIM, hidden.Tint.A);
        Assert.Equal(1f, normal.Tint.A);
        Assert.Equal((hidden.First, hidden.Count), (normal.First, normal.Count));
        Assert.Equal(4, p.LineCount);                        // the vertices are shared
        // consecutive x-ray draws extend the pair
        r.Line(B, A, new DrawStyle { Depth = DepthMode.XRay });
        Assert.Equal(2, p.ItemCount);
        Assert.Equal(2, p.Items[0].Count);
        Assert.Equal(2, p.Items[1].Count);
        // the hidden pass of an opaque draw blends (it is dimmed)
        r.Box(A, B, new DrawStyle { Depth = DepthMode.XRay, Blend = BlendMode.Opaque });
        Assert.Equal(BlendMode.Alpha, p.Items[2].Key.Blend);
        Assert.Equal(BlendMode.Opaque, p.Items[3].Key.Blend);
    }

    [Fact]
    public void marker_is_ring_pillar_and_diamond_with_pulse() {
        (Recorder r, FramePacket p) = New();
        r.Marker(Anchor.Player(), default);
        Assert.Equal(3, p.ItemCount);
        Assert.Equal(ItemFlags.Pulse, p.Items[0].Flags);     // ring
        Assert.Equal(ItemFlags.None, p.Items[1].Flags);      // pillar
        Assert.Equal(ItemFlags.Pulse, p.Items[2].Flags);     // diamond
        Assert.Equal(ShaderKind.Lit, p.Items[2].Key.Shader);
        Assert.Equal(8 * 3, p.TriCount);                     // the diamond: 8 faces
        Assert.All(p.Items[..3], i => Assert.Equal(0, i.Anchor));
        r.Marker(A, new MarkerStyle { RingOnly = true, NoPulse = true });
        Assert.Equal(4, p.ItemCount);
        Assert.Equal(ItemFlags.None, p.Items[3].Flags);
    }

    [Fact]
    public void lit_and_textured_shaders_follow_the_style() {
        var ids = new FakeIds();
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ids, 0);
        var tex = new FakeTexture();
        r.Box(A, B, new DrawStyle { Lighting = Lighting.SimpleLit });
        r.Box(A, B, new DrawStyle { Texture = tex });
        r.Box(A, B, new DrawStyle { Texture = tex, Lighting = Lighting.SimpleLit });
        r.Line(A, B, new DrawStyle { Texture = tex, Lighting = Lighting.SimpleLit });
        Assert.Equal([ShaderKind.Lit, ShaderKind.Textured, ShaderKind.LitTextured, ShaderKind.Color],
                     p.Items[..4].Select(i => i.Key.Shader));
        Assert.Equal([-1, 0, 0, -1], p.Items[..4].Select(i => i.Texture));
        Assert.Single(p.Textures);
    }

    [Fact]
    public void mesh_records_a_transform_item() {
        var ids = new FakeIds();
        var p = new FramePacket();
        var r = new Recorder();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ids, 3);
        r.PushTransform(Matrix4x4.CreateTranslation(1, 0, 0));
        r.Mesh(new FakeMesh(), Matrix4x4.CreateScale(2), default);
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(StreamKind.Mesh, p.Items[0].Key.Stream);
        Assert.Equal(0, p.Items[0].Mesh);
        Assert.Equal(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(1, 0, 0), p.Items[0].Transform);
        Assert.Equal(3, p.Items[0].Order);
        r.WireMesh(new FakeMesh(), Matrix4x4.Identity, default);
        Assert.Equal(3 * 4, p.LineCount);                    // one triangle's 3 edges
        Assert.Equal(new Vector3(1, 0, 0), p.Lines[0].P);   // the stack transform applies
    }

    [Fact]
    public void path_records_dash_distances() {
        (Recorder r, FramePacket p) = New();
        r.Path([Vector3.Zero, new Vector3(3, 0, 0), new Vector3(3, 0, 4)], 0.5f);
        Assert.Equal(8, p.LineCount);
        Assert.Equal(new Vector2(0, 0.5f), p.Lines[0].Dash);
        Assert.Equal(new Vector2(3, 0.5f), p.Lines[2].Dash);
        Assert.Equal(new Vector2(3, 0.5f), p.Lines[4].Dash);
        Assert.Equal(new Vector2(7, 0.5f), p.Lines[6].Dash);
    }

    [Fact]
    public void dash_style_records_offset_and_gap() {
        (Recorder r, FramePacket p) = New();
        r.Path([Vector3.Zero, new Vector3(3, 0, 0)], new DashStyle { On = 1, Off = 0.5f, Offset = 0.25f }, default);
        Assert.Equal(new Vector2(-0.25f, 1), p.Lines[0].Dash);    // distance minus the offset (marching: grow Offset)
        Assert.Equal(new Vector2(2.75f, 1), p.Lines[2].Dash);
        Assert.Equal(0.5f, BitConverter.UInt32BitsToSingle(p.Items[0].Param));   // the gap
        r.Path([Vector3.Zero, new Vector3(3, 0, 0)], new DashStyle { On = 1 }, default);   // no gap given: gap = on
        Assert.Equal(1f, BitConverter.UInt32BitsToSingle(p.Items[1].Param));
        r.Path([Vector3.Zero, new Vector3(3, 0, 0)], new DashStyle(), default);           // on 0: solid
        Assert.Equal(0f, p.Lines[8].Dash.Y);
        r.Path([Vector3.Zero, new Vector3(3, 0, 0)], new DashStyle { On = 1, Off = float.NaN, Offset = float.PositiveInfinity }, default);
        Assert.Equal(new Vector2(0, 1), p.Lines[12].Dash);          // non-finite offset and gap: 0 and on
        Assert.Equal(1f, BitConverter.UInt32BitsToSingle(p.Items[3].Param));
    }

    [Fact]
    public void path_with_a_dash_length_keeps_equal_gaps() {
        (Recorder r, FramePacket p) = New();
        r.Path([Vector3.Zero, new Vector3(3, 0, 0)], 0.5f);
        Assert.Equal(0.5f, BitConverter.UInt32BitsToSingle(p.Items[0].Param));
    }

    [Fact]
    public void xray_alpha_sets_the_hidden_pass_tint() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B, new DrawStyle { Depth = DepthMode.XRay, XRayAlpha = 0.6f });
        Assert.Equal(0.6f, p.Items[0].Tint.A);
        r.Line(A, B, new DrawStyle { Depth = DepthMode.XRay, XRayAlpha = 7 });
        Assert.Equal(1f, p.Items[2].Tint.A);                       // clamped to 0..1
        r.Line(A, B, new DrawStyle { Depth = DepthMode.XRay, XRayAlpha = float.NaN });
        Assert.Equal(Recorder.XRAY_DIM, p.Items[4].Tint.A);         // not finite: the default
        r.Marker(A, new MarkerStyle { Depth = DepthMode.XRay, XRayAlpha = 0.5f });
        Assert.All(p.Items[6..p.ItemCount].Where(i => i.Key.Pass == DepthPass.Hidden), i => Assert.Equal(0.5f, i.Tint.A));
    }

    [Fact]
    public void soft_points_carry_their_softness() {
        (Recorder r, FramePacket p) = New();
        r.Point(A, new DrawStyle { Thickness = 8, Softness = 0.5f });
        Assert.Equal(0.5f, p.Items[0].Softness);
        r.Point(B, new DrawStyle { Thickness = 8 });
        Assert.Equal(0f, p.Items[1].Softness);
        r.Point(B, new DrawStyle { Thickness = 8, Softness = 3 });
        Assert.Equal(1f, p.Items[2].Softness);
        r.Point(B, new DrawStyle { Thickness = 8, Softness = float.NaN });
        Assert.Equal(0f, p.Items[3].Softness);
    }

    [Fact]
    public void lines_carry_softness_and_it_splits_items() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B, new DrawStyle { Softness = 0.6f });
        r.Line(A, B, new DrawStyle { Softness = 0.6f });
        Assert.Equal(1, p.ItemCount);                                   // same softness: merged
        Assert.Equal(0.6f, p.Items[0].Softness);
        r.Line(A, B);
        Assert.Equal(2, p.ItemCount);                                   // crisp line: its own item
        Assert.Equal(0f, p.Items[1].Softness);
        r.Box(A, B, new DrawStyle { Softness = 0.6f });
        Assert.Equal(0f, p.Items[2].Softness);                          // only lines and points use it
    }

    [Fact]
    public void lines_span_takes_each_end_colour() {
        (Recorder r, FramePacket p) = New();
        r.Lines([new LineVertex { Position = A, Color = Color4.Red }, new LineVertex { Position = B, Color = Color4.Blue }],
                DrawStyle.Of(Color4.White));
        Assert.Equal(4, p.LineCount);
        Assert.All(p.Lines[..4].Where(v => v.P == A), v => Assert.Equal(Color4.Red.ToRgba8(), v.Rgba));
        Assert.All(p.Lines[..4].Where(v => v.P == B), v => Assert.Equal(Color4.Blue.ToRgba8(), v.Rgba));
    }

    [Fact]
    public void beam_shades_from_end_to_end_in_world_width() {
        (Recorder r, FramePacket p) = New();
        r.Beam(A, B, 3, Color4.Red, Color4.Blue, default);
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(4, p.LineCount);
        Assert.Equal(2, p.Lines[..4].Count(v => v.P == A));
        Assert.All(p.Lines[..4].Where(v => v.P == A), v => Assert.Equal(Color4.Red.ToRgba8(), v.Rgba));
        Assert.All(p.Lines[..4].Where(v => v.P == B), v => Assert.Equal(Color4.Blue.ToRgba8(), v.Rgba));
        Assert.All(p.Lines[..4], v => Assert.Equal(-3f, v.Width));       // world units, whatever the style says
        Assert.Equal(Vector3.Zero, p.Items[0].Plane);                      // camera-facing, not in a plane
        Assert.Equal(BlendMode.Alpha, p.Items[0].Key.Blend);              // the style's blend
    }

    [Fact]
    public void beam_style_colour_multiplies_both_ends_and_style_applies() {
        (Recorder r, FramePacket p) = New();
        var style = new DrawStyle {
            Color = Color4.Rgba(1, 1, 1, 0.5f), Thickness = 9, Size = SizeMode.Pixels, Blend = BlendMode.Additive,
            Softness = 0.7f, MinPixels = 2, MaxPixels = 40,
        };
        r.Beam(A, B, 3, Color4.Red, Color4.Blue, style);
        Assert.All(p.Lines[..4].Where(v => v.P == A), v => Assert.Equal(Color4.Red.WithAlpha(0.5f).ToRgba8(), v.Rgba));
        Assert.All(p.Lines[..4].Where(v => v.P == B), v => Assert.Equal(Color4.Blue.WithAlpha(0.5f).ToRgba8(), v.Rgba));
        Assert.All(p.Lines[..4], v => Assert.Equal(-3f, v.Width));
        Assert.Equal(BlendMode.Additive, p.Items[0].Key.Blend);
        Assert.Equal(0.7f, p.Items[0].Softness);
        Assert.Equal(new Vector2(2, 40), p.Items[0].PixelClamp);         // world width: the pixel limits apply
    }

    [Fact]
    public void beams_merge_and_bad_beams_are_rejected() {
        (Recorder r, FramePacket p) = New();
        r.Beam(A, B, 3, Color4.Red, Color4.Blue, default);
        r.Beam(B, A, 1, Color4.Green, Color4.Cyan, default);
        Assert.Equal(1, p.ItemCount);                                     // one draw for many beams
        Assert.Equal(8, p.LineCount);
        r.Beam(A, A, 3, Color4.Red, Color4.Blue, default);
        r.Beam(A, B, 0, Color4.Red, Color4.Blue, default);
        r.Beam(A, B, float.NaN, Color4.Red, Color4.Blue, default);
        r.Beam(new Vector3(float.PositiveInfinity, 0, 0), B, 3, Color4.Red, Color4.Blue, default);
        Assert.Equal(8, p.LineCount);
        Assert.Equal(4, p.Rejected);
    }

    [Fact]
    public void beam_in_an_anchor_scope_is_anchored() {
        (Recorder r, FramePacket p) = New();
        r.PushAnchor(Anchor.Player(new Vector3(0, -5, 0)));
        r.Beam(Vector3.Zero, GameSpace.Up * 40, 4, Color4.Cyan, Color4.Cyan.WithAlpha(0), default);
        r.PopAnchor();
        Assert.Equal(1, p.AnchorCount);
        Assert.All(p.Lines[..4], v => Assert.Equal(0f, v.Anchor));
        Assert.Equal(2, p.Lines[..4].Count(v => v.P == new Vector3(0, -5, 0)));
    }

    [Fact]
    public void frame_time_ms_is_exposed() {
        var r = new Recorder();
        r.Begin(new FramePacket(), Recorder.NullCamera.Instance, new FrameInfo(true, 1, 0.016f, 123456), RecorderLimits.Default, null, 0);
        Assert.Equal(123456, r.TimeMs);
    }

    [Fact]
    public void billboards_record_one_item_with_a_quad_each() {
        (Recorder r, FramePacket p) = New();
        BillboardInstance[] motes = [
            new() { Position = A, Size = 2, Color = Color4.Red },
            new() { Position = B, Size = 4, Color = Color4.Green, Rotation = MathF.PI / 2 },
            new() { Position = new Vector3(float.NaN), Size = 1, Color = Color4.White },   // rejected
            new() { Position = A, Size = 0, Color = Color4.White },                         // size 0 = the style's
        ];
        r.Billboards(motes, new DrawStyle { Size = SizeMode.World, Thickness = 3 });
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(3 * 4, p.QuadCount);
        Assert.Equal(1, p.Rejected);
        Assert.Equal(3, p.Items[0].Count);
        Assert.All(p.Quads[..12], q => Assert.Equal(1f, q.Mode));                   // world units
        Assert.Equal(new Vector2(-1, -1), p.Quads[0].Offset);                      // half of size 2
        Assert.Equal(Color4.Red.ToRgba8(), p.Quads[0].Rgba);
        // rotated a quarter turn: the corner (-2, -2) goes to (2, -2) (x right, y down on screen)
        Vector2 c = p.Quads[4].Offset;
        Assert.Equal(2f, c.X, 4);
        Assert.Equal(-2f, c.Y, 4);
        Assert.Equal(new Vector2(-1.5f, -1.5f), p.Quads[8].Offset);                // the style's thickness 3
    }

    [Fact]
    public void min_and_max_pixels_reach_the_item() {
        (Recorder r, FramePacket p) = New();
        r.Billboard(A, 2, new DrawStyle { Size = SizeMode.World, MinPixels = 3, MaxPixels = 40 });
        Assert.Equal(new Vector2(3, 40), p.Items[0].PixelClamp);
        r.Line(A, B, new DrawStyle { Size = SizeMode.World, Thickness = 0.5f, MinPixels = 1, MaxPixels = float.NaN });
        Assert.Equal(new Vector2(1, 0), p.Items[1].PixelClamp);                  // not finite: no limit
        r.Line(A, B, new DrawStyle { Size = SizeMode.World, Thickness = 0.5f, MinPixels = 9, MaxPixels = 4 });
        Assert.Equal(new Vector2(9, 9), p.Items[2].PixelClamp);                  // max below min: max = min
        r.Line(A, B, new DrawStyle { Thickness = 2, MinPixels = 5 });
        Assert.Equal(Vector2.Zero, p.Items[3].PixelClamp);                       // pixel sizes are not clamped
    }

    [Fact]
    public void frame_info_is_exposed() {
        var r = new Recorder();
        r.Begin(new FramePacket(), Recorder.NullCamera.Instance, new FrameInfo(false, 0, 0.008f, 0), RecorderLimits.Default, null, 0);
        Assert.False(r.IsTick);
        Assert.Equal(0, r.TicksSinceLastBuild);
        Assert.Equal(0.008f, r.FrameSeconds);
    }

    [Fact]
    public void rollback_removes_a_failed_source() {
        (Recorder r, FramePacket p) = New();
        r.Line(A, B);
        PacketMark m = p.Mark();
        r.Text(A, "abc");
        r.Point(Anchor.Player(), default);
        p.Rollback(m);
        Assert.Equal(4, p.LineCount);
        Assert.Equal(0, p.QuadCount);
        Assert.Equal(1, p.ItemCount);
        Assert.Equal(0, p.AnchorCount);
    }

    [Fact]
    public void steady_recording_does_not_allocate() {
        var p = new FramePacket();
        var r = new Recorder();
        void Frame() {
            p.Reset();
            r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, null, 0);
            for (int i = 0; i < 100; i++) { r.Line(A, B + new Vector3(i, 0, 0)); }
            r.WireSphere(A, 10);
            r.Sphere(A, 5);
            r.Marker(Anchor.Player(), default);
            r.Label(A, "steady");
            r.VolumeBox(A, B, default);
        }
        Frame();
        Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class FakeTexture : IDraw3DTexture {
        public int Width => 32;
        public int Height => 16;
        public bool IsReady => true;
        public string? Error => null;
        public void Dispose() { }
    }

    private sealed class FakeMesh : IDraw3DMesh {
        public bool IsReady => true;
        public string? Error => null;
        public void Dispose() { }
    }

    [Fact]
    public void anchored_wire_mesh_preserves_call_translation_but_not_stack_translation() {
        var r = new Recorder(); var p = new FramePacket();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, new FakeIds(), 0);
        r.PushTransform(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(99, 0, 0));
        r.PushAnchor(Anchor.Player(new Vector3(0, -5, 0)));
        r.WireMesh(new FakeMesh(), Matrix4x4.CreateTranslation(10, 0, 0), default);
        Assert.Equal(0, p.Items[0].Anchor);
        Assert.Equal(new Vector3(20, -5, 0), p.Lines[0].P);
        Assert.Equal(new Vector3(22, -5, 0), p.Lines[0].Other);
        Assert.Equal(new Vector3(20, -5, 0), p.Items[0].Centre);
    }

    [Fact]
    public void anchored_mesh_world_matrix_preserves_call_translation_and_scope_offset() {
        var r = new Recorder(); var p = new FramePacket();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, new FakeIds(), 0);
        r.PushTransform(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(99, 0, 0));
        r.PushAnchor(Anchor.Player(new Vector3(0, -5, 0)));
        r.Mesh(new FakeMesh(), Matrix4x4.CreateTranslation(10, 0, 0), default);
        Assert.Equal(0, p.Items[0].Anchor);
        Assert.Equal(new Vector3(20, -5, 0), p.Items[0].Transform.Translation);
        Assert.Equal(new Vector3(20, -5, 0), p.Items[0].Centre);
    }

    private sealed class FakeIds : IResourceIds {
        public int TextureId(FramePacket packet, IDraw3DTexture? texture) {
            if (texture == null) { return -1; }
            int i = packet.Textures.IndexOf(texture);
            if (i >= 0) { return i; }
            packet.Textures.Add(texture);
            return packet.Textures.Count - 1;
        }

        public int MeshId(FramePacket packet, IDraw3DMesh mesh) {
            packet.Meshes.Add(mesh);
            return packet.Meshes.Count - 1;
        }

        public bool MeshEdges(IDraw3DMesh mesh, ILineSink sink) {
            sink.Segment(Vector3.Zero, Vector3.UnitX);
            sink.Segment(Vector3.UnitX, Vector3.UnitZ);
            sink.Segment(Vector3.UnitZ, Vector3.Zero);
            return true;
        }
    }

    // ---- core review r1 ----

    [Fact]
    public void bulk_vertices_without_a_colour_take_the_style_colour() {
        // review r1 #5: default(Color4) is transparent black, so a LineVertex/PointVertex/BillboardInstance without a
        // colour drew nothing; a null colour now means "the style's colour"
        (Recorder r, FramePacket p) = New();
        r.Lines([new LineVertex { Position = A }, new LineVertex { Position = B }], DrawStyle.Of(Color4.Red));
        Assert.All(p.Lines[..4], v => Assert.Equal(Color4.Red.ToRgba8(), v.Rgba));
        r.Points([new PointVertex { Position = A }], DrawStyle.Of(Color4.Green));
        Assert.Equal(Color4.Green.ToRgba8(), p.Quads[0].Rgba);
        r.Billboards([new BillboardInstance { Position = A }], DrawStyle.Of(Color4.Blue));
        Assert.Equal(Color4.Blue.ToRgba8(), p.Quads[4].Rgba);
        // an explicit colour still multiplies the style's
        r.Lines([new LineVertex { Position = A, Color = Color4.Transparent }, new LineVertex { Position = B }], DrawStyle.Of(Color4.Red));
        Assert.Equal(0u, p.Lines[4].Rgba);
    }

    [Fact]
    public void rejected_middle_points_never_make_a_nan_sort_centre() {
        // review r1 #6: the item centre was the middle INPUT point even when it was rejected
        (Recorder r, FramePacket p) = New();
        Vector3 nan = new(float.NaN, 0, 0);
        r.Polyline([A, B, nan, A, B], false);
        r.Path([A, B, nan, A, B], 1f);
        r.Lines([new LineVertex { Position = A }, new LineVertex { Position = B }, new LineVertex { Position = nan },
                 new LineVertex { Position = A }, new LineVertex { Position = B }, new LineVertex { Position = A }]);
        r.Points([new PointVertex { Position = A }, new PointVertex { Position = nan }, new PointVertex { Position = B }]);
        r.Triangles([A, B, A + Vector3.UnitX, nan, B, A, B, A, B + Vector3.UnitY], default);
        Assert.True(p.ItemCount > 0);
        for (int i = 0; i < p.ItemCount; i++) {
            Vector3 c = p.Items[i].Centre;
            Assert.True(float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z), $"item {i}: {c}");
        }
    }

    [Fact]
    public void lines_with_an_odd_count_count_the_unpaired_vertex() {
        // review r1 #12: bad input is counted
        (Recorder r, FramePacket p) = New();
        r.Lines([new LineVertex { Position = A }, new LineVertex { Position = B }, new LineVertex { Position = A }]);
        Assert.Equal(4, p.LineCount);
        Assert.Equal(1, p.Rejected);
    }
}
