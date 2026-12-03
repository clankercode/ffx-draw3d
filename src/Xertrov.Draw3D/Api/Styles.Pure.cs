using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>How a draw looks. Every field's zero value is its default, so <c>default(DrawStyle)</c> and
///     <c>new DrawStyle { Thickness = 3 }</c> are complete styles: white, 2 px, hidden behind the world, alpha
///     blended, unlit, layer and depth bias chosen per primitive.</summary>
public readonly record struct DrawStyle {
    /// <summary>The colour; null = white.</summary>
    public Color4? Color { get; init; }
    /// <summary>Line width or point size, in pixels or world units (<see cref="Size"/>); 0 or less = 2 px or 0.1
    ///     world units.</summary>
    public float Thickness { get; init; }
    /// <summary>Whether <see cref="Thickness"/> is in pixels (the default) or world units.</summary>
    public SizeMode Size { get; init; }
    /// <summary>How the draw meets the game's depth buffer.</summary>
    public DepthMode Depth { get; init; }
    /// <summary>Pulls the draw towards the camera by this fraction of its distance (0.002 = 0.2 %), so shapes lying
    ///     on the floor do not flicker against it. The on-screen position does not change. Null = automatic:
    ///     <see cref="GameSpace.GroundDepthBias"/> for ground shapes (rings, discs, grids, sectors, marker rings, volume
    ///     floors), none for the rest.</summary>
    public float? DepthBias { get; init; }
    /// <summary>How the draw blends with what is behind it.</summary>
    public BlendMode Blend { get; init; }
    /// <summary>Where in the frame the draw happens; null = automatic: <see cref="Api.Layer.AfterPost"/> for text,
    ///     labels and icons, <see cref="Api.Layer.World"/> for everything else.</summary>
    public Layer? Layer { get; init; }
    /// <summary>Shading for solid shapes and meshes.</summary>
    public Lighting Lighting { get; init; }
    /// <summary>Which faces of solid shapes are skipped.</summary>
    public CullMode Cull { get; init; }
    /// <summary>A texture for quads, billboards and meshes with texture coordinates; null = none.</summary>
    public IDraw3DTexture? Texture { get; init; }
    /// <summary>With <see cref="DepthMode.XRay"/>: the opacity of the parts hidden behind the world, 0 to 1; null = 0.4.
    ///     The hidden parts are drawn solid (no dashes or stipple), only fainter.</summary>
    public float? XRayAlpha { get; init; }
    /// <summary>Points, lines and beams: how far in from the edge the fade starts, 0 (a crisp edge) to 1 (soft all the
    ///     way to the centre: a glow).</summary>
    public float Softness { get; init; }
    /// <summary>With <see cref="SizeMode.World"/>: the smallest on-screen size in pixels (a far mote never vanishes);
    ///     0 or less = none. Applies to billboards, points and line widths. Real target pixels, unlike the 1080-line
    ///     pixels of <see cref="Thickness"/> and label sizes: scale by <c>Camera.TargetSize.Y / 1080</c> to match them.</summary>
    public float MinPixels { get; init; }
    /// <summary>With <see cref="SizeMode.World"/>: the largest on-screen size in pixels (a near mote never swells);
    ///     0 or less = none. Real target pixels, like <see cref="MinPixels"/>.</summary>
    public float MaxPixels { get; init; }
    /// <summary>The style everything starts with (equal to <c>default</c>).</summary>
    public static DrawStyle Default => default;
    /// <summary>The default style in <paramref name="color"/>.</summary>
    public static DrawStyle Of(Color4 color) => new() { Color = color };
    /// <summary>The default style in <paramref name="color"/> with a line width of <paramref name="thicknessPx"/>
    ///     pixels.</summary>
    public static DrawStyle Of(Color4 color, float thicknessPx) => new() { Color = color, Thickness = thicknessPx };
}

