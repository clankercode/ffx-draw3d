using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Frame;

/// <summary>The <c>dev.stress</c> scene: the design's cost case (section 1, criterion 4), 10 000 lines and 1 000 shapes
///     around the player every frame, for the debug readout's timings. Lines are a field of short segments in a
///     200 x 200 unit square; shapes alternate wire boxes, wire spheres and filled discs on a grid. Every 5 seconds the
///     lines switch between 10 000 separate <c>Line</c> calls (the worst case) and one <c>Lines(span)</c> call (the way
///     the docs recommend), and an overlay caption says which is running.</summary>
internal static class StressScene {
    public const int LINES = 10_000, SHAPES = 1_000, PHASE_MS = 5_000;

    [ThreadStatic] private static LineVertex[]? t_lines;
    private static readonly Vector2[] _directions = Directions();

    private static Vector2[] Directions() {
        var directions = new Vector2[LINES];
        for (int i = 0; i < directions.Length; i++) {
            float a = i * 0.37f;
            directions[i] = new Vector2(MathF.Cos(a), MathF.Sin(a)) * 1.5f;
        }
        return directions;
    }

    /// <summary>Whether the lines are drawn with one bulk call at <paramref name="timeMs"/>.</summary>
    public static bool Bulk(long timeMs) => (timeMs / PHASE_MS) % 2 == 1;

    public static void Draw(IDraw3DFrame f) {
        bool bulk = Bulk(f.TimeMs);
        f.PushAnchor(Anchor.Player());
        var line = DrawStyle.Of(Color4.Cyan.WithAlpha(0.6f), 1);
        float t = f.TimeMs * 0.001f;
        // Rotate the field by one shared angle instead of benchmarking 20 000 trig calls per frame.
        (float sin, float cos) = MathF.SinCos(t);
        LineVertex[] buf = bulk ? (t_lines ??= new LineVertex[LINES * 2]) : [];
        for (int i = 0; i < LINES; i++) {
            float x = (i % 100) * 2f - 100f, z = (i / 100) * 2f - 100f;
            Vector2 d = _directions[i];
            var from = new Vector3(x, -1, z);
            var to = new Vector3(x + (cos * d.X - sin * d.Y), -1, z + (sin * d.X + cos * d.Y));
            if (bulk) {
                buf[2 * i] = new LineVertex { Position = from };
                buf[2 * i + 1] = new LineVertex { Position = to };
            } else {
                f.Line(from, to, line);
            }
        }
        if (bulk) { f.Lines(buf, line); }
        var wire = DrawStyle.Of(Color4.Orange, 1.5f);
        var fill = new DrawStyle { Color = Color4.Magenta.WithAlpha(0.3f) };
        for (int i = 0; i < SHAPES; i++) {
            var c = new Vector3((i % 32) * 7f - 112f, -3, (i / 32) * 7f - 112f);
            switch (i % 3) {
                case 0: f.WireBox(c - Vector3.One, c + Vector3.One, wire); break;
                case 1: f.WireSphere(c, 1.5f, wire); break;
                default: f.Disc(c, 1.5f, GameSpace.Up, fill); break;
            }
        }
        f.Text(Vector3.Zero, bulk ? "stress: 10 000 lines in one Lines(span) call" : "stress: 10 000 separate Line calls",
               new TextStyle { Color = Color4.Yellow, Layer = Layer.Overlay, OffsetPx = new Vector2(0, 100), Align = TextAlign.Centre });
        f.PopAnchor();
    }
}
