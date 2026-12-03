// xertrov.draw3d: the Fahrenheit module. Design: docs/superpowers/specs/2026-12-03-draw3d-design.md (revision 3).
//
// Frame flow (design 4.2):
// - Main thread, PostUpdate: count game ticks; make sure draw3d's delegation (flag 0x4000) is registered (the game
//   clears delegations on every map init). Only the main thread ever touches the delegation registry.
// - Main thread, inside PhyreScene_render (the 0x4000 delegation, once per rendered frame, after the world is
//   recorded and after fps-unlock's interpolation): snapshot the camera, rent a packet, run every frame source into it,
//   resolve anchors, queue the render callback (0x2c command) with the packet. Nothing to draw: nothing queued.
// - Render thread, the 0x2c callback (one frame later, in stream order, with the world's colour and depth bound):
//   draw the packet through draw3d's own D3D11 interop, restore every state, free the packet.
// Every address: Game/GameAddresses.Pure.cs.

using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Game;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Maths;
using Xertrov.Draw3D.Render;
using Xertrov.Draw3D.Text;

namespace Xertrov.Draw3D;

/// <summary>The draw3d module. Its full type name is permanent: Fahrenheit keys settings and the lang folder on it,
///     and consumers find it with <c>FhModuleHandle&lt;Draw3DModule&gt;</c>.</summary>
[FhLoad(FhGameId.FFX)]
public sealed unsafe partial class Draw3DModule : FhModule, IDraw3D {
    private const uint MAGIC = 0xD3D3D3D3;

    private static Draw3DModule? _self;

    private readonly Draw3DSettings? _settings;
    private readonly string? _settings_error;
    private readonly FrameBuilder _builder = new();
    private readonly PacketPool _pool = new();
    private readonly Backend _backend = new();
    private ResourceCache? _resources;
    private readonly GameMemory _mem = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    private volatile Draw3DStatus _status = Draw3DStatus.Starting;
    private volatile string? _status_reason;
    private volatile SnapshotCamera _camera = SnapshotCamera.None;
    private long _frame;                 // rendered frames (delegation calls)
    private readonly CameraCuts _cuts = new();   // R9: IDraw3DCamera.CutIndex (main thread)
    private int _ticks;                  // game updates since the last build (PostUpdate, main thread)
    private double _last_frame_s;
    private float _output_aspect;   // main thread: G_OUTPUT_ASPECT read with the last camera
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _loader_log = new();   // resource loader -> PostUpdate
    private long _registered, _queue_failures, _faults, _render_faults, _rendered, _built, _queued, _empty, _no_camera;
    private int _last_items, _last_vertices;
    private double _last_stats_s;
    private bool _collecting;   // main thread: costs are collected for the stats line (demo or readout on)
    private readonly CostWindow _build_costs = new();   // build µs per kind since the last stats line
    private bool _stress_on;                             // dev.stress is on (set at load, like the scene itself)
    private volatile bool _render_broken;
    private uint* _magic_block;
    private bool _enabled = true;
    private IDraw3DContext? _demo;

    public Draw3DModule() {
        _self = this;
        try { _settings = new Draw3DSettings(); }
        catch (Exception e) { _settings_error = e.Message; }
    }

    // ---- IDraw3D ----
    public int ApiMajor => ApiVersion.Major;
    public int ApiMinor => ApiVersion.Minor;
    public Draw3DStatus Status => _status;
    public string? StatusReason => _status_reason;
    /// <summary>The last rendered frame's camera; <c>IsValid</c> false once no 3D frame has run for
    ///     <see cref="SnapshotCamera.STALE_SECONDS"/> (sphere grid, full-screen menus, movies, loads), the other fields
    ///     kept (<see cref="SnapshotCamera.ForReader"/>).</summary>
    public IDraw3DCamera Camera => _camera.ForReader(System.Diagnostics.Stopwatch.GetTimestamp());

    public IDraw3DContext CreateContext(string owner, string modFolder) => _builder.CreateContext(owner, modFolder);

    public bool TryResolve(Anchor anchor, out Vector3 position) {
        if (anchor.Kind == AnchorKind.Position) { position = anchor.Offset; return Shapes.Finite(position); }
        bool ok = AnchorResolver.Resolve(_mem, Tables(), anchor with { Offset = Vector3.Zero }, out Vector3 p);
        position = ok ? p + anchor.Offset : default;
        return ok;
    }

