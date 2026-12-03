using System.Numerics;
using System.Reflection;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Maths;

namespace Xertrov.Draw3D.Game;

/// <summary>Reads the game process's memory (absolute addresses).</summary>
internal sealed unsafe class GameMemory : IGameMemory {
    public nint Pointer(nint address) => address == 0 ? 0 : *(nint*)address;
    public byte Byte(nint address) => address == 0 ? (byte)0 : *(byte*)address;
    public Vector3 Vector(nint address) => address == 0 ? new Vector3(float.NaN) : *(Vector3*)address;
    public float Float(nint address) => address == 0 ? float.NaN : *(float*)address;
}

/// <summary>The FFX.exe image base (Fahrenheit offsets are relative to it).</summary>
internal static unsafe class Base {
    public static nint Address => (nint)FhUtil.ptr_at<byte>(0);
}

/// <summary>The game's delegation registry (design 8): presence scan under the game's mutex, and registration.
///     Main thread only (registration from the render thread could deadlock against <c>queueCallback</c>).</summary>
internal static unsafe class Delegations {
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool ReleaseMutex(nint h);
    private const uint WAIT_OBJECT_0 = 0, WAIT_ABANDONED = 0x80;

    /// <summary>Whether a record with <paramref name="fn"/> exists. Waits at most 5 ms for the mutex; on a timeout it
    ///     reports present (try again next update) so a busy registry never causes a double registration.</summary>
    public static bool Present(nint helperOffset, nint mutexOffset, nint fn) {
        uint* helper = *(uint**)FhUtil.ptr_at<byte>(helperOffset);
        if (helper == null) { return true; }   // not built yet
        nint mutex = *(nint*)FhUtil.ptr_at<byte>(mutexOffset);
        uint w = WaitForSingleObject(mutex, 5);
        if (w != WAIT_OBJECT_0 && w != WAIT_ABANDONED) { return true; }
        try {
            uint count = helper[0] & 0x7FFFFFFF;
            uint** records = (uint**)helper[1];
            return records != null && DelegationScan.Contains(new ReadOnlySpan<nint>(records, (int)count), fn);
        } finally {
            ReleaseMutex(mutex);
        }
    }

    /// <summary><c>graphicRegisterDelegation</c>(data, size, flags, fn): the game copies the data block.</summary>
    public static nint Register(nint registerOffset, void* data, uint size, uint flags, nint fn) {
        var reg = (delegate* unmanaged[Cdecl]<void*, uint, uint, nint, nint>)FhUtil.ptr_at<byte>(registerOffset);
        return reg(data, size, flags, fn);
    }
}

/// <summary>Render-target facts the delegation reads on the main thread.</summary>
internal static unsafe class Targets {
    /// <summary>The 3D scene target's size: <c>g_RenderInterface</c> keeps the bound target size, but the main thread
    ///     must not read render-side state; the scene's projection uses the target aspect, so the live viewport is
    ///     taken on the render thread. Here: the last size the render thread reported.</summary>
    public static Vector2 SceneTargetSize() => _lastTarget;

    private static Vector2 _lastTarget = new(1920, 1080);

    /// <summary>Called by the render thread with the bound viewport size.</summary>
    public static void ReportTarget(Vector2 size) {
        if (size.X >= 1 && size.Y >= 1) { _lastTarget = size; }
    }

    public static SceneKind Kind(byte scene3d, sbyte btlStatus) => SceneKinds.From(scene3d, btlStatus);

    private static Vector2 _lastWindow;

    /// <summary>Called from <c>render_imgui</c> (render thread) with ImGui's display size: the game window's client
    ///     area, which the back buffer fills.</summary>
    public static void ReportWindow(Vector2 size) {
        if (size.X >= 1 && size.Y >= 1 && float.IsFinite(size.X) && float.IsFinite(size.Y)) { _lastWindow = size; }
    }

    /// <summary>The output rectangle in window pixels: the picture of <paramref name="outputAspect"/> centred in the
    ///     window (the last size ImGui reported; the 3D target's size until the first report). The window size comes
    ///     from the previous Present, so for one frame after a resize it is the old one; the Overlay layer letterboxes
    ///     again at Present (Draw3DModule.draw_overlay) and is never misplaced by it.</summary>
    public static ScreenRect OutputRect(float outputAspect) =>
        SnapshotCamera.Letterbox(_lastWindow.X >= 1 ? _lastWindow : _lastTarget, outputAspect);
}

/// <summary>Pre-compiles draw3d's methods at init (design 7): the render thread and the delegation must never JIT
///     (Fahrenheit alpha12's Stage 0 JIT trap, ff33 research note section 7). Every non-generic method of the
///     assembly's own (non-API) types is prepared; generic methods are skipped (they compile per instantiation).</summary>
internal static class PreJit {
    public static int All(Assembly asm) {
        int n = 0;
        const BindingFlags ALL = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (Type t in asm.GetTypes()) {
            if (t.ContainsGenericParameters || t.Namespace == "Xertrov.Draw3D.Api") { continue; }
            foreach (MethodInfo m in t.GetMethods(ALL)) {
                if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null) { continue; }
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); n++; } catch (Exception) { /* not preparable (e.g. a varargs stub) */ }
            }
            foreach (ConstructorInfo c in t.GetConstructors(ALL)) {
                if (c.GetMethodBody() == null) { continue; }
                try { RuntimeHelpers.PrepareMethod(c.MethodHandle); n++; } catch (Exception) { }
            }
        }
        return n;
    }
}
