using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The World late pass (task 30; spec section 6, "World, split by depth write"): the World items that write no
///     depth, drawn after the game's <c>postTransparent</c> pass (its refractive water draws into the scene colour with
///     the scene depth and would paint over them) and before glow and the rest of post-processing. The module records
///     <c>beginScene(0)</c> before this callback, so the scene colour and depth are bound (no clear) and the viewport is
///     theirs, and <c>endScene(1)</c> after it, so the game resolves draw3d's pixels with the scene (MSAA). Vertices come
///     from the World callback's upload: its ring bases are kept (only the World callback writes the rings).</summary>
internal sealed unsafe partial class Backend {
    private int _lateLines = -1, _lateQuads = -1, _lateTris = -1;

    private bool KeepLate(int lineBase, int quadBase, int triBase) {
        _lateLines = lineBase;
        _lateQuads = quadBase;
        _lateTris = triBase;
        return true;
    }

    /// <summary>Draws the packet's non-depth-writing World items, then its AfterPost items when no AfterPost callback
    ///     was queued (they write no depth either), on the targets the game bound. Saves and restores every state it
    ///     touches.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void DrawLate(FramePacket p) {
        if (!Ready || !p.Camera.IsValid) { return; }
        SavedState saved, expect = default;
        SavedTargets targets = default;
        StateGuard.Save(_ctx, &saved);
        bool check = StateCheck;
        if (check) { CheckBegin(&saved, &expect, &targets); }
        try {
            Viewport(out Vector2 size);
            if (size.X < 1 || size.Y < 1) { return; }
            TimingBegin(GpuPass.Late);
            SetFrame(p, size);
            DrawLayer(p, Layer.World, _lateLines, _lateQuads, _lateTris, part: WorldPart.Late);
            if (!p.AfterPostQueued) { DrawLayer(p, Layer.AfterPost, _lateLines, _lateQuads, _lateTris); }
            TimingEnd(GpuPass.Late);
            if (!p.AfterPostQueued && TimingOpen && !HasOverlayFor(p)) { TimingClose(); }   // the frame's last pass
        } finally {
            StateGuard.Restore(_ctx, &saved);
            if (check) { CheckEnd(GpuPass.Late, &expect, &targets); }
        }
    }
}
