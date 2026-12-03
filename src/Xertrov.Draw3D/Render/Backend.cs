using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Interop;
using Xertrov.Draw3D.Maths;
using Xertrov.Draw3D.Text;

namespace Xertrov.Draw3D.Render;

/// <summary>Draws a <see cref="FramePacket"/> on the render thread inside the game's 3D pass (design 7). Called only
///     from the 0x2c render callback, so every D3D11 context call happens on the thread that owns the immediate
///     context. Any exception disables the backend for the session (the caller logs it once).</summary>
internal sealed unsafe partial class Backend : IDisposable {
    private Device _device;
    private Context _ctx;
    private Pipelines? _pipes;
    private DynamicRing? _lines, _quads, _tris;
    private ConstantBuffer? _frameCb, _anchorCb, _itemCb;
    private void* _quadIndices;
    private void* _fontTexture, _fontSrv;
    private readonly int[] _order = new int[1024];
    private int[] _orderBuf = new int[1024];
    private float[] _distBuf = new float[1024];

    /// <summary>A line for the log once, on the first callback (device, feature level, targets).</summary>
    public string? FirstLog { get; private set; }
    public bool Ready => _pipes != null;
    /// <summary>Draw calls of the last frame (debug readout).</summary>
    public int LastDraws { get; private set; }

