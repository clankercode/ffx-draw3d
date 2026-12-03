using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>Records the draws of one game update (immediate mode) or of a retained object. Positions are game space
///     (y down; <see cref="GameSpace.Up"/>). Every call has an overload without a style, which uses <see cref="Style"/>
///     (the top of the style stack, <see cref="DrawStyle.Default"/> at the start). Calls with a non-finite position
///     or size draw nothing. Only valid inside the callback it was given to.</summary>
public interface IDraw3DFrame {
    /// <summary>The camera of the frame being drawn. In a retained build (<see cref="IDraw3DScene.Add"/>) it is not
    ///     valid: retained geometry is recorded once, for every later camera.</summary>
    IDraw3DCamera Camera { get; }
    /// <summary>True when the game updated (ran its logic) since this source was last called. With a frame-rate
    ///     unlocker the game draws several frames per update; positions read from game memory only change on
    ///     ticks.</summary>
    bool IsTick { get; }
    /// <summary>Game updates since this source was last called (0 on frames drawn between updates; more than 1
    ///     when the game caught up).</summary>
    int TicksSinceLastBuild { get; }
    /// <summary>Seconds since the previous rendered frame (0 for the first frame and retained builds), for
    ///     consumers that move things smoothly themselves.</summary>
    float FrameSeconds { get; }
    /// <summary>Milliseconds on draw3d's frame clock when this frame was built (monotonic, from draw3d's start): one
    ///     clock for every source, for animations that must agree.</summary>
    long TimeMs { get; }
    /// <summary>The current style (the top of the style stack).</summary>
    DrawStyle Style { get; }
    /// <summary>The current transform (the top of the transform stack): applied to every position recorded after
    ///     it. For positions relative to an anchor only its rotation and scale apply (the anchor is the origin).</summary>
    Matrix4x4 Transform { get; }

    /// <summary>Makes <paramref name="style"/> current until the matching <see cref="PopStyle"/>.</summary>
    void PushStyle(DrawStyle style);
    /// <summary>Restores the style before the last <see cref="PushStyle"/>.</summary>
    void PopStyle();
    /// <summary>Applies <paramref name="transform"/> (game space, row vectors) on top of the current transform until
    ///     the matching <see cref="PopTransform"/>.</summary>
    void PushTransform(Matrix4x4 transform);
    /// <summary>Restores the transform before the last <see cref="PushTransform"/>.</summary>
    void PopTransform();
    /// <summary>Until the matching <see cref="PopAnchor"/>, every position recorded by a call without its own
    ///     <see cref="Anchor"/> is an offset from <paramref name="anchor"/>'s position, resolved on every rendered
    ///     frame (translation only: the actor's rotation does not apply). The anchor's own offset adds to every
    ///     position. Calls that take an <see cref="Anchor"/> keep theirs. <see cref="Anchor.At"/> is a plain offset.
    ///     When the actor is absent on a frame, everything recorded in the scope is skipped for that frame.</summary>
    void PushAnchor(Anchor anchor);
    /// <summary>Restores the anchor scope before the last <see cref="PushAnchor"/>.</summary>
    void PopAnchor();

    // ---- lines ----