    public Vector2 MeasureText(string text, float sizePx) => LabelLayout.MeasureText(BitmapFont.Default, text, sizePx);
    public Vector2 MeasureLabel(string text, LabelStyle style) => LabelLayout.MeasureLabel(BitmapFont.Default, text, style);

    // ---- lifecycle ----
    public override bool init(FhModContext mod_context, FileStream global_state_file) {
        _enabled = _settings?.enabled.get() ?? true;
        init_afterpost();
        init_late();
        _builder.Log = msg => _logger.Warning(msg);
        // the loader thread never writes the log itself (FhLogger has no lock): its lines wait for the next PostUpdate
        _builder.Resources = _resources = new ResourceCache(msg => _loader_log.Enqueue(msg));
        _resources.SetEnabled(_enabled);
        _builder.Limits = new RecorderLimits(Math.Clamp(_settings?.max_vertices.get() ?? RecorderLimits.Default.MaxVertices, 4096, 4_194_304));
        var jit_clock = System.Diagnostics.Stopwatch.StartNew();
        int jitted = PreJit.All(typeof(Draw3DModule).Assembly);
        long jit_ms = jit_clock.ElapsedMilliseconds;
        _magic_block = (uint*)NativeMemory.AllocZeroed(8);
        _magic_block[0] = MAGIC;
        FhApi.Events.Common.GameLoop.PostUpdate.subscribe(_ => on_post_update());
        if (_settings?.dev_demo.get() == true) {
            _demo = CreateContext("draw3d demo", mod_context.Paths.ModDir.FullName);
            _demo.AddFrameSource(DemoScene.Draw, int.MaxValue);
            DemoResources.Add(_demo);
            _logger.Info("dev.demo: demo scene on");
        }
        if (_settings?.dev_stress.get() == true) {
            _demo ??= CreateContext("draw3d demo", mod_context.Paths.ModDir.FullName);
            _demo.AddFrameSource(StressScene.Draw, int.MaxValue - 1);
            _stress_on = true;
            _logger.Info($"dev.stress: {StressScene.LINES} lines and {StressScene.SHAPES} shapes every frame");
        }
        if (!_enabled) {
            _status = Draw3DStatus.Disabled;
            _status_reason = "disabled in the settings";
        }
        _logger.Info($"xertrov.draw3d {mod_context.Manifest.Version}: api {ApiVersion.Major}.{ApiVersion.Minor}, pre-JIT {jitted} methods in {jit_ms} ms"
                     + (_settings_error != null ? $"; settings unavailable: {_settings_error}" : "") + (_enabled ? "" : "; disabled"));
        return true;
    }

    // ---- main thread: game updates ----
    private void on_post_update() {
        while (_loader_log.TryDequeue(out string? line)) { _logger.Warning(line); }
        if (_backend.TargetsNote is string targets) { _backend.TargetsNote = null; _logger.Info(targets); }
        check_afterpost();
        check_late();
        // review r1 N4: the latch sees every game tick (menus and loads too), so it resets between battles whether or
        // not anything looks up an anchor; Tables() only reads it
        _in_battle = _battle_actors.Update((sbyte)_mem.Byte(Base.Address + GameAddresses.G_BTL_STATUS));
        _ticks++;
        apply_enabled(_settings?.enabled.get() ?? true);
        _hud_on = _settings?.debug_hud.get() == true;
        _backend.ReadoutOn = _hud_on;
        _backend.StateCheck = _settings?.dev_state_check.get() == true;
        if (_backend.ReadoutNote is string note) { _backend.ReadoutNote = null; _logger.Warning(note); }
        if (_backend.StateNote is string stateNote) { _backend.StateNote = null; _logger.Warning(stateNote); }
        log_stats();
        try {   // registered while off too: the delegation keeps Camera current and builds nothing
            if (!Delegations.Present(GameAddresses.G_DELEGATION_HELPER, GameAddresses.G_DELEGATION_MUTEX, DelegationFn)) {
                Delegations.Register(GameAddresses.REGISTER_DELEGATION, _magic_block, 8, GameAddresses.FLAG_WORLD, DelegationFn);
                _registered++;
                if (_registered <= 3 || _registered % 100 == 0) { _logger.Info($"delegation registered (#{_registered})"); }
            }
        } catch (Exception e) {
            if (_faults++ < 3) { _logger.Error($"registration: {e.Message}"); }
        }
    }

