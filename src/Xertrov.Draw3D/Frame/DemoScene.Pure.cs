using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Frame;

/// <summary>The <c>dev.demo</c> scene: one of each primitive around the player, for live checks and screenshots
///     (design 10). Everything is anchored to the player, so it follows the model; distances are game units (Tidus
///     is about 30 units tall).</summary>
internal static class DemoScene {
    public static void Draw(IDraw3DFrame f) {
        Anchor player = Anchor.Player();
        Vector3 up = Api.Draw3D.Up;

        // ground: a marker ring under the player, a grid, a sector
        f.Ring(player, 14, DrawStyle.Of(Color4.Cyan, 3));
        f.Marker(player.Plus(new Vector3(40, 0, 0)), new MarkerStyle { Color = Color4.Yellow, Label = "Marker" });
        f.Marker(player.Plus(new Vector3(-40, 0, 0)), new MarkerStyle { Color = Color4.Magenta, Depth = DepthMode.XRay, Label = "X-ray" });

        // wire and solid shapes on the far side
        f.PushStyle(DrawStyle.Of(Color4.Green, 2));
        f.WireBox(new Vector3(-10, -40, 50), new Vector3(10, 0, 70));
        f.PopStyle();
        f.Sphere(new Vector3(0, -15, 0) + Offset(f, 0, 90), 8, new DrawStyle { Color = Color4.Orange, Lighting = Lighting.SimpleLit, Blend = BlendMode.Opaque, Depth = DepthMode.TestWrite });

        // text and labels
        f.Label(player.Plus(up * 34), "draw3d", new LabelStyle { Text = new TextStyle { Color = Color4.White, SizePx = 20 } });
        f.Text(player.Plus(new Vector3(0, 0, -30)), "behind", new TextStyle { Color = Color4.Yellow });

        // a dashed path and an arrow
        Span<Vector3> path = stackalloc Vector3[5];
        for (int i = 0; i < path.Length; i++) { path[i] = new Vector3(MathF.Sin(i * 0.8f) * 30, -2, 20 + i * 25); }
        f.Path(path, 4, DrawStyle.Of(Color4.White, 3));
        f.Arrow(new Vector3(0, -2, 0), new Vector3(0, -2, 40), 6, DrawStyle.Of(Color4.Red, 3));
    }

    /// <summary>A point ahead of the camera at <paramref name="distance"/> (for the solid sphere): the demo's
    ///     non-anchored shapes stay near where the camera looks.</summary>
    private static Vector3 Offset(IDraw3DFrame f, float side, float distance) {
        IDraw3DCamera c = f.Camera;
        if (!c.IsValid) { return Vector3.Zero; }
        return c.Eye + c.Forward * distance + new Vector3(side, 0, 0);
    }
}
