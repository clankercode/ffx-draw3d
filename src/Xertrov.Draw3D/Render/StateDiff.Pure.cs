using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The bound targets, read alongside <see cref="SavedState"/> by the state check (passes that rebind them).</summary>
internal unsafe struct SavedTargets {
    public void* Rtv0, Rtv1, Dsv;
}

/// <summary><c>dev.state_check</c> (plan task 17; design 7 "StateGuard"): after a pass restores the context, a second
///     snapshot must equal the first. Names the first state that differs, or null. Pure: compares snapshots only
///     (COM pointers by identity, viewports and scissors by value).</summary>
internal static unsafe class StateDiff {
    public static string? First(SavedState* a, SavedState* b, SavedTargets* ta = null, SavedTargets* tb = null) {
        if (a->Layout != b->Layout) { return "input layout"; }
        if (a->Topology != b->Topology) { return "primitive topology"; }
        if (a->Vb0 != b->Vb0 || a->VbStride0 != b->VbStride0 || a->VbOffset0 != b->VbOffset0) { return "vertex buffer 0"; }
        if (a->Ib != b->Ib || a->IbFormat != b->IbFormat || a->IbOffset != b->IbOffset) { return "index buffer"; }
        if (a->Vs != b->Vs) { return "vertex shader"; }
        if (a->Ps != b->Ps) { return "pixel shader"; }
        if (a->Gs != b->Gs || a->Hs != b->Hs || a->Ds != b->Ds) { return "geometry/hull/domain shader"; }
        if (a->VsCb0 != b->VsCb0 || a->VsCb1 != b->VsCb1 || a->VsCb2 != b->VsCb2) { return "VS constant buffers 0-2"; }
        if (a->PsCb0 != b->PsCb0 || a->PsCb1 != b->PsCb1 || a->PsCb2 != b->PsCb2) { return "PS constant buffers 0-2"; }
        if (a->PsSrv0 != b->PsSrv0) { return "PS shader resource 0"; }
        if (a->PsSampler0 != b->PsSampler0) { return "PS sampler 0"; }
        if (a->Rs != b->Rs) { return "rasteriser state"; }
        if (a->ViewportCount != b->ViewportCount) { return "viewport count"; }
        for (int i = 0; i < a->ViewportCount; i++) {
            D3D11_VIEWPORT va = ((D3D11_VIEWPORT*)&a->Viewport)[i], vb = ((D3D11_VIEWPORT*)&b->Viewport)[i];
            if (va.TopLeftX != vb.TopLeftX || va.TopLeftY != vb.TopLeftY || va.Width != vb.Width || va.Height != vb.Height
                || va.MinDepth != vb.MinDepth || va.MaxDepth != vb.MaxDepth) { return $"viewport {i}"; }
        }
        if (a->ScissorCount != b->ScissorCount) { return "scissor count"; }
        for (int i = 0; i < a->ScissorCount; i++) {
            D3D11_RECT ra = ((D3D11_RECT*)&a->Scissor)[i], rb = ((D3D11_RECT*)&b->Scissor)[i];
            if (ra.left != rb.left || ra.top != rb.top || ra.right != rb.right || ra.bottom != rb.bottom) { return $"scissor {i}"; }
        }
        if (a->Blend != b->Blend || a->SampleMask != b->SampleMask) { return "blend state"; }
        for (int i = 0; i < 4; i++) {
            if (a->BlendFactor[i] != b->BlendFactor[i]) { return "blend factor"; }
        }
        if (a->DepthStencil != b->DepthStencil || a->StencilRef != b->StencilRef) { return "depth-stencil state"; }
        if (ta != null && tb != null && (ta->Rtv0 != tb->Rtv0 || ta->Rtv1 != tb->Rtv1 || ta->Dsv != tb->Dsv)) { return "render targets"; }
        return null;
    }
}
