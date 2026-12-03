using Xertrov.Draw3D.Render;
using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Geometry;

namespace Xertrov.Draw3D.Frame;

/// <summary>Which vertex stream a draw item uses.</summary>
internal enum StreamKind : byte {
    /// <summary><see cref="LineVert"/>, four per segment, drawn with the shared quad index pattern.</summary>
    Lines = 0,
    /// <summary><see cref="QuadVert"/>, four per quad (billboards, points, glyphs, plates), shared quad index
    ///     pattern.</summary>
    Quads = 1,
    /// <summary><see cref="MeshVert"/> triangle list.</summary>
    Triangles = 2,
    /// <summary>A GPU mesh drawn with a transform (<see cref="DrawItem.Mesh"/>).</summary>
    Mesh = 3,
}

/// <summary>Which pixel shader a draw item uses.</summary>
internal enum ShaderKind : byte {
    Color = 0,
    Textured = 1,
    /// <summary>Signed-distance-field text from the built-in font atlas; <see cref="DrawItem.Param"/> is the outline
    ///     colour.</summary>
    Text = 2,
    /// <summary>Round points: discards outside the unit circle of the quad's uv.</summary>
    Point = 3,
    /// <summary>Simple lighting (fixed key light from above the camera + ambient).</summary>
    Lit = 4,
    LitTextured = 5,
    /// <summary>A rounded rectangle filling the quad (label and text plates).</summary>
    Plate = 6,
}

/// <summary>Which depth pass of an item this is. <see cref="DepthMode.XRay"/> records a <see cref="Hidden"/> item
///     (depth GREATER, dimmed, no depth write) followed by a <see cref="Normal"/> one.</summary>
internal enum DepthPass : byte {
    Normal = 0,
    Hidden = 1,
}

/// <summary>Per-item flags.</summary>
[Flags]
internal enum ItemFlags : byte {
    None = 0,
    /// <summary>The item's alpha pulses gently over time (markers).</summary>
    Pulse = 1,
}

/// <summary>Everything that selects GPU state for an item; consecutive items with equal keys (and texture, tint,
///     param, flags, anchor) are merged into one draw.</summary>
internal readonly record struct PipelineKey(Layer Layer, DepthMode Depth, DepthPass Pass, BlendMode Blend, CullMode Cull,
                                            StreamKind Stream, ShaderKind Shader) {
    /// <summary>Opaque items draw before transparent ones; transparent ones are sorted back to front.</summary>
    public bool Transparent => Blend != BlendMode.Opaque;
}

/// <summary>One draw: a range of a stream (or a mesh with a transform) and its state. Camera-independent: the
///     renderer sorts transparent items by the distance to <see cref="Centre"/> (plus the anchor's position).</summary>
internal struct DrawItem {
    public PipelineKey Key;
    /// <summary>First element: segment, quad or vertex index in its stream.</summary>
    public int First;
    /// <summary>Element count: segments, quads or vertices (0 for meshes).</summary>
    public int Count;
    /// <summary>The texture's id in <see cref="FramePacket.Textures"/>, or -1.</summary>
    public int Texture;
    /// <summary>For <see cref="StreamKind.Mesh"/>: the mesh's id in <see cref="FramePacket.Meshes"/>; else -1.</summary>
    public int Mesh;
    /// <summary>The anchor slot every vertex of the item is relative to, or -1.</summary>
    public int Anchor;
    /// <summary>For meshes and retained objects: the game-space transform. Identity for immediate draws (their
    ///     vertices are already transformed).</summary>
    public Matrix4x4 Transform;
    /// <summary>Multiplies the item's colours (retained tint, x-ray dimming).</summary>
    public Color4 Tint;
    /// <summary>The item's centre in game space (relative to the anchor when <see cref="Anchor"/> is set), for
    ///     back-to-front sorting.</summary>
    public Vector3 Centre;
    /// <summary>Shader parameter: the outline colour (RGBA8) for <see cref="ShaderKind.Text"/>.</summary>
    public uint Param;
    public ItemFlags Flags;
    /// <summary>The source or scene order (draw order between consumers).</summary>
    public int Order;
    /// <summary>Recording sequence (stable order within an order value).</summary>
    public int Sequence;
    /// <summary>For world-width lines of a flat shape (rings, circles, arcs, grids): the unit normal of the shape's
    ///     plane in game space. The vertex shader widens such a line within the plane, in world units, so its depth
    ///     follows the surface it lies on; zero for every other item (screen-space widening).</summary>
    public Vector3 Plane;
    /// <summary>For world-size items: the on-screen size limits in pixels (min, max; 0 = none).</summary>
    public Vector2 PixelClamp;
    /// <summary>Lines and points: how far in from the edge the fade starts, 0 (crisp) to 1 (from the centre).</summary>
    public float Softness;
    /// <summary>Plates: the stripe colour (RGBA8; 0 = none). <see cref="Param"/> is the border colour.</summary>
    public uint Accent;
    /// <summary>Plates: corner radius, border width, stripe width (draw3d pixels), unused.</summary>
    public Vector4 Shape;
}

