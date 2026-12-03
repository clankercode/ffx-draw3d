using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Render;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public class PacketPoolTests {
    /// <summary>What the render callback does: take the packet by its token, then finish with it.</summary>
    private static void Render(PacketPool pool, FramePacket p) {
        FramePacket? taken = pool.TakeForRender(PacketPool.Serial(PacketPool.Token(p.Serial)));
        Assert.Same(p, taken);
        pool.Rendered(p);
    }

    [Fact]
    public void queued_packet_is_never_rented() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 1);
        FramePacket b = pool.Rent();
        Assert.NotSame(a, b);
        pool.Queued(b, 2);
        FramePacket c = pool.Rent();
        Assert.NotSame(a, c);
        Assert.NotSame(b, c);
        Assert.Equal(3, pool.Count);
        Render(pool, a);
        pool.Unused(c);
        FramePacket d = pool.Rent();
        Assert.True(ReferenceEquals(d, a) || ReferenceEquals(d, c));
        Assert.Equal(3, pool.Count);
    }

    [Fact]
    public void rent_resets_the_packet() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        a.LineCount = 8;
        a.ItemCount = 1;
        long serial = a.Serial;
        pool.Unused(a);
        FramePacket b = pool.Rent();
        Assert.Same(a, b);
        Assert.Equal(0, b.TotalVertices);
        Assert.Equal(0, b.ItemCount);
        Assert.True(b.Serial > serial);
    }

    [Fact]
    public void rendered_packet_is_reused_without_allocating() {
        var pool = new PacketPool();
        void Cycle(long f) {
            FramePacket p = pool.Rent();
            pool.Queued(p, f);
            Render(pool, p);
        }
        Cycle(0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i <= 100; i++) { Cycle(i); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, pool.Count);
    }

    [Fact]
    public void stale_queued_packet_is_reclaimed() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 10);
        pool.ReclaimStale(12);
        Assert.Equal(PacketState.Queued, pool.StateOf(a));
        pool.ReclaimStale(10 + PacketPool.STALE_FRAMES);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(1, pool.Reclaimed);
        // a late callback for a reclaimed packet is counted, not trusted
        Assert.Null(pool.TakeForRender(PacketPool.Serial(PacketPool.Token(a.Serial))));
        Assert.Equal(1, pool.Strays);
    }

    [Fact]
    public void a_late_callback_never_touches_the_packet_rented_again() {
        // core review r1 finding 2 (probe p25): reclaim, rent the same packet, queue it again, then the late
        // frame-10 callback arrives; it must not draw or free the frame-13 packet
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        nint oldToken = PacketPool.Token(a.Serial);
        pool.Queued(a, 10);
        pool.ReclaimStale(13);
        FramePacket again = pool.Rent();
        Assert.Same(a, again);
        pool.Queued(a, 13);
        Assert.Null(pool.TakeForRender(PacketPool.Serial(oldToken)));
        Assert.Equal(PacketState.Queued, pool.StateOf(a));
        Assert.Equal(1, pool.Strays);
        Assert.NotSame(a, pool.Rent());   // still queued for frame 13: not handed out
        Render(pool, a);                  // the frame-13 callback still works
        Assert.Equal(PacketState.Free, pool.StateOf(a));
    }

    [Fact]
    public void a_packet_being_rendered_is_never_reclaimed() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 10);
        Assert.Same(a, pool.TakeForRender(PacketPool.Serial(PacketPool.Token(a.Serial))));
        pool.ReclaimStale(10 + 10 * PacketPool.STALE_FRAMES);
        Assert.Equal(PacketState.Rendering, pool.StateOf(a));
        pool.Rendered(a);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(0, pool.Reclaimed);
    }

    [Fact]
    public void tokens_are_never_zero_and_round_trip() {
        Assert.Equal(5L, PacketPool.Serial(PacketPool.Token(5)));
        Assert.Equal(0xFFFF_FFFFL, PacketPool.Serial(PacketPool.Token(0xFFFF_FFFFL)));
        Assert.Equal(7L, PacketPool.Serial(PacketPool.Token(0x1_0000_0007L)));   // low 32 bits
        var pool = new PacketPool();
        for (int i = 0; i < 100; i++) { FramePacket p = pool.Rent(); Assert.NotEqual(0, PacketPool.Token(p.Serial)); pool.Unused(p); }
    }

    [Fact]
    public void overlay_hold_keeps_the_packet_until_present_frees_it() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        Assert.Same(a, pool.TakeForRender(PacketPool.Serial(PacketPool.Token(a.Serial))));
        Assert.True(pool.HoldForOverlay(a));
        Assert.Equal(PacketState.Overlay, pool.StateOf(a));
        Assert.NotSame(a, pool.Rent());   // a held packet is never handed out
        Assert.True(pool.BeginOverlay(a));
        pool.ReclaimStale(5 + 10 * PacketPool.STALE_FRAMES);   // drawing: never reclaimed
        Assert.Equal(PacketState.OverlayDrawing, pool.StateOf(a));
        pool.OverlayDone(a);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(0, pool.Reclaimed);
        Assert.Equal(0, pool.Strays);
    }

    private static long Tok(FramePacket p) => PacketPool.Serial(PacketPool.Token(p.Serial));

    [Fact]
    public void afterpost_hold_then_free() {
        // World callback draws World, holds for the AfterPost callback (queued from renderBright the same frame)
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        Assert.Same(a, pool.TakeForRender(Tok(a)));
        Assert.True(pool.HoldForAfterPost(a));
        Assert.Equal(PacketState.AfterPost, pool.StateOf(a));
        Assert.NotSame(a, pool.Rent());   // held: never handed out
        Assert.Same(a, pool.TakeForAfterPost(Tok(a)));
        Assert.Equal(PacketState.AfterPostDrawing, pool.StateOf(a));
        pool.ReclaimStale(5 + 10 * PacketPool.STALE_FRAMES);   // drawing: never reclaimed
        Assert.Equal(PacketState.AfterPostDrawing, pool.StateOf(a));
        pool.AfterPostDone(a, keepForOverlay: false);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(0, pool.Reclaimed);
        Assert.Equal(0, pool.Strays);
    }

    [Fact]
    public void afterpost_then_overlay_frees_after_present() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        Assert.True(pool.HoldForAfterPost(a));
        pool.TakeForAfterPost(Tok(a));
        Assert.True(pool.AfterPostDone(a, keepForOverlay: true));
        Assert.Equal(PacketState.Overlay, pool.StateOf(a));
        Assert.True(pool.BeginOverlay(a));
        pool.OverlayDone(a);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(0, pool.Strays);
    }

    [Fact]
    public void afterpost_done_says_whether_it_kept_the_packet_for_overlay() {
        // review r1 N3: the module sets _overlay_held only when the pool really holds the packet for the Overlay layer
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        pool.HoldForAfterPost(a);
        Assert.False(pool.AfterPostDone(a, keepForOverlay: true));   // not taken by the AfterPost callback: a stray
        Assert.Equal(1, pool.Strays);
        pool.TakeForAfterPost(Tok(a));
        Assert.False(pool.AfterPostDone(a, keepForOverlay: false));  // freed, not kept
        Assert.Equal(PacketState.Free, pool.StateOf(a));
    }

    [Fact]
    public void a_reset_packet_waits_for_no_afterpost_callback() {
        // review r1 S2: the hold decision is per packet, made when it is queued; a re-rented packet starts without it
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        a.AfterPostQueued = true;
        a.LateQueued = true;
        a.Reset();
        Assert.False(a.AfterPostQueued);
        Assert.False(a.LateQueued);   // review late N3
    }

    [Fact]
    public void an_afterpost_packet_whose_callback_never_ran_is_reclaimed_and_not_drawn_late() {
        // renderBright did not run (a renderer error exit): stale reclaim frees it; a late callback finds nothing
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        long token = Tok(a);
        pool.TakeForRender(token);
        pool.HoldForAfterPost(a);
        pool.ReclaimStale(5 + PacketPool.STALE_FRAMES);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(1, pool.Reclaimed);
        FramePacket again = pool.Rent();
        Assert.Same(a, again);                       // re-rented with a new serial
        Assert.Null(pool.TakeForAfterPost(token));   // the late callback draws nothing
        Assert.Equal(PacketState.Building, pool.StateOf(again));
        Assert.Equal(1, pool.Strays);
    }

    [Fact]
    public void afterpost_take_needs_the_afterpost_state() {
        // an AfterPost callback for a packet still Queued (its World callback has not run) or Rendering takes nothing
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        Assert.Null(pool.TakeForAfterPost(Tok(a)));
        Assert.Equal(PacketState.Queued, pool.StateOf(a));
        pool.TakeForRender(Tok(a));
        Assert.Null(pool.TakeForAfterPost(Tok(a)));
        Assert.Equal(PacketState.Rendering, pool.StateOf(a));
        Assert.Equal(2, pool.Strays);
    }

    [Fact]
    public void afterpost_hold_keeps_leases_until_free() {
        var pool = new PacketPool();
        using var tex = new TextureHandle(default);
        var payload = new CountingPayload();
        tex.Publish(payload, 2, 2);
        FramePacket a = pool.Rent();
        Assert.Equal(0, ResourceIds.Shared.TextureId(a, tex));
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        pool.HoldForAfterPost(a);
        tex.Dispose();
        Assert.Equal(0, payload.Releases);            // held for AfterPost: the payload stays
        pool.TakeForAfterPost(Tok(a));
        Assert.Equal(0, payload.Releases);
        pool.AfterPostDone(a, keepForOverlay: false);
        Assert.Equal(1, payload.Releases);            // released when the packet is freed
    }

    [Fact]
    public void afterpost_views_are_released_once_on_every_path_to_free() {
        var released = new List<nint>();
        Action<nint>? before = FramePacket.ReleaseView;
        FramePacket.ReleaseView = v => { lock (released) { released.Add(v); } };
        try {
            var pool = new PacketPool();
            // drawn: World -> AfterPost -> done
            FramePacket a = pool.Rent();
            a.AfterPostRtv = 11; a.AfterPostDsv = 12;
            pool.Queued(a, 1); pool.TakeForRender(Tok(a)); pool.HoldForAfterPost(a);
            pool.TakeForAfterPost(Tok(a)); pool.AfterPostDone(a, keepForOverlay: false);
            Assert.Equal([11, 12], released);
            // the AfterPost callback never came: reclaimed
            released.Clear();
            FramePacket b = pool.Rent();
            b.AfterPostRtv = 21; b.AfterPostDsv = 22;
            pool.Queued(b, 10); pool.TakeForRender(Tok(b)); pool.HoldForAfterPost(b);
            pool.ReclaimStale(10 + PacketPool.STALE_FRAMES);
            Assert.Equal([21, 22], released);
            // the queue call failed
            released.Clear();
            FramePacket c = pool.Rent();
            c.AfterPostRtv = 31;
            pool.Queued(c, 20); pool.Unqueue(c);
            Assert.Equal([31], released);
            // nothing is released twice (Reset on the next Rent finds no views)
            released.Clear();
            pool.Rent(); pool.Rent(); pool.Rent();
            Assert.Empty(released);
        } finally {
            FramePacket.ReleaseView = before;
        }
    }

    private sealed class CountingPayload : IDisposable {
        public int Releases { get; private set; }
        public void Dispose() => Releases++;
    }

    [Fact]
    public void an_overlay_packet_no_present_drew_is_reclaimed_and_not_drawn_late() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        Assert.Same(a, pool.TakeForRender(PacketPool.Serial(PacketPool.Token(a.Serial))));
        Assert.True(pool.HoldForOverlay(a));
        pool.ReclaimStale(5 + PacketPool.STALE_FRAMES);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(1, pool.Reclaimed);
        FramePacket again = pool.Rent();   // reused for a new frame
        Assert.Same(a, again);
        Assert.False(pool.BeginOverlay(a));   // the late Present must not draw it
        pool.OverlayDone(a);                  // nor free it from under the builder
        Assert.Equal(PacketState.Building, pool.StateOf(a));
    }

    [Fact]
    public void holding_a_packet_that_is_not_being_rendered_is_a_stray() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        Assert.False(pool.HoldForOverlay(a));
        Assert.Equal(PacketState.Building, pool.StateOf(a));
        Assert.Equal(1, pool.Strays);
    }

    [Fact]
    public void foreign_packet_is_refused() {
        var pool = new PacketPool();
        Assert.Throws<InvalidOperationException>(() => pool.Queued(new FramePacket(), 0));
    }

    [Fact]
    public void concurrent_build_and_render_never_tear() {
        var pool = new PacketPool();
        var queue = new System.Collections.Concurrent.BlockingCollection<(nint token, long expect)>(4);
        Exception? error = null;
        int checkedCount = 0;
        var render = new Thread(() => {
            try {
                foreach ((nint token, long expect) in queue.GetConsumingEnumerable()) {
                    FramePacket? p = pool.TakeForRender(PacketPool.Serial(token));
                    if (p == null || p.Update != expect) {
                        throw new InvalidOperationException($"torn packet: {p?.Update} != {expect}");
                    }
                    Thread.SpinWait(50);
                    if (p.Update != expect) { throw new InvalidOperationException("written while queued"); }
                    pool.Rendered(p);
                    checkedCount++;
                }
            } catch (Exception ex) { error = ex; }
        });
        render.Start();
        for (long i = 0; i < 10_000 && error == null; i++) {
            FramePacket p = pool.Rent();
            p.Update = i;
            pool.Queued(p, i);
            queue.Add((PacketPool.Token(p.Serial), i));
        }
        queue.CompleteAdding();
        render.Join();
        Assert.Null(error);
        Assert.Equal(10_000, checkedCount);
        Assert.InRange(pool.Count, 1, 6);
    }
    // ---- the World late stage (task 30): after the game's postTransparent water pass, before AfterPost ----

    [Fact]
    public void late_then_afterpost_then_overlay_in_frame_order() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        Assert.True(pool.HoldForLate(a));
        Assert.Equal(PacketState.Late, pool.StateOf(a));
        Assert.NotSame(a, pool.Rent());                       // held: never handed out
        Assert.Same(a, pool.TakeForLate(Tok(a)));
        Assert.Equal(PacketState.LateDrawing, pool.StateOf(a));
        pool.ReclaimStale(5 + 10 * PacketPool.STALE_FRAMES);   // drawing: never reclaimed
        Assert.Equal(PacketState.LateDrawing, pool.StateOf(a));
        Assert.True(pool.LateDone(a, PacketState.AfterPost));
        Assert.Same(a, pool.TakeForAfterPost(Tok(a)));
        Assert.True(pool.AfterPostDone(a, keepForOverlay: true));
        Assert.True(pool.BeginOverlay(a));
        pool.OverlayDone(a);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(0, pool.Strays);
    }

    [Fact]
    public void late_hands_on_to_overlay_or_frees() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        pool.HoldForLate(a);
        pool.TakeForLate(Tok(a));
        Assert.True(pool.LateDone(a, PacketState.Overlay));
        Assert.Equal(PacketState.Overlay, pool.StateOf(a));
        FramePacket b = pool.Rent();
        pool.Queued(b, 6);
        pool.TakeForRender(Tok(b));
        pool.HoldForLate(b);
        pool.TakeForLate(Tok(b));
        Assert.False(pool.LateDone(b, PacketState.Free));
        Assert.Equal(PacketState.Free, pool.StateOf(b));
        Assert.Equal(0, pool.Strays);
    }

    [Fact]
    public void a_late_packet_whose_callback_never_ran_is_reclaimed_and_not_drawn_late() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        long serial = a.Serial;
        pool.Queued(a, 5);
        pool.TakeForRender(Tok(a));
        pool.HoldForLate(a);
        pool.ReclaimStale(5 + PacketPool.STALE_FRAMES);
        Assert.Equal(PacketState.Free, pool.StateOf(a));
        Assert.Equal(1, pool.Reclaimed);
        Assert.Null(pool.TakeForLate(PacketPool.Serial(PacketPool.Token(serial))));   // the late callback: a stray
        Assert.Equal(1, pool.Strays);
    }

    [Fact]
    public void the_late_callback_needs_its_packet_held_for_late() {
        var pool = new PacketPool();
        FramePacket a = pool.Rent();
        pool.Queued(a, 5);
        Assert.Null(pool.TakeForLate(Tok(a)));                 // its World callback has not run: a stray, no draw
        Assert.Equal(PacketState.Queued, pool.StateOf(a));
        pool.TakeForRender(Tok(a));
        pool.HoldForLate(a);
        Assert.False(pool.LateDone(a, PacketState.Free));      // not taken by the late callback: a stray
        Assert.Equal(PacketState.Late, pool.StateOf(a));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.LateDone(a, PacketState.Queued));
    }
}

