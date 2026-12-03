using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The Overlay layer (design 3 "C+", 6): drawn over everything, the game's UI included, from Fahrenheit's
///     Present hook (an ImGui draw-list callback, render thread), into the output rectangle of the back buffer with no
///     depth buffer. The World callback uploads every layer's vertices; the Overlay items reuse them, so the ring bases
///     are kept from that callback to the Present of the same frame (only that callback writes the rings).</summary>
internal sealed unsafe partial class Backend {
    private int _overlayLines = -1, _overlayQuads = -1, _overlayTris = -1;

    /// <summary>Whether the packet has Overlay items; remembers the ring bases for <see cref="DrawOverlay"/>.</summary>
    private bool KeepOverlay(FramePacket p, int lineBase, int quadBase, int triBase) {
        if (!HasLayer(p, Layer.Overlay)) { return false; }
        _overlayLines = lineBase;
        _overlayQuads = quadBase;
        _overlayTris = triBase;
        return true;
    }

    /// <summary>Whether the packet has Overlay items (the ring bases were kept by the World pass of the same frame).</summary>
    public bool HasOverlayFor(FramePacket p) => HasLayer(p, Layer.Overlay);

    private static bool HasLayer(FramePacket p, Layer layer) {
        for (int i = 0; i < p.ItemCount; i++) {
            if (p.Items[i].Key.Layer == layer) { return true; }
        }
        return false;
    }

    /// <summary>Draws the packet's Overlay items into <paramref name="output"/> (window pixels) of the bound target
    ///     (ImGui's back-buffer view, inside its RenderDrawData). Saves and restores every state it touches; binds no
    ///     depth buffer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void DrawOverlay(FramePacket p, ScreenRect output) {
        if (!Ready || !p.Camera.IsValid || output.Width < 1 || output.Height < 1) { return; }
        SavedState saved, expect = default;
        SavedTargets targets = default;
        StateGuard.Save(_ctx, &saved);
        bool check = StateCheck;
        if (check) { CheckBegin(&saved, &expect, &targets); }
        void* rtv = null, dsv = null;
        _ctx.OMGetRenderTargets(1, &rtv, &dsv);
        try {
            if (rtv == null) { return; }
            BindOverlayTarget(rtv, output);
            TimingBegin(GpuPass.Overlay);
            SetFrame(p, new Vector2(output.Width, output.Height));
            DrawLayer(p, Layer.Overlay, _overlayLines, _overlayQuads, _overlayTris);
            TimingEnd(GpuPass.Overlay);
            TimingClose();
        } finally {
            _ctx.OMSetRenderTargets(1, &rtv, dsv);
            Com.Release(rtv);
            Com.Release(dsv);
            StateGuard.Restore(_ctx, &saved);
            if (check) { CheckEnd(GpuPass.Overlay, &expect, &targets); }
        }
    }

    /// <summary>Keeps the bound colour target (ImGui's back-buffer view) and unbinds the depth buffer for the pass
    ///     (Overlay items are always <see cref="DepthMode.Always"/>); the viewport is the output rectangle.</summary>
    private void BindOverlayTarget(void* rtv, ScreenRect output) {
        _ctx.OMSetRenderTargets(1, &rtv, null);
        var vp = new D3D11_VIEWPORT { TopLeftX = output.X, TopLeftY = output.Y, Width = output.Width, Height = output.Height, MaxDepth = 1 };
        _ctx.RSSetViewports(1, &vp);
    }
}