/// <summary>The fill levels of a packet, for rolling back a source that failed half way.</summary>
internal readonly record struct PacketMark(int Lines, int Quads, int Tris, int Items, int Anchors, int Textures, int Meshes,
                                           int Dropped, int Rejected);

/// <summary>A game update's draws (design 4.2): immutable once published, camera-independent, reused from a pool.
///     Arrays grow by doubling and never shrink, so a steady scene allocates nothing.</summary>
internal sealed class FramePacket {
    public LineVert[] Lines = new LineVert[256];
    /// <summary>Line vertices (4 per segment).</summary>
    public int LineCount;
    public QuadVert[] Quads = new QuadVert[256];
    /// <summary>Quad vertices (4 per quad).</summary>
    public int QuadCount;
    public MeshVert[] Tris = new MeshVert[256];
    /// <summary>Triangle vertices (3 per triangle).</summary>
    public int TriCount;
    public DrawItem[] Items = new DrawItem[64];
    public int ItemCount;
    /// <summary>Anchors the vertices refer to by slot; the renderer resolves them every frame.</summary>
    public Anchor[] Anchors = new Anchor[16];
    public int AnchorCount;
    /// <summary>A retained object's recording (never queued; its handles are leased by the frames it is copied into).</summary>
    public bool Retained { get; init; }
    /// <summary>Textures referenced by items (kept alive until the packet is released).</summary>
    public readonly List<object> Textures = [];
    /// <summary>Meshes referenced by items.</summary>
    public readonly List<object> Meshes = [];
    /// <summary>Vertices not recorded because a vertex limit was reached.</summary>
    public int Dropped;
    /// <summary>Draw calls ignored because of bad input (non-finite or non-positive values, zero-length lines).</summary>
    public int Rejected;
    /// <summary>The camera of the frame it was built for (main thread, in the delegation).</summary>
    public Maths.CameraSnapshot Camera;
    /// <summary>Where the 3D picture is in the game window (window pixels) for that camera, as the main thread saw it
    ///     (what <see cref="Api.IDraw3DCamera.OutputRect"/> told the sources).</summary>
    public ScreenRect Output;
    /// <summary>The picture's aspect (<c>G_OUTPUT_ASPECT</c>): the Overlay layer letterboxes it into the back buffer
    ///     it draws to at Present, so a resize between the build and the Present cannot misplace it.</summary>
    public float OutputAspect;
    /// <summary>Resolved anchor positions for this frame (xyz game space, w = 1 valid / 0 absent), one per
    ///     <see cref="Anchors"/> entry; filled in the delegation after the build.</summary>
    public Vector4[] AnchorPositions = new Vector4[Recorder.MAX_ANCHORS];
    /// <summary>The debug readout's depth probe: the player's feet in scene-target pixels (x, y) and their D3D depth (z)
    ///     for this camera (main thread, only while the readout is on; NaN = none).</summary>
    public Vector3 ProbePlayer = new(float.NaN);
    /// <summary>Seconds (wrapping hourly) for shader animation.</summary>
    public float Time;
    /// <summary>The game update that built it.</summary>
    public long Update;
    /// <summary>A monotonically increasing id, set by the pool on publish.</summary>
    public long Serial;