/// <summary>How <see cref="IDraw3DFrame.Text(Vector3, string, TextStyle)"/> looks. Zero values are defaults.</summary>
public readonly record struct TextStyle {
    /// <summary>Height of a line of text in pixels; 0 or less = 18.</summary>
    public float SizePx { get; init; }
    /// <summary>The text colour; null = white.</summary>
    public Color4? Color { get; init; }
    /// <summary>The outline colour; null = a dark outline, <see cref="Color4.Transparent"/> = none.</summary>
    public Color4? Outline { get; init; }
    /// <summary>Horizontal alignment on the anchor point.</summary>
    public TextAlign Align { get; init; }
    /// <summary>Moves the text on screen, in pixels (x right, y down), after projecting the anchor.</summary>
    public Vector2 OffsetPx { get; init; }
    /// <summary>A plate behind the text in this colour; null = none.</summary>
    public Color4? Background { get; init; }
    /// <summary>How the text meets the game's depth buffer. The default hides text behind walls.</summary>
    public DepthMode Depth { get; init; }
    /// <summary>With <see cref="DepthMode.XRay"/>: the opacity of the text where the world hides it; null = 0.4.</summary>
    public float? XRayAlpha { get; init; }
    /// <summary>Where in the frame the text draws; null = <see cref="Api.Layer.AfterPost"/>.
    ///     <see cref="Api.Layer.Overlay"/> puts it over everything, the game's menus included, with no depth test (debug
    ///     readouts). For a label, the first line's layer is the whole label's.</summary>
    public Layer? Layer { get; init; }
}

/// <summary>How <see cref="IDraw3DFrame.Label(Vector3, string, LabelStyle)"/> looks: one or two lines of text on a
///     plate, lifted above the anchor with a leader line. The plate can shade from top to bottom and have a border
///     and a coloured stripe on its left edge. Zero values are defaults. Sizes are draw3d pixels (see
///     <see cref="IDraw3D.MeasureText"/>).</summary>
public readonly record struct LabelStyle {
    /// <summary>The first line's look (size, colour, outline, alignment, depth); its <see cref="TextStyle.Background"/>
    ///     is the plate colour when <see cref="PlateTop"/> is null (both null = a translucent dark plate). Its
    ///     <see cref="TextStyle.OffsetPx"/> moves the whole label.</summary>
    public TextStyle Text { get; init; }
    /// <summary>How far above the anchor the plate's centre sits, in pixels; 0 or less = 28.</summary>
    public float LiftPx { get; init; }
    /// <summary>True: no leader line from the anchor to the plate.</summary>
    public bool NoLeader { get; init; }
    /// <summary>The plate's colour at its top edge; null = <see cref="TextStyle.Background"/> of <see cref="Text"/>,
    ///     else a translucent dark plate. <see cref="Color4.Transparent"/> with no border or stripe = no plate.</summary>
    public Color4? PlateTop { get; init; }
    /// <summary>The plate's colour at its bottom edge (a vertical gradient from <see cref="PlateTop"/>); null = the
    ///     top colour.</summary>
    public Color4? PlateBottom { get; init; }
    /// <summary>A border just inside the plate's edge in this colour; null = none.</summary>
    public Color4? Border { get; init; }
    /// <summary>A vertical stripe along the plate's left edge in this colour (a team or status colour); null = none.</summary>
    public Color4? Stripe { get; init; }
    /// <summary>The plate's corner radius in pixels; null = 6, 0 = square corners.</summary>
    public float? CornerPx { get; init; }
    /// <summary>The border's width in pixels; 0 or less = 1.</summary>
    public float BorderPx { get; init; }
    /// <summary>The stripe's width in pixels (the text moves right to make room); 0 or less = 3.</summary>
    public float StripePx { get; init; }
    /// <summary>Space between the text and the plate's edge (x left and right, y top and bottom), in pixels; null =
    ///     0.35 × and 0.15 × the first line's size; <see cref="Vector2.Zero"/> = none.</summary>
    public Vector2? PaddingPx { get; init; }
    /// <summary>A second line under the first, on the same plate (a level, a status); null or empty = none.</summary>
    public string? SecondLine { get; init; }
    /// <summary>The second line's size, colour and outline (its alignment and depth follow <see cref="Text"/>). Size
    ///     0 = 0.8 × the first line's; colour null = the first line's colour at 75 % alpha.</summary>
    public TextStyle SecondLineStyle { get; init; }
}