public class BatchingTests {
    private static DrawItem Item(Layer layer, BlendMode blend, Vector3 centre, int seq, DepthPass pass = DepthPass.Normal,
                                 int order = 0, int anchor = -1, ShaderKind shader = ShaderKind.Color) => new() {
        Key = new PipelineKey(layer, DepthMode.Test, pass, blend, CullMode.None, StreamKind.Lines, shader),
        Count = 1, Texture = -1, Mesh = -1, Anchor = anchor, Centre = centre, Sequence = seq, Order = order, Tint = Color4.White,
    };

    private static int[] Order(FramePacket p, Layer layer, Vector3 eye, params Vector3[] anchors) =>
        Order(p, layer, eye, WorldPart.All, anchors);

    private static int[] Order(FramePacket p, Layer layer, Vector3 eye, WorldPart part, params Vector3[] anchors) {
        var order = new int[p.ItemCount];
        var dist = new float[p.ItemCount];
        int n = Batching.Order(p, layer, eye, anchors, order, dist, part);
        return order[..n];
    }

    private static FramePacket Packet(params DrawItem[] items) {
        var p = new FramePacket();
        FramePacket.Grow(ref p.Items, items.Length);
        items.CopyTo(p.Items, 0);
        p.ItemCount = items.Length;
        return p;
    }