    /// <summary>Creates everything once from the game's device (render thread, first callback).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Init(void* device, void* context) {
        _device = new Device(device);
        _ctx = new Context(context);
        _pipes = Pipelines.Create(_device);
        _lines = new DynamicRing(D3D.BIND_VERTEX_BUFFER, "line ring");
        _quads = new DynamicRing(D3D.BIND_VERTEX_BUFFER, "quad ring");
        _tris = new DynamicRing(D3D.BIND_VERTEX_BUFFER, "triangle ring");
        _frameCb = new ConstantBuffer(_device, FrameConstants.SIZE, "frame constants");
        _anchorCb = new ConstantBuffer(_device, AnchorConstants.SIZE, "anchor constants");
        _itemCb = new ConstantBuffer(_device, ItemConstants.SIZE, "item constants");
        _quadIndices = QuadIndices.Create(_device);
        CreateFont();
        FirstLog = $"backend ready: feature level 0x{_device.FeatureLevel:X}";
    }

    private void CreateFont() {
        BitmapFont f = BitmapFont.Default;
        fixed (byte* pixels = f.Atlas) {
            var desc = new D3D11_TEXTURE2D_DESC {
                Width = (uint)f.AtlasWidth, Height = (uint)f.AtlasHeight, MipLevels = 1, ArraySize = 1, Format = D3D.FORMAT_R8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Usage = D3D.USAGE_IMMUTABLE, BindFlags = D3D.BIND_SHADER_RESOURCE,
            };
            var init = new D3D11_SUBRESOURCE_DATA { pSysMem = pixels, SysMemPitch = (uint)f.AtlasWidth };
            _fontTexture = _device.CreateTexture2D(&desc, &init, "font atlas");
        }
        _fontSrv = _device.CreateShaderResourceView(_fontTexture, null, "font view");
    }

    /// <summary>The <c>renderBright</c> hook is installed and AfterPost has not given up (main thread only: it decides
    ///     whether a packet's AfterPost callback is queued; the render thread follows
    ///     <see cref="FramePacket.AfterPostQueued"/>).</summary>
    public bool AfterPostHooked;

    /// <summary>What the World callback left for later passes of this frame.</summary>
    public readonly record struct Later(bool Late, bool AfterPost, bool Overlay);

    /// <summary>Draws the packet's World-layer items, and its AfterPost items after them when no AfterPost callback was
    ///     queued for the packet (<see cref="FramePacket.AfterPostQueued"/>: no hook, a miss, or the session gave up).
    ///     With a World late callback queued (<see cref="FramePacket.LateQueued"/>), only the depth-writing World items
    ///     draw here and the rest wait for <see cref="DrawLate"/>, after the game's water pass. Saves and restores every
    ///     state it touches. Returns which later passes have items (Late, AfterPost, Overlay); their vertices stay in
    ///     the rings until then (only this callback writes the rings).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public Later Draw(FramePacket p) {
        if (p.ItemCount == 0 || !p.Camera.IsValid) { return default; }
        SavedState saved, expect = default;
        SavedTargets targets = default;
        StateGuard.Save(_ctx, &saved);
        bool check = StateCheck;
        if (check) { CheckBegin(&saved, &expect, &targets); }
        try {
            Viewport(out Vector2 size);
            Game.Targets.ReportTarget(size);
            NoteTargets();
            if (size.X < 1 || size.Y < 1) { return default; }
            ProbeFrame(p.Camera.D3dVp, size);   // the game's depth, before draw3d draws into it (debug readout only)
            TimingFrame();
            TimingBegin(GpuPass.World);
            Upload(p, out int lineBase, out int quadBase, out int triBase);
            SetFrame(p, size);
            LastDraws = 0;
            bool late = p.LateQueued && KeepLate(lineBase, quadBase, triBase);
            DrawLayer(p, Layer.World, lineBase, quadBase, triBase, part: late ? WorldPart.Early : WorldPart.All);
            bool after = p.AfterPostQueued && KeepAfterPost(p, lineBase, quadBase, triBase);
            if (!p.AfterPostQueued && !late) { DrawLayer(p, Layer.AfterPost, lineBase, quadBase, triBase); }
            TimingEnd(GpuPass.World);
            var later = new Later(late, after, KeepOverlay(p, lineBase, quadBase, triBase));
            if (!later.Late && !later.AfterPost && !later.Overlay) { TimingClose(); }
            return later;
        } finally {
            StateGuard.Restore(_ctx, &saved);
            if (check) { CheckEnd(GpuPass.World, &expect, &targets); }
        }
    }

    private uint _seenSamples;

    /// <summary>A line for the log (render thread sets it, the module logs and clears it): the World pass's bound
    ///     colour and depth sample counts, the first time and whenever they change (MSAA in the game's settings).</summary>
    public volatile string? TargetsNote;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void NoteTargets() {
        void** rtv = stackalloc void*[1];
        void* dsv = null;
        rtv[0] = null;
        _ctx.OMGetRenderTargets(1, rtv, &dsv);
        uint c = rtv[0] != null && Com.ViewTextureDesc(rtv[0], out D3D11_TEXTURE2D_DESC cd) ? cd.SampleDesc.Count : 0;
        uint d = dsv != null && Com.ViewTextureDesc(dsv, out D3D11_TEXTURE2D_DESC dd) ? dd.SampleDesc.Count : 0;
        Com.Release(rtv[0]);
        Com.Release(dsv);
        uint key = c << 8 | d;
        if (key == _seenSamples) { return; }
        _seenSamples = key;
        TargetsNote = $"world pass targets: colour {c} sample(s), depth {d} sample(s)";
    }

    private void Viewport(out Vector2 size) {
        uint n = 1;
        D3D11_VIEWPORT vp;
        _ctx.RSGetViewports(&n, &vp);
        size = n > 0 ? new Vector2(vp.Width, vp.Height) : Vector2.Zero;
    }

    /// <summary>Copies the three vertex streams into the rings; the bases are vertex offsets.</summary>
    private void Upload(FramePacket p, out int lineBase, out int quadBase, out int triBase) {
        lineBase = quadBase = triBase = -1;
        fixed (LineVert* l = p.Lines) {
            int off = _lines!.Write(_device, _ctx, l, p.LineCount * LineVert.SIZE, LineVert.SIZE);
            if (off >= 0) { lineBase = off / LineVert.SIZE; }
        }
        fixed (QuadVert* q = p.Quads) {
            int off = _quads!.Write(_device, _ctx, q, p.QuadCount * QuadVert.SIZE, QuadVert.SIZE);
            if (off >= 0) { quadBase = off / QuadVert.SIZE; }
        }
        fixed (MeshVert* t = p.Tris) {
            int off = _tris!.Write(_device, _ctx, t, p.TriCount * MeshVert.SIZE, MeshVert.SIZE);
            if (off >= 0) { triBase = off / MeshVert.SIZE; }
        }
    }

    private void SetFrame(FramePacket p, Vector2 size) {
        CameraSnapshot cam = p.Camera;
        FrameConstants f = new() {
            VP = cam.D3dVp, Viewport = size, InvViewport = new Vector2(1f / size.X, 1f / size.Y), Time = p.Time,
            BiasB = LineExpansion.ProjectionZOffset(cam.D3dVp, cam.Eye, cam.Forward),
            PixelScale = size.Y / 1080f, FocalY = CameraMath.FocalY(cam.D3dVp, cam.Eye, cam.Forward), Eye = cam.Eye,
        };
        _frameCb!.Write(_ctx, &f, FrameConstants.SIZE);
        fixed (Vector4* a = p.AnchorPositions) {
            _anchorCb!.Write(_ctx, a, Math.Min(p.AnchorPositions.Length, AnchorConstants.COUNT) * 16);
        }
        void** cbs = stackalloc void*[3] { _frameCb.Buffer, _anchorCb.Buffer, _itemCb!.Buffer };
        _ctx.VSSetConstantBuffers(0, 3, cbs);
        _ctx.PSSetConstantBuffers(0, 3, cbs);
        void* sampler = _pipes!.SamplerLinear;
        _ctx.PSSetSamplers(0, 1, &sampler);
        _ctx.IASetPrimitiveTopology(D3D.TOPOLOGY_TRIANGLELIST);
        _ctx.GSSetShader(null, null, 0);
        _ctx.HSSetShader(null, null, 0);
        _ctx.DSSetShader(null, null, 0);
    }

    private void DrawLayer(FramePacket p, Layer layer, int lineBase, int quadBase, int triBase, bool depthless = false,
                           WorldPart part = WorldPart.All) {
        _depthless = depthless;
        if (_orderBuf.Length < p.ItemCount) {
            _orderBuf = new int[p.ItemCount * 2];
            _distBuf = new float[p.ItemCount * 2];
        }
        Vector3* anchors = stackalloc Vector3[Math.Max(p.AnchorCount, 1)];
        for (int i = 0; i < p.AnchorCount; i++) {
            Vector4 a = p.AnchorPositions[i];
            anchors[i] = a.W > 0.5f ? new Vector3(a.X, a.Y, a.Z) : new Vector3(float.NaN);
        }
        int n = Batching.Order(p, layer, p.Camera.Eye, new ReadOnlySpan<Vector3>(anchors, p.AnchorCount), _orderBuf, _distBuf, part);
        StreamKind bound = (StreamKind)255;
        _set = default;
        for (int k = 0; k < n; k++) {
            ref DrawItem item = ref p.Items[_orderBuf[k]];
            int vbase = item.Key.Stream switch { StreamKind.Lines => lineBase, StreamKind.Quads => quadBase, StreamKind.Triangles => triBase, _ => -1 };
            if (item.Key.Stream == StreamKind.Mesh) {
                if (bound != StreamKind.Mesh) { BindMeshShaders(); bound = StreamKind.Mesh; }
                DrawItemNow(p, ref item, 0);
                continue;
            }
            if (vbase < 0) { continue; }   // the stream did not fit the ring
            if (item.Key.Stream != bound) { BindStream(item.Key.Stream); bound = item.Key.Stream; }
            DrawItemNow(p, ref item, vbase);
        }
    }

    /// <summary>What the last item of this pass set (pixel shader, blend, depth, raster, item constants), so an item
    ///     with the same state skips those calls: a scene of alternating shapes repeats two or three states.</summary>
    private struct BoundState {
        public void* Ps, Blend, Depth, Raster;
        public ItemConstants Constants;
        public bool HasConstants;
    }

    private BoundState _set;
    private bool _depthless;   // this pass has no depth buffer bound: every item draws with depth Always

    private void BindStream(StreamKind s) {
        Pipelines pp = _pipes!;
        uint stride, offset = 0;
        void* vb;
        switch (s) {
            case StreamKind.Lines:
                _ctx.IASetInputLayout(pp.LayoutLine); _ctx.VSSetShader(pp.VsLine, null, 0);
                vb = _lines!.Buffer; stride = LineVert.SIZE; break;
            case StreamKind.Quads:
                _ctx.IASetInputLayout(pp.LayoutQuad); _ctx.VSSetShader(pp.VsQuad, null, 0);
                vb = _quads!.Buffer; stride = QuadVert.SIZE; break;
            default:
                _ctx.IASetInputLayout(pp.LayoutMesh); _ctx.VSSetShader(pp.VsMesh, null, 0);
                vb = _tris!.Buffer; stride = MeshVert.SIZE; break;
        }
        _ctx.IASetVertexBuffers(0, 1, &vb, &stride, &offset);
        _ctx.IASetIndexBuffer(_quadIndices, D3D.FORMAT_R16_UINT, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BindMeshShaders() {
        _ctx.IASetInputLayout(_pipes!.LayoutMesh);
        _ctx.VSSetShader(_pipes.VsMesh, null, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawItemNow(FramePacket p, ref DrawItem item, int vbase) {
        Pipelines pp = _pipes!;
        PipelineKey k = item.Key;
        GpuMesh? mesh = item.Mesh >= 0 ? ((MeshHandle)p.Meshes[item.Mesh]).Payload as GpuMesh : null;
        if (k.Stream == StreamKind.Mesh && mesh == null) { return; }
        if (!BindTexture(p, ref item, pp, out float alphaMode)) { return; }
        ItemConstants ic = new() {
            World = mesh != null ? item.Transform : Matrix4x4.Identity,
            Tint = new Vector4(item.Tint.R, item.Tint.G, item.Tint.B, item.Tint.A),
            Outline = Unpack(item.Param),
            Pulse = (item.Flags & ItemFlags.Pulse) != 0 ? 1f : 0f,
            Plane = item.Plane,
            Extra = new Vector4(k.Shader == ShaderKind.Text ? 0f : BitConverter.UInt32BitsToSingle(item.Param),
                                mesh != null ? item.Anchor : item.PixelClamp.X, mesh != null ? -1f : item.PixelClamp.Y,
                                item.Texture >= 0 ? alphaMode : item.Softness),
            Accent = Unpack(item.Accent),
            Shape = item.Shape,
        };
        if (!_set.HasConstants || !Same(ic, _set.Constants)) {
            _itemCb!.Write(_ctx, &ic, ItemConstants.SIZE);
            _set.Constants = ic;
            _set.HasConstants = true;
        }
        void* ps = pp.Pixel(k.Stream, k.Shader), blend = pp.Blend(k.Blend), depth = pp.Depth(_depthless ? DepthMode.Always : k.Depth, k.Pass), raster = pp.Raster(k.Cull);
        if (ps != _set.Ps) { _ctx.PSSetShader(ps, null, 0); _set.Ps = ps; }
        if (blend != _set.Blend) { _ctx.OMSetBlendState(blend, null, 0xFFFFFFFF); _set.Blend = blend; }
        if (depth != _set.Depth) { _ctx.OMSetDepthStencilState(depth, 0); _set.Depth = depth; }
        if (raster != _set.Raster) { _ctx.RSSetState(raster); _set.Raster = raster; }
        if (mesh != null) { DrawMesh(mesh); return; }
        if (k.Stream == StreamKind.Triangles) {
            _ctx.Draw((uint)item.Count, (uint)(vbase + item.First));
            LastDraws++;
            return;
        }
        // quads and segments: 4 vertices each, the shared 0,1,2 2,1,3 pattern, at most QUADS per draw
        int first = item.First, left = item.Count;
        while (left > 0) {
            int batch = Math.Min(left, QuadIndices.QUADS);
            _ctx.DrawIndexed((uint)(batch * 6), 0, vbase + first * 4);
            LastDraws++;
            first += batch;
            left -= batch;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool BindTexture(FramePacket p, ref DrawItem item, Pipelines pipes, out float alphaMode) {
        alphaMode = 0;
        void* view, sampler;
        if (item.Key.Shader == ShaderKind.Text) {
            view = _fontSrv;
            sampler = pipes.SamplerLinear;
        } else if (item.Texture >= 0) {
            var handle = (TextureHandle)p.Textures[item.Texture];
            if (handle.Payload is not GpuTexture texture) { return false; }
            view = texture.View;
            sampler = pipes.TextureSampler(handle.Options);
            bool blendPremul = item.Key.Blend == BlendMode.Premultiplied;
            alphaMode = handle.Options.Premultiplied ? (blendPremul ? 2 : -1) : (blendPremul ? 1 : 0);
        } else { return true; }
        _ctx.PSSetShaderResources(0, 1, &view);
        _ctx.PSSetSamplers(0, 1, &sampler);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawMesh(GpuMesh mesh) {
        uint stride = MeshVert.SIZE, offset = 0;
        void* vb = mesh.Vertex;
        _ctx.IASetVertexBuffers(0, 1, &vb, &stride, &offset);
        _ctx.IASetIndexBuffer(mesh.Index, mesh.IndexFormat, 0);
        _ctx.DrawIndexed(mesh.Count, 0, 0);
        LastDraws++;
    }

    /// <summary>Bitwise equality of two item constant blocks (NaN-safe, unlike field-wise ==).</summary>
    private static bool Same(in ItemConstants a, in ItemConstants b) =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<ItemConstants>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<ItemConstants>(in b)));

    private static Vector4 Unpack(uint rgba) =>
        new((rgba & 0xFF) / 255f, ((rgba >> 8) & 0xFF) / 255f, ((rgba >> 16) & 0xFF) / 255f, (rgba >> 24) / 255f);

    public void Dispose() {
        _pipes?.Dispose();
        _lines?.Dispose();
        _quads?.Dispose();
        _tris?.Dispose();
        _frameCb?.Dispose();
        _anchorCb?.Dispose();
        _itemCb?.Dispose();
        Com.Clear(ref _quadIndices);
        Com.Clear(ref _fontSrv);
        Com.Clear(ref _fontTexture);
        ReleaseReadout();
    }
}
