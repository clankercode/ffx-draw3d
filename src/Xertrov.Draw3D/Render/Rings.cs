using Xertrov.Draw3D.Interop;

namespace Xertrov.Draw3D.Render;

/// <summary>A dynamic vertex, index or constant buffer written with <c>Map(NO_OVERWRITE)</c> until full, then
///     <c>DISCARD</c> and restart (design 7, "Buffers"). Starts at 1 MB and doubles up to the cap; a write larger than
///     the cap fails (the caller splits it).</summary>
internal sealed unsafe class DynamicRing : IDisposable {
    public const int START_BYTES = 1 << 20, MAX_BYTES = 8 << 20;

    private readonly uint _bind;
    private readonly string _name;
    private void* _buffer;
    private int _size;
    private int _head;

    public DynamicRing(uint bindFlags, string name) {
        _bind = bindFlags;
        _name = name;
    }

    public void* Buffer => _buffer;
    public int Size => _size;

    /// <summary>Copies <paramref name="bytes"/> bytes in and returns their byte offset in the buffer, or -1 when
    ///     they cannot fit even at the cap. <paramref name="align"/> is the element size (offsets are multiples).</summary>
    public int Write(Device device, Context ctx, void* data, int bytes, int align) {
        if (bytes <= 0) { return 0; }
        if (bytes > MAX_BYTES) { return -1; }
        if (_buffer == null || bytes > _size) { Grow(device, Math.Max(bytes, _size * 2)); }
        int offset = (_head + align - 1) / align * align;
        uint mode = D3D.MAP_WRITE_NO_OVERWRITE;
        if (offset + bytes > _size) {
            offset = 0;
            mode = D3D.MAP_WRITE_DISCARD;
        }
        D3D11_MAPPED_SUBRESOURCE m;
        if (ctx.Map(_buffer, 0, mode, 0, &m) < 0) { return -1; }
        System.Buffer.MemoryCopy(data, (byte*)m.pData + offset, _size - offset, bytes);
        ctx.Unmap(_buffer, 0);
        _head = offset + bytes;
        return offset;
    }

    private void Grow(Device device, int need) {
        int size = Math.Max(START_BYTES, _size);
        while (size < need && size < MAX_BYTES) { size *= 2; }
        Com.Clear(ref _buffer);
        var desc = new D3D11_BUFFER_DESC {
            ByteWidth = (uint)size, Usage = D3D.USAGE_DYNAMIC, BindFlags = _bind, CPUAccessFlags = D3D.CPU_ACCESS_WRITE,
        };
        _buffer = device.CreateBuffer(&desc, null, _name);
        _size = size;
        _head = size;   // the first write discards
    }

    public void Dispose() => Com.Clear(ref _buffer);
}

/// <summary>A small dynamic constant buffer rewritten with DISCARD (constant buffers cannot be bound at an offset
///     without <c>ID3D11DeviceContext1</c>; the per-item buffer is tiny, so discarding is cheap under DXVK).</summary>
internal sealed unsafe class ConstantBuffer : IDisposable {
    private void* _buffer;
    private readonly int _size;

    public ConstantBuffer(Device device, int size, string name) {
        _size = size;
        var desc = new D3D11_BUFFER_DESC {
            ByteWidth = (uint)size, Usage = D3D.USAGE_DYNAMIC, BindFlags = D3D.BIND_CONSTANT_BUFFER, CPUAccessFlags = D3D.CPU_ACCESS_WRITE,
        };
        _buffer = device.CreateBuffer(&desc, null, name);
    }

    public void* Buffer => _buffer;

    public bool Write(Context ctx, void* data, int bytes) {
        D3D11_MAPPED_SUBRESOURCE m;
        if (ctx.Map(_buffer, 0, D3D.MAP_WRITE_DISCARD, 0, &m) < 0) { return false; }
        System.Buffer.MemoryCopy(data, m.pData, _size, Math.Min(bytes, _size));
        ctx.Unmap(_buffer, 0);
        return true;
    }

    public void Dispose() => Com.Clear(ref _buffer);
}

/// <summary>The shared quad index pattern (0,1,2, 2,1,3 per quad: corners TL, TR, BL, BR for quads; for line
///     segments the four corners a+, a-, b-, b+ — both counter-clockwise with culling off, so the order only needs to
///     cover the quad). One immutable 16-bit index buffer of <see cref="QUADS"/> quads; draws use a base vertex.</summary>
internal static unsafe class QuadIndices {
    public const int QUADS = 16384;   // 65 536 vertices: the 16-bit limit

    public static void* Create(Device device) {
        ushort[] idx = new ushort[QUADS * 6];
        for (int q = 0; q < QUADS; q++) {
            int v = q * 4, i = q * 6;
            idx[i] = (ushort)v; idx[i + 1] = (ushort)(v + 1); idx[i + 2] = (ushort)(v + 2);
            idx[i + 3] = (ushort)(v + 2); idx[i + 4] = (ushort)(v + 1); idx[i + 5] = (ushort)(v + 3);
        }
        fixed (ushort* p = idx) {
            var desc = new D3D11_BUFFER_DESC { ByteWidth = (uint)(idx.Length * 2), Usage = D3D.USAGE_IMMUTABLE, BindFlags = D3D.BIND_INDEX_BUFFER };
            var init = new D3D11_SUBRESOURCE_DATA { pSysMem = p };
            return device.CreateBuffer(&desc, &init, "quad indices");
        }
    }
}
