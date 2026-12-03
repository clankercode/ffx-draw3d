// The half of the sample that uses draw3d's types. Every method here runs only after start() found draw3d, and
// start() is never inlined into init (SampleModule.cs), so the sample loads and runs without xertrov.draw3d.dll.

using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Sample;

public sealed partial class SampleModule {
    private IDraw3D? _d3;
    private IDraw3DContext? _ctx;
    private IDraw3DSourceHandle? _source;
    private IDraw3DScene? _scene;
    private bool _told_disabled;

    /// <summary>Finds draw3d, creates the sample's context and registers its drawing. False when the loaded draw3d is
    ///     too old (its API major differs).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool start(string modFolder) {
        IDraw3D? d3 = find_draw3d();
        if (d3 == null) {
            _logger.Info("draw3d is loaded but does not offer API 1.x (its module did not load?): the sample shows only its readout");
            return false;
        }
        _d3 = d3;
        // docs:context begin
        // One context per mod: it names your mod in draw3d's log and debug readout, resolves relative texture paths
        // against your folder, and frees everything you made when disposed.
        _ctx = d3.CreateContext("xertrov.draw3d-sample", modFolder);
        _source = _ctx.AddFrameSource(draw_frame);     // called once per rendered frame on the game's main thread
        // docs:context end
        if (_settings?.marker.get() == true) { build_scene(_ctx); }
        return true;
    }

    // docs:find begin
    /// <summary>The module by its type, then its API major: draw3d 1.x or null. Only start() calls this, so it never
    ///     runs without xertrov.draw3d.dll.</summary>
    private IDraw3D? find_draw3d() =>
        new FhModuleHandle<Xertrov.Draw3D.Draw3DModule>(this).try_get_module(out var module)
        && module.ApiMajor == ApiVersion.Major ? module : null;
    // docs:find end

    private void draw_frame(IDraw3DFrame f) {
        if (_settings?.marker.get() == true) { draw_player(f); }
        if (_settings?.enemies.get() == true && f.Camera.Kind == SceneKind.Battle) { draw_enemies(f); }
    }

    private static void draw_player(IDraw3DFrame f) {
        // docs:marker begin
        // A marker on the player: a ground ring, a pillar and a floating diamond, gently pulsing. Anchor.Player()
        // follows the player character every frame; with no player (a menu, a movie) it draws nothing.
        f.Marker(Anchor.Player(), new MarkerStyle { Color = Color4.Cyan });
        // docs:marker end

        // docs:label begin
        // A label 30 game units above the feet (y points down in game space: GameSpace.Up is (0, -1, 0)). Text and labels
        // draw after the world, hidden behind walls unless their style says otherwise.
        f.Label(Anchor.Player(GameSpace.Up * 30), "you", new LabelStyle { Text = new TextStyle { Color = Color4.White } });
        // docs:label end

        // docs:tag begin
        // A name tag: a plate shading from top to bottom, a border, a team stripe on its left edge and a second line.
        // Sizes are draw3d pixels (a 1080-line target), so the tag looks the same at any resolution.
        f.Label(Anchor.Player(GameSpace.Up * 30), "player 2", new LabelStyle {
            Text = new TextStyle { Color = Color4.White, SizePx = 16 }, LiftPx = 64,
            PlateTop = Color4.Rgba(0.10f, 0.22f, 0.36f, 0.85f), PlateBottom = Color4.Rgba(0.03f, 0.07f, 0.14f, 0.85f),
            Border = Color4.Rgba(0.55f, 0.80f, 1f, 0.9f), Stripe = Color4.Orange, StripePx = 4,
            SecondLine = "Lv 18", NoLeader = true,
        });
        // docs:tag end

        // docs:lines begin
        // Lines, a dashed path that marches along, and an arrow, all in one anchor scope: positions inside it are
        // offsets from the player's position this frame.
        f.PushAnchor(Anchor.Player());
        f.Line(new Vector3(0, -1, 0), new Vector3(20, -1, 0), DrawStyle.Of(Color4.Red, 2));
        ReadOnlySpan<Vector3> path = [new(0, -1, 0), new(10, -1, 25), new(-10, -1, 50), new(0, -1, 75)];
        f.Path(path, new DashStyle { On = 4, Off = 2, Offset = f.TimeMs * 0.01f }, DrawStyle.Of(Color4.Yellow, 3));
        f.Arrow(new Vector3(0, -1, 75), new Vector3(0, -1, 90), 5, DrawStyle.Of(Color4.Yellow, 3));
        f.PopAnchor();
        // docs:lines end
    }

    private static void draw_enemies(IDraw3DFrame f) {
        // docs:xray begin
        // In battle: a beacon and a ring on every enemy slot (absent slots draw nothing). XRay keeps them visible
        // through walls and other models, at XRayAlpha where hidden.
        for (int slot = 0; slot < 8; slot++) {
            Anchor enemy = Anchor.Enemy(slot, Vector3.Zero);
            f.Beacon(enemy, 40, new DrawStyle { Color = Color4.Red, Depth = DepthMode.XRay, XRayAlpha = 0.5f });
            f.Ring(enemy, 10, new DrawStyle { Color = Color4.Red, Thickness = 3, Depth = DepthMode.XRay });
        }
        // docs:xray end
    }

    private void build_scene(IDraw3DContext ctx) {
        // docs:scene begin
        // Retained geometry: recorded once, drawn every frame until disposed. Anchored draws in it follow their anchor;
        // Transform, Tint and Visible change it without recording again.
        _scene = ctx.CreateScene();
        IDraw3DObject ring = _scene.Add(f => {
            f.Ring(Anchor.Player(), 18, new DrawStyle { Color = Color4.Cyan.WithAlpha(0.5f), Thickness = 1.5f, Size = SizeMode.World });
        });
        ring.Tint = Color4.White;
        // docs:scene end
    }

    /// <summary>The readout line: draw3d's status, and where the player's feet are on screen, in window pixels.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string readout_line() {
        if (_d3 == null) { return "draw3d absent"; }
        if (_source is { Disabled: true } && !_told_disabled) {
            // docs:disabled begin
            // A frame source that throws is disabled (the frame it was recording is dropped); the handle says why.
            _logger.Error($"draw3d sample: our frame source stopped: {_source.DisabledReason}");
            // docs:disabled end
            _told_disabled = true;
        }
        // docs:camera begin
        // The camera of the last rendered frame. WorldToScreen gives pixels of the 3D target; OutputRect maps them to
        // window pixels (ImGui's), letterboxing and Widerscreen included.
        IDraw3DCamera cam = _d3.Camera;
        if (!cam.IsValid) { return $"draw3d {_d3.Status}: no camera"; }
        if (!_d3.TryResolve(Anchor.Player(), out Vector3 feet)) { return $"draw3d {_d3.Status}, {cam.Kind}: no player"; }
        if (cam.WorldToScreen(feet, out Vector2 px, out float depth)) {
            ScreenRect r = cam.OutputRect;
            Vector2 window = r.Position + px * r.Size / cam.TargetSize;
            return $"draw3d {_d3.Status}, {cam.Kind}: player at {window.X:0},{window.Y:0} (depth {depth:0.000})";
        }
        return $"draw3d {_d3.Status}, {cam.Kind}: player off screen";
        // docs:camera end
    }

    /// <summary>How big the tag is in window pixels: for placing ImGui next to it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string measure_line() {
        if (_d3 == null) { return ""; }
        // docs:measure begin
        // MeasureLabel and MeasureText give draw3d pixels (a 1080-line target); scale them to the window with the
        // output rectangle's height.
        Vector2 tag = _d3.MeasureLabel("player 2", new LabelStyle { Text = new TextStyle { SizePx = 16 }, SecondLine = "Lv 18", Stripe = Color4.Orange, StripePx = 4 });
        float toWindow = _d3.Camera.OutputRect.Size.Y / 1080f;
        // docs:measure end
        return $"tag {tag.X * toWindow:0}x{tag.Y * toWindow:0} px, cuts {_d3.Camera.CutIndex}";
    }

}