    [Fact]
    public void the_world_splits_into_depth_writing_early_and_the_rest_late() {
        // task 30: depth-writing World items draw before the game's postTransparent water pass, the rest after it
        DrawItem Depth(DepthMode d, int seq) {
            DrawItem i = Item(Layer.World, BlendMode.Opaque, new Vector3(0, 0, seq), seq);
            i.Key = i.Key with { Depth = d };
            return i;
        }
        FramePacket p = Packet(
            Depth(DepthMode.TestWrite, 0), Depth(DepthMode.Test, 1), Depth(DepthMode.XRay, 2), Depth(DepthMode.Always, 3),
            Item(Layer.AfterPost, BlendMode.Alpha, new Vector3(0, 0, 5), 4));
        Assert.Equal([0], Order(p, Layer.World, Vector3.Zero, WorldPart.Early));
        Assert.Equal([1, 2, 3], Order(p, Layer.World, Vector3.Zero, WorldPart.Late));
        Assert.Equal([0, 1, 2, 3], Order(p, Layer.World, Vector3.Zero, WorldPart.All).Order());   // all (grouped by state)
        Assert.Equal([4], Order(p, Layer.AfterPost, Vector3.Zero, WorldPart.Early));   // other layers: no split
        Assert.True(Batching.Has(p, Layer.World, WorldPart.Late));
        Assert.False(Batching.Has(Packet(Depth(DepthMode.TestWrite, 0)), Layer.World, WorldPart.Late));
    }

