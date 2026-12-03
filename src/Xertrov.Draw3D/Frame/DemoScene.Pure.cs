using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Frame;

/// <summary>The <c>dev.demo</c> scene: one of each primitive around the player, for live checks and screenshots
///     (design 10). Everything sits in an anchor scope on the player, so it follows the model; distances are game
///     units (Tidus is about 18 units tall, measured on screen at Luca; y is down).</summary>
internal static class DemoScene {
    private static readonly string[] ENEMY_NAMES = ["enemy 0", "enemy 1", "enemy 2", "enemy 3", "enemy 4", "enemy 5", "enemy 6", "enemy 7"];

    public static void Draw(IDraw3DFrame f) {
        Vector3 up = GameSpace.Up;
        f.PushAnchor(Anchor.Player());

        // ground: a ring under the player, a grid and a sector beside them (world-width bands, widened in the floor)
        f.Ring(Vector3.Zero, 14, DrawStyle.Of(Color4.Cyan, 3));
        f.Grid(new Vector3(-70, 0, 40), up, 10, 4, new DrawStyle { Color = Color4.Green.WithAlpha(0.8f), Thickness = 0.6f, Size = SizeMode.World });
        f.Sector(Vector3.Zero, 30, Vector3.UnitZ, MathF.PI / 3, new DrawStyle { Color = Color4.Cyan.WithAlpha(0.25f) });

        // markers: plain, and x-ray (seen through walls, dimmed where hidden)
        f.Marker(new Vector3(40, 0, 0), new MarkerStyle { Color = Color4.Yellow, Label = "Marker" });
        f.Marker(new Vector3(-40, 0, 0), new MarkerStyle { Color = Color4.Magenta, Depth = DepthMode.XRay, XRayAlpha = 0.6f, Label = "X-ray" });

        // wire and solid shapes
        f.WireBox(new Vector3(50, -20, 40), new Vector3(70, 0, 60), DrawStyle.Of(Color4.Green, 2));
        f.Sphere(new Vector3(-55, -12, 60), 10, new DrawStyle {
            Color = Color4.Orange, Lighting = Lighting.SimpleLit, Blend = BlendMode.Opaque, Depth = DepthMode.TestWrite,
        });

        // text and labels
        f.Label(up * 22, "draw3d", new LabelStyle { Text = new TextStyle { Color = Color4.White, SizePx = 20 } });
        // a friend's tag: a gradient plate with a team stripe, a border and a second line
        f.Label(new Vector3(40, 0, 0) + up * 40, "player 2", new LabelStyle {
            Text = new TextStyle { Color = Color4.White, SizePx = 16 }, LiftPx = 34,
            PlateTop = Color4.Rgba(0.10f, 0.22f, 0.36f, 0.85f), PlateBottom = Color4.Rgba(0.03f, 0.07f, 0.14f, 0.85f),
            Border = Color4.Rgba(0.55f, 0.80f, 1f, 0.9f), Stripe = Color4.Orange, StripePx = 4,
            SecondLine = "team blue  Lv 18",
        });
        f.Text(new Vector3(0, -2, -35), "behind", new TextStyle { Color = Color4.Yellow });
        // the Overlay layer: over everything (walls, the game's UI), crisp, for debug readouts
        // (below the feet: in battle that is over the command window)
        f.Text(Vector3.Zero, "overlay: over walls and UI", new TextStyle {
            Color = Color4.Rgba(0.6f, 1f, 0.6f, 1f), SizePx = 15, Layer = Layer.Overlay, Background = Color4.Rgba(0, 0, 0, 0.55f),
            OffsetPx = new Vector2(0, 70),
        });
        f.Ring(new Vector3(0, 0, 0), 20, new DrawStyle { Color = Color4.Rgba(0.6f, 1f, 0.6f, 0.9f), Thickness = 1.5f, Layer = Layer.Overlay });

        // a dashed path ahead and an arrow
        Span<Vector3> path = stackalloc Vector3[6];
        for (int i = 0; i < path.Length; i++) { path[i] = new Vector3(MathF.Sin(i * 0.9f) * 20, -1, 25 + i * 20); }
        f.Path(path, new DashStyle { On = 5, Off = 3, Offset = f.TimeMs * 0.01f }, DrawStyle.Of(Color4.White, 3));   // marching

        // beams: one between the two markers, shading yellow to magenta, and a soft column rising from the player
        f.Beam(new Vector3(40, -14, 0), new Vector3(-40, -14, 0), 2.5f, Color4.Yellow, Color4.Magenta,
               new DrawStyle { Blend = BlendMode.Additive, Softness = 0.9f, MinPixels = 2 });
        f.Beam(Vector3.Zero, up * 60, 6, Color4.Cyan.WithAlpha(0.7f), Color4.Cyan.WithAlpha(0),
               new DrawStyle { Blend = BlendMode.Additive, Softness = 1f });

        // a spiral of 120 motes rising around the yellow marker: one draw, 2..12 px on screen
        Span<BillboardInstance> motes = stackalloc BillboardInstance[120];
        float t = f.TimeMs * 0.001f;
        for (int i = 0; i < motes.Length; i++) {
            float u = (float)i / motes.Length;
            float a = u * MathF.Tau * 4 + t;
            motes[i] = new BillboardInstance {
                Position = new Vector3(40 + MathF.Cos(a) * (4 + 6 * u), -2 - 34 * u, MathF.Sin(a) * (4 + 6 * u)),
                Size = 0.7f, Color = Color4.Rgba(1f, 0.8f + 0.2f * u, 0.3f + 0.6f * u, 0.55f), Rotation = a * 3,
            };
        }
        f.Billboards(motes, new DrawStyle { Size = SizeMode.World, MinPixels = 2, MaxPixels = 12, Blend = BlendMode.Additive });

        // soft points in a ring above the player
        for (int i = 0; i < 8; i++) {
            float a = i * MathF.Tau / 8 + f.TimeMs * 0.001f;
            f.Point(new Vector3(MathF.Cos(a) * 12, -24, MathF.Sin(a) * 12),
                    new DrawStyle { Color = Color4.Cyan, Thickness = 10, Softness = 0.8f, Blend = BlendMode.Additive });
        }
        f.Arrow(new Vector3(0, -1, 0), new Vector3(0, -1, 22), 6, DrawStyle.Of(Color4.Red, 3));

        f.PopAnchor();

        // battle: a ring and a label on every enemy slot and party slots 1-2 (absent slots draw nothing)
        if (f.Camera.Kind == SceneKind.Battle) {
            for (int i = 0; i < 8; i++) {
                Anchor e = Anchor.Enemy(i, Vector3.Zero);
                f.Ring(e, 12, DrawStyle.Of(Color4.Red, 3));
                f.Label(e.Plus(up * 30), ENEMY_NAMES[i], new LabelStyle { Text = new TextStyle { Color = Color4.Red, Depth = DepthMode.XRay } });
            }
            for (int i = 1; i < 3; i++) { f.Ring(Anchor.PartyMember(i, Vector3.Zero), 10, DrawStyle.Of(Color4.Green, 3)); }
        }
    }
}
