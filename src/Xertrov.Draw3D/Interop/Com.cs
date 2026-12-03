using System.Runtime.CompilerServices;

namespace Xertrov.Draw3D.Interop;

/// <summary>Raw COM calls: <c>vtbl[slot](this, ...)</c> as unmanaged stdcall function pointers (design 7). Every
///     wrapper is one call so methods that use several stay small; nothing here allocates. No fh.dll type, so the
///     same source builds for Fahrenheit alpha12 and alpha13.</summary>
internal static unsafe class Com {
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void* Fn(void* obj, int slot) => (*(void***)obj)[slot];

    public static uint AddRef(void* obj) => obj == null ? 0 : ((delegate* unmanaged[Stdcall]<void*, uint>)Fn(obj, Slots.AddRef))(obj);

    public static uint Release(void* obj) => obj == null ? 0 : ((delegate* unmanaged[Stdcall]<void*, uint>)Fn(obj, Slots.Release))(obj);

    /// <summary>Releases and clears <paramref name="obj"/>.</summary>
    public static void Clear(ref void* obj) {
        if (obj != null) { Release(obj); obj = null; }
    }

    public static int QueryInterface(void* obj, Guid* iid, void** result) =>
        ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Fn(obj, Slots.QueryInterface))(obj, iid, result);

    /// <summary>The device a device child (context, view, resource) belongs to (AddRef'd).</summary>
    public static void* GetDevice(void* child) {
        void* dev = null;
        ((delegate* unmanaged[Stdcall]<void*, void**, void>)Fn(child, Slots.GetDevice))(child, &dev);
        return dev;
    }

    /// <summary>The resource a view refers to (AddRef'd).</summary>
    public static void* ViewResource(void* view) {
        void* res = null;
        ((delegate* unmanaged[Stdcall]<void*, void**, void>)Fn(view, Slots.ViewGetResource))(view, &res);
        return res;
    }

    /// <summary>The description of the 2D texture behind a view; false when it is not a 2D texture.</summary>
    public static bool ViewTextureDesc(void* view, out D3D11_TEXTURE2D_DESC desc) {
        desc = default;
        if (view == null) { return false; }
        void* res = ViewResource(view);
        if (res == null) { return false; }
        void* tex = null;
        Guid iid = D3D.IID_ID3D11Texture2D;
        int hr = QueryInterface(res, &iid, &tex);
        Release(res);
        if (hr < 0 || tex == null) { return false; }
        D3D11_TEXTURE2D_DESC d;
        ((delegate* unmanaged[Stdcall]<void*, D3D11_TEXTURE2D_DESC*, void>)Fn(tex, Slots.Texture2DGetDesc))(tex, &d);
        Release(tex);
        desc = d;
        return true;
    }
}

/// <summary>A failed D3D11 creation call (only thrown on creation paths, never per frame).</summary>
internal sealed class D3DException(string what, int hr) : Exception($"{what} failed: HRESULT 0x{hr:X8}") {
    public int HResult2 { get; } = hr;
}