    /// <summary>A line from <paramref name="a"/> to <paramref name="b"/>.</summary>
    void Line(Vector3 a, Vector3 b);
    /// <inheritdoc cref="Line(Vector3, Vector3)"/>
    void Line(Vector3 a, Vector3 b, DrawStyle style);
    /// <summary>Connected lines through <paramref name="points"/>; <paramref name="closed"/> joins the last to the
    ///     first.</summary>
    void Polyline(ReadOnlySpan<Vector3> points, bool closed);
    /// <inheritdoc cref="Polyline(ReadOnlySpan{Vector3}, bool)"/>
    void Polyline(ReadOnlySpan<Vector3> points, bool closed, DrawStyle style);
    /// <summary>A path through <paramref name="points"/> drawn as dashes of <paramref name="dash"/> world units with
    ///     equal gaps (0 = solid).</summary>
    void Path(ReadOnlySpan<Vector3> points, float dash);
    /// <inheritdoc cref="Path(ReadOnlySpan{Vector3}, float)"/>
    void Path(ReadOnlySpan<Vector3> points, float dash, DrawStyle style);
    /// <summary>A path through <paramref name="points"/> drawn with <paramref name="dashes"/> (dash and gap lengths and
    ///     an offset for marching dashes, world units).</summary>
    void Path(ReadOnlySpan<Vector3> points, DashStyle dashes, DrawStyle style);
    /// <summary>An arrow from <paramref name="from"/> to <paramref name="to"/> with a head of
    ///     <paramref name="headSize"/> world units.</summary>
    void Arrow(Vector3 from, Vector3 to, float headSize);
    /// <inheritdoc cref="Arrow(Vector3, Vector3, float)"/>
    void Arrow(Vector3 from, Vector3 to, float headSize, DrawStyle style);
    /// <summary>The three axes of <paramref name="transform"/> as red (x), green (y) and blue (z) lines of
    ///     <paramref name="size"/> world units.</summary>
    void Axes(Matrix4x4 transform, float size);
    /// <summary>A square grid of <paramref name="cells"/> × <paramref name="cells"/> cells of
    ///     <paramref name="cellSize"/> world units, centred on <paramref name="centre"/>, lying in the plane with
    ///     normal <paramref name="normal"/>. A ground shape (automatic depth bias).</summary>
    void Grid(Vector3 centre, Vector3 normal, float cellSize, int cells);
    /// <inheritdoc cref="Grid(Vector3, Vector3, float, int)"/>
    void Grid(Vector3 centre, Vector3 normal, float cellSize, int cells, DrawStyle style);
    /// <summary>A beam of light from <paramref name="from"/> to <paramref name="to"/>, <paramref name="width"/> world
    ///     units wide: a strip that turns about its axis to face the camera, shading from
    ///     <paramref name="fromColor"/> to <paramref name="toColor"/> (the style's colour multiplies both). The style's
    ///     thickness and size mode are ignored; its blend, depth, <see cref="DrawStyle.Softness"/> (fade across the
    ///     width) and <see cref="DrawStyle.MinPixels"/>/<see cref="DrawStyle.MaxPixels"/> apply. Many beams with one style
    ///     are one draw.</summary>
    void Beam(Vector3 from, Vector3 to, float width, Color4 fromColor, Color4 toColor);
    /// <inheritdoc cref="Beam(Vector3, Vector3, float, Color4, Color4)"/>
    void Beam(Vector3 from, Vector3 to, float width, Color4 fromColor, Color4 toColor, DrawStyle style);
    /// <summary>Many independent lines at once: each pair of vertices is a line, shading from the first vertex's colour
    ///     to the second's. No allocation.</summary>
    void Lines(ReadOnlySpan<LineVertex> vertices);
    /// <inheritdoc cref="Lines(ReadOnlySpan{LineVertex})"/>
    void Lines(ReadOnlySpan<LineVertex> vertices, DrawStyle style);
    /// <summary>Many round points at once. No allocation.</summary>
    void Points(ReadOnlySpan<PointVertex> points);
    /// <inheritdoc cref="Points(ReadOnlySpan{PointVertex})"/>
    void Points(ReadOnlySpan<PointVertex> points, DrawStyle style);
    /// <summary>A round point of the style's thickness.</summary>
    void Point(Vector3 position);
    /// <inheritdoc cref="Point(Vector3)"/>
    void Point(Vector3 position, DrawStyle style);
    /// <inheritdoc cref="Point(Vector3)"/>
    void Point(Anchor position, DrawStyle style);

    // ---- wire shapes ----

