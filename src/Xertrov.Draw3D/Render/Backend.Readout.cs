using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The debug readout's GPU side (plan task 18; M3 HUD): timestamp queries around each draw3d pass, and the
///     depth probe (a copy of the scene depth the game drew, read back a few frames later). Both run only while the
///     readout is on (<see cref="ReadoutOn"/>, set by the module), never wait for the GPU (results are read with
///     DONOTFLUSH / DO_NOT_WAIT and skipped while not ready), and create their objects on first use. A failure to
///     create them turns the part off for the session (logged once through <see cref="ReadoutNote"/>); drawing is never
///     affected. Render thread only.</summary>
internal sealed unsafe partial class Backend {
    /// <summary>The module's debug.hud setting (main thread writes, render thread reads).</summary>
    public volatile bool ReadoutOn;
    /// <summary>A line for the log (render thread sets it, the module logs and clears it).</summary>
    public volatile string? ReadoutNote;

    // ---- GPU timing ----
    private readonly GpuTimingRing _timing = new();
    private readonly void*[] _qDisjoint = new void*[GpuTimingRing.SLOTS];
    private readonly void*[] _qBegin = new void*[GpuTimingRing.SLOTS * GpuTimingRing.PASSES];
    private readonly void*[] _qEnd = new void*[GpuTimingRing.SLOTS * GpuTimingRing.PASSES];
    private bool _timingBroken, _frameOpen;

    public GpuTimingRing Timing => _timing;
    /// <summary>A frame's timestamps are being recorded (its last pass has not run yet).</summary>
    private bool TimingOpen => _frameOpen;
    /// <summary>Why GPU times are off, when they are.</summary>
    public string? TimingOff => _timingBroken ? "timestamp queries unavailable" : null;