    public int TotalVertices => LineCount + QuadCount + TriCount;

    /// <summary>The next <see cref="DrawItem.Sequence"/>: one recording order for the whole packet, so immediate and
    ///     retained items with the same <see cref="DrawItem.Order"/> keep the order they were added in every frame
    ///     (core review r1 finding 11).</summary>
    public int NextSequence;

    public void Reset() {
        LineCount = QuadCount = TriCount = ItemCount = AnchorCount = Dropped = Rejected = NextSequence = 0;
        AfterPostQueued = LateQueued = false;
        ProbePlayer = new Vector3(float.NaN);
        ReleaseResources();
    }

    /// <summary>The scene colour and depth views for the AfterPost layer (D3D11 RTV and DSV, AddRef'd on the main thread
    ///     when the AfterPost callback is queued); 0 = none. Released through <see cref="ReleaseView"/> whenever the
    ///     packet is freed, drawn or not.</summary>
    public nint AfterPostRtv, AfterPostDsv;

    /// <summary>Main thread: this packet's AfterPost callback was queued (review r1 S2). The World callback holds the
    ///     packet for it only when set; otherwise it draws the AfterPost items itself. Set before queueCallback returns
    ///     and read by the World callback of the same frame, which the render thread plays only after
    ///     <c>PhyreScene_render</c> for that frame has returned (the order <see cref="PacketPool.STALE_FRAMES"/> rests
    ///     on too).</summary>
    public volatile bool AfterPostQueued;

    /// <summary>Main thread, decided when the packet is queued: a World late callback follows this packet's World
    ///     callback in the same frame (task 30), so the World callback draws only the depth-writing World items.</summary>
    public volatile bool LateQueued;

    /// <summary>Releases one view reference (the module sets it to COM Release; tests count calls).</summary>
    public static Action<nint>? ReleaseView;

    public void ReleaseResources() {
        ResourceIds.Release(Textures, 0, Retained);
        ResourceIds.Release(Meshes, 0, Retained);
        ReleaseViews();
    }

    /// <summary>Drops the AfterPost views' references (idempotent).</summary>
    public void ReleaseViews() {
        nint rtv = AfterPostRtv, dsv = AfterPostDsv;
        AfterPostRtv = AfterPostDsv = 0;
        if (rtv != 0) { ReleaseView?.Invoke(rtv); }
        if (dsv != 0) { ReleaseView?.Invoke(dsv); }
    }

    public PacketMark Mark() => new(LineCount, QuadCount, TriCount, ItemCount, AnchorCount, Textures.Count, Meshes.Count, Dropped, Rejected);

    /// <summary>Removes everything recorded after <paramref name="m"/>.</summary>
    public void Rollback(PacketMark m) {
        LineCount = m.Lines;
        QuadCount = m.Quads;
        TriCount = m.Tris;
        ItemCount = m.Items;
        AnchorCount = m.Anchors;
        Dropped = m.Dropped;
        Rejected = m.Rejected;
        ResourceIds.Release(Textures, m.Textures, Retained);
        ResourceIds.Release(Meshes, m.Meshes, Retained);
    }

    public static void Grow<T>(ref T[] array, int needed) {
        if (needed <= array.Length) { return; }
        int size = Math.Max(array.Length, 16);
        while (size < needed) { size *= 2; }
        Array.Resize(ref array, size);
    }
}
