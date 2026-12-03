using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hexa.NET.ImGui;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Game;
using Xertrov.Draw3D.Maths;

namespace Xertrov.Draw3D;

// The Overlay layer (design 3 "C+", 6). The render callback draws World and AfterPost and, when the packet has Overlay
// items, holds it; Fahrenheit's Present hook (same render thread, same frame) calls render_imgui, which adds a callback
// to ImGui's background draw list: ImGui's D3D11 backend calls it inside RenderDrawData with the back-buffer view
// bound, so the items draw over the game's UI and under every ImGui window. No back-buffer reference is kept
// (ResizeBuffers and Alt+Enter stay safe). A held packet that no Present draws is reclaimed as stale.
public sealed unsafe partial class Draw3DModule {
    private FramePacket? _overlay_held;    // render thread: held by the last render callback, not yet given to ImGui
    private FramePacket? _overlay_queued;  // render thread: in this frame's ImGui draw data
    private long _overlay_drawn, _overlay_dropped;
    private System.Numerics.Vector2 _display;    // render thread: ImGui's display size in this Present (the back buffer)

    /// <summary>Holds the packet for this frame's Present (render thread); a packet still held from an earlier frame
    ///     (no Present ran) is let go first.</summary>
    private bool hold_overlay(FramePacket p) {
        if (_overlay_held != null) { _pool.OverlayDone(_overlay_held); _overlay_dropped++; }
        if (!_pool.HoldForOverlay(p)) { _overlay_held = null; return false; }
        _overlay_held = p;
        return true;
    }

    /// <summary>Window size for <see cref="Targets.OutputRect"/>, and the Overlay layer's callback (render thread,
    ///     Present, before ImGui.Render).</summary>
    public override void render_imgui() {
        _display = ImGui.GetIO().DisplaySize;
        Targets.ReportWindow(_display);
        render_hud();
        if (_overlay_queued != null) { _pool.OverlayDone(_overlay_queued); _overlay_queued = null; _overlay_dropped++; }
        FramePacket? p = _overlay_held;
        _overlay_held = null;
        if (p == null || !_enabled || _render_broken) { if (p != null) { _pool.OverlayDone(p); } return; }
        _overlay_queued = p;
        ImDrawListPtr list = ImGui.GetBackgroundDrawList();
        // the binding types a raw callback as a managed function pointer but only hands its address to native ImGui
        list.AddCallback((delegate*<ImDrawList*, ImDrawCmd*, void>)(delegate* unmanaged[Cdecl]<ImDrawList*, ImDrawCmd*, void>)&on_overlay, null);
        // ImGui's backend then sets its own state again for whatever the list draws after us
        list.AddCallback((delegate*<ImDrawList*, ImDrawCmd*, void>)ImGui.GetPlatformIO().DrawCallbackResetRenderState, null);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_overlay(ImDrawList* list, ImDrawCmd* cmd) {
        Draw3DModule? self = _self;
        FramePacket? p = self?._overlay_queued;
        if (self == null || p == null) { return; }
        self._overlay_queued = null;
        try { self.draw_overlay(p); }
        catch (Exception e) { self.render_fault(e); }
        finally { self._pool.OverlayDone(p); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void draw_overlay(FramePacket p) {
        if (!_pool.BeginOverlay(p)) { _overlay_dropped++; return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // this Present's back buffer, not the main thread's view of the window: after a resize they differ for a frame
        ScreenRect output = _display.X >= 1 && _display.Y >= 1 ? SnapshotCamera.Letterbox(_display, p.OutputAspect) : p.Output;
        _backend.DrawOverlay(p, output);
        _overlay_us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
        _overlay_drawn++;
    }
}
