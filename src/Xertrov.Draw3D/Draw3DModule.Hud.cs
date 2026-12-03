using System.Numerics;
using Hexa.NET.ImGui;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;

namespace Xertrov.Draw3D;

// The debug readout (setting debug.hud, design 6 "Settings"): a small ImGui window with draw3d's status, the frame's
// items, vertices and draw calls, dropped and rejected draws, the packet pool, GPU times per pass and the depth probe
// (Draw3DModule.Readout.cs), and one line per frame source and retained scene (owner, order, items, vertices, build
// time). The main thread snapshots the numbers at most four times a second into an immutable record; render_imgui
// (render thread) only reads the latest one.
public sealed unsafe partial class Draw3DModule {
    private volatile bool _hud_on;
    private double _render_us, _overlay_us, _build_us;   // the last frame's costs (render thread / main thread)
    private double _frame_build_us;   // main thread: this delegation's build (0 when it built nothing)
    private double _hud_last_s;
    private volatile HudSnapshot? _hud;

    private sealed record HudSnapshot(Draw3DStatus Status, string? Reason, SceneKind Kind, long Frame, long Cuts, int Items,
                                      int Vertices, int Dropped, int Rejected, int Anchors, int Packets, long Reclaimed,
                                      long Strays, long Faults, long OverlayDrawn, long OverlayDropped, SourceStats[] Sources);

    /// <summary>Main thread, after a build: a new snapshot at most every 0.25 s.</summary>
    private void hud_snapshot(FramePacket p, double now) {
        if (now - _hud_last_s < 0.25) { return; }
        _hud_last_s = now;
        _hud = new HudSnapshot(_status, _status_reason, p.Camera.Kind, _frame, p.Camera.CutIndex, p.ItemCount, p.TotalVertices,
                               p.Dropped, p.Rejected, p.AnchorCount, _pool.Count, _pool.Reclaimed, _pool.Strays,
                               _faults + _render_faults, _overlay_drawn, _overlay_dropped, [.. _builder.Stats]);
    }

    /// <summary>Render thread, inside render_imgui.</summary>
    private void render_hud() {
        HudSnapshot? h = _hud;
        if (!_hud_on || h == null) { return; }
        ImGui.SetNextWindowPos(new Vector2(12, 120), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.8f);
        // NoInputs: a window the mouse is over or that holds focus makes ImGui want the mouse or keyboard, and Fahrenheit
        // then skips the game's whole PInput_Update (alpha12 runtime/imgui.cs h_pinput): with the readout over the
        // pointer, no key reached the game (Esc never opened the pause menu, live 2026-12-04). The readout only shows text.
        const ImGuiWindowFlags FLAGS = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing
                                     | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (!ImGui.Begin("draw3d", FLAGS)) { ImGui.End(); return; }
        ImGui.TextUnformatted($"{h.Status}{(h.Reason != null ? $": {h.Reason}" : "")}  {h.Kind}  frame {h.Frame}  cuts {h.Cuts}");
        double age = Maths.SnapshotCamera.Age(_camera.Stamp, System.Diagnostics.Stopwatch.GetTimestamp());
        if (age >= Maths.SnapshotCamera.STALE_SECONDS) {
            ImGui.TextUnformatted(double.IsInfinity(age) ? "no 3D frame yet"
                                                          : $"no 3D frame for {age:0.0} s (menu, movie or load): the numbers are the last frame's");
        }
        ImGui.TextUnformatted($"items {h.Items}  vertices {h.Vertices}  draws {_backend.LastDraws}  anchors {h.Anchors}");
        ImGui.TextUnformatted($"dropped {h.Dropped}  rejected {h.Rejected}  faults {h.Faults}");
        ImGui.TextUnformatted($"packets {h.Packets} (reclaimed {h.Reclaimed}, strays {h.Strays})  overlay {h.OverlayDrawn} drawn, {h.OverlayDropped} superseded");
        ImGui.TextUnformatted(_backend.AfterPostHooked
            ? $"after post: {_afterpost_queued} queued, {_afterpost_drawn} drawn, {_afterpost_missed} missed"
            : $"after post: drawn with the world ({_afterpost_off ?? "hook not installed"})");
        ImGui.TextUnformatted(_late_hooked
            ? $"world late: {_late_queued} queued, {_late_drawn} drawn, {_late_missed} missed"
            : "world late: off (all World items before the game's water)");
        ImGui.TextUnformatted($"cpu: build {_build_us:0} us (main), draw {_render_us:0} + late {_late_us:0} + after post {_afterpost_us:0} + overlay {_overlay_us:0} us (render thread)");
        render_readout();
        ImGui.Separator();
        foreach (SourceStats s in h.Sources) {
            ImGui.TextUnformatted($"{s.Owner} {s.Kind} @{s.Order}: {(s.Disabled ? "disabled" : $"{s.Items} items, {s.Vertices} vertices, {s.Microseconds:0} us")}");
        }
        ImGui.End();
    }
}
