using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Game;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D;

// The AfterPost layer (design 3 "C+", 6; ff33 research section 8). A chaining hook on PostProcessManager_renderBright
// 0x00695440, the last post pass, runs on the main thread while PhyreScene_render records the frame, after draw3d's
// world delegation queued this frame's packet. It calls the game's function, then queues a second 0x2c callback for
// the same packet (its serial as the token), with the scene colour and depth views, AddRef'd here and released when
// the packet is freed. The render thread plays that callback after the post passes and before the UI and the screen
// fade: AfterPost items (text, labels and icons by default) are drawn into the finished picture, depth-tested against
// the scene, and are neither blurred nor sharpened by the post-processing. Without the hook (not installed), AfterPost
// items keep drawing with the World layer and the log says so.
public sealed unsafe partial class Draw3DModule {
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void RenderBrightFn(nint pm, nint renderer, nint target);

    private static FhCallHandle<RenderBrightFn> render_bright() =>
        new(new FhCallLocation("FFX.exe", GameAddresses.RENDER_BRIGHT));

    private RenderBrightFn? _render_bright_next;
    private bool _afterpost_queued_hook;     // init queued the hook (alpha12 installs it later)
    private bool _afterpost_checked;         // the first update checked the install
    private FramePacket? _afterpost_candidate;   // main thread: this frame's queued packet with AfterPost items
    private long _afterpost_queued, _afterpost_drawn, _afterpost_missed;
    private int _afterpost_miss_run;             // misses in a row; reset by a queued callback
    private string? _afterpost_off;              // why AfterPost went back to the World layer (null: it did not)
    private double _afterpost_us;

    /// <summary>Misses in a row (no scene view, a failed queue, or no renderBright after the world pass) after which
    ///     AfterPost items go back to drawing with the World layer for the session: about 2 s at 60 fps. Each miss
    ///     otherwise leaves the frame's AfterPost items undrawn.</summary>
    private const int AFTERPOST_GIVE_UP = 120;

    private void init_afterpost() {
        FramePacket.ReleaseView = static v => Com.Release((void*)v);
        _afterpost_queued_hook = render_bright().hook(this, h_render_bright);
        if (!_afterpost_queued_hook) { _logger.Warning("AfterPost: could not queue the renderBright hook; AfterPost items draw with the world"); }
    }

    /// <summary>First update: whether the hook took (alpha12 installs queued hooks after init).</summary>
    private void check_afterpost() {
        if (_afterpost_checked) { return; }
        _afterpost_checked = true;
        bool live = _afterpost_queued_hook && render_bright().chain_from(h_render_bright).fnptr != null;
        _backend.AfterPostHooked = live;
        _logger.Info(live ? "AfterPost: renderBright hook live (0x00695440)"
                          : "AfterPost: renderBright hook not installed; AfterPost items draw with the world (see the Fahrenheit log)");
    }

    /// <summary>Main thread, before the World callback is queued: whether this packet waits for an AfterPost callback
    ///     (<see cref="FramePacket.AfterPostQueued"/>, decided here so the World callback never depends on what the main
    ///     thread does later in the frame; review r1 S2). Its renderBright queues that callback, with the scene views
    ///     or, on a miss, without them (the callback then hands the packet to the Overlay layer and draws nothing).</summary>
    private void afterpost_plan(FramePacket p) {
        uint capture = *(uint*)(Base.Address + GameAddresses.G_MENU_CAPTURE_STATE);
        p.AfterPostQueued = AfterPostPlan.Decide(_backend.AfterPostHooked, HasAfterPost(p), capture);
    }

    /// <summary>The world delegation queued <paramref name="p"/>: remember it for this frame's renderBright when it waits
    ///     for an AfterPost callback (main thread).</summary>
    private void afterpost_candidate(FramePacket p) {
        _afterpost_candidate = p.AfterPostQueued ? p : null;
    }

    /// <summary>The world delegation starts a frame (main thread): a candidate still set means the last frame's
    ///     renderBright never ran (a renderer error exit, research section 8). Drop it, so it is never queued a frame
    ///     late with this frame's views.</summary>
    private void afterpost_frame() {
        if (_afterpost_candidate == null) { return; }
        _afterpost_candidate = null;
        afterpost_miss("renderBright did not run after the world pass");
    }