    [Fact]
    public void sort_orders_layers_then_passes_then_back_to_front() {
        FramePacket p = Packet(
            Item(Layer.World, BlendMode.Alpha, new Vector3(0, 0, 1), 0),          // near transparent
            Item(Layer.World, BlendMode.Opaque, new Vector3(0, 0, 50), 1),        // opaque
            Item(Layer.AfterPost, BlendMode.Alpha, new Vector3(0, 0, 5), 2),      // other layer
            Item(Layer.World, BlendMode.Alpha, new Vector3(0, 0, 30), 3),         // far transparent
            Item(Layer.World, BlendMode.Alpha, new Vector3(0, 0, 9), 4, DepthPass.Hidden));
        Assert.Equal([1, 4, 3, 0], Order(p, Layer.World, Vector3.Zero));
        Assert.Equal([2], Order(p, Layer.AfterPost, Vector3.Zero));
    }

    [Fact]
    public void opaque_items_keep_source_order_then_group_by_state() {
        FramePacket p = Packet(
            Item(Layer.World, BlendMode.Opaque, Vector3.Zero, 0, order: 1),
            Item(Layer.World, BlendMode.Opaque, Vector3.Zero, 1, order: 0, shader: ShaderKind.Lit),
            Item(Layer.World, BlendMode.Opaque, Vector3.Zero, 2, order: 0, shader: ShaderKind.Color),
            Item(Layer.World, BlendMode.Opaque, Vector3.Zero, 3, order: 0, shader: ShaderKind.Lit));
        Assert.Equal([2, 1, 3, 0], Order(p, Layer.World, Vector3.Zero));
    }

