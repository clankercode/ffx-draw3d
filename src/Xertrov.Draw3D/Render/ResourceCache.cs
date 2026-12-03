using System.Collections.Concurrent;
using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Imaging;
using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>The worker owns D3D11 device creation calls only; the immediate context stays on the render thread.</summary>
internal sealed unsafe class ResourceCache : IResourceFactory {
    private readonly BlockingCollection<Action<Device>> _jobs = new();
    private readonly ManualResetEventSlim _attached = new();
    private readonly Action<string> _log;
    private nint _device;
    private bool _wicReady;
    private int _pending;
    public bool HasPending => Volatile.Read(ref _pending) != 0;

    public ResourceCache(Action<string> log) {
        _log = log;
        new Thread(Load) { Name = "Draw3D resource loader", IsBackground = true }.Start();
    }

    /// <summary>Called exactly once, once the backend initialises successfully. There is no Fahrenheit unload.</summary>
    public void Attach(void* device) {
        Com.AddRef(device);
        _device = (nint)device;
        _attached.Set();
    }

    private void Load() {
        try { Wic.EnterMta(); _wicReady = true; }
        catch (Exception e) { _log($"WIC unavailable: {e.Message}"); }
        try {
            _attached.Wait();
            Device device = new((void*)_device);
            foreach (Action<Device> job in _jobs.GetConsumingEnumerable()) { job(device); }
        } finally {
            if (_wicReady) { Wic.LeaveMta(); }
            Com.Release((void*)_device);
        }
    }

    private void Add(string label, ResourceHandle handle, Action<Device> work) {
        Interlocked.Increment(ref _pending);
        _jobs.Add(device => {
            try { if (!handle.Disposed) { work(device); } }
            catch (Exception e) { Fail(label, handle, e); }
            finally { Interlocked.Decrement(ref _pending); }
        });
    }

    private void Fail(string label, ResourceHandle handle, Exception error) {
        if (handle.Fail(error.Message)) { _log($"{label}: {error.Message}"); }
    }

    public IDraw3DTexture LoadTexture(string owner, string folder, string path, TextureOptions options) {
        var texture = new TextureHandle(options);
        string label = $"{owner} texture '{path}'";
        try {
            string full = ResourcePaths.Resolve(folder, path);
            Add(label, texture, device => UploadTexture(device, texture, ReadImage(full, options)));
        } catch (Exception e) { Fail(label, texture, e); }
        return texture;
    }

    public IDraw3DTexture CreateTexture(string owner, TextureData data) {
        var texture = new TextureHandle(data.Options);
        string label = $"{owner} memory texture";
        try {
            Image.ValidateSize(data.Width, data.Height);
            if (data.Rgba8.Length != data.Width * data.Height * 4) { throw new InvalidDataException("invalid RGBA8 byte count"); }
            byte[] copy = data.Rgba8.ToArray();
            Add(label, texture, device => UploadTexture(device, texture, CpuMips.Build(data.Width, data.Height, copy, data.Options)));
        } catch (Exception e) { Fail(label, texture, e); }
        return texture;
    }

    public IDraw3DMesh CreateMesh(string owner, MeshData data) {
        ArgumentNullException.ThrowIfNull(data);
        var mesh = new MeshHandle(data.Topology);
        string label = $"{owner} mesh";
        try {
            if (data.Positions.Length > PreparedMesh.MaxPositions || data.Indices.Length > PreparedMesh.MaxIndices ||
                data.Normals.Length > PreparedMesh.MaxPositions || data.Uvs.Length > PreparedMesh.MaxPositions || data.Colors.Length > PreparedMesh.MaxPositions) {
                throw new ArgumentException("mesh exceeds input size limit");
            }
            var copy = new MeshData { Positions = data.Positions.ToArray(), Indices = data.Indices.ToArray(),
                Normals = data.Normals.ToArray(), Uvs = data.Uvs.ToArray(), Colors = data.Colors.ToArray(), Topology = data.Topology };
            Add(label, mesh, device => mesh.Complete(UploadMesh(device, PreparedMesh.Build(copy))));
        } catch (Exception e) { Fail(label, mesh, e); }
        return mesh;
    }

