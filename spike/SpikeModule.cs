// THROWAWAY M1 spike for xertrov.draw3d (never shipped). See the csproj header.
//
// Main thread: a RenderDelegationHelper delegation with flag 0x4000 runs inside PhyreScene_render right after
// Draw3DWorld (FFX.exe 0x00669424). It snapshots the camera and the player position into a ring slot and queues a
// render-command 0x2c callback (PRenderCommandQueue_queueCallback 0x005b5880). Render thread: the callback logs the
// bound targets once per change and draws, with the game's depth buffer:
//   - GREEN triangle + wire box around the player, transformed with render space = (-x, -y, z) (hypothesis H1),
//   - MAGENTA wire box, transformed with render space = (x, y, z) (hypothesis H2),
//   - a YELLOW line 300 units along +x and a CYAN line 300 units along +z from the player (H1), for occlusion.
// Whichever box sits on the player tells the convention. Log: Z:\tmp\draw3d-spike\spike.log.

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi.Common;

namespace Xertrov.Draw3D.Spike;

[FhLoad(FhGameId.FFX)]
public sealed unsafe class SpikeModule : FhModule {
    // ---- FFX.exe addresses (Fahrenheit offsets = VA - 0x400000), build 25501027 ----
    private const nint OFF_REGISTER_DELEGATION = 0x2429F0; // 0x006429f0 graphicRegisterDelegation cdecl(data*, size, flags, fn)
    private const nint OFF_G_DELEGATION_HELPER = 0x8CCA98; // 0x00ccca98 RenderDelegationHelper* {count|flag, records*}
    private const nint OFF_G_DELEGATION_MUTEX  = 0x8CCAA0; // 0x00cccaa0 HANDLE (Win32 mutex)
    private const nint OFF_QUEUE_CALLBACK      = 0x1B5880; // 0x005b5880 thiscall(renderer; fn, data) -> 0 ok
    private const nint OFF_G_PHYRE_SCENE       = 0x8CB9D8; // 0x00ccb9d8 PhyreScene*: +0xd0 renderer, +0xdc camera
    private const nint OFF_G_SCENE_3D          = 0x8CB9C0; // 0x00ccb9c0 byte: 1 = real-time 3D scene
    private const nint OFF_G_PLAYER_POS        = 0x8CB9A8; // 0x00ccb9a8 f32[3] player position (game space)
    private const uint DELEGATION_FLAG         = 0x4000;
    private const uint MAGIC                   = 0xD3D3D3D3;

    // g_RenderInterface (0x00c94f00) offsets, passed to the 0x2c callback as arg[0]
    private const int RI_DEVICE = 0x6C, RI_CONTEXT = 0x70, RI_RTVS = 0x2B8, RI_RTV_COUNT = 0x2FC, RI_DSV = 0x2D8;
    private const int RI_TARGET_W = 0x1334, RI_TARGET_H = 0x1338;

    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool ReleaseMutex(nint h);

    private static SpikeModule? _self;

    private struct Packet {
        public Matrix4x4 Vp;      // camera +0x74 (render space -> GL clip)
        public Vector3 Player;
        public int Scene3D;
        public long Frame;
    }
    private readonly Packet[] _ring = new Packet[8];
    private long _frame;
    private long _delegations, _callbacks, _queue_fail, _registered;
    private string _last_targets = "";
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _last_stat_ms;
    private StreamWriter? _log;
    private readonly Lock _log_lock = new();
    private bool _broken;

    // render-thread objects
    private ID3D11Device* _dev;
    private ID3D11VertexShader* _vs;
    private ID3D11PixelShader* _ps;
    private ID3D11InputLayout* _layout;
    private ID3D11Buffer* _vb;
    private ID3D11Buffer* _cb;
    private ID3D11BlendState* _blend;
    private ID3D11DepthStencilState* _depth;
    private ID3D11RasterizerState* _raster;
    private const int VB_BYTES = 64 * 1024, VERTEX = 28;
    private readonly float[] _verts = new float[VB_BYTES / 4]; // render-thread scratch (no large stackalloc)

    public SpikeModule() { _self = this; }

