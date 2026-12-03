using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Game;

namespace Xertrov.Draw3D;

// The World late pass (task 30; spec section 6, "World, split by depth write"; ff33 research
// 2026-12-03-draw3d-late-draw.md). After draw3d's World callback the game records its postTransparent pass: refractive
// water drawn into the scene colour, tested against the scene depth, which paints over draw3d items that wrote no depth
// (live: the room 77 sea). A chaining hook on PhyreScene_isGlowAfterVFX 0x0065efa0 (fastcall(scene), result in AL),
// whose first call in a frame is at 0x0066983d, the join after that pass (run or skipped) and before glow, records
// beginScene(0) (binds the selected scene colour and depth, no clear), the late callback for this frame's packet, and
// endScene(1) (the game resolves draw3d's pixels with the scene). The packet waits for it like it waits for AfterPost.
// Without the hook, every World item draws in the World callback, as before.
public sealed unsafe partial class Draw3DModule {
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int GlowAfterVfxFn(nint scene);

    private static FhCallHandle<GlowAfterVfxFn> glow_after_vfx() =>
        new(new FhCallLocation("FFX.exe", GameAddresses.IS_GLOW_AFTER_VFX));

    private GlowAfterVfxFn? _glow_after_vfx_next;
    private bool _late_queued_hook, _late_checked;
    private bool _late_hooked;                   // main thread: the hook is live and the late pass has not given up
    private FramePacket? _late_candidate;        // main thread: this frame's packet waiting for its late callback
    private long _late_queued, _late_drawn, _late_missed;
    private double _late_us;

    private void init_late() {
        _late_queued_hook = glow_after_vfx().hook(this, h_glow_after_vfx);
        if (!_late_queued_hook) { _logger.Warning("World late pass: could not queue the isGlowAfterVFX hook; all World items draw before the game's water"); }
    }

    /// <summary>First update: whether the hook took (alpha12 installs queued hooks after init).</summary>
    private void check_late() {
        if (_late_checked) { return; }
        _late_checked = true;
        _late_hooked = _late_queued_hook && glow_after_vfx().chain_from(h_glow_after_vfx).fnptr != null;
        _logger.Info(_late_hooked ? "World late pass: isGlowAfterVFX hook live (0x0065efa0)"
                                  : "World late pass: hook not installed; all World items draw before the game's water (see the Fahrenheit log)");
    }

    /// <summary>Main thread, before the World callback is queued: whether this packet waits for a late callback (its
    ///     World items that write no depth, or AfterPost items drawn with the world).</summary>
    private void late_plan(FramePacket p) {
        p.LateQueued = _late_hooked && (Batching.Has(p, Api.Layer.World, WorldPart.Late)
                                        || (!p.AfterPostQueued && Batching.Has(p, Api.Layer.AfterPost)));
    }

    private void late_candidate(FramePacket p) {
        _late_candidate = p.LateQueued ? p : null;
    }

    /// <summary>The world delegation starts a frame: a late candidate still set means the last frame never reached the
    ///     join (a renderer error exit); its packet is reclaimed as stale.</summary>
    private void late_frame() {
        if (_late_candidate == null) { return; }
        _late_candidate = null;
        _late_missed++;
    }

    // ---- main thread, inside PhyreScene_render: the join after postTransparent (first call of the frame) ----
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int h_glow_after_vfx(nint scene) {
        int result = (_glow_after_vfx_next ??= glow_after_vfx().chain_from(h_glow_after_vfx).fnptr!)(scene);
        FramePacket? p = _late_candidate;
        _late_candidate = null;   // the second call (after the VFX, 0x00669ec9) finds nothing
        if (p != null) {
            try { queue_late(scene, p); }
            catch (Exception e) { delegation_fault(e); }
        }
        return result;
    }

    private static nint LateFn => (nint)(delegate* unmanaged[Cdecl]<nint*, void>)&on_late;

    private void queue_late(nint scene, FramePacket p) {
        nint renderer = scene == 0 ? 0 : _mem.Pointer(scene + GameAddresses.SCENE_RENDERER);
        if (renderer == 0) { _late_missed++; return; }   // reclaimed as stale
        nint b = Base.Address;
        var begin_scene = (delegate* unmanaged[Thiscall]<nint, int, int>)(b + GameAddresses.BEGIN_SCENE);
        var end_scene = (delegate* unmanaged[Thiscall]<nint, int, int>)(b + GameAddresses.END_SCENE);
        var queue_callback = (delegate* unmanaged[Thiscall]<nint, nint, nint, int>)(b + GameAddresses.QUEUE_CALLBACK);
        int rc = begin_scene(renderer, 0);           // binds the scene colour and depth selected for postTransparent
        if (rc != 0) {
            // 0x16: already in a scene (a game pass failed before us), leave it alone. 0xd: the ring is full, and
            // beginScene set the in-scene bit before it failed to record; clear that bit as endScene would (without
            // recording an unpaired resolve), so the game's next beginScene is not refused (review late N2).
            if (rc != 0x16) { *(uint*)(renderer + GameAddresses.RENDERER_FLAGS) &= ~1u; }
            _late_missed++;
            return;
        }
        if (queue_callback(renderer, LateFn, PacketPool.Token(p.Serial)) != 0) { _late_missed++; }   // the ring is full
        else { _late_queued++; }
        end_scene(renderer, 1);                       // resolves the scene with draw3d's pixels in it
    }

    // ---- render thread: the late callback ----
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_late(nint* arg) {
        Draw3DModule? self = _self;
        if (self == null || arg == null || arg[1] == 0) { return; }
        FramePacket? p = self._pool.TakeForLate(PacketPool.Serial(arg[1]));
        if (p == null) { return; }   // reclaimed meanwhile (a stray): draws nothing
        try { self.draw_late(p); }
        catch (Exception e) { self.render_fault(e); }
        finally { self.late_done(p); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void draw_late(FramePacket p) {
        if (_render_broken || !_enabled) { return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _backend.DrawLate(p);
        _late_us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
        _late_drawn++;
    }

    /// <summary>Hands the packet to the next pass of this frame: AfterPost (its callback follows), the Overlay layer
    ///     (Present), or frees it.</summary>
    private void late_done(FramePacket p) {
        if (p.AfterPostQueued) { _pool.LateDone(p, PacketState.AfterPost); return; }
        if (!_backend.HasOverlayFor(p)) { _pool.LateDone(p, PacketState.Free); return; }
        FramePacket? previous = _overlay_held;
        if (!_pool.LateDone(p, PacketState.Overlay)) { return; }
        if (previous != null) { _pool.OverlayDone(previous); _overlay_dropped++; }
        _overlay_held = p;
    }
}