    private bool TimingReady() {
        if (_timingBroken || !ReadoutOn) { return false; }
        if (_qDisjoint[0] != null) { return true; }
        for (int i = 0; i < GpuTimingRing.SLOTS; i++) {
            _qDisjoint[i] = _device.CreateQuery(D3D.QUERY_TIMESTAMP_DISJOINT);
            if (_qDisjoint[i] == null) { return TimingFailed(); }
        }
        for (int i = 0; i < _qBegin.Length; i++) {
            _qBegin[i] = _device.CreateQuery(D3D.QUERY_TIMESTAMP);
            _qEnd[i] = _device.CreateQuery(D3D.QUERY_TIMESTAMP);
            if (_qBegin[i] == null || _qEnd[i] == null) { return TimingFailed(); }
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TimingFailed() {
        _timingBroken = true;
        ReleaseTiming();
        ReadoutNote = "debug readout: GPU timestamp queries unavailable; GPU times off for this session";
        return false;
    }

    /// <summary>The World callback starts a frame: read finished slots, then open the next one.</summary>
    private void TimingFrame() {
        if (_frameOpen) { CloseFrame(); }   // the last frame's later passes never came: end it as it is
        if (!TimingReady()) { return; }
        ReadTimings();
        _timing.BeginFrame();
        _ctx.Begin(_qDisjoint[_timing.Current]);
        _frameOpen = true;
    }

    private void TimingBegin(GpuPass pass) {
        if (_frameOpen) { _ctx.End(_qBegin[_timing.Current * GpuTimingRing.PASSES + (int)pass]); }
    }

    private void TimingEnd(GpuPass pass) {
        if (!_frameOpen) { return; }
        _ctx.End(_qEnd[_timing.Current * GpuTimingRing.PASSES + (int)pass]);
        _timing.Used(pass);
    }

    /// <summary>The frame's last pass is done (Overlay, or the last of World/Late/AfterPost when no Overlay follows).</summary>
    public void TimingClose() {
        if (_frameOpen) { CloseFrame(); }
    }

    private void CloseFrame() {
        _ctx.End(_qDisjoint[_timing.Current]);
        _timing.EndFrame();
        _frameOpen = false;
    }

    private void ReadTimings() {
        try { ReadTimingSlots(); }
        finally { _timing.Publish(); }   // the stats line (main thread) reads one coherent copy
    }

    private void ReadTimingSlots() {
        Span<int> slots = stackalloc int[GpuTimingRing.SLOTS];
        Span<ulong> ticks = stackalloc ulong[GpuTimingRing.PASSES];
        int n = _timing.Pending(slots);
        for (int k = 0; k < n; k++) {
            int s = slots[k];
            D3D11_QUERY_DATA_TIMESTAMP_DISJOINT dj;
            int hr = _ctx.GetData(_qDisjoint[s], &dj, (uint)sizeof(D3D11_QUERY_DATA_TIMESTAMP_DISJOINT), D3D.ASYNC_GETDATA_DONOTFLUSH);
            if (hr < 0) { TimingReadFailed(s, hr); continue; }
            if (hr != D3D.S_OK) { return; }   // not there yet; the later slots are newer still
            hr = D3D.S_OK;
            for (int p = 0; p < GpuTimingRing.PASSES && hr == D3D.S_OK; p++) {
                ticks[p] = 0;
                if (!_timing.UsedIn(s, (GpuPass)p)) { continue; }
                ulong t0 = 0, t1 = 0;
                int i = s * GpuTimingRing.PASSES + p;
                hr = _ctx.GetData(_qBegin[i], &t0, 8, D3D.ASYNC_GETDATA_DONOTFLUSH);
                if (hr == D3D.S_OK) { hr = _ctx.GetData(_qEnd[i], &t1, 8, D3D.ASYNC_GETDATA_DONOTFLUSH); }
                if (hr == D3D.S_OK) { ticks[p] = t1 >= t0 ? t1 - t0 : GpuTimingRing.REVERSED; }
            }
            if (hr < 0) { TimingReadFailed(s, hr); continue; }
            if (hr != D3D.S_OK) { return; }
            _timing.Complete(s, ticks, dj.Frequency, dj.Disjoint != 0);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TimingReadFailed(int slot, int hr) {
        if (_timing.Failed == 0) { ReadoutNote = $"debug readout: reading a GPU timestamp failed (HRESULT 0x{hr:X8}); that frame is skipped"; }
        _timing.Fail(slot);
    }

    private void ReleaseTiming() {
        for (int i = 0; i < _qDisjoint.Length; i++) { Com.Release(_qDisjoint[i]); _qDisjoint[i] = null; }
        for (int i = 0; i < _qBegin.Length; i++) {
            Com.Release(_qBegin[i]); _qBegin[i] = null;
            Com.Release(_qEnd[i]); _qEnd[i] = null;
        }
        _frameOpen = false;
    }

    // ---- depth probe ----
    private const int PROBE_SLOTS = 3;   // copies in flight; read back about 2 frames later
    private const double PROBE_PERIOD_S = 0.25;
    private readonly void*[] _probeTex = new void*[PROBE_SLOTS];
    private readonly bool[] _probeBusy = new bool[PROBE_SLOTS];
    private readonly Matrix4x4[] _probeVp = new Matrix4x4[PROBE_SLOTS];
    private readonly Vector2[] _probeTarget = new Vector2[PROBE_SLOTS];
    private readonly Vector2[][] _probePx = [new Vector2[3], new Vector2[3], new Vector2[3]];
    private uint _probeW, _probeH, _probeFormat;
    private int _probeNext;
    private bool _probeBroken;
    private long _probeLast;

    /// <summary>The probe's last samples: 0 the screen centre, 1 the player's feet, 2 the mouse (render thread writes the
    ///     array's entries, the HUD reads them on the same thread). <see cref="DepthSample.Valid"/> false = none yet.</summary>
    public readonly DepthSample[] Probe = new DepthSample[3];
    /// <summary>Why the probe is off, when it is (MSAA, a depth format it cannot read, or a failure).</summary>
    public string? ProbeOff { get; private set; }
    /// <summary>The probe pixels for the next copy (render thread: the module sets them before Draw; NaN = skip).</summary>
    public readonly Vector2[] ProbePixels = [new(float.NaN), new(float.NaN), new(float.NaN)];

    /// <summary>The World callback, before draw3d draws anything: maybe copy the scene depth (the game's alone), and read
    ///     back any earlier copy that is ready.</summary>
    private void ProbeFrame(in Matrix4x4 vp, Vector2 target) {
        if (!ReadoutOn || _probeBroken) { return; }
        ReadProbes();
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_probeLast != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_probeLast, now).TotalSeconds < PROBE_PERIOD_S) { return; }
        int slot = _probeNext;
        if (_probeBusy[slot]) { return; }   // still waiting for that copy: try again next frame
        void* rtv = null, dsv = null;
        _ctx.OMGetRenderTargets(1, &rtv, &dsv);
        Com.Release(rtv);
        try {
            if (dsv == null) { return; }
            void* res = Com.ViewResource(dsv);
            if (res == null) { return; }
            try {
                if (!ProbeTextures(dsv)) { return; }
                _ctx.CopyResource(_probeTex[slot], res);
            } finally { Com.Release(res); }
        } finally { Com.Release(dsv); }
        _probeBusy[slot] = true;
        _probeVp[slot] = vp;
        _probeTarget[slot] = target;
        for (int i = 0; i < 3; i++) { _probePx[slot][i] = ProbePixels[i]; }
        _probeNext = (slot + 1) % PROBE_SLOTS;
        _probeLast = now;
    }

    /// <summary>Makes (or remakes after a resize) the staging copies to match the bound depth; false when the probe
    ///     cannot read it (multisampled, not D24S8), with the reason in <see cref="ProbeOff"/>.</summary>
    private bool ProbeTextures(void* dsv) {
        if (!Com.ViewTextureDesc(dsv, out D3D11_TEXTURE2D_DESC d)) { return false; }
        if (d.SampleDesc.Count != 1) { ProbeOff = "the scene depth is multisampled (MSAA on)"; return false; }
        if (d.Format != D3D.FORMAT_R24G8_TYPELESS && d.Format != D3D.FORMAT_D24_UNORM_S8_UINT) {
            ProbeOff = $"depth format {d.Format} not read";
            return false;
        }
        ProbeOff = null;
        if (_probeTex[0] != null && d.Width == _probeW && d.Height == _probeH && d.Format == _probeFormat) { return true; }
        ReleaseProbe();
        var desc = new D3D11_TEXTURE2D_DESC {
            Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1, Format = d.Format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Usage = D3D.USAGE_STAGING, CPUAccessFlags = D3D.CPU_ACCESS_READ,
        };
        try {
            for (int i = 0; i < PROBE_SLOTS; i++) { _probeTex[i] = _device.CreateTexture2D(&desc, null, "depth probe copy"); }
        } catch (D3DException e) {
            ReleaseProbe();
            _probeBroken = true;
            ProbeOff = e.Message;
            ReadoutNote = $"debug readout: depth probe off for this session ({e.Message})";
            return false;
        }
        _probeW = d.Width;
        _probeH = d.Height;
        _probeFormat = d.Format;
        return true;
    }

    private void ReadProbes() {
        for (int k = 1; k <= PROBE_SLOTS; k++) {
            int s = (_probeNext + k) % PROBE_SLOTS;   // oldest first
            if (!_probeBusy[s] || _probeTex[s] == null) { continue; }
            D3D11_MAPPED_SUBRESOURCE m;
            int hr = _ctx.Map(_probeTex[s], 0, D3D.MAP_READ, D3D.MAP_FLAG_DO_NOT_WAIT, &m);
            if (hr == D3D.DXGI_ERROR_WAS_STILL_DRAWING) { return; }
            _probeBusy[s] = false;
            if (hr < 0) { continue; }
            try {
                for (int i = 0; i < 3; i++) {
                    Vector2 px = _probePx[s][i];
                    // the probe pixels are scene-target pixels; the copy has the depth texture's size (the same here)
                    if (!DepthProbe.Texel(px, _probeW, _probeH, out uint x, out uint y)) { Probe[i] = default; continue; }
                    uint texel = *(uint*)((byte*)m.pData + y * m.RowPitch + x * 4);
                    Probe[i] = DepthProbe.Sample(_probeVp[s], _probeTarget[s], px, texel);
                }
            } finally {
                _ctx.Unmap(_probeTex[s], 0);
            }
        }
    }

    private void ReleaseProbe() {
        for (int i = 0; i < PROBE_SLOTS; i++) {
            Com.Release(_probeTex[i]);
            _probeTex[i] = null;
            _probeBusy[i] = false;
        }
        _probeW = _probeH = 0;
    }

    private void ReleaseReadout() {
        ReleaseTiming();
        ReleaseProbe();
    }
}