    /// <summary>Follows the <c>enabled</c> setting live (the F7 settings take effect without a restart). Off: nothing
    ///     is built or queued and frame sources are not called, but <see cref="Camera"/> keeps updating (a consumer may
    ///     draw its own fallback); the status is <see cref="Draw3DStatus.Disabled"/>. Main thread.</summary>
    private void apply_enabled(bool on) {
        if (on == _enabled) { return; }
        _enabled = on;
        _resources?.SetEnabled(on);
        if (_render_broken) { return; }   // Unavailable stays: the backend is gone for the session
        _status = on ? (_backend.Ready ? Draw3DStatus.Ready : Draw3DStatus.Starting) : Draw3DStatus.Disabled;
        _status_reason = on ? null : "disabled in the settings";
        _logger.Info(on ? "enabled in the settings" : "disabled in the settings");
    }

    private static nint DelegationFn => (nint)(delegate* unmanaged[Cdecl]<uint*, void>)&on_delegation;
    private static nint RenderFn => (nint)(delegate* unmanaged[Cdecl]<nint*, void>)&on_render;

    // ---- main thread: once per rendered frame, inside PhyreScene_render (delegation mutex held) ----
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_delegation(uint* data) {
        Draw3DModule? self = _self;
        if (self == null || data == null || *data != MAGIC) { return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        self._frame_build_us = 0;
        bool faulted = false;
        try { self.frame(); }
        catch (Exception e) { faulted = true; self.delegation_fault(e); }
        // design criterion 4: the whole callback (inclusive: the time the game's delegation mutex is held) and the
        // callback less the frame build (exclusive: camera, anchors, queueing, packet bookkeeping), while a stats line is
        // written. A callback a fault escaped is counted apart, not timed (its time is the fault's handling).
        if (self._collecting) {
            self._build_costs.Callback(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds, self._frame_build_us, faulted);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void delegation_fault(Exception e) {
        if (_faults++ < 3) { _logger.Error($"frame: {e}"); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void frame() {
        long f = ++_frame;
        _pool.ReclaimStale(f);
        afterpost_frame();
        late_frame();
        nint scene = _mem.Pointer(GameAddresses.G_PHYRE_SCENE + Base.Address);
        if (scene == 0) { return; }
        nint renderer = _mem.Pointer(scene + GameAddresses.SCENE_RENDERER);
        nint camera = _mem.Pointer(scene + GameAddresses.SCENE_CAMERA);
        if (renderer == 0 || camera == 0) { return; }
        SnapshotCamera cam = read_camera(camera, f);
        _camera = cam;
        if (!cam.IsValid) { _no_camera++; }
        if (!_enabled || _render_broken || (!_builder.HasWork && !NeedsResourceDevice()) || !cam.IsValid) { _ticks = 0; return; }
        build_and_queue(renderer, cam, f);
    }

    private bool NeedsResourceDevice() => !_backend.Ready && _resources?.HasPending == true;

    private SnapshotCamera read_camera(nint camera, long f) {
        nint b = Base.Address;
        Matrix4x4 vp = *(Matrix4x4*)(camera + GameAddresses.CAM_VP);
        float near = *(float*)(camera + GameAddresses.CAM_NEAR), far = *(float*)(camera + GameAddresses.CAM_FAR);
        float aspect = *(float*)(camera + GameAddresses.CAM_ASPECT), fov = *(float*)(camera + GameAddresses.CAM_FOV);
        Vector2 target = Targets.SceneTargetSize();
        SceneKind kind = Targets.Kind(_mem.Byte(b + GameAddresses.G_SCENE_3D), (sbyte)_mem.Byte(b + GameAddresses.G_BTL_STATUS));
        CameraSnapshot s = CameraSnapshot.From(vp, target, kind, f, near, far, fov, aspect);
        // the focus for the cut thresholds: how far the player is (the field's subject); unknown in battle and menus
        float focus = s.IsValid && kind != SceneKind.Battle && TryResolve(Anchor.Player(), out Vector3 player)
            ? Vector3.Distance(s.Eye, player) : 0f;
        s = s with { CutIndex = _cuts.Update(s, focus) };
        float outputAspect = *(float*)(b + GameAddresses.G_OUTPUT_ASPECT);
        _output_aspect = outputAspect;
        return new SnapshotCamera(s, Targets.OutputRect(outputAspect), System.Diagnostics.Stopwatch.GetTimestamp());
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void build_and_queue(nint renderer, SnapshotCamera cam, long f) {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = _last_frame_s > 0 ? (float)(now - _last_frame_s) : 0f;
        _last_frame_s = now;
        var info = new FrameInfo(_ticks > 0, _ticks, dt, (long)(now * 1000.0));
        _ticks = 0;
        FramePacket p = _pool.Rent();
        p.Camera = cam.Snapshot;
        p.Output = cam.OutputRect;
        p.OutputAspect = _output_aspect;
        p.Time = (float)(now % 3600.0);
        p.Update = f;
        _builder.Timing = _hud_on;
        long tb = System.Diagnostics.Stopwatch.GetTimestamp();
        try { _builder.Build(p, cam, info); }
        finally {
            // in a finally so a build that throws still leaves the callback's exclusive time without it
            _build_us = System.Diagnostics.Stopwatch.GetElapsedTime(tb).TotalMicroseconds;
            _frame_build_us = _build_us;
        }
        if (_collecting) { _build_costs.Add(_stress_on ? CostWindow.StressKind(info.TimeMs) : CostWindow.BUILD, _build_us); }
        _built++;
        _last_items = p.ItemCount;
        _last_vertices = p.TotalVertices;
        if (_hud_on) { hud_snapshot(p, now); probe_player(p, cam); }
        if (p.ItemCount == 0 && !NeedsResourceDevice()) { _pool.Unused(p); _empty++; return; }
        resolve_anchors(p);
        queue(renderer, p, f);
    }

    private void resolve_anchors(FramePacket p) {
        if (p.AnchorCount == 0) { return; }
        AnchorResolver.Resolve(_mem, Tables(), p.Anchors.AsSpan(0, p.AnchorCount), p.AnchorPositions);
    }

    private BattleActorsLatch _battle_actors;
    private volatile bool _in_battle;   // main thread: battle anchors resolve (the latch, updated every tick)

    /// <summary>Where the game keeps actors now (main thread).</summary>
    private ActorTables Tables() {
        nint b = Base.Address;
        sbyte btl = (sbyte)_mem.Byte(b + GameAddresses.G_BTL_STATUS);
        return new ActorTables(
            PlayerActor: _mem.Pointer(b + GameAddresses.G_PLAYER_ACTOR),
            FieldActors: _mem.Pointer(b + GameAddresses.G_ACTORS),
            FieldActorCount: ActorCount(b),
            BattleChrs: _mem.Pointer(b + GameAddresses.G_BTL_CHR_TOP),
            InBattle: _in_battle && btl != 0);
    }

    private static int ActorCount(nint b) {
        int n = *(int*)(b + GameAddresses.G_ACTOR_COUNT);
        return n is > 0 and <= GameAddresses.ACTOR_COUNT_MAX ? n : 0;
    }

    /// <summary>Queues the render callback with the packet's serial as its token (core review r1 finding 2: the pool
    ///     finds the packet by serial, so a late callback never draws or frees a packet that was rented again). The
    ///     packet is marked Queued first: the render thread may run the callback before queueCallback returns.</summary>
    private void queue(nint renderer, FramePacket p, long f) {
        afterpost_plan(p);
        late_plan(p);
        _pool.Queued(p, f);
        var queue_callback = (delegate* unmanaged[Thiscall]<nint, nint, nint, int>)(Base.Address + GameAddresses.QUEUE_CALLBACK);
        int rc = queue_callback(renderer, RenderFn, PacketPool.Token(p.Serial));
        if (rc != 0) {
            _pool.Unqueue(p);
            _queue_failures++;
            return;
        }
        _queued++;
        afterpost_candidate(p);
        late_candidate(p);
    }

    /// <summary>A stats line every 10 s while the demo or the debug readout is on (main thread). Costs are collected only
    ///     then (<see cref="_collecting"/>); when collection starts again (F7), the window starts afresh, so its first line
    ///     covers its own 10 s and not what was collected before it stopped.</summary>
    private void log_stats() {
        bool on = _demo != null || _settings?.debug_hud.get() == true;
        double now = _clock.Elapsed.TotalSeconds;
        if (on && !_collecting) { _build_costs.Reset(); _last_stats_s = now; }
        _collecting = on;
        if (!on) { return; }
        if (now - _last_stats_s < 10) { return; }
        _last_stats_s = now;
        _logger.Info($"stats: frames {_frame}, built {_built}, queued {_queued}, rendered {_rendered}, empty {_empty}, no camera {_no_camera}, "
                     + $"queue failures {_queue_failures}, faults {_faults}/{_render_faults}, last items {_last_items}, vertices {_last_vertices}, "
                     + $"packets {_pool.Count} (reclaimed {_pool.Reclaimed}, strays {_pool.Strays}), late {_late_queued}/{_late_drawn}/{_late_missed}, after post {_afterpost_queued}/{_afterpost_drawn}/{_afterpost_missed}{(_afterpost_off != null ? $" (off: {_afterpost_off})" : "")}, "
                     + $"registered {_registered}, status {_status}{gpu_stats()}{_build_costs.Summary()}"
                     + (_backend.StateCheck ? $", state checks {_backend.StateChecks} ({_backend.StateDiffs} differ)" : ""));
    }

    // ---- render thread: the 0x2c callback ----
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void on_render(nint* arg) {
        Draw3DModule? self = _self;
        if (self == null || arg == null || arg[1] == 0) { return; }
        FramePacket? p = self._pool.TakeForRender(PacketPool.Serial(arg[1]));
        if (p == null) { return; }   // a late callback for a reclaimed packet: counted as a stray, draws nothing
        bool held = false;
        try { held = self.render(arg[0], p); }
        catch (Exception e) { self.render_fault(e); }
        finally { if (!held) { self._pool.Rendered(p); } }
    }

    /// <summary>Draws the World layer; true when the packet is now held for a later pass of this frame: the AfterPost
    ///     callback (which hands it on to the Overlay layer if it has Overlay items too) or the Overlay layer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool render(nint ri, FramePacket p) {
        if (_render_broken) { return false; }
        if (!_backend.Ready) { first_render(ri); }
        if (_hud_on) { probe_pixels(p); }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        Render.Backend.Later later = _backend.Draw(p);
        _render_us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
        _rendered++;
        if (later.Late) { return _pool.HoldForLate(p); }
        if (later.AfterPost) { return _pool.HoldForAfterPost(p); }
        return later.Overlay && hold_overlay(p);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void first_render(nint ri) {
        void* device = *(void**)(ri + GameAddresses.RI_DEVICE);
        void* context = *(void**)(ri + GameAddresses.RI_CONTEXT);
        if (device == null || context == null) { throw new InvalidOperationException("no D3D11 device in g_RenderInterface"); }
        _backend.Init(device, context);
        _resources?.Attach(device);
        _status = Draw3DStatus.Ready;
        _logger.Info(_backend.FirstLog ?? "backend ready");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void render_fault(Exception e) {
        _render_broken = true;
        _render_faults++;
        _status = Draw3DStatus.Unavailable;
        _status_reason = $"render error: {e.GetType().Name}: {e.Message}";
        _resources?.Shutdown(_status_reason);
        _logger.Error($"render: disabled for this session after {e}");
    }

    // ---- settings ----
    private sealed class Draw3DSettings : FhSettingProvider<Draw3DModule> {
        public readonly FhSettingToggle enabled = new("enabled", true);
        public readonly FhSettingNumber<int> max_vertices = new("limits.max_vertices", RecorderLimits.Default.MaxVertices, 4096, 4_194_304, 4096);
        public readonly FhSettingToggle debug_hud = new("debug.hud", false);
        public readonly FhSettingToggle dev_demo = new("dev.demo", false);
        public readonly FhSettingToggle dev_stress = new("dev.stress", false);
        public readonly FhSettingToggle dev_state_check = new("dev.state_check", false);

        protected override IEnumerable<FhSetting> get() => [enabled, max_vertices, debug_hud, dev_demo, dev_stress, dev_state_check];
    }
}