/// <summary>How <see cref="IDraw3DFrame.Marker(Vector3, MarkerStyle)"/> looks: a ring on the ground, a pillar and a
///     floating diamond (or icon), gently pulsing. Zero values are defaults.</summary>
public readonly record struct MarkerStyle {
    /// <summary>The colour; null = yellow.</summary>
    public Color4? Color { get; init; }
    /// <summary>The ground ring's radius in world units; 0 or less = 6.</summary>
    public float Radius { get; init; }
    /// <summary>The pillar's height in world units; 0 or less = 20.</summary>
    public float Height { get; init; }
    /// <summary>True: no pillar and no floating diamond (only the ring).</summary>
    public bool RingOnly { get; init; }
    /// <summary>True: no pulsing.</summary>
    public bool NoPulse { get; init; }
    /// <summary>An icon instead of the floating diamond; null, or a texture not ready yet (loading or failed), = the
    ///     diamond.</summary>
    public IDraw3DTexture? Icon { get; init; }
    /// <summary>Text above the marker; null = none.</summary>
    public string? Label { get; init; }
    /// <summary>How the marker meets the game's depth buffer. <see cref="DepthMode.XRay"/> keeps it visible, dimmed,
    ///     behind walls.</summary>
    public DepthMode Depth { get; init; }
    /// <summary>With <see cref="DepthMode.XRay"/>: the opacity of the parts the world hides; null = 0.4.</summary>
    public float? XRayAlpha { get; init; }
}

/// <summary>Dashes for <see cref="IDraw3DFrame.Path(ReadOnlySpan{Vector3}, DashStyle, DrawStyle)"/>, in world units
///     along the path. Zero values are defaults.</summary>
public readonly record struct DashStyle {
    /// <summary>Length of a dash; 0 or less = a solid line.</summary>
    public float On { get; init; }
    /// <summary>Length of a gap; 0 or less = <see cref="On"/>.</summary>
    public float Off { get; init; }
    /// <summary>Shifts the dashes forward along the path by this distance; grow it every frame for marching
    ///     dashes.</summary>
    public float Offset { get; init; }
}

/// <summary>One end of a line for <see cref="IDraw3DFrame.Lines(ReadOnlySpan{LineVertex})"/>.</summary>
public readonly record struct LineVertex {
    /// <summary>Position in game space.</summary>
    public Vector3 Position { get; init; }
    /// <summary>Colour, multiplied by the style's; null = white (the style's colour as it is).</summary>
    public Color4? Color { get; init; }
}

/// <summary>One square for <see cref="IDraw3DFrame.Billboards(ReadOnlySpan{BillboardInstance}, DrawStyle)"/>.</summary>
public readonly record struct BillboardInstance {
    /// <summary>Centre in game space.</summary>
    public Vector3 Position { get; init; }
    /// <summary>Width and height (pixels or world units per the style); 0 or less = the style's thickness.</summary>
    public float Size { get; init; }
    /// <summary>Colour, multiplied by the style's; null = white (the style's colour as it is).</summary>
    public Color4? Color { get; init; }
    /// <summary>Rotation on screen in radians (clockwise, as y points down on screen).</summary>
    public float Rotation { get; init; }
}

/// <summary>A point for <see cref="IDraw3DFrame.Points(ReadOnlySpan{PointVertex})"/>.</summary>
public readonly record struct PointVertex {
    /// <summary>Position in game space.</summary>
    public Vector3 Position { get; init; }
    /// <summary>Colour, multiplied by the style's; null = white (the style's colour as it is).</summary>
    public Color4? Color { get; init; }
    /// <summary>Diameter (pixels or world units per the style); 0 or less = the style's thickness.</summary>
    public float Size { get; init; }
}

/// <summary>Directions and constants of game space (the game's y axis points down).</summary>
public static class GameSpace {
    /// <summary>Up in game space: the game's y axis points down.</summary>
    public static Vector3 Up => new(0f, -1f, 0f);
    /// <summary>Down in game space.</summary>
    public static Vector3 Down => new(0f, 1f, 0f);
    /// <summary>The automatic <see cref="DrawStyle.DepthBias"/> of shapes that lie on the floor.</summary>
    public const float GroundDepthBias = 0.002f;
}
