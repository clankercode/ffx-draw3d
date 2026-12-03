using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

internal static unsafe class StateGuard {
    public static void Save(Context c, SavedState* s) {
        SaveIa(c, s);
        SaveShaders(c, s);
        SaveBindings(c, s);
        SaveRs(c, s);
        SaveOm(c, s);
    }

    /// <summary>Releases the references a <see cref="Save"/> took without setting anything (the state check's second
    ///     snapshot).</summary>
    public static void Release(SavedState* s) {
        Com.Clear(ref s->Layout); Com.Clear(ref s->Vb0); Com.Clear(ref s->Ib);
        Com.Clear(ref s->Vs); Com.Clear(ref s->Ps); Com.Clear(ref s->Gs); Com.Clear(ref s->Hs); Com.Clear(ref s->Ds);
        Com.Clear(ref s->VsCb0); Com.Clear(ref s->VsCb1); Com.Clear(ref s->VsCb2);
        Com.Clear(ref s->PsCb0); Com.Clear(ref s->PsCb1); Com.Clear(ref s->PsCb2);
        Com.Clear(ref s->PsSrv0); Com.Clear(ref s->PsSampler0); Com.Clear(ref s->Rs);
        Com.Clear(ref s->Blend); Com.Clear(ref s->DepthStencil);
    }

    /// <summary>The bound render targets 0-1 and depth view (AddRef'd; <see cref="ReleaseTargets"/>).</summary>
    public static void SaveTargets(Context c, SavedTargets* t) {
        void** rtvs = stackalloc void*[2];
        void* dsv = null;
        rtvs[0] = rtvs[1] = null;
        c.OMGetRenderTargets(2, rtvs, &dsv);
        t->Rtv0 = rtvs[0];
        t->Rtv1 = rtvs[1];
        t->Dsv = dsv;
    }

    public static void ReleaseTargets(SavedTargets* t) {
        Com.Clear(ref t->Rtv0); Com.Clear(ref t->Rtv1); Com.Clear(ref t->Dsv);
    }

    /// <summary>Restores what <see cref="Save"/> saved and releases the references the Get calls took.</summary>
    public static void Restore(Context c, SavedState* s) {
        RestoreIa(c, s);
        RestoreShaders(c, s);
        RestoreBindings(c, s);
        RestoreRs(c, s);
        RestoreOm(c, s);
    }

    private static void SaveIa(Context c, SavedState* s) {
        c.IAGetInputLayout(&s->Layout);
        c.IAGetPrimitiveTopology(&s->Topology);
        c.IAGetVertexBuffers(0, 1, &s->Vb0, &s->VbStride0, &s->VbOffset0);
        c.IAGetIndexBuffer(&s->Ib, &s->IbFormat, &s->IbOffset);
    }

    private static void RestoreIa(Context c, SavedState* s) {
        c.IASetInputLayout(s->Layout);
        c.IASetPrimitiveTopology(s->Topology);
        c.IASetVertexBuffers(0, 1, &s->Vb0, &s->VbStride0, &s->VbOffset0);
        c.IASetIndexBuffer(s->Ib, s->IbFormat, s->IbOffset);
        Com.Clear(ref s->Layout);
        Com.Clear(ref s->Vb0);
        Com.Clear(ref s->Ib);
    }

    private static void SaveShaders(Context c, SavedState* s) {
        // class instances are not used by the game (shader model 4 path); the counts are 0
        uint n = 0;
        c.VSGetShader(&s->Vs, null, &n);
        n = 0;
        c.PSGetShader(&s->Ps, null, &n);
        n = 0;
        c.GSGetShader(&s->Gs, null, &n);
        n = 0;
        c.HSGetShader(&s->Hs, null, &n);
        n = 0;
        c.DSGetShader(&s->Ds, null, &n);
    }

    private static void RestoreShaders(Context c, SavedState* s) {
        c.VSSetShader(s->Vs, null, 0);
        c.PSSetShader(s->Ps, null, 0);
        c.GSSetShader(s->Gs, null, 0);
        c.HSSetShader(s->Hs, null, 0);
        c.DSSetShader(s->Ds, null, 0);
        Com.Clear(ref s->Vs);
        Com.Clear(ref s->Ps);
        Com.Clear(ref s->Gs);
        Com.Clear(ref s->Hs);
        Com.Clear(ref s->Ds);
    }

    private static void SaveBindings(Context c, SavedState* s) {
        c.VSGetConstantBuffers(0, 3, &s->VsCb0);
        c.PSGetConstantBuffers(0, 3, &s->PsCb0);
        c.PSGetShaderResources(0, 1, &s->PsSrv0);
        c.PSGetSamplers(0, 1, &s->PsSampler0);
    }

    private static void RestoreBindings(Context c, SavedState* s) {
        c.VSSetConstantBuffers(0, 3, &s->VsCb0);
        c.PSSetConstantBuffers(0, 3, &s->PsCb0);
        c.PSSetShaderResources(0, 1, &s->PsSrv0);
        c.PSSetSamplers(0, 1, &s->PsSampler0);
        Com.Clear(ref s->VsCb0);
        Com.Clear(ref s->VsCb1);
        Com.Clear(ref s->VsCb2);
        Com.Clear(ref s->PsCb0);
        Com.Clear(ref s->PsCb1);
        Com.Clear(ref s->PsCb2);
        Com.Clear(ref s->PsSrv0);
        Com.Clear(ref s->PsSampler0);
    }

    private static void SaveRs(Context c, SavedState* s) {
        c.RSGetState(&s->Rs);
        uint n = D3D.VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;
        c.RSGetViewports(&n, (D3D11_VIEWPORT*)&s->Viewport);
        s->ViewportCount = n;
        n = D3D.VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;
        c.RSGetScissorRects(&n, (D3D11_RECT*)&s->Scissor);
        s->ScissorCount = n;
    }

    private static void RestoreRs(Context c, SavedState* s) {
        c.RSSetState(s->Rs);
        c.RSSetViewports(s->ViewportCount, (D3D11_VIEWPORT*)&s->Viewport);
        c.RSSetScissorRects(s->ScissorCount, (D3D11_RECT*)&s->Scissor);
        Com.Clear(ref s->Rs);
    }

    private static void SaveOm(Context c, SavedState* s) {
        c.OMGetBlendState(&s->Blend, (float*)&s->BlendFactor, &s->SampleMask);
        c.OMGetDepthStencilState(&s->DepthStencil, &s->StencilRef);
    }

    private static void RestoreOm(Context c, SavedState* s) {
        c.OMSetBlendState(s->Blend, (float*)&s->BlendFactor, s->SampleMask);
        c.OMSetDepthStencilState(s->DepthStencil, s->StencilRef);
        Com.Clear(ref s->Blend);
        Com.Clear(ref s->DepthStencil);
    }
}
