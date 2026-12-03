using System.Numerics;
using System.Runtime.CompilerServices;
using Hexa.NET.ImGui;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Maths;
using Xertrov.Draw3D.Render;

namespace Xertrov.Draw3D;

// The debug readout's GPU times and depth probe (plan task 18; M3 HUD, "debug HUD with depth readback"). Both run only
// while debug.hud is on. The probe reads the depth the game drew (before draw3d draws) at three pixels: the screen
// centre, the player's feet and the mouse, and shows the depth and the game-space point it is. The player's own
// projected depth sits next to the buffer's: when the buffer's is smaller, something of the game's is in front, which
// is what decides whether a depth-tested drawing at the player shows (task 20's question, answered on screen).
public sealed unsafe partial class Draw3DModule {
    private Vector2 _mouse_window = new(float.NaN);   // render thread: ImGui's mouse in window pixels (last Present)

    /// <summary>Main thread, after the build: the player's feet on screen for the probe.</summary>
    private void probe_player(FramePacket p, SnapshotCamera cam) {
        p.ProbePlayer = new Vector3(float.NaN);
        if (!cam.IsValid || !TryResolve(Anchor.Player(), out Vector3 feet)) { return; }
        if (cam.WorldToScreen(feet, out Vector2 px, out float depth)) { p.ProbePlayer = new Vector3(px, depth); }
    }

    /// <summary>Render thread, before the World pass: the probe pixels in scene-target pixels.</summary>
    private void probe_pixels(FramePacket p) {
        Vector2 target = p.Camera.TargetSize;
        _backend.ProbePixels[0] = target * 0.5f;
        _backend.ProbePixels[1] = new Vector2(p.ProbePlayer.X, p.ProbePlayer.Y);
        ScreenRect o = p.Output;
        Vector2 m = _mouse_window;
        _backend.ProbePixels[2] = o.Width >= 1 && o.Height >= 1 && float.IsFinite(m.X)
            ? new Vector2((m.X - o.X) / o.Width * target.X, (m.Y - o.Y) / o.Height * target.Y)
            : new Vector2(float.NaN);
        _probe_player_depth = p.ProbePlayer.Z;
    }

    private float _probe_player_depth = float.NaN;   // render thread

    /// <summary>Render thread, in render_imgui: the readout's GPU and depth lines.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void render_readout() {
        _mouse_window = ImGui.GetIO().MousePos;
        GpuTimingRing t = _backend.Timing;
        if (_backend.TimingOff is string off) {
            ImGui.TextUnformatted($"gpu: off ({off})");
        } else if (t.Read == 0) {
            ImGui.TextUnformatted($"gpu: waiting for the first results (dropped {t.Dropped}, disjoint {t.Disjoint}, failed {t.Failed})");
        } else {
            ImGui.TextUnformatted($"gpu: world {Us(t.Microseconds(GpuPass.World))} + late {Us(t.Microseconds(GpuPass.Late))} + after post "
                                  + $"{Us(t.Microseconds(GpuPass.AfterPost))} + overlay {Us(t.Microseconds(GpuPass.Overlay))} us"
                                  + (t.Dropped + t.Disjoint + t.Failed > 0 ? $"  (dropped {t.Dropped}, disjoint {t.Disjoint}, failed {t.Failed})" : ""));
        }
        if (_backend.ProbeOff is string probeOff) { ImGui.TextUnformatted($"depth probe: off ({probeOff})"); return; }
        ImGui.TextUnformatted($"depth centre: {Sample(_backend.Probe[0], "none yet")}");
        ImGui.TextUnformatted($"depth player: {Sample(_backend.Probe[1], "not on screen")}"
                              + (float.IsFinite(_probe_player_depth) ? $"  (feet at {_probe_player_depth:0.00000})" : ""));
        ImGui.TextUnformatted($"depth mouse:  {Sample(_backend.Probe[2], "not over the picture")}");
    }

    // "-": the pass did not run in the last frame read (or its timestamps were reversed); one decimal, so a pass
    // under 0.5 µs is not shown as 0
    private static string Us(double us) => double.IsNaN(us) ? "-" : us.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Sample(DepthSample s, string none) {
        if (!s.Valid) { return none; }
        if (!s.HasWorld) { return $"{s.Depth:0.00000} (far: nothing drawn)"; }
        return $"{s.Depth:0.00000} at {s.World.X:0.0}, {s.World.Y:0.0}, {s.World.Z:0.0}";
    }

    /// <summary>The stats line's GPU part (main thread; the numbers are a render-thread snapshot, fine for a log).</summary>
    private string gpu_stats() {
        if (!_hud_on) { return ""; }
        GpuTimingRing t = _backend.Timing;
        if (t.Read == 0) { return _backend.TimingOff is string off ? $", gpu off ({off})" : $", gpu no results yet (dropped {t.Dropped}, disjoint {t.Disjoint}, failed {t.Failed})"; }
        return $", gpu us world {Us(t.Microseconds(GpuPass.World))} late {Us(t.Microseconds(GpuPass.Late))} after post "
               + $"{Us(t.Microseconds(GpuPass.AfterPost))} overlay {Us(t.Microseconds(GpuPass.Overlay))} (read {t.Read}, dropped {t.Dropped}, disjoint {t.Disjoint}, failed {t.Failed}, reversed {t.Reversed})";
    }
}