    [Fact]
    public void anchored_items_sort_by_resolved_position_and_absent_anchors_are_skipped() {
        FramePacket p = Packet(
            Item(Layer.World, BlendMode.Alpha, Vector3.Zero, 0, anchor: 0),
            Item(Layer.World, BlendMode.Alpha, new Vector3(0, 0, 20), 1),
            Item(Layer.World, BlendMode.Alpha, Vector3.Zero, 2, anchor: 1));
        Vector3 eye = Vector3.Zero;
        // anchor 0 is 100 away: drawn first (farthest); anchor 1 is missing (NaN): skipped
        Assert.Equal([0, 1], Order(p, Layer.World, eye, new Vector3(0, 0, 100), new Vector3(float.NaN, 0, 0)));
    }

    [Fact]
    public void ordering_does_not_allocate() {
        var items = new DrawItem[200];
        for (int i = 0; i < items.Length; i++) {
            items[i] = Item(i % 2 == 0 ? Layer.World : Layer.AfterPost, i % 3 == 0 ? BlendMode.Opaque : BlendMode.Alpha,
                            new Vector3(i, 0, 0), i);
        }
        FramePacket p = Packet(items);
        var order = new int[200];
        var dist = new float[200];
        Batching.Order(p, Layer.World, Vector3.Zero, [], order, dist);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Batching.Order(p, Layer.World, Vector3.Zero, [], order, dist);
        Batching.Order(p, Layer.AfterPost, Vector3.Zero, [], order, dist);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

}
