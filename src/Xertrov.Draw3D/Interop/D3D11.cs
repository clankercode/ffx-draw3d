using System.Runtime.CompilerServices;

namespace Xertrov.Draw3D.Interop;

/// <summary>An <c>ID3D11Device</c> (not owned: the game's). Creation methods are thread-safe (the game created the
///     device without the single-threaded flag, FFX.exe 0x00595940).</summary>
internal readonly unsafe struct Device(void* ptr) {
    public readonly void* Ptr = ptr;

    private void* F(int slot) => Com.Fn(Ptr, slot);

    public void* CreateBuffer(D3D11_BUFFER_DESC* desc, D3D11_SUBRESOURCE_DATA* init, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, void**, int>)F(Slots.CreateBuffer))(Ptr, desc, init, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateTexture2D(D3D11_TEXTURE2D_DESC* desc, D3D11_SUBRESOURCE_DATA* init, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, void**, int>)F(Slots.CreateTexture2D))(Ptr, desc, init, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateShaderResourceView(void* resource, D3D11_SHADER_RESOURCE_VIEW_DESC* desc, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, void*, D3D11_SHADER_RESOURCE_VIEW_DESC*, void**, int>)F(Slots.CreateShaderResourceView))(Ptr, resource, desc, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateInputLayout(D3D11_INPUT_ELEMENT_DESC* elems, uint count, ReadOnlySpan<byte> vs, string what) {
        void* r = null;
        int hr;
        fixed (byte* code = vs) {
            hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_INPUT_ELEMENT_DESC*, uint, byte*, nuint, void**, int>)F(Slots.CreateInputLayout))(Ptr, elems, count, code, (nuint)vs.Length, &r);
        }
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateVertexShader(ReadOnlySpan<byte> code, string what) {
        void* r = null;
        int hr;
        fixed (byte* c = code) {
            hr = ((delegate* unmanaged[Stdcall]<void*, byte*, nuint, void*, void**, int>)F(Slots.CreateVertexShader))(Ptr, c, (nuint)code.Length, null, &r);
        }
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreatePixelShader(ReadOnlySpan<byte> code, string what) {
        void* r = null;
        int hr;
        fixed (byte* c = code) {
            hr = ((delegate* unmanaged[Stdcall]<void*, byte*, nuint, void*, void**, int>)F(Slots.CreatePixelShader))(Ptr, c, (nuint)code.Length, null, &r);
        }
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateBlendState(D3D11_BLEND_DESC* desc, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_BLEND_DESC*, void**, int>)F(Slots.CreateBlendState))(Ptr, desc, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateDepthStencilState(D3D11_DEPTH_STENCIL_DESC* desc, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_DEPTH_STENCIL_DESC*, void**, int>)F(Slots.CreateDepthStencilState))(Ptr, desc, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateRasterizerState(D3D11_RASTERIZER_DESC* desc, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_RASTERIZER_DESC*, void**, int>)F(Slots.CreateRasterizerState))(Ptr, desc, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    public void* CreateSamplerState(D3D11_SAMPLER_DESC* desc, string what) {
        void* r = null;
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_SAMPLER_DESC*, void**, int>)F(Slots.CreateSamplerState))(Ptr, desc, &r);
        return hr < 0 ? throw new D3DException(what, hr) : r;
    }

    /// <summary>A query (timestamp or timestamp-disjoint for the debug readout's GPU timing); null on failure (the
    ///     readout then shows no GPU numbers; nothing else depends on it).</summary>
    public void* CreateQuery(uint kind) {
        void* r = null;
        var desc = new D3D11_QUERY_DESC { Query = kind };
        int hr = ((delegate* unmanaged[Stdcall]<void*, D3D11_QUERY_DESC*, void**, int>)F(Slots.CreateQuery))(Ptr, &desc, &r);
        return hr < 0 ? null : r;
    }

    public int CheckFeatureSupport(uint feature, void* data, uint size) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, void*, uint, int>)F(Slots.CheckFeatureSupport))(Ptr, feature, data, size);

    public uint FeatureLevel => ((delegate* unmanaged[Stdcall]<void*, uint>)F(Slots.GetFeatureLevel))(Ptr);
}