    /// <summary>The edges of an axis-aligned box from <paramref name="min"/> to <paramref name="max"/>.</summary>
    void WireBox(Vector3 min, Vector3 max);
    /// <inheritdoc cref="WireBox(Vector3, Vector3)"/>
    void WireBox(Vector3 min, Vector3 max, DrawStyle style);
    /// <summary>The edges of a box of <paramref name="halfExtents"/> placed by <paramref name="transform"/>.</summary>
    void WireBox(Matrix4x4 transform, Vector3 halfExtents, DrawStyle style);
    /// <summary>Three great circles of a sphere.</summary>
    void WireSphere(Vector3 centre, float radius);
    /// <inheritdoc cref="WireSphere(Vector3, float)"/>
    void WireSphere(Vector3 centre, float radius, DrawStyle style);
    /// <summary>A circle with normal <paramref name="normal"/>.</summary>
    void WireCircle(Vector3 centre, float radius, Vector3 normal);
    /// <inheritdoc cref="WireCircle(Vector3, float, Vector3)"/>
    void WireCircle(Vector3 centre, float radius, Vector3 normal, DrawStyle style);
    /// <summary>An arc around <paramref name="normal"/> from <paramref name="startDirection"/>, sweeping
    ///     <paramref name="sweepRadians"/> (positive = counter-clockwise seen from the normal's tip).</summary>
    void WireArc(Vector3 centre, float radius, Vector3 normal, Vector3 startDirection, float sweepRadians, DrawStyle style);
    /// <summary>A vertical cylinder standing on <paramref name="baseCentre"/> (rising along <see cref="GameSpace.Up"/>).</summary>
    void WireCylinder(Vector3 baseCentre, float radius, float height);
    /// <inheritdoc cref="WireCylinder(Vector3, float, float)"/>
    void WireCylinder(Vector3 baseCentre, float radius, float height, DrawStyle style);
    /// <summary>A cone from <paramref name="apex"/> along <paramref name="direction"/> for
    ///     <paramref name="length"/> units, opening by <paramref name="halfAngleRadians"/>: a sight or aggro cone.</summary>
    void WireCone(Vector3 apex, Vector3 direction, float length, float halfAngleRadians, DrawStyle style);
    /// <summary>A capsule between <paramref name="a"/> and <paramref name="b"/>.</summary>
    void WireCapsule(Vector3 a, Vector3 b, float radius, DrawStyle style);
    /// <summary>The edges of the volume a view-projection sees (game space to D3D clip, like
    ///     <see cref="IDraw3DCamera.ViewProjection"/>).</summary>
    void WireFrustum(Matrix4x4 viewProjection, DrawStyle style);
    /// <summary>The edges of a mesh's triangles placed by <paramref name="transform"/>.</summary>
    void WireMesh(IDraw3DMesh mesh, Matrix4x4 transform, DrawStyle style);

    // ---- solid shapes ----