    /// <summary>This frame's AfterPost items cannot be drawn after post-processing (main thread): no scene view, a
    ///     failed queue, or no renderBright. Its AfterPost items are not drawn this frame. After <see cref="AFTERPOST_GIVE_UP"/> in a row, AfterPost items draw with
    ///     the World layer again and the log says why.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void afterpost_miss(string why) {
        _afterpost_missed++;
        if (++_afterpost_miss_run < AFTERPOST_GIVE_UP || !_backend.AfterPostHooked) { return; }
        afterpost_give_up($"{AFTERPOST_GIVE_UP} frames in a row without the AfterPost callback ({why})", why);
    }

    /// <summary>AfterPost items draw with the World layer for the rest of the session (main thread).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void afterpost_give_up(string message, string reason) {
        _backend.AfterPostHooked = false;
        _afterpost_candidate = null;
        _afterpost_off = reason;
        _logger.Warning($"AfterPost: {message}; AfterPost items draw with the world for this session");
    }

    private static bool HasAfterPost(FramePacket p) {
        for (int i = 0; i < p.ItemCount; i++) {
            if (p.Items[i].Key.Layer == Api.Layer.AfterPost) { return true; }
        }
        return false;
    }

    // ---- main thread, inside PhyreScene_render: the last post pass ----
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void h_render_bright(nint pm, nint renderer, nint target) {
        (_render_bright_next ??= render_bright().chain_from(h_render_bright).fnptr!)(pm, renderer, target);
        FramePacket? p = _afterpost_candidate;
        _afterpost_candidate = null;
        if (p == null) { return; }
        try { queue_afterpost(renderer, target, pm, p); }
        catch (Exception e) { delegation_fault(e); }
    }

    private static nint AfterPostFn => (nint)(delegate* unmanaged[Cdecl]<nint*, void>)&on_afterpost;

    private void queue_afterpost(nint renderer, nint target, nint pm, FramePacket p) {
        if (renderer == 0) { afterpost_miss("no renderer"); return; }   // reclaimed as stale (its Overlay items too)
        bool views = true;
        if (SceneTargets.Multisampled(_mem, target)) {
            // review r1 S1: renderBright's endScene already resolved the multisampled colour; drawing into it now
            // would miss this frame's picture. The World layer is drawn before that resolve.
            afterpost_give_up("the scene is multisampled (MSAA on)", "MSAA on");
            views = false;
        }
        nint rtv = views ? SceneTargets.ColourView(_mem, target) : 0, dsv = views ? SceneTargets.DepthView(_mem, pm) : 0;
        if (views && rtv == 0) { afterpost_miss("no scene colour view"); views = false; }
        if (views) {
            Com.AddRef((void*)rtv);
            if (dsv != 0) { Com.AddRef((void*)dsv); }
            p.AfterPostRtv = rtv;    // released with the packet (FramePacket.ReleaseViews), drawn or not
            p.AfterPostDsv = dsv;
        }
        // queued with or without views: the World callback already decided to hold the packet for this callback, which
        // hands it to the Overlay layer (review r1 S2: a miss must not drop the frame's Overlay items)
        var queue_callback = (delegate* unmanaged[Thiscall]<nint, nint, nint, int>)(Base.Address + GameAddresses.QUEUE_CALLBACK);
        if (queue_callback(renderer, AfterPostFn, PacketPool.Token(p.Serial)) != 0) {
            afterpost_miss("queueCallback failed");   // reclaimed as stale (its Overlay items too); the ring was full
            return;
        }
        if (!views) { return; }
        _afterpost_queued++;
        _afterpost_miss_run = 0;
    }

    // ---- render thread: the AfterPost callback ----
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_afterpost(nint* arg) {
        Draw3DModule? self = _self;
        if (self == null || arg == null || arg[1] == 0) { return; }
        FramePacket? p = self._pool.TakeForAfterPost(PacketPool.Serial(arg[1]));
        if (p == null) { return; }   // reclaimed meanwhile (a stray): draws nothing
        bool overlay = false;
        try { overlay = self.draw_afterpost(p); }
        catch (Exception e) { self.render_fault(e); }
        finally { self.afterpost_done(p, overlay); }
    }

    /// <summary>Draws the packet's AfterPost items; true when it also has Overlay items for this frame's Present.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool draw_afterpost(FramePacket p) {
        if (_render_broken || !_enabled) { return false; }
        if (p.AfterPostRtv == 0) { return _backend.HasOverlayFor(p); }   // a miss: nothing after post, the Overlay still
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _backend.DrawAfterPost(p, (void*)p.AfterPostRtv, (void*)p.AfterPostDsv);
        _afterpost_us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
        _afterpost_drawn++;
        return _backend.HasOverlayFor(p);
    }

    private void afterpost_done(FramePacket p, bool overlay) {
        p.ReleaseViews();
        if (!overlay) { _pool.AfterPostDone(p, keepForOverlay: false); return; }
        FramePacket? previous = _overlay_held;
        if (!_pool.AfterPostDone(p, keepForOverlay: true)) { return; }
        if (previous != null) { _pool.OverlayDone(previous); _overlay_dropped++; }
        _overlay_held = p;
    }
}