/// <summary>The game's immediate <c>ID3D11DeviceContext</c> (render thread only; not owned).</summary>
internal readonly unsafe struct Context(void* ptr) {
    public readonly void* Ptr = ptr;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void* F(int slot) => Com.Fn(Ptr, slot);

    // ---- set ----
    public void VSSetConstantBuffers(uint start, uint n, void** b) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.VSSetConstantBuffers))(Ptr, start, n, b);
    public void PSSetConstantBuffers(uint start, uint n, void** b) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSSetConstantBuffers))(Ptr, start, n, b);
    public void PSSetShaderResources(uint start, uint n, void** v) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSSetShaderResources))(Ptr, start, n, v);
    public void PSSetSamplers(uint start, uint n, void** s) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSSetSamplers))(Ptr, start, n, s);
    public void VSSetShader(void* s, void** inst, uint n) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)F(Slots.VSSetShader))(Ptr, s, inst, n);
    public void PSSetShader(void* s, void** inst, uint n) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)F(Slots.PSSetShader))(Ptr, s, inst, n);
    public void GSSetShader(void* s, void** inst, uint n) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)F(Slots.GSSetShader))(Ptr, s, inst, n);
    public void HSSetShader(void* s, void** inst, uint n) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)F(Slots.HSSetShader))(Ptr, s, inst, n);
    public void DSSetShader(void* s, void** inst, uint n) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)F(Slots.DSSetShader))(Ptr, s, inst, n);
    public void IASetInputLayout(void* l) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)F(Slots.IASetInputLayout))(Ptr, l);
    public void IASetVertexBuffers(uint start, uint n, void** b, uint* strides, uint* offsets) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, uint*, void>)F(Slots.IASetVertexBuffers))(Ptr, start, n, b, strides, offsets);
    public void IASetIndexBuffer(void* b, uint format, uint offset) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, void>)F(Slots.IASetIndexBuffer))(Ptr, b, format, offset);
    public void IASetPrimitiveTopology(uint t) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, void>)F(Slots.IASetPrimitiveTopology))(Ptr, t);
    public void OMSetBlendState(void* s, float* factor, uint mask) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, float*, uint, void>)F(Slots.OMSetBlendState))(Ptr, s, factor, mask);
    public void OMSetDepthStencilState(void* s, uint stencilRef) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)F(Slots.OMSetDepthStencilState))(Ptr, s, stencilRef);
    public void OMSetRenderTargets(uint n, void** rtvs, void* dsv) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, void**, void*, void>)F(Slots.OMSetRenderTargets))(Ptr, n, rtvs, dsv);
    public void RSSetState(void* s) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)F(Slots.RSSetState))(Ptr, s);
    public void RSSetViewports(uint n, D3D11_VIEWPORT* v) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, D3D11_VIEWPORT*, void>)F(Slots.RSSetViewports))(Ptr, n, v);
    public void RSSetScissorRects(uint n, D3D11_RECT* r) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, D3D11_RECT*, void>)F(Slots.RSSetScissorRects))(Ptr, n, r);

    // ---- draw / map ----
    public void DrawIndexed(uint count, uint startIndex, int baseVertex) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, int, void>)F(Slots.DrawIndexed))(Ptr, count, startIndex, baseVertex);
    public void Draw(uint count, uint start) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void>)F(Slots.Draw))(Ptr, count, start);
    public int Map(void* res, uint sub, uint type, uint flags, D3D11_MAPPED_SUBRESOURCE* m) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)F(Slots.Map))(Ptr, res, sub, type, flags, m);
    public void Unmap(void* res, uint sub) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)F(Slots.Unmap))(Ptr, res, sub);

    // ---- queries and copies (the debug readout) ----
    public void Begin(void* query) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)F(Slots.Begin))(Ptr, query);
    public void End(void* query) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)F(Slots.End))(Ptr, query);
    /// <summary>S_OK with the data, S_FALSE (1) while the GPU has not got there yet, an error otherwise.</summary>
    public int GetData(void* query, void* data, uint size, uint flags) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void*, uint, uint, int>)F(Slots.GetData))(Ptr, query, data, size, flags);
    public void CopyResource(void* dst, void* src) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)F(Slots.CopyResource))(Ptr, dst, src);

    // ---- get (each AddRefs what it returns) ----
    public void VSGetConstantBuffers(uint start, uint n, void** b) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.VSGetConstantBuffers))(Ptr, start, n, b);
    public void PSGetConstantBuffers(uint start, uint n, void** b) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSGetConstantBuffers))(Ptr, start, n, b);
    public void PSGetShaderResources(uint start, uint n, void** v) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSGetShaderResources))(Ptr, start, n, v);
    public void PSGetSamplers(uint start, uint n, void** s) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)F(Slots.PSGetSamplers))(Ptr, start, n, s);
    public void VSGetShader(void** s, void** inst, uint* n) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void**, uint*, void>)F(Slots.VSGetShader))(Ptr, s, inst, n);
    public void PSGetShader(void** s, void** inst, uint* n) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void**, uint*, void>)F(Slots.PSGetShader))(Ptr, s, inst, n);
    public void GSGetShader(void** s, void** inst, uint* n) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void**, uint*, void>)F(Slots.GSGetShader))(Ptr, s, inst, n);
    public void HSGetShader(void** s, void** inst, uint* n) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void**, uint*, void>)F(Slots.HSGetShader))(Ptr, s, inst, n);
    public void DSGetShader(void** s, void** inst, uint* n) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void**, uint*, void>)F(Slots.DSGetShader))(Ptr, s, inst, n);
    public void IAGetInputLayout(void** l) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void>)F(Slots.IAGetInputLayout))(Ptr, l);
    public void IAGetVertexBuffers(uint start, uint n, void** b, uint* strides, uint* offsets) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, uint*, void>)F(Slots.IAGetVertexBuffers))(Ptr, start, n, b, strides, offsets);
    public void IAGetIndexBuffer(void** b, uint* format, uint* offset) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, uint*, uint*, void>)F(Slots.IAGetIndexBuffer))(Ptr, b, format, offset);
    public void IAGetPrimitiveTopology(uint* t) =>
        ((delegate* unmanaged[Stdcall]<void*, uint*, void>)F(Slots.IAGetPrimitiveTopology))(Ptr, t);
    public void OMGetBlendState(void** s, float* factor, uint* mask) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, float*, uint*, void>)F(Slots.OMGetBlendState))(Ptr, s, factor, mask);
    public void OMGetDepthStencilState(void** s, uint* stencilRef) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, uint*, void>)F(Slots.OMGetDepthStencilState))(Ptr, s, stencilRef);
    public void OMGetRenderTargets(uint n, void** rtvs, void** dsv) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, void**, void**, void>)F(Slots.OMGetRenderTargets))(Ptr, n, rtvs, dsv);
    public void RSGetState(void** s) =>
        ((delegate* unmanaged[Stdcall]<void*, void**, void>)F(Slots.RSGetState))(Ptr, s);
    public void RSGetViewports(uint* n, D3D11_VIEWPORT* v) =>
        ((delegate* unmanaged[Stdcall]<void*, uint*, D3D11_VIEWPORT*, void>)F(Slots.RSGetViewports))(Ptr, n, v);
    public void RSGetScissorRects(uint* n, D3D11_RECT* r) =>
        ((delegate* unmanaged[Stdcall]<void*, uint*, D3D11_RECT*, void>)F(Slots.RSGetScissorRects))(Ptr, n, r);
}