    private Image ReadImage(string path, TextureOptions options) {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".dds" or ".png" or ".tga" or ".jpg" or ".jpeg" or ".bmp")) {
            throw new InvalidDataException("expected DDS, PNG, TGA, JPEG or BMP");
        }
        const int inputLimit = 256 * 1024 * 1024 + 1024 * 1024;
        using var input = File.OpenRead(path);
        if (input.Length > inputLimit) { throw new InvalidDataException("image file exceeds 257 MiB"); }
        int w, h;
        byte[] raw;
        if (extension is ".jpg" or ".jpeg" or ".bmp") {
            if (!_wicReady) { throw new InvalidDataException("WIC unavailable on loader thread"); }
            raw = Wic.Decode(path, out w, out h);
        } else {
            byte[] bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (extension == ".dds") { return Dds.Decode(bytes, options.NoMips); }
            raw = extension == ".png" ? Png.Decode(bytes, out w, out h) : Tga.Decode(bytes, out w, out h);
        }
        return CpuMips.Build(w, h, raw, options);
    }

    private static void UploadTexture(Device device, TextureHandle handle, Image image) {
        var desc = new D3D11_TEXTURE2D_DESC {
            Width = (uint)image.Width, Height = (uint)image.Height, MipLevels = (uint)image.Mips.Length, ArraySize = 1,
            Format = (uint)image.Format, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = D3D.USAGE_IMMUTABLE, BindFlags = D3D.BIND_SHADER_RESOURCE,
        };
        void* texture, view;
        D3D11_SUBRESOURCE_DATA* init = stackalloc D3D11_SUBRESOURCE_DATA[image.Mips.Length];
        fixed (byte* data = image.Bytes) {
            for (int i = 0; i < image.Mips.Length; i++) {
                ImageMip m = image.Mips[i];
                init[i] = new D3D11_SUBRESOURCE_DATA { pSysMem = data + m.Offset, SysMemPitch = (uint)m.RowPitch };
            }
            texture = device.CreateTexture2D(&desc, init, "immutable texture");
        }
        try { view = device.CreateShaderResourceView(texture, null, "texture view"); }
        finally { Com.Release(texture); }
        handle.Publish(new GpuTexture(view), image.Width, image.Height);
    }

    private static GpuMesh UploadMesh(Device device, PreparedMesh mesh) {
        var gpu = new GpuMesh(mesh);
        if (mesh.Topology == MeshTopology.Lines) { return gpu; }
        try {
            fixed (MeshVert* verts = mesh.Vertices) { gpu.Vertex = Buffer(device, verts, mesh.Vertices.Length * MeshVert.SIZE, D3D.BIND_VERTEX_BUFFER); }
            if (mesh.Vertices.Length < 65536) {
                ushort[] indices = new ushort[mesh.Indices.Length];
                for (int i = 0; i < indices.Length; i++) { indices[i] = (ushort)mesh.Indices[i]; }
                gpu.IndexFormat = D3D.FORMAT_R16_UINT;
                fixed (ushort* index = indices) { gpu.Index = Buffer(device, index, indices.Length * sizeof(ushort), D3D.BIND_INDEX_BUFFER); }
            } else {
                gpu.IndexFormat = D3D.FORMAT_R32_UINT;
                fixed (int* index = mesh.Indices) { gpu.Index = Buffer(device, index, mesh.Indices.Length * sizeof(int), D3D.BIND_INDEX_BUFFER); }
            }
            return gpu;
        } catch { gpu.Dispose(); throw; }
    }

    private static void* Buffer(Device device, void* data, int bytes, uint bind) {
        var desc = new D3D11_BUFFER_DESC { ByteWidth = (uint)bytes, Usage = D3D.USAGE_IMMUTABLE, BindFlags = bind };
        var init = new D3D11_SUBRESOURCE_DATA { pSysMem = data };
        return device.CreateBuffer(&desc, &init, "immutable mesh buffer");
    }

    public int TextureId(FramePacket packet, IDraw3DTexture? texture) => ResourceIds.Shared.TextureId(packet, texture);
    public int MeshId(FramePacket packet, IDraw3DMesh mesh) => ResourceIds.Shared.MeshId(packet, mesh);
    public bool MeshEdges(IDraw3DMesh mesh, ILineSink sink) => ResourceIds.Shared.MeshEdges(mesh, sink);
}

internal sealed unsafe class GpuTexture(void* view) : IDisposable {
    public void* View = view;
    public void Dispose() => Com.Clear(ref View);
}

internal sealed unsafe class GpuMesh(PreparedMesh source) : IMeshPayload {
    public PreparedMesh Geometry { get; } = source;
    public void* Vertex, Index;
    public uint IndexFormat;
    public uint Count => (uint)Geometry.Indices.Length;
    public void Dispose() { Com.Clear(ref Index); Com.Clear(ref Vertex); }
}
