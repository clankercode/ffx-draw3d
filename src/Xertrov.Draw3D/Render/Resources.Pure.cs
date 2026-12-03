using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;

namespace Xertrov.Draw3D.Render;

internal static class ResourcePaths {
    public static string Resolve(string folder, string path) => Path.GetFullPath(path,
        Path.GetFullPath(folder.Length == 0 ? "." : folder));
}

internal abstract class ResourceHandle : IDisposable {
    private readonly object _gate = new();
    private IDisposable? _payload;
    private int _packets;
    private volatile bool _disposed;
    private string? _error;
    public bool Disposed => _disposed;
    public bool IsReady => !_disposed && Volatile.Read(ref _payload) != null;
    public string? Error => Volatile.Read(ref _error);
    public IDisposable? Payload => Volatile.Read(ref _payload);

    protected void Publish(IDisposable resource) {
        lock (_gate) {
            if (!_disposed && _error == null) { Volatile.Write(ref _payload, resource); return; }
        }
        resource.Dispose();
    }

    public bool Fail(string error) {
        lock (_gate) {
            if (_disposed || _error != null || _payload != null) { return false; }
            Volatile.Write(ref _error, error);
            return true;
        }
    }

    public bool AcquirePacket() {
        lock (_gate) {
            if (_disposed || _payload == null) { return false; }
            _packets++;
            return true;
        }
    }

    public void ReleasePacket() {
        IDisposable? release = null;
        lock (_gate) {
            if (--_packets == 0 && _disposed) { release = _payload; _payload = null; }
        }
        release?.Dispose();
    }

    public void Dispose() {
        IDisposable? release = null;
        lock (_gate) {
            if (_disposed) { return; }
            _disposed = true;
            if (_packets == 0) { release = _payload; _payload = null; }
        }
        release?.Dispose();
    }
}

internal sealed class TextureHandle(TextureOptions options) : ResourceHandle, IDraw3DTexture {
    public TextureOptions Options { get; } = options;
    private int _width, _height;
    public int Width => Volatile.Read(ref _width);
    public int Height => Volatile.Read(ref _height);
    public void Publish(IDisposable payload, int width, int height) {
        Volatile.Write(ref _width, width);
        Volatile.Write(ref _height, height);
        Publish(payload);
    }
}

internal interface IMeshPayload : IDisposable {
    PreparedMesh Geometry { get; }
}

internal sealed class MeshHandle(MeshTopology topology) : ResourceHandle, IDraw3DMesh {
    public MeshTopology Topology { get; } = topology;
    public void Complete(IMeshPayload payload) => Publish(payload);
}

internal interface IResourceFactory : IResourceIds {
    IDraw3DTexture LoadTexture(string owner, string folder, string path, TextureOptions options);
    IDraw3DTexture CreateTexture(string owner, TextureData data);
    IDraw3DMesh CreateMesh(string owner, MeshData data);
}

internal sealed class ResourceIds : IResourceIds {
    public static readonly ResourceIds Shared = new();

    public int TextureId(FramePacket packet, IDraw3DTexture? texture) => texture is TextureHandle handle ? GetId(packet, packet.Textures, handle) : -1;
    public int MeshId(FramePacket packet, IDraw3DMesh mesh) => mesh is MeshHandle handle ? GetId(packet, packet.Meshes, handle) : -1;

    public bool MeshEdges(IDraw3DMesh mesh, ILineSink sink) {
        if (mesh is not MeshHandle handle || !handle.IsReady || handle.Payload is not IMeshPayload payload) { return false; }
        PreparedMesh m = payload.Geometry;
        for (int i = 0; i < m.Edges.Length; i += 2) { sink.Segment(m.Positions[m.Edges[i]], m.Positions[m.Edges[i + 1]]); }
        return true;
    }

    private static int GetId(FramePacket packet, List<object> list, ResourceHandle handle) {
        if (handle.Disposed) { return -1; }
        int id = list.IndexOf(handle);
        if (id >= 0) { return id; }
        if (!packet.Retained && !handle.AcquirePacket()) { return -1; }
        list.Add(handle);
        return list.Count - 1;
    }

    public static void Release(List<object> list, int from, bool retained) {
        if (!retained) {
            for (int i = from; i < list.Count; i++) { if (list[i] is ResourceHandle handle) { handle.ReleasePacket(); } }
        }
        list.RemoveRange(from, list.Count - from);
    }
}
