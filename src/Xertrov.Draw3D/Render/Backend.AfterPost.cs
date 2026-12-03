using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The AfterPost layer (design 3 "C+", 6): drawn after the game's post-processing (motion blur, depth of field,
///     SMAA/FXAA, bright) and before its UI and screen fade, into the finished scene colour and tested against the
///     scene depth (ff33 research note section 8). The callback is queued by the <c>renderBright</c> hook later in the
///     same frame's command list than the World callback, which uploaded every layer's vertices: the ring bases are kept
///     from that callback (only the World callback writes the rings).</summary>
internal sealed unsafe partial class Backend {
    private int _afterLines = -1, _afterQuads = -1, _afterTris = -1;
    private bool _msaaWarned;

    /// <summary>Set once when the scene depth is multisampled and the resolved colour is not: AfterPost items then draw
    ///     without the depth test (the log says so once).</summary>
    public bool AfterPostWithoutDepth { get; private set; }

    /// <summary>Whether the packet has AfterPost items; remembers the ring bases for <see cref="DrawAfterPost"/>.</summary>
    private bool KeepAfterPost(FramePacket p, int lineBase, int quadBase, int triBase) {
        if (!HasLayer(p, Layer.AfterPost)) { return false; }
        _afterLines = lineBase;
        _afterQuads = quadBase;
        _afterTris = triBase;
        return true;
    }

    /// <summary>Draws the packet's AfterPost items into <paramref name="rtv"/> (the scene colour after post-processing),
    ///     tested against <paramref name="dsv"/> (the scene depth; null = no depth test). Binds only those two, saves
    ///     and restores the bound targets and every state it touches. The depth is read-only here: AfterPost items are
    ///     recorded with a test-only depth mode.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void DrawAfterPost(FramePacket p, void* rtv, void* dsv) {
        if (!Ready || !p.Camera.IsValid || rtv == null) { return; }
        if (!Com.ViewTextureDesc(rtv, out D3D11_TEXTURE2D_DESC colour) || colour.Width < 1 || colour.Height < 1) { return; }
        if (dsv != null && Com.ViewTextureDesc(dsv, out D3D11_TEXTURE2D_DESC depth) && depth.SampleDesc.Count != colour.SampleDesc.Count) {
            // MSAA: the colour was resolved at endScene, the depth was not; D3D11 cannot bind the pair
            if (!_msaaWarned) {
                _msaaWarned = true;
                AfterPostWithoutDepth = true;
                Warning = $"AfterPost: the scene depth has {depth.SampleDesc.Count} samples and the colour {colour.SampleDesc.Count}; AfterPost items draw without the depth test";
            }
            dsv = null;
        }
        SavedState saved;
        StateGuard.Save(_ctx, &saved);
        void** oldRtvs = stackalloc void*[2];
        void* oldDsv = null;
        oldRtvs[0] = oldRtvs[1] = null;
        _ctx.OMGetRenderTargets(2, oldRtvs, &oldDsv);
        try {
            _ctx.OMSetRenderTargets(1, &rtv, dsv);
            var vp = new D3D11_VIEWPORT { Width = colour.Width, Height = colour.Height, MaxDepth = 1 };
            _ctx.RSSetViewports(1, &vp);
            SetFrame(p, new Vector2(colour.Width, colour.Height));
            DrawLayer(p, Layer.AfterPost, _afterLines, _afterQuads, _afterTris, depthless: dsv == null);
        } finally {
            _ctx.OMSetRenderTargets(2, oldRtvs, oldDsv);
            Com.Release(oldRtvs[0]);
            Com.Release(oldRtvs[1]);
            Com.Release(oldDsv);
            StateGuard.Restore(_ctx, &saved);
        }
    }

    /// <summary>A one-time message for the module to log (render thread sets it; the module logs and clears it).</summary>
    public string? Warning;
}
