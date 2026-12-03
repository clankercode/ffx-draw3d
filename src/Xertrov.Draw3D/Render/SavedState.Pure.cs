using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>Everything draw3d's draws change, saved before and restored after (design 7, "StateGuard"). The game's
///     renderer caches its bound state (PRendererD3D11), so leaving anything changed would corrupt later passes.
///     Each stage is a separate small method (the alpha12 JIT rule: no large methods on the render thread).</summary>
internal unsafe struct SavedState {
    // IA
    public void* Layout;
    public uint Topology;
    public void* Vb0;
    public uint VbStride0, VbOffset0;
    public void* Ib;
    public uint IbFormat, IbOffset;
    // shaders
    public void* Vs, Ps, Gs, Hs, Ds;
    public void* VsCb0, VsCb1, VsCb2, PsCb0, PsCb1, PsCb2;
    public void* PsSrv0;
    public void* PsSampler0;
    // RS
    public void* Rs;
    public uint ViewportCount, ScissorCount;
    public Viewports Viewport;
    public Rects Scissor;
    // OM
    public void* Blend;
    public Floats4 BlendFactor;
    public uint SampleMask;
    public void* DepthStencil;
    public uint StencilRef;

    [System.Runtime.CompilerServices.InlineArray(D3D.VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE)]
    internal struct Viewports { private D3D11_VIEWPORT _e0; }

    /// <summary>The blend factor (an inline array, not a fixed buffer: a fixed buffer makes a public nested type).</summary>
    [System.Runtime.CompilerServices.InlineArray(4)]
    internal struct Floats4 { private float _e0; }

    [System.Runtime.CompilerServices.InlineArray(D3D.VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE)]
    internal struct Rects { private D3D11_RECT _e0; }
}