    public override bool init(FhModContext mod_context, FileStream global_state_file) {
        try {
            Directory.CreateDirectory(@"Z:\tmp\draw3d-spike");
            _log = new StreamWriter(@"Z:\tmp\draw3d-spike\spike.log", append: false) { AutoFlush = true };
        } catch (Exception e) { _logger.Error($"spike log: {e.Message}"); }
        log("spike init");
        // Compile the delegation and render-thread path now, on the loading thread, so the render thread never JITs
        // (the first spike build crashed with a 1 MB stack overflow inside clrjit on a runtime worker thread).
        var sw = Stopwatch.StartNew(); int jitted = 0;
        foreach (var m in typeof(SpikeModule).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance
                     | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly)) {
            if ((m.MethodImplementationFlags & (System.Reflection.MethodImplAttributes.AggressiveOptimization | System.Reflection.MethodImplAttributes.NoOptimization)) != 0 && !m.ContainsGenericParameters)
                { RuntimeHelpers.PrepareMethod(m.MethodHandle); jitted++; }
        }
        log($"pre-JIT {jitted} methods in {sw.ElapsedMilliseconds} ms");
        FhApi.Events.Common.GameLoop.PreUpdate.subscribe(_ => on_update());
        return true;
    }

    private void log(string msg) {
        string line = $"{_clock.Elapsed.TotalMilliseconds,10:F1} {msg}";
        lock (_log_lock) { _log?.WriteLine(line); }
        _logger.Info(msg);
    }

    // ---- game thread ----
    private void on_update() {
        try {
            if (!delegation_present()) {
                uint magic = MAGIC;
                nint fn = (nint)(delegate* unmanaged[Cdecl]<uint*, void>)&on_delegation;
                var reg = (delegate* unmanaged[Cdecl]<void*, uint, uint, nint, nint>)FhUtil.ptr_at<byte>(OFF_REGISTER_DELEGATION);
                nint rec = reg(&magic, 4, DELEGATION_FLAG, fn);
                _registered++;
                log($"registered delegation #{_registered}: record 0x{rec:X}");
            }
            long now = _clock.ElapsedMilliseconds;
            if (now - _last_stat_ms >= 5000) {
                _last_stat_ms = now;
                log($"stats: delegations {_delegations}, callbacks {_callbacks}, queue failures {_queue_fail}, registered {_registered}");
            }
        } catch (Exception e) { log($"on_update: {e}"); }
    }

    private static bool delegation_present() {
        uint* helper = *(uint**)FhUtil.ptr_at<byte>(OFF_G_DELEGATION_HELPER);
        if (helper == null) return true; // not built yet: try later
        nint mutex = *(nint*)FhUtil.ptr_at<byte>(OFF_G_DELEGATION_MUTEX);
        nint fn = (nint)(delegate* unmanaged[Cdecl]<uint*, void>)&on_delegation;
        WaitForSingleObject(mutex, 0xFFFFFFFF);
        try {
            uint count = helper[0] & 0x7FFFFFFF;
            uint** records = (uint**)helper[1];
            for (uint i = 0; i < count; i++) {
                uint* r = records[i];
                if (r != null && (nint)r[4] == fn) return true;
            }
            return false;
        } finally { ReleaseMutex(mutex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_delegation(uint* data) {
        SpikeModule? s = _self;
        if (s == null || data == null || *data != MAGIC) return;
        try { s.queue_frame(); } catch (Exception e) { s.log($"delegation: {e}"); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void queue_frame() {
        _delegations++;
        nint scene = *(nint*)FhUtil.ptr_at<byte>(OFF_G_PHYRE_SCENE);
        if (scene == 0) return;
        nint camera = *(nint*)(scene + 0xDC);
        nint renderer = *(nint*)(scene + 0xD0);
        if (camera == 0 || renderer == 0) return;
        long f = ++_frame;
        ref Packet p = ref _ring[f & 7];
        p.Vp = *(Matrix4x4*)(camera + 0x74);
        p.Player = *(Vector3*)FhUtil.ptr_at<byte>(OFF_G_PLAYER_POS);
        p.Scene3D = *FhUtil.ptr_at<byte>(OFF_G_SCENE_3D);
        p.Frame = f;
        var queue = (delegate* unmanaged[Thiscall]<nint, nint, nint, int>)FhUtil.ptr_at<byte>(OFF_QUEUE_CALLBACK);
        int rc = queue(renderer, (nint)(delegate* unmanaged[Cdecl]<nint*, void>)&on_render, (nint)(f & 7));
        if (rc != 0) _queue_fail++;
    }

    // ---- render thread ----
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_render(nint* arg) {
        SpikeModule? s = _self;
        if (s == null || s._broken) return;
        try { s.render(arg[0], (int)arg[1]); }
        catch (Exception e) { s._broken = true; s.log($"render: disabled after {e}"); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void render(nint ri, int slot) {
        _callbacks++;
        Packet p = _ring[slot & 7];
        var ctx = *(ID3D11DeviceContext**)(ri + RI_CONTEXT);
        if (_dev == null) first_render(ri, ctx);
        log_targets(ri, ctx, p);
        build(p.Player);
        upload(ctx);
        Saved saved;
        save(ctx, &saved);
        draw(ctx, p.Vp);
        restore(ctx, &saved);
    }

    [MethodImpl(MethodImplOptions.NoOptimization)] // the optimising x86 JIT hits an implementation limit here
    private void first_render(nint ri, ID3D11DeviceContext* ctx) {
        _dev = *(ID3D11Device**)(ri + RI_DEVICE);
        ID3D11Device* via_ctx;
        ctx->GetDevice(&via_ctx);
        log($"device ri+0x6c 0x{(nint)_dev:X}, ctx 0x{(nint)ctx:X}, ctx->GetDevice 0x{(nint)via_ctx:X}, FL 0x{_dev->GetFeatureLevel():X}");
        via_ctx->Release();
        create_objects();
    }

    private int _tri_verts, _lines_start, _h1_lines, _h2_start, _h2_lines, _floats;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void build(Vector3 c) {
        Span<float> v = _verts;
        int n = 0;
        Vector4 green = new(0.1f, 1f, 0.2f, 0.85f), magenta = new(1f, 0.1f, 1f, 1f);
        Vector4 yellow = new(1f, 1f, 0.1f, 1f), cyan = new(0.1f, 1f, 1f, 1f);
        // H1 triangle: a vertical triangle rising 24 units above the player (y down: up is -y)
        put(v, ref n, c + new Vector3(-8, 0, 0), green); put(v, ref n, c + new Vector3(8, 0, 0), green); put(v, ref n, c + new Vector3(0, -24, 0), green);
        _tri_verts = n / 7;
        _lines_start = _tri_verts;
        box(v, ref n, c, 10f, 20f, green);
        line(v, ref n, c + new Vector3(0, -2, 0), c + new Vector3(300, -2, 0), yellow);
        line(v, ref n, c + new Vector3(0, -2, 0), c + new Vector3(0, -2, 300), cyan);
        _h1_lines = n / 7 - _lines_start;
        _h2_start = n / 7;
        box(v, ref n, c, 12f, 22f, magenta);
        _h2_lines = n / 7 - _h2_start;
        _floats = n;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void upload(ID3D11DeviceContext* ctx) {
        D3D11_MAPPED_SUBRESOURCE m;
        ctx->Map((ID3D11Resource*)_vb, 0, D3D11_MAP.D3D11_MAP_WRITE_DISCARD, 0, &m);
        fixed (float* src = _verts) Buffer.MemoryCopy(src, m.pData, VB_BYTES, _floats * 4);
        ctx->Unmap((ID3D11Resource*)_vb, 0);
    }

    private struct Saved {
        public ID3D11InputLayout* Layout; public D3D_PRIMITIVE_TOPOLOGY Topo;
        public ID3D11Buffer* Vb; public uint Stride, Off;
        public ID3D11VertexShader* Vs; public ID3D11PixelShader* Ps; public ID3D11GeometryShader* Gs;
        public ID3D11Buffer* Cb;
        public ID3D11BlendState* Blend; public fixed float Factor[4]; public uint Mask;
        public ID3D11DepthStencilState* Depth; public uint Ref;
        public ID3D11RasterizerState* Raster;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void save(ID3D11DeviceContext* ctx, Saved* o) {
        ctx->IAGetInputLayout(&o->Layout);
        ctx->IAGetPrimitiveTopology(&o->Topo);
        ctx->IAGetVertexBuffers(0, 1, &o->Vb, &o->Stride, &o->Off);
        uint n = 0; ctx->VSGetShader(&o->Vs, null, &n);
        n = 0; ctx->PSGetShader(&o->Ps, null, &n);
        n = 0; ctx->GSGetShader(&o->Gs, null, &n);
        ctx->VSGetConstantBuffers(0, 1, &o->Cb);
        ctx->OMGetBlendState(&o->Blend, o->Factor, &o->Mask);
        ctx->OMGetDepthStencilState(&o->Depth, &o->Ref);
        ctx->RSGetState(&o->Raster);
    }

    [MethodImpl(MethodImplOptions.NoOptimization)] // the optimising x86 JIT hits an implementation limit here
    private static void restore(ID3D11DeviceContext* ctx, Saved* o) {
        ctx->IASetInputLayout(o->Layout);
        ctx->IASetPrimitiveTopology(o->Topo);
        ctx->IASetVertexBuffers(0, 1, &o->Vb, &o->Stride, &o->Off);
        ctx->VSSetShader(o->Vs, null, 0);
        ctx->PSSetShader(o->Ps, null, 0);
        ctx->GSSetShader(o->Gs, null, 0);
        ctx->VSSetConstantBuffers(0, 1, &o->Cb);
        ctx->OMSetBlendState(o->Blend, o->Factor, o->Mask);
        ctx->OMSetDepthStencilState(o->Depth, o->Ref);
        ctx->RSSetState(o->Raster);
        // CsWin32 wrapper calls only: mixing them with an inlined raw calli in one method makes the x86 JIT hit an
        // implementation limit (MinOpts fallback), which crashes the game under Fahrenheit alpha12's Stage 0.
        if (o->Layout != null) o->Layout->Release(); if (o->Vb != null) o->Vb->Release(); if (o->Vs != null) o->Vs->Release();
        if (o->Ps != null) o->Ps->Release(); if (o->Gs != null) o->Gs->Release(); if (o->Cb != null) o->Cb->Release();
        if (o->Blend != null) o->Blend->Release(); if (o->Depth != null) o->Depth->Release(); if (o->Raster != null) o->Raster->Release();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void draw(ID3D11DeviceContext* ctx, Matrix4x4 vp) {
        Matrix4x4 negxy = Matrix4x4.CreateScale(-1, -1, 1);
        Matrix4x4 zfix = Matrix4x4.Identity; zfix.M33 = 0.5f; zfix.M43 = 0.5f;  // GL z (-w..w) -> D3D z (0..w)
        Matrix4x4 h1 = negxy * vp * zfix;
        Matrix4x4 h2 = vp * zfix;
        ID3D11Buffer* vb = _vb; uint stride = VERTEX, off = 0;
        ctx->IASetInputLayout(_layout);
        ctx->IASetVertexBuffers(0, 1, &vb, &stride, &off);
        ctx->VSSetShader(_vs, null, 0);
        ctx->PSSetShader(_ps, null, 0);
        ctx->GSSetShader(null, null, 0);
        ID3D11Buffer* cb = _cb;
        ctx->VSSetConstantBuffers(0, 1, &cb);
        ctx->OMSetBlendState(_blend, null, 0xFFFFFFFF);
        ctx->OMSetDepthStencilState(_depth, 0);
        ctx->RSSetState(_raster);
        ctx->UpdateSubresource((ID3D11Resource*)_cb, 0, null, &h1, 0, 0);
        ctx->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->Draw((uint)_tri_verts, 0);
        ctx->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_LINELIST);
        ctx->Draw((uint)_h1_lines, (uint)_lines_start);
        ctx->UpdateSubresource((ID3D11Resource*)_cb, 0, null, &h2, 0, 0);
        ctx->Draw((uint)_h2_lines, (uint)_h2_start);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
    private static void release(void* p) { if (p != null) ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)p)[2])(p); }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void put(Span<float> v, ref int n, Vector3 p, Vector4 c) {
        v[n++] = p.X; v[n++] = p.Y; v[n++] = p.Z; v[n++] = c.X; v[n++] = c.Y; v[n++] = c.Z; v[n++] = c.W;
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void line(Span<float> v, ref int n, Vector3 a, Vector3 b, Vector4 c) { put(v, ref n, a, c); put(v, ref n, b, c); }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void box(Span<float> v, ref int n, Vector3 feet, float half, float height, Vector4 c) {
        // feet at y = feet.Y, top at feet.Y - height (y down)
        Span<Vector3> k = stackalloc Vector3[8];
        for (int i = 0; i < 8; i++) {
            k[i] = feet + new Vector3((i & 1) != 0 ? half : -half, (i & 4) != 0 ? -height : 0, (i & 2) != 0 ? half : -half);
        }
        ReadOnlySpan<int> e = [0,1, 1,3, 3,2, 2,0, 4,5, 5,7, 7,6, 6,4, 0,4, 1,5, 2,6, 3,7];
        for (int i = 0; i < e.Length; i += 2) line(v, ref n, k[e[i]], k[e[i + 1]], c);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void log_targets(nint ri, ID3D11DeviceContext* ctx, in Packet p) {
        var sb = new System.Text.StringBuilder();
        uint count = *(uint*)(ri + RI_RTV_COUNT);
        sb.Append($"scene3d {p.Scene3D}; ri rtv count {count}, ri target {*(int*)(ri + RI_TARGET_W)}x{*(int*)(ri + RI_TARGET_H)}");
        ID3D11RenderTargetView** rtvs = stackalloc ID3D11RenderTargetView*[8];
        ID3D11DepthStencilView* dsv;
        ctx->OMGetRenderTargets(8, rtvs, &dsv);
        for (int i = 0; i < 8; i++) {
            if (rtvs[i] == null) continue;
            bool same = (nint)rtvs[i] == *(nint*)(ri + RI_RTVS + 4 * i);
            ID3D11Resource* res; rtvs[i]->GetResource(&res);
            sb.Append($"; RTV{i} {(same ? "=ri" : "!=ri")} {tex_desc(res)}");
            release(res); release(rtvs[i]);
        }
        if (dsv != null) {
            bool same = (nint)dsv == *(nint*)(ri + RI_DSV);
            D3D11_DEPTH_STENCIL_VIEW_DESC dd; dsv->GetDesc(&dd);
            ID3D11Resource* res; dsv->GetResource(&res);
            sb.Append($"; DSV {(same ? "=ri" : "!=ri")} view {dd.Format} dim {dd.ViewDimension} flags {dd.Flags} tex {tex_desc(res)}");
            release(res); release(dsv);
        } else sb.Append("; DSV none");
        uint nvp = 1; D3D11_VIEWPORT vp; ctx->RSGetViewports(&nvp, &vp);
        sb.Append($"; viewport {vp.TopLeftX},{vp.TopLeftY} {vp.Width}x{vp.Height} z {vp.MinDepth}..{vp.MaxDepth}");
        string s = sb.ToString();
        if (s != _last_targets) {
            _last_targets = s;
            log($"targets (frame {p.Frame}): {s}");
            log($"  vp row0 {p.Vp.M11:F4} {p.Vp.M12:F4} {p.Vp.M13:F4} {p.Vp.M14:F4} row2 {p.Vp.M31:F4} {p.Vp.M32:F4} {p.Vp.M33:F4} {p.Vp.M34:F4} row3 {p.Vp.M41:F2} {p.Vp.M42:F2} {p.Vp.M43:F2} {p.Vp.M44:F2}; player {p.Player}");
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static string tex_desc(ID3D11Resource* res) {
        if (res == null) return "null";
        ID3D11Texture2D* t;
        Guid iid = ID3D11Texture2D.IID_Guid;
        if (((delegate* unmanaged[Stdcall]<ID3D11Resource*, Guid*, void**, int>)(*(void***)res)[0])(res, &iid, (void**)&t) < 0) return "not-2d";
        D3D11_TEXTURE2D_DESC d; t->GetDesc(&d);
        release(t);
        return $"{d.Width}x{d.Height} {d.Format} x{d.SampleDesc.Count} q{d.SampleDesc.Quality} bind {d.BindFlags}";
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void create_objects() {
        ID3D11VertexShader* o_vs; ID3D11PixelShader* o_ps; ID3D11InputLayout* o_layout; ID3D11Buffer* o_vb; ID3D11Buffer* o_cb;
        ID3D11BlendState* o_blend; ID3D11DepthStencilState* o_depth; ID3D11RasterizerState* o_raster;
        fixed (byte* vs = SpikeShaders.VS) _dev->CreateVertexShader(vs, (nuint)SpikeShaders.VS.Length, null, &o_vs);
        fixed (byte* ps = SpikeShaders.PS) _dev->CreatePixelShader(ps, (nuint)SpikeShaders.PS.Length, null, &o_ps);
        byte* pos = stackalloc byte[] { (byte)'P', (byte)'O', (byte)'S', (byte)'I', (byte)'T', (byte)'I', (byte)'O', (byte)'N', 0 };
        byte* col = stackalloc byte[] { (byte)'C', (byte)'O', (byte)'L', (byte)'O', (byte)'R', 0 };
        D3D11_INPUT_ELEMENT_DESC* el = stackalloc D3D11_INPUT_ELEMENT_DESC[2];
        el[0] = new() { SemanticName = new PCSTR(pos), Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 0, InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA };
        el[1] = new() { SemanticName = new PCSTR(col), Format = DXGI_FORMAT.DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 12, InputSlotClass = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_VERTEX_DATA };
        fixed (byte* vs = SpikeShaders.VS) _dev->CreateInputLayout(el, 2, vs, (nuint)SpikeShaders.VS.Length, &o_layout);

        D3D11_BUFFER_DESC vbd = new() { ByteWidth = VB_BYTES, Usage = D3D11_USAGE.D3D11_USAGE_DYNAMIC };
        vbd.BindFlags = D3D11_BIND_FLAG.D3D11_BIND_VERTEX_BUFFER; vbd.CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_WRITE;
        _dev->CreateBuffer(&vbd, null, &o_vb);
        D3D11_BUFFER_DESC cbd = new() { ByteWidth = 64, Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT };
        cbd.BindFlags = D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER;
        _dev->CreateBuffer(&cbd, null, &o_cb);

        D3D11_BLEND_DESC bd = new() { IndependentBlendEnable = true };
        var rts = bd.RenderTarget.AsSpan();
        rts[0] = new() {
            BlendEnable = true, SrcBlend = D3D11_BLEND.D3D11_BLEND_SRC_ALPHA, DestBlend = D3D11_BLEND.D3D11_BLEND_INV_SRC_ALPHA,
            BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, SrcBlendAlpha = D3D11_BLEND.D3D11_BLEND_ONE, DestBlendAlpha = D3D11_BLEND.D3D11_BLEND_INV_SRC_ALPHA,
            BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, RenderTargetWriteMask = 0xF,
        };
        for (int i = 1; i < 8; i++) rts[i] = new() { RenderTargetWriteMask = 0, SrcBlend = D3D11_BLEND.D3D11_BLEND_ONE, DestBlend = D3D11_BLEND.D3D11_BLEND_ZERO, BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, SrcBlendAlpha = D3D11_BLEND.D3D11_BLEND_ONE, DestBlendAlpha = D3D11_BLEND.D3D11_BLEND_ZERO, BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD };
        _dev->CreateBlendState(&bd, &o_blend);

        D3D11_DEPTH_STENCIL_DESC dd = new() {
            DepthEnable = true, DepthWriteMask = D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ZERO,
            DepthFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_LESS_EQUAL, StencilEnable = false,
        };
        _dev->CreateDepthStencilState(&dd, &o_depth);
        D3D11_RASTERIZER_DESC rd = new() { FillMode = D3D11_FILL_MODE.D3D11_FILL_SOLID, CullMode = D3D11_CULL_MODE.D3D11_CULL_NONE, DepthClipEnable = true };
        _dev->CreateRasterizerState(&rd, &o_raster);
        _vs = o_vs; _ps = o_ps; _layout = o_layout; _vb = o_vb; _cb = o_cb; _blend = o_blend; _depth = o_depth; _raster = o_raster;
        log("objects created");
    }
}