    /// <summary>A filled axis-aligned box.</summary>
    void Box(Vector3 min, Vector3 max);
    /// <inheritdoc cref="Box(Vector3, Vector3)"/>
    void Box(Vector3 min, Vector3 max, DrawStyle style);
    /// <summary>A filled box of <paramref name="halfExtents"/> placed by <paramref name="transform"/>.</summary>
    void Box(Matrix4x4 transform, Vector3 halfExtents, DrawStyle style);
    /// <summary>A filled sphere.</summary>
    void Sphere(Vector3 centre, float radius);
    /// <inheritdoc cref="Sphere(Vector3, float)"/>
    void Sphere(Vector3 centre, float radius, DrawStyle style);
    /// <summary>A filled vertical cylinder standing on <paramref name="baseCentre"/>.</summary>
    void Cylinder(Vector3 baseCentre, float radius, float height, DrawStyle style);
    /// <summary>A filled cone from <paramref name="apex"/> along <paramref name="direction"/>.</summary>
    void Cone(Vector3 apex, Vector3 direction, float length, float halfAngleRadians, DrawStyle style);
    /// <summary>A filled capsule.</summary>
    void Capsule(Vector3 a, Vector3 b, float radius, DrawStyle style);
    /// <summary>A filled disc with normal <paramref name="normal"/>. A ground shape when the normal is vertical.</summary>
    void Disc(Vector3 centre, float radius, Vector3 normal);
    /// <inheritdoc cref="Disc(Vector3, float, Vector3)"/>
    void Disc(Vector3 centre, float radius, Vector3 normal, DrawStyle style);
    /// <summary>A filled pie slice on the ground, from <paramref name="startDirection"/> sweeping
    ///     <paramref name="sweepRadians"/> around <see cref="GameSpace.Up"/>: a sight or aggro sector. A ground shape.</summary>
    void Sector(Vector3 centre, float radius, Vector3 startDirection, float sweepRadians, DrawStyle style);
    /// <summary>A filled quad with corners in order (texture coordinates (0,0), (1,0), (1,1), (0,1)).</summary>
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, DrawStyle style);
    /// <summary>A filled triangle.</summary>
    void Triangle(Vector3 a, Vector3 b, Vector3 c, DrawStyle style);
    /// <summary>Filled triangles: each three positions are one. No allocation.</summary>
    void Triangles(ReadOnlySpan<Vector3> positions, DrawStyle style);
    /// <summary>A mesh placed by <paramref name="transform"/>.</summary>
    void Mesh(IDraw3DMesh mesh, Matrix4x4 transform, DrawStyle style);

    // ---- markers and indicators ----

    /// <summary>A marker: ring on the ground, pillar and floating diamond (see <see cref="MarkerStyle"/>).</summary>
    void Marker(Vector3 position);
    /// <inheritdoc cref="Marker(Vector3)"/>
    void Marker(Vector3 position, MarkerStyle style);
    /// <inheritdoc cref="Marker(Vector3)"/>
    void Marker(Anchor position, MarkerStyle style);
    /// <summary>A flat ring on the ground (a circle with a width). A ground shape.</summary>
    void Ring(Vector3 centre, float radius);
    /// <inheritdoc cref="Ring(Vector3, float)"/>
    void Ring(Vector3 centre, float radius, DrawStyle style);
    /// <inheritdoc cref="Ring(Vector3, float)"/>
    void Ring(Anchor centre, float radius, DrawStyle style);
    /// <summary>A vertical beam of light from <paramref name="baseCentre"/>, <paramref name="height"/> world units
    ///     tall (additive, fading upwards): "something is here", visible from afar.</summary>
    void Beacon(Vector3 baseCentre, float height);
    /// <inheritdoc cref="Beacon(Vector3, float)"/>
    void Beacon(Vector3 baseCentre, float height, DrawStyle style);
    /// <inheritdoc cref="Beacon(Vector3, float)"/>
    void Beacon(Anchor baseCentre, float height, DrawStyle style);
    /// <summary>A camera-facing square of <paramref name="size"/> (pixels or world units per the style), textured
    ///     with the style's texture or filled with its colour.</summary>
    void Billboard(Vector3 centre, float size, DrawStyle style);
    /// <inheritdoc cref="Billboard(Vector3, float, DrawStyle)"/>
    void Billboard(Anchor centre, float size, DrawStyle style);
    /// <summary>Many camera-facing squares in one draw (particles, motes): each with its own position, size (pixels
    ///     or world units per the style; 0 or less = the style's thickness), colour (multiplied by the style's) and
    ///     rotation on screen. No allocation.</summary>
    void Billboards(ReadOnlySpan<BillboardInstance> items, DrawStyle style);
    /// <summary>A camera-facing texture <paramref name="sizePx"/> pixels tall (aspect kept), on the AfterPost layer
    ///     by default.</summary>
    void Icon(Vector3 position, IDraw3DTexture texture, float sizePx);
    /// <inheritdoc cref="Icon(Vector3, IDraw3DTexture, float)"/>
    void Icon(Vector3 position, IDraw3DTexture texture, float sizePx, DrawStyle style);
    /// <inheritdoc cref="Icon(Vector3, IDraw3DTexture, float)"/>
    void Icon(Anchor position, IDraw3DTexture texture, float sizePx, DrawStyle style);

    // ---- text ----

    /// <summary>Camera-facing text centred on <paramref name="position"/> (see <see cref="TextStyle"/>), on the
    ///     AfterPost layer: crisp, hidden behind walls, under the menus. Newlines start new lines.</summary>
    void Text(Vector3 position, string text);
    /// <inheritdoc cref="Text(Vector3, string)"/>
    void Text(Vector3 position, string text, TextStyle style);
    /// <inheritdoc cref="Text(Vector3, string)"/>
    void Text(Anchor position, string text, TextStyle style);
    /// <summary>Text on a plate lifted above <paramref name="position"/> with a leader line down to it: a name
    ///     plate (see <see cref="LabelStyle"/>).</summary>
    void Label(Vector3 position, string text);
    /// <inheritdoc cref="Label(Vector3, string)"/>
    void Label(Vector3 position, string text, LabelStyle style);
    /// <inheritdoc cref="Label(Vector3, string)"/>
    void Label(Anchor position, string text, LabelStyle style);

    // ---- volumes ----

    /// <summary>A trigger-zone look: a translucent axis-aligned box with solid edges.</summary>
    void VolumeBox(Vector3 min, Vector3 max, DrawStyle style);
    /// <summary>A translucent sphere with its outline.</summary>
    void VolumeSphere(Vector3 centre, float radius, DrawStyle style);
    /// <summary>A translucent vertical cylinder with its rims.</summary>
    void VolumeCylinder(Vector3 baseCentre, float radius, float height, DrawStyle style);
}
