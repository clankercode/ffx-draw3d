using Xertrov.Draw3D.Render;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Text;

namespace Xertrov.Draw3D.Frame;

/// <summary>Limits a recorder enforces per packet.</summary>
internal readonly record struct RecorderLimits(int MaxVertices) {
    public static RecorderLimits Default => new(262_144);
}

/// <summary>What a frame source learns about the frame (design 4.2).</summary>
internal readonly record struct FrameInfo(bool IsTick, int TicksSinceLastBuild, float FrameSeconds, long TimeMs);

/// <summary>Maps texture and mesh handles to packet-local ids (the frame builder owns the real handles).</summary>
internal interface IResourceIds {
    /// <summary>The texture's id in <see cref="FramePacket.Textures"/> (added when new); -1 when it is null or not
    ///     usable (disposed, failed, not draw3d's).</summary>
    int TextureId(FramePacket packet, IDraw3DTexture? texture);
    /// <summary>The mesh's id in <see cref="FramePacket.Meshes"/>; -1 when not usable.</summary>
    int MeshId(FramePacket packet, IDraw3DMesh mesh);
    /// <summary>Sends every edge of the mesh's triangles (or its lines) to <paramref name="sink"/>; false when the
    ///     mesh is not usable.</summary>
    bool MeshEdges(IDraw3DMesh mesh, ILineSink sink);
}

/// <summary>Records <see cref="IDraw3DFrame"/> calls into a <see cref="FramePacket"/> (design 4.2, plan task 6).
///     Allocation-free once the packet's arrays have grown. Positions go through the transform stack on the CPU;
///     anchored draws store positions relative to the anchor plus an anchor slot the vertex shader adds (only the
///     transform's rotation and scale apply to them). Consecutive draws with the same state merge into one item.</summary>
internal sealed class Recorder : IDraw3DFrame, ILineSink, ITriSink {
    /// <summary>Line width when the style's thickness is 0: pixels, or world units for <see cref="SizeMode.World"/>.</summary>
    public const float DEFAULT_PX = 2f, DEFAULT_WORLD = 0.1f;
    /// <summary>A ring's band width as a fraction of its radius when the style gives no thickness.</summary>
    public const float RING_WIDTH_FRACTION = 0.12f;
    /// <summary>Alpha of the hidden pass of <see cref="DepthMode.XRay"/> draws.</summary>
    public const float XRAY_DIM = 0.4f;
    /// <summary>Anchors per packet (the vertex shader's anchor table).</summary>
    public const int MAX_ANCHORS = 256;
    /// <summary>Marker defaults (<see cref="MarkerStyle"/>), world units.</summary>
    public const float MARKER_RADIUS = 6f, MARKER_HEIGHT = 20f, DIAMOND_RADIUS = 3f, DIAMOND_HALF_HEIGHT = 4.5f;

    private static readonly Vector3 UP = GameSpace.Up;
    private static readonly Color4 PLATE = Color4.Rgba(0.05f, 0.06f, 0.09f, 0.72f);
    private static readonly Color4 OUTLINE = Color4.Rgba(0, 0, 0, 0.85f);

    private FramePacket _p = new();
    private RecorderLimits _limits = RecorderLimits.Default;
    private IResourceIds? _ids;
    private IDraw3DCamera _camera = NullCamera.Instance;
    private FrameInfo _info;
    private int _order;
    private readonly Stack<DrawStyle> _styles = new();
    private readonly Stack<Matrix4x4> _transforms = new();
    private Matrix4x4 _transform = Matrix4x4.Identity;
    private bool _identity = true;
    private readonly Stack<Anchor?> _anchorScopes = new();
    private Anchor? _scope;          // PushAnchor: positions of calls without their own anchor are relative to it
    private PlacedGlyph[] _glyphs = new PlacedGlyph[64];

    // the item being recorded (set by BeginItem)
    private PipelineKey _key;
    private bool _skip;              // the item is rejected (anchor table full)
    private bool _anchored;
    private float _anchor = Pack.NO_ANCHOR;
    private int _texture = -1;
    private int _anchorHint = -1;   // the last anchor slot AnchorSlot returned (checked against the packet before use)
    private int _start;
    private uint _rgba;
    private float _width;            // + pixels, - world units
    private float _bias;
    private uint _param;
    private ItemFlags _flags;
    private Vector3 _plane;          // world-width flat shapes: the plane normal (game space), else zero
    private Vector3 _shift;          // added to every position of the item (the anchor scope's offset)
    private float _xrayAlpha = XRAY_DIM;   // the x-ray hidden pass's opacity (DrawStyle.XRayAlpha)
    private Vector2 _pixelClamp;     // world-size items: on-screen min/max pixels (DrawStyle.MinPixels/MaxPixels)
    private float _softness;         // lines and points: DrawStyle.Softness, 0..1
    private uint _accent;            // plates: the stripe colour
    private Vector4 _shape;          // plates: corner, border, stripe (px)
    private int _triPhase;
    private bool _triSkip;
    private int _firstItem;          // the packet's item count at Begin: items before it belong to earlier sources
    private bool _noMerge;           // screen-space text, plates, icons, leaders: one call = its own items (sorting)

    /// <summary>Starts recording into <paramref name="packet"/> (appending to what it holds).</summary>
    public void Begin(FramePacket packet, IDraw3DCamera camera, FrameInfo info, RecorderLimits limits, IResourceIds? ids, int order) {
        _p = packet;
        _camera = camera;
        _info = info;
        _limits = limits;
        _ids = ids;
        _order = order;
        _firstItem = packet.ItemCount;   // never merge into an item of an earlier source (core review r1 finding 1)
        _styles.Clear();
        _transforms.Clear();
        _transform = Matrix4x4.Identity;
        _identity = true;
        _anchorScopes.Clear();
        _scope = null;
        _triPhase = 0;
    }

    /// <summary>The packet being recorded into.</summary>
    public FramePacket Packet => _p;

    // ---------------- state ----------------

    public IDraw3DCamera Camera => _camera;
    public bool IsTick => _info.IsTick;
    public int TicksSinceLastBuild => _info.TicksSinceLastBuild;
    public float FrameSeconds => _info.FrameSeconds;
    public long TimeMs => _info.TimeMs;
    public DrawStyle Style => _styles.Count > 0 ? _styles.Peek() : default;
    public Matrix4x4 Transform => _transform;

    public void PushStyle(DrawStyle style) => _styles.Push(style);
    public void PopStyle() { if (_styles.Count > 0) { _styles.Pop(); } }

    public void PushTransform(Matrix4x4 transform) {
        _transforms.Push(_transform);
        if (!Finite(transform)) { _p.Rejected++; return; }   // keeps the push/pop pairing; the transform is unchanged
        _transform = transform * _transform;
        _identity = _transform.IsIdentity;
    }

    public void PopTransform() {
        if (_transforms.Count == 0) { return; }
        _transform = _transforms.Pop();
        _identity = _transform.IsIdentity;
    }

    public void PushAnchor(Anchor anchor) {
        _anchorScopes.Push(_scope);
        if (!Ok(anchor.Offset)) { _p.Rejected++; return; }   // keeps the push/pop pairing; the scope is unchanged
        _scope = anchor;
    }

    public void PopAnchor() {
        if (_anchorScopes.Count == 0) { return; }
        _scope = _anchorScopes.Pop();
    }

    // ---------------- item plumbing ----------------

    private static bool Finite(Matrix4x4 m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14) &&
        float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24) &&
        float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34) &&
        float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Ok(Vector3 v) => Shapes.Finite(v);
    private static bool Positive(float f) => f > 0 && float.IsFinite(f);
    private static Anchor? Anc(Anchor a) => a.Kind == AnchorKind.Position ? null : a;

    private void Reject() => _p.Rejected++;

    /// <summary>A bulk vertex's colour times the style's (null = the style's colour).</summary>
    private uint Tinted(Color4? c) => c is Color4 v ? Pack.Mul(_rgba, v.ToRgba8()) : _rgba;

    /// <summary>The mean of the finite points (the sort centre must never be NaN); zero when there are none.</summary>
    private static Vector3 FiniteCentre(ReadOnlySpan<Vector3> points) {
        var c = new CentreSum();
        foreach (Vector3 p in points) { if (Ok(p)) { c.Add(p); } }
        return c.Value;
    }

    private struct CentreSum {
        private Vector3 _sum;
        private int _n;
        public void Add(Vector3 p) { _sum += p; _n++; }
        public readonly Vector3 Value => _n > 0 ? _sum / _n : Vector3.Zero;
    }

    /// <summary>A position through the transform stack (full for world positions, rotation and scale only for
    ///     positions relative to an anchor), then shifted by the anchor scope's offset.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector3 X(Vector3 p) =>
        (_identity ? p : _anchored ? Vector3.TransformNormal(p, _transform) : Vector3.Transform(p, _transform)) + _shift;

    private int StreamEnd() => _key.Stream switch {
        StreamKind.Lines => _p.LineCount / 4,
        StreamKind.Quads => _p.QuadCount / 4,
        _ => _p.TriCount,
    };

    private void BeginItem(in DrawStyle s, StreamKind stream, ShaderKind shader, bool textLike, bool ground, Anchor? anchor) {
        _skip = false;
        _shift = Vector3.Zero;
        if (anchor == null && _scope is Anchor scope) {
            // the anchor scope: a plain offset for Anchor.At, else this item becomes relative to the scope's actor
            _shift = scope.Offset;
            anchor = scope.Kind == AnchorKind.Position ? null : scope;
        }
        _anchored = anchor.HasValue;
        _anchor = Pack.NO_ANCHOR;
        _plane = Vector3.Zero;
        _xrayAlpha = s.XRayAlpha is float xa && float.IsFinite(xa) ? Math.Clamp(xa, 0f, 1f) : XRAY_DIM;
        _pixelClamp = PixelClamp(s);
        _softness = stream == StreamKind.Lines || shader == ShaderKind.Point ? Softness(s) : 0f;
        // a merged item's sort centre moves, so a label's plate could sort over its text: screen-space items stay apart
        _noMerge = textLike;
        if (anchor is Anchor a) {
            _anchor = AnchorSlot(a with { Offset = Vector3.Zero });
            if (_anchor < 0) { _skip = true; _p.Rejected++; }
        }
        _rgba = (s.Color ?? Color4.White).ToRgba8();
        float t = Positive(s.Thickness) ? s.Thickness : (s.Size == SizeMode.World ? DEFAULT_WORLD : DEFAULT_PX);
        _width = s.Size == SizeMode.World ? -t : t;
        _bias = s.DepthBias is float b && float.IsFinite(b) ? Math.Clamp(b, 0f, 0.5f) : (ground ? GameSpace.GroundDepthBias : 0f);
        bool takesTexture = shader == ShaderKind.Color && stream != StreamKind.Lines;
        _texture = takesTexture ? _ids?.TextureId(_p, s.Texture) ?? -1 : -1;
        if (takesTexture && s.Texture != null && _texture < 0) { _skip = true; }
        _param = 0;
        _accent = 0;
        _shape = Vector4.Zero;
        _flags = ItemFlags.None;
        _triPhase = 0;
        if (shader is ShaderKind.Color) {
            bool lit = s.Lighting == Lighting.SimpleLit && stream is StreamKind.Triangles or StreamKind.Mesh;
            bool tex = _texture >= 0;
            shader = (lit, tex) switch {
                (true, true) => ShaderKind.LitTextured, (true, false) => ShaderKind.Lit,
                (false, true) => ShaderKind.Textured, _ => ShaderKind.Color,
            };
        }
        CullMode cull = stream is StreamKind.Triangles or StreamKind.Mesh ? s.Cull : CullMode.None;
        Layer layer = s.Layer ?? (textLike ? Layer.AfterPost : Layer.World);
        // Overlay draws over everything (the game's UI too) with no depth buffer bound: no test, no x-ray pass; after
        // post-processing nothing may change the scene depth: AfterPost tests but never writes
        DepthMode depth = layer switch {
            Layer.Overlay => DepthMode.Always,
            Layer.AfterPost when s.Depth == DepthMode.TestWrite => DepthMode.Test,
            _ => s.Depth,
        };
        _key = new PipelineKey(layer, depth, DepthPass.Normal, s.Blend, cull, stream, shader);
        _start = StreamEnd();
    }

    /// <summary>Ends the current item: adds it (after its x-ray hidden pass) when it recorded anything, or extends
    ///     the previous item(s) when they continue it.</summary>
    private void EndItem(Vector3 centre) {
        int count = StreamEnd() - _start;
        if (count <= 0 || _skip) { return; }
        Vector3 c = X(Ok(centre) ? centre : Vector3.Zero);
        if (_key.Depth == DepthMode.XRay) {
            PipelineKey hidden = _key with { Pass = DepthPass.Hidden, Blend = _key.Blend == BlendMode.Opaque ? BlendMode.Alpha : _key.Blend };
            Color4 dim = Color4.Rgba(1, 1, 1, _xrayAlpha);
            if (_p.ItemCount - 2 >= _firstItem && Continues(_p.Items[_p.ItemCount - 2], hidden, dim) && Continues(_p.Items[_p.ItemCount - 1], _key, Color4.White)) {
                Extend(ref _p.Items[_p.ItemCount - 2], count, c);
                Extend(ref _p.Items[_p.ItemCount - 1], count, c);
                return;
            }
            Add(hidden, _start, count, -1, Matrix4x4.Identity, c, dim);
            Add(_key, _start, count, -1, Matrix4x4.Identity, c, Color4.White);
            return;
        }
        if (_p.ItemCount - 1 >= _firstItem && Continues(_p.Items[_p.ItemCount - 1], _key, Color4.White)) {
            Extend(ref _p.Items[_p.ItemCount - 1], count, c);
            return;
        }
        Add(_key, _start, count, -1, Matrix4x4.Identity, c, Color4.White);
    }

    /// <summary>Whether <paramref name="prev"/> can absorb the current item: same state, and its range ends where
    ///     the current item starts.</summary>
    private bool Continues(in DrawItem prev, in PipelineKey key, Color4 tint) =>
        !_noMerge && prev.Key == key && prev.Mesh < 0 && prev.Texture == _texture && prev.Anchor == (int)_anchor && prev.Order == _order
        && prev.Param == _param && prev.Flags == _flags && prev.Tint == tint && prev.Plane == _plane && prev.PixelClamp == _pixelClamp
        && prev.Softness == _softness && prev.Accent == _accent && prev.Shape == _shape
        && prev.First + prev.Count == _start;

    private static void Extend(ref DrawItem item, int count, Vector3 centre) {
        float w = (float)item.Count / (item.Count + count);
        item.Centre = item.Centre * w + centre * (1 - w);
        item.Count += count;
    }

    private void Add(in PipelineKey key, int first, int count, int mesh, Matrix4x4 transform, Vector3 centre, Color4 tint) {
        FramePacket.Grow(ref _p.Items, _p.ItemCount + 1);
        _p.Items[_p.ItemCount++] = new DrawItem {
            Key = key, First = first, Count = count, Texture = _texture, Mesh = mesh, Anchor = (int)_anchor,
            Transform = transform, Tint = tint, Centre = centre, Param = _param, Flags = _flags, Order = _order,
            Sequence = _p.NextSequence++, Plane = _plane, PixelClamp = _pixelClamp, Softness = _softness,
            Accent = _accent, Shape = _shape,
        };
    }

    private float AnchorSlot(Anchor a) {
        // most draws in a row share an anchor (a scope, or one actor's decorations): try the last slot first; the
        // check against the packet keeps it right after a rollback or a new packet
        int hint = _anchorHint;
        if ((uint)hint < (uint)_p.AnchorCount && _p.Anchors[hint] == a) { return hint; }
        for (int i = 0; i < _p.AnchorCount; i++) { if (_p.Anchors[i] == a) { _anchorHint = i; return i; } }
        if (_p.AnchorCount >= MAX_ANCHORS) { return Pack.NO_ANCHOR; }
        FramePacket.Grow(ref _p.Anchors, _p.AnchorCount + 1);
        _p.Anchors[_p.AnchorCount] = a;
        _anchorHint = _p.AnchorCount;
        return _p.AnchorCount++;
    }

    private bool Room(int vertices) {
        if (_p.TotalVertices + vertices <= _limits.MaxVertices) { return true; }
        _p.Dropped += vertices;
        return false;
    }

    private int RemainingVertices() => Math.Max(0, Math.Max(0, _limits.MaxVertices) - _p.TotalVertices);

    // ---------------- emitters ----------------

    void ILineSink.Segment(Vector3 a, Vector3 b) => Seg(X(a), X(b), 0f, 0f, 0f);

    /// <summary>One segment, positions already transformed.</summary>
    private void Seg(Vector3 a, Vector3 b, float dashA, float dashB, float dashLength) => Seg(a, b, dashA, dashB, dashLength, _rgba, _rgba);

    /// <summary>One segment shading from <paramref name="rgbaA"/> at <paramref name="a"/> to
    ///     <paramref name="rgbaB"/> at <paramref name="b"/>.</summary>
    private void Seg(Vector3 a, Vector3 b, float dashA, float dashB, float dashLength, uint rgbaA, uint rgbaB) {
        if (_skip || !Ok(a) || !Ok(b) || a == b || !Room(4)) { return; }
        int n = _p.LineCount;
        FramePacket.Grow(ref _p.Lines, n + 4);
        WriteSegment(_p.Lines.AsSpan(n, 4), a, b, dashA, dashB, dashLength, rgbaA, rgbaB);
        _p.LineCount = n + 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteSegment(Span<LineVert> v, Vector3 a, Vector3 b, float dashA, float dashB, float dashLength, uint rgbaA, uint rgbaB) {
        // the side flips with the end, so both ends agree on which side of the segment a corner is
        Lv(ref v[0], a, b, +1, dashA, dashLength, rgbaA);
        Lv(ref v[1], a, b, -1, dashA, dashLength, rgbaA);
        Lv(ref v[2], b, a, -1, dashB, dashLength, rgbaB);
        Lv(ref v[3], b, a, +1, dashB, dashLength, rgbaB);
    }

    // Empty edges means adjacent points; otherwise draw pairs of point indices (a box). Transforms `points` in place:
    // callers pass a scratch span.
    private void ShapeLines(Span<Vector3> points, ReadOnlySpan<byte> edges = default) {
        int segments = edges.IsEmpty ? points.Length - 1 : edges.Length / 2;
        int capacity = Math.Min(segments, RemainingVertices() / 4);
        int first = _p.LineCount;
        FramePacket.Grow(ref _p.Lines, first + capacity * 4);
        Span<LineVert> output = _p.Lines.AsSpan(first, capacity * 4);
        for (int i = 0; i < points.Length; i++) { points[i] = X(points[i]); }
        int written = 0, dropped = 0;
        for (int i = 0; i < segments; i++) {
            Vector3 a = points[edges.IsEmpty ? i : edges[i * 2]];
            Vector3 b = points[edges.IsEmpty ? i + 1 : edges[i * 2 + 1]];
            // A finite input can still overflow or collapse after tessellation or transformation.
            if (!Ok(a) || !Ok(b) || a == b) { continue; }
            if (written == output.Length) { dropped += 4; continue; }
            WriteSegment(output.Slice(written, 4), a, b, 0, 0, 0, _rgba, _rgba);
            written += 4;
        }
        _p.LineCount += written;
        _p.Dropped += dropped;
    }

    private void ShapeArc(Vector3 centre, float radius, Vector3 normal, Vector3 start, float sweep, int segments) {
        if (_skip) { return; }
        Span<Vector3> points = stackalloc Vector3[segments + 1];
        Shapes.ArcPoints(points, centre, radius, normal, start, sweep);
        ShapeLines(points);
    }

    private void ShapeCircle(Vector3 centre, float radius, Vector3 normal, int segments) {
        Shapes.Basis(normal, out Vector3 start, out _);
        ShapeArc(centre, radius, normal, start, MathF.Tau, segments);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Lv(ref LineVert v, Vector3 p, Vector3 other, float side, float dash, float dashLength, uint rgba) {
        v.P = p; v.Other = other; v.Side = side; v.Width = _width; v.Rgba = rgba; v.DepthBias = _bias; v.Anchor = _anchor;
        v.Dash = new Vector2(dash, dashLength);
    }

    void ITriSink.Vertex(Vector3 p, Vector3 n, Vector2 uv) {
        if (_skip) { return; }
        if (_triPhase == 0) { _triSkip = !Room(3); }
        _triPhase = (_triPhase + 1) % 3;
        if (_triSkip) { return; }
        Vector3 tn = _identity ? n : Vector3.TransformNormal(n, _transform);
        FramePacket.Grow(ref _p.Tris, _p.TriCount + 1);
        _p.Tris[_p.TriCount++] = new MeshVert {
            P = X(p), N = Shapes.SafeNormal(tn, UP), Uv = uv, Rgba = _rgba, Anchor = _anchor, DepthBias = _bias,
        };
    }

    /// <summary>A camera-facing quad around <paramref name="centre"/> (untransformed): corners at
    ///     <paramref name="offset"/> ± <paramref name="half"/> (pixels, or world units for mode 1; x right, y down).</summary>
    private void Quad(Vector3 centre, Vector2 half, Vector2 uvMin, Vector2 uvMax, Vector2 offset, float mode) {
        if (_skip || !Room(4)) { return; }
        Vector3 c = X(centre);
        FramePacket.Grow(ref _p.Quads, _p.QuadCount + 4);
        Span<QuadVert> q = _p.Quads.AsSpan(_p.QuadCount, 4);
        q[0] = Qv(c, offset + new Vector2(-half.X, -half.Y), uvMin, mode);
        q[1] = Qv(c, offset + new Vector2(half.X, -half.Y), new Vector2(uvMax.X, uvMin.Y), mode);
        q[2] = Qv(c, offset + new Vector2(-half.X, half.Y), new Vector2(uvMin.X, uvMax.Y), mode);
        q[3] = Qv(c, offset + new Vector2(half.X, half.Y), uvMax, mode);
        _p.QuadCount += 4;
    }

    private QuadVert Qv(Vector3 c, Vector2 offset, Vector2 uv, float mode) =>
        new() { Centre = c, Offset = offset, Uv = uv, Rgba = _rgba, DepthBias = _bias, Anchor = _anchor, Mode = mode };

    /// <summary>For a flat shape drawn as world-width lines: records the plane (transformed, unit length) so the
    ///     shader widens the lines within it (call after BeginItem).</summary>
    private void FlatLines(Vector3 normal) {
        if (_key.Stream != StreamKind.Lines || _width >= 0) { return; }
        Vector3 n = _identity ? normal : Vector3.TransformNormal(normal, _transform);
        float len = n.Length();
        _plane = len > 1e-6f && float.IsFinite(len) ? n / len : Vector3.Zero;
    }

    private static bool IsFlat(Vector3 normal) {
        float len = normal.Length();
        return len > 1e-6f && float.IsFinite(len) && MathF.Abs(normal.Y / len) > 0.95f;
    }

    // ---------------- lines ----------------

    public void Line(Vector3 a, Vector3 b) => Line(a, b, Style);
    public void Line(Vector3 a, Vector3 b, DrawStyle style) {
        if (!Ok(a) || !Ok(b) || a == b) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Seg(X(a), X(b), 0, 0, 0);
        EndItem((a + b) * 0.5f);
    }

    public void Polyline(ReadOnlySpan<Vector3> points, bool closed) => Polyline(points, closed, Style);
    public void Polyline(ReadOnlySpan<Vector3> points, bool closed, DrawStyle style) {
        if (points.Length < 2) { return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        for (int i = 0; i + 1 < points.Length; i++) { Segment(points[i], points[i + 1]); }
        if (closed && points.Length > 2) { Segment(points[^1], points[0]); }
        EndItem(FiniteCentre(points));
    }

    /// <summary>One segment of a multi-segment call: counts bad input once per bad segment.</summary>
    private void Segment(Vector3 a, Vector3 b) {
        if (!Ok(a) || !Ok(b)) { _p.Rejected++; return; }
        Seg(X(a), X(b), 0, 0, 0);
    }

    public void Path(ReadOnlySpan<Vector3> points, float dash) => Path(points, dash, Style);
    /// <summary>The style's softness, clamped to 0..1 (not finite = 0).</summary>
    private static float Softness(in DrawStyle s) => float.IsFinite(s.Softness) ? Math.Clamp(s.Softness, 0f, 1f) : 0f;

    public void Path(ReadOnlySpan<Vector3> points, float dash, DrawStyle style) =>
        PathCore(points, Positive(dash) ? dash : 0f, Positive(dash) ? dash : 0f, 0f, style);

    public void Path(ReadOnlySpan<Vector3> points, DashStyle dashes, DrawStyle style) {
        float on = Positive(dashes.On) ? dashes.On : 0f;
        float off = on > 0 ? (Positive(dashes.Off) ? dashes.Off : on) : 0f;
        PathCore(points, on, off, float.IsFinite(dashes.Offset) ? dashes.Offset : 0f, style);
    }

    /// <summary>Dashes: the vertex carries (distance along the path − offset, dash length); the gap goes in the item's
    ///     Param (float bits), so on + off is the period the pixel shader repeats.</summary>
    private void PathCore(ReadOnlySpan<Vector3> points, float d, float off, float offset, in DrawStyle style) {
        if (points.Length < 2) { return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        _param = BitConverter.SingleToUInt32Bits(off);
        float along = -offset;
        for (int i = 0; i + 1 < points.Length; i++) {
            Vector3 a = points[i], b = points[i + 1];
            if (!Ok(a) || !Ok(b)) { _p.Rejected++; continue; }
            Vector3 ta = X(a), tb = X(b);
            float len = Vector3.Distance(ta, tb);
            Seg(ta, tb, along, along + len, d);
            along += len;
        }
        EndItem(FiniteCentre(points));
    }

    public void Arrow(Vector3 from, Vector3 to, float headSize) => Arrow(from, to, headSize, Style);
    public void Arrow(Vector3 from, Vector3 to, float headSize, DrawStyle style) {
        if (!Ok(from) || !Ok(to) || from == to) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Shapes.Arrow(this, from, to, headSize);
        EndItem((from + to) * 0.5f);
    }

    public void Axes(Matrix4x4 transform, float size) {
        if (!Positive(size) || !Finite(transform)) { Reject(); return; }
        Vector3 o = transform.Translation;
        DrawStyle s = Style;
        Line(o, o + Shapes.SafeNormal(Vector3.TransformNormal(Vector3.UnitX, transform), Vector3.UnitX) * size, s with { Color = Color4.Red });
        Line(o, o + Shapes.SafeNormal(Vector3.TransformNormal(Vector3.UnitY, transform), Vector3.UnitY) * size, s with { Color = Color4.Green });
        Line(o, o + Shapes.SafeNormal(Vector3.TransformNormal(Vector3.UnitZ, transform), Vector3.UnitZ) * size, s with { Color = Color4.Blue });
    }

    public void Grid(Vector3 centre, Vector3 normal, float cellSize, int cells) => Grid(centre, normal, cellSize, cells, Style);
    public void Grid(Vector3 centre, Vector3 normal, float cellSize, int cells, DrawStyle style) {
        if (!Ok(centre) || !Ok(normal) || !Positive(cellSize) || cells < 1 || cells > 1000) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, IsFlat(normal), null);
        FlatLines(normal);
        Shapes.Grid(this, centre, normal, cellSize, cells);
        EndItem(centre);
    }

    public void Lines(ReadOnlySpan<LineVertex> vertices) => Lines(vertices, Style);
    public void Lines(ReadOnlySpan<LineVertex> vertices, DrawStyle style) {
        if (vertices.Length < 2) { return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        if ((vertices.Length & 1) != 0) { _p.Rejected++; }       // the unpaired last vertex
        var centre = new CentreSum();
        for (int i = 0; i + 1 < vertices.Length; i += 2) {
            LineVertex va = vertices[i], vb = vertices[i + 1];
            if (!Ok(va.Position) || !Ok(vb.Position)) { _p.Rejected++; continue; }
            Seg(X(va.Position), X(vb.Position), 0, 0, 0, Tinted(va.Color), Tinted(vb.Color));
            centre.Add(va.Position);
            centre.Add(vb.Position);
        }
        EndItem(centre.Value);
    }

    public void Beam(Vector3 from, Vector3 to, float width, Color4 fromColor, Color4 toColor) =>
        Beam(from, to, width, fromColor, toColor, Style);
    public void Beam(Vector3 from, Vector3 to, float width, Color4 fromColor, Color4 toColor, DrawStyle style) {
        if (!Ok(from) || !Ok(to) || from == to || !Positive(width)) { Reject(); return; }
        // a world-width line (camera-facing around its axis, thinner with distance) whose ends carry their colours
        BeginItem(style with { Thickness = width, Size = SizeMode.World }, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Seg(X(from), X(to), 0, 0, 0, Pack.Mul(_rgba, fromColor.ToRgba8()), Pack.Mul(_rgba, toColor.ToRgba8()));
        EndItem((from + to) * 0.5f);
    }

    public void Points(ReadOnlySpan<PointVertex> points) => Points(points, Style);
    public void Points(ReadOnlySpan<PointVertex> points, DrawStyle style) {
        if (points.Length == 0) { return; }
        BeginItem(style, StreamKind.Quads, ShaderKind.Point, false, false, null);
        uint styleRgba = _rgba;
        float mode = _width < 0 ? 1f : 0f;
        var centre = new CentreSum();
        foreach (PointVertex p in points) {
            if (!Ok(p.Position)) { _p.Rejected++; continue; }
            float size = Positive(p.Size) ? p.Size : MathF.Abs(_width);
            _rgba = p.Color is Color4 pc ? Pack.Mul(styleRgba, pc.ToRgba8()) : styleRgba;
            Quad(p.Position, new Vector2(size * 0.5f), Vector2.Zero, Vector2.One, Vector2.Zero, mode);
            centre.Add(p.Position);
        }
        _rgba = styleRgba;
        EndItem(centre.Value);
    }

    public void Point(Vector3 position) => Point(position, Style);
    public void Point(Vector3 position, DrawStyle style) => PointAt(position, null, style);
    public void Point(Anchor position, DrawStyle style) => PointAt(position.Offset, Anc(position), style);

    private void PointAt(Vector3 p, Anchor? anchor, in DrawStyle style) {
        if (!Ok(p)) { Reject(); return; }
        BeginItem(style, StreamKind.Quads, ShaderKind.Point, false, false, anchor);
        float size = MathF.Abs(_width);
        Quad(p, new Vector2(size * 0.5f), Vector2.Zero, Vector2.One, Vector2.Zero, _width < 0 ? 1f : 0f);
        EndItem(p);
    }

    // ---------------- wire shapes ----------------

    public void WireBox(Vector3 min, Vector3 max) => WireBox(min, max, Style);
    public void WireBox(Vector3 min, Vector3 max, DrawStyle style) {
        if (!Ok(min) || !Ok(max)) { Reject(); return; }
        WireBox(Matrix4x4.CreateTranslation((min + max) * 0.5f), Vector3.Abs(max - min) * 0.5f, style);
    }

    public void WireBox(Matrix4x4 transform, Vector3 halfExtents, DrawStyle style) {
        if (!Finite(transform) || !Ok(halfExtents)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        if (!_skip) {
            Span<Vector3> points = stackalloc Vector3[8];
            Shapes.BoxCorners(points, transform, Vector3.Abs(halfExtents));
            ShapeLines(points, Shapes.BoxEdges);
        }
        EndItem(transform.Translation);
    }

    public void WireSphere(Vector3 centre, float radius) => WireSphere(centre, radius, Style);
    public void WireSphere(Vector3 centre, float radius, DrawStyle style) {
        if (!Ok(centre) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        int segments = Shapes.Segments(radius);
        ShapeCircle(centre, radius, Vector3.UnitX, segments);
        ShapeCircle(centre, radius, Vector3.UnitY, segments);
        ShapeCircle(centre, radius, Vector3.UnitZ, segments);
        EndItem(centre);
    }

    public void WireCircle(Vector3 centre, float radius, Vector3 normal) => WireCircle(centre, radius, normal, Style);
    public void WireCircle(Vector3 centre, float radius, Vector3 normal, DrawStyle style) {
        if (!Ok(centre) || !Ok(normal) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, IsFlat(normal), null);
        FlatLines(normal);
        ShapeCircle(centre, radius, normal, Shapes.Segments(radius));
        EndItem(centre);
    }

    public void WireArc(Vector3 centre, float radius, Vector3 normal, Vector3 startDirection, float sweepRadians, DrawStyle style) {
        if (!Ok(centre) || !Ok(normal) || !Ok(startDirection) || !Positive(radius) || !float.IsFinite(sweepRadians) || sweepRadians == 0) {
            Reject();
            return;
        }
        float sweep = Math.Clamp(sweepRadians, -MathF.Tau, MathF.Tau);
        int segments = Math.Max(2, (int)MathF.Ceiling(Shapes.Segments(radius) * MathF.Abs(sweep) / MathF.Tau));
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, IsFlat(normal), null);
        FlatLines(normal);
        ShapeArc(centre, radius, normal, startDirection, sweep, segments);
        EndItem(centre);
    }

    public void WireCylinder(Vector3 baseCentre, float radius, float height) => WireCylinder(baseCentre, radius, height, Style);
    public void WireCylinder(Vector3 baseCentre, float radius, float height, DrawStyle style) {
        if (!Ok(baseCentre) || !Positive(radius) || !Positive(height)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Shapes.WireCylinder(this, baseCentre, UP, radius, height);
        EndItem(baseCentre + UP * (height * 0.5f));
    }

    public void WireCone(Vector3 apex, Vector3 direction, float length, float halfAngleRadians, DrawStyle style) {
        if (!Ok(apex) || !Ok(direction) || !Positive(length) || !Positive(halfAngleRadians) || halfAngleRadians >= MathF.PI / 2) {
            Reject();
            return;
        }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Shapes.WireCone(this, apex, direction, length, halfAngleRadians);
        EndItem(apex + Shapes.SafeNormal(direction, UP) * (length * 0.5f));
    }

    public void WireCapsule(Vector3 a, Vector3 b, float radius, DrawStyle style) {
        if (!Ok(a) || !Ok(b) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Shapes.WireCapsule(this, a, b, radius);
        EndItem((a + b) * 0.5f);
    }

    public void WireFrustum(Matrix4x4 viewProjection, DrawStyle style) {
        if (!Finite(viewProjection) || !Matrix4x4.Invert(viewProjection, out Matrix4x4 inv)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        Shapes.WireFrustum(this, viewProjection);
        Vector4 c = Vector4.Transform(new Vector4(0, 0, 0.5f, 1), inv);
        EndItem(MathF.Abs(c.W) > 1e-9f ? new Vector3(c.X, c.Y, c.Z) / c.W : Vector3.Zero);
    }

    public void WireMesh(IDraw3DMesh mesh, Matrix4x4 transform, DrawStyle style) {
        if (mesh == null || _ids == null || !Finite(transform)) { Reject(); return; }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, false, null);
        // The call's placement translates relative to the anchor; only the outer stack's translation is ignored.
        Vector3 centre = X(transform.Translation);
        Matrix4x4 savedTransform = _transform;
        bool savedIdentity = _identity, savedAnchored = _anchored;
        Vector3 savedShift = _shift;
        _transform = transform * _transform;
        _transform.Translation = centre;
        _identity = _transform.IsIdentity;
        _anchored = false;
        _shift = Vector3.Zero;
        bool ok;
        try { ok = _ids.MeshEdges(mesh, this); }
        finally {
            _transform = savedTransform; _identity = savedIdentity;
            _anchored = savedAnchored; _shift = savedShift;
        }
        if (!ok && mesh is not MeshHandle) { _p.Rejected++; }
        EndItem(transform.Translation);
    }

    // ---------------- solid shapes ----------------

    public void Box(Vector3 min, Vector3 max) => Box(min, max, Style);
    public void Box(Vector3 min, Vector3 max, DrawStyle style) {
        if (!Ok(min) || !Ok(max)) { Reject(); return; }
        Box(Matrix4x4.CreateTranslation((min + max) * 0.5f), Vector3.Abs(max - min) * 0.5f, style);
    }

    public void Box(Matrix4x4 transform, Vector3 halfExtents, DrawStyle style) {
        if (!Finite(transform) || !Ok(halfExtents)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Box(this, transform, Vector3.Abs(halfExtents));
        EndItem(transform.Translation);
    }

    public void Sphere(Vector3 centre, float radius) => Sphere(centre, radius, Style);
    public void Sphere(Vector3 centre, float radius, DrawStyle style) {
        if (!Ok(centre) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Sphere(this, centre, radius);
        EndItem(centre);
    }

    public void Cylinder(Vector3 baseCentre, float radius, float height, DrawStyle style) {
        if (!Ok(baseCentre) || !Positive(radius) || !Positive(height)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Cylinder(this, baseCentre, UP, radius, height);
        EndItem(baseCentre + UP * (height * 0.5f));
    }

    public void Cone(Vector3 apex, Vector3 direction, float length, float halfAngleRadians, DrawStyle style) {
        if (!Ok(apex) || !Ok(direction) || !Positive(length) || !Positive(halfAngleRadians) || halfAngleRadians >= MathF.PI / 2) {
            Reject();
            return;
        }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Cone(this, apex, direction, length, halfAngleRadians);
        EndItem(apex + Shapes.SafeNormal(direction, UP) * (length * 0.5f));
    }

    public void Capsule(Vector3 a, Vector3 b, float radius, DrawStyle style) {
        if (!Ok(a) || !Ok(b) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Capsule(this, a, b, radius);
        EndItem((a + b) * 0.5f);
    }

    public void Disc(Vector3 centre, float radius, Vector3 normal) => Disc(centre, radius, normal, Style);
    public void Disc(Vector3 centre, float radius, Vector3 normal, DrawStyle style) {
        if (!Ok(centre) || !Ok(normal) || !Positive(radius)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, IsFlat(normal), null);
        if (!_skip) { DiscFan(centre, radius, normal); }
        EndItem(centre);
    }

    private void DiscFan(Vector3 centre, float radius, Vector3 normal) {
        // Match Sector's full-turn count, and drop only whole triangles.
        int segments = Shapes.SectorSegments(radius, MathF.Tau);
        int count = Math.Min(segments, RemainingVertices() / 3);
        _p.Dropped += (segments - count) * 3;
        if (count == 0) { return; }
        FramePacket.Grow(ref _p.Tris, _p.TriCount + count * 3);
        Span<MeshVert> output = _p.Tris.AsSpan(_p.TriCount, count * 3);
        Shapes.SectorBasis(normal, Vector3.Zero, out Vector3 n, out Vector3 u, out Vector3 v);
        Vector3 tn = _identity ? n : Vector3.TransformNormal(n, _transform);
        var middle = new MeshVert {
            P = X(centre), N = Shapes.SafeNormal(tn, UP), Uv = new Vector2(0.5f), Rgba = _rgba, Anchor = _anchor, DepthBias = _bias,
        };
        ReadOnlySpan<Vector2> ring = Shapes.Ring(segments);
        MeshVert next = DiscVertex(middle, centre, radius, u, v, ring[0]);
        for (int i = 0; i < output.Length; i += 3) {
            MeshVert last = next;
            next = DiscVertex(middle, centre, radius, u, v, ring[i / 3 + 1]);   // triangle i/3 spans rim points i/3 and i/3+1
            output[i] = middle;
            output[i + 1] = last;
            output[i + 2] = next;
        }
        _p.TriCount += output.Length;
    }

    private MeshVert DiscVertex(MeshVert vertex, Vector3 centre, float radius, Vector3 u, Vector3 v, Vector2 cs) {
        vertex.P = X(Shapes.RimPoint(centre, radius, u, v, cs));
        vertex.Uv = Shapes.DiscUv(cs);
        return vertex;
    }

    public void Sector(Vector3 centre, float radius, Vector3 startDirection, float sweepRadians, DrawStyle style) {
        if (!Ok(centre) || !Ok(startDirection) || !Positive(radius) || !float.IsFinite(sweepRadians) || sweepRadians == 0) {
            Reject();
            return;
        }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, true, null);
        Shapes.Sector(this, centre, radius, UP, startDirection, Math.Clamp(sweepRadians, -MathF.Tau, MathF.Tau));
        EndItem(centre);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, DrawStyle style) {
        if (!Ok(a) || !Ok(b) || !Ok(c) || !Ok(d)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Quad(this, a, b, c, d);
        EndItem((a + b + c + d) * 0.25f);
    }

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, DrawStyle style) {
        if (!Ok(a) || !Ok(b) || !Ok(c)) { Reject(); return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        Shapes.Triangle(this, a, b, c);
        EndItem((a + b + c) / 3f);
    }

    public void Triangles(ReadOnlySpan<Vector3> positions, DrawStyle style) {
        if (positions.Length < 3) { return; }
        BeginItem(style, StreamKind.Triangles, ShaderKind.Color, false, false, null);
        for (int i = 0; i + 2 < positions.Length; i += 3) {
            Vector3 a = positions[i], b = positions[i + 1], c = positions[i + 2];
            if (!Ok(a) || !Ok(b) || !Ok(c)) { _p.Rejected++; continue; }
            Shapes.Triangle(this, a, b, c);
        }
        EndItem(FiniteCentre(positions));
    }

    public void Mesh(IDraw3DMesh mesh, Matrix4x4 transform, DrawStyle style) {
        if (mesh is MeshHandle { Topology: MeshTopology.Lines }) { WireMesh(mesh, transform, style); return; }
        if (mesh == null || !Finite(transform)) { Reject(); return; }
        BeginItem(style, StreamKind.Mesh, ShaderKind.Color, false, false, null);
        if (_skip) { return; }
        int id = _ids?.MeshId(_p, mesh) ?? -1;
        if (id < 0) { if (mesh is not MeshHandle) { Reject(); } return; }
        Matrix4x4 world = transform * _transform;
        world.Translation = X(transform.Translation);
        Color4 tint = style.Color ?? Color4.White;
        _param = BitConverter.SingleToUInt32Bits(_bias);
        if (_key.Depth == DepthMode.XRay) {
            PipelineKey hidden = _key with { Pass = DepthPass.Hidden, Blend = _key.Blend == BlendMode.Opaque ? BlendMode.Alpha : _key.Blend };
            Add(hidden, 0, 0, id, world, world.Translation, Color4.Rgba(tint.R, tint.G, tint.B, tint.A * _xrayAlpha));
        }
        Add(_key, 0, 0, id, world, world.Translation, tint);
    }

    // ---------------- markers and indicators ----------------

    public void Marker(Vector3 position) => Marker(position, default(MarkerStyle));
    public void Marker(Vector3 position, MarkerStyle style) => MarkerAt(position, null, style);
    public void Marker(Anchor position, MarkerStyle style) => MarkerAt(position.Offset, Anc(position), style);

    private void MarkerAt(Vector3 p, Anchor? anchor, in MarkerStyle m) {
        if (!Ok(p)) { Reject(); return; }
        Color4 color = m.Color ?? Color4.Yellow;
        float radius = Positive(m.Radius) ? m.Radius : MARKER_RADIUS, height = Positive(m.Height) ? m.Height : MARKER_HEIGHT;
        ItemFlags pulse = m.NoPulse ? ItemFlags.None : ItemFlags.Pulse;
        RingAt(p, anchor, radius, new DrawStyle { Color = color, Depth = m.Depth, XRayAlpha = m.XRayAlpha }, pulse);
        if (m.RingOnly) { return; }
        Vector3 top = p + UP * height;
        BeginItem(new DrawStyle { Color = color, Depth = m.Depth, Thickness = 2, XRayAlpha = m.XRayAlpha }, StreamKind.Lines, ShaderKind.Color, false, false, anchor);
        Seg(X(p), X(top), 0, 0, 0);
        EndItem((p + top) * 0.5f);
        Vector3 icon = top + UP * (DIAMOND_HALF_HEIGHT + 1);
        if (m.Icon?.IsReady == true) {
            IconAt(icon, anchor, m.Icon, 28, new DrawStyle { Depth = m.Depth, XRayAlpha = m.XRayAlpha });
        } else {
            DiamondAt(icon, anchor, color, m.Depth, m.XRayAlpha, pulse);
        }
        if (!string.IsNullOrEmpty(m.Label)) {
            TextAt(icon + UP * (DIAMOND_HALF_HEIGHT + 1), anchor, m.Label,
                   new TextStyle { Color = color, Depth = m.Depth, XRayAlpha = m.XRayAlpha, OffsetPx = new Vector2(0, -12) });
        }
    }

    private void DiamondAt(Vector3 c, Anchor? anchor, Color4 color, DepthMode depth, float? xrayAlpha, ItemFlags flags) {
        BeginItem(new DrawStyle { Color = color, Depth = depth, XRayAlpha = xrayAlpha, Lighting = Lighting.SimpleLit }, StreamKind.Triangles, ShaderKind.Color,
                  false, false, anchor);
        _flags = flags;
        Vector3 top = c + UP * DIAMOND_HALF_HEIGHT, bottom = c - UP * DIAMOND_HALF_HEIGHT;
        const float R = DIAMOND_RADIUS;
        ReadOnlySpan<Vector3> ring = [new(R, 0, 0), new(0, 0, R), new(-R, 0, 0), new(0, 0, -R)];
        for (int i = 0; i < 4; i++) {
            Vector3 a = c + ring[i], b = c + ring[(i + 1) % 4];
            Outward(top, a, b, c);
            Outward(bottom, a, b, c);
        }
        EndItem(c);
    }

    /// <summary>A triangle wound to face away from <paramref name="centre"/>.</summary>
    private void Outward(Vector3 x, Vector3 y, Vector3 z, Vector3 centre) {
        if (Vector3.Dot(Vector3.Cross(y - x, z - x), (x + y + z) / 3f - centre) < 0) { (y, z) = (z, y); }
        Shapes.Triangle(this, x, y, z);
    }

    public void Ring(Vector3 centre, float radius) => Ring(centre, radius, Style);
    public void Ring(Vector3 centre, float radius, DrawStyle style) => RingAt(centre, null, radius, style, ItemFlags.None);
    public void Ring(Anchor centre, float radius, DrawStyle style) => RingAt(centre.Offset, Anc(centre), radius, style, ItemFlags.None);

    private void RingAt(Vector3 c, Anchor? anchor, float radius, DrawStyle style, ItemFlags flags) {
        if (!Ok(c) || !Positive(radius)) { Reject(); return; }
        // a flat band: a world-width line loop (12 % of the radius) unless the style gives a thickness
        if (!Positive(style.Thickness)) {
            style = style with { Thickness = MathF.Max(radius * RING_WIDTH_FRACTION, 0.05f), Size = SizeMode.World };
        }
        BeginItem(style, StreamKind.Lines, ShaderKind.Color, false, true, anchor);
        _flags = flags;
        FlatLines(UP);
        Shapes.Circle(this, c, radius, UP, Shapes.Segments(radius));
        EndItem(c);
    }

    public void Beacon(Vector3 baseCentre, float height) => Beacon(baseCentre, height, Style);
    public void Beacon(Vector3 baseCentre, float height, DrawStyle style) => BeaconAt(baseCentre, null, height, style);
    public void Beacon(Anchor baseCentre, float height, DrawStyle style) => BeaconAt(baseCentre.Offset, Anc(baseCentre), height, style);

    private void BeaconAt(Vector3 b, Anchor? anchor, float height, in DrawStyle style) {
        if (!Ok(b) || !Positive(height)) { Reject(); return; }
        bool own = Positive(style.Thickness);
        Color4 c = style.Color ?? Color4.Cyan;
        DrawStyle s = style with {
            Blend = style.Blend == BlendMode.Alpha ? BlendMode.Additive : style.Blend,
            Thickness = own ? style.Thickness : 3f,
            Size = own ? style.Size : SizeMode.World,
            Color = c,
        };
        BeginItem(s, StreamKind.Lines, ShaderKind.Color, false, false, anchor);
        const int STEPS = 8;
        for (int i = 0; i < STEPS; i++) {
            _rgba = c.WithAlpha(c.A * (1f - (float)i / STEPS)).ToRgba8();
            Seg(X(b + UP * (height * i / STEPS)), X(b + UP * (height * (i + 1) / STEPS)), 0, 0, 0);
        }
        EndItem(b + UP * (height * 0.5f));
    }

    public void Billboards(ReadOnlySpan<BillboardInstance> items, DrawStyle style) {
        if (items.Length == 0) { return; }
        BeginItem(style, StreamKind.Quads, ShaderKind.Color, false, false, null);
        uint styleRgba = _rgba;
        float mode = style.Size == SizeMode.World ? 1f : 0f;
        float fallback = MathF.Abs(_width);
        Vector3 centre = default;
        int n = 0;
        foreach (BillboardInstance b in items) {
            if (!Ok(b.Position)) { _p.Rejected++; continue; }
            float size = Positive(b.Size) ? b.Size : fallback;
            _rgba = b.Color is Color4 bc ? Pack.Mul(styleRgba, bc.ToRgba8()) : styleRgba;
            float rot = float.IsFinite(b.Rotation) ? b.Rotation : 0f;
            if (rot == 0f) {
                Quad(b.Position, new Vector2(size * 0.5f), Vector2.Zero, Vector2.One, Vector2.Zero, mode);
            } else {
                RotatedQuad(b.Position, size * 0.5f, rot, mode);
            }
            centre += b.Position;
            n++;
        }
        _rgba = styleRgba;
        EndItem(n > 0 ? centre / n : items[0].Position);
    }

    /// <summary>A camera-facing square with its corners rotated by <paramref name="radians"/> on screen.</summary>
    private void RotatedQuad(Vector3 centre, float half, float radians, float mode) {
        if (_skip || !Room(4)) { return; }
        Vector3 c = X(centre);
        (float sin, float cos) = MathF.SinCos(radians);
        Vector2 R(float x, float y) => new(x * cos - y * sin, x * sin + y * cos);
        FramePacket.Grow(ref _p.Quads, _p.QuadCount + 4);
        Span<QuadVert> q = _p.Quads.AsSpan(_p.QuadCount, 4);
        q[0] = Qv(c, R(-half, -half), Vector2.Zero, mode);
        q[1] = Qv(c, R(half, -half), new Vector2(1, 0), mode);
        q[2] = Qv(c, R(-half, half), new Vector2(0, 1), mode);
        q[3] = Qv(c, R(half, half), Vector2.One, mode);
        _p.QuadCount += 4;
    }

    /// <summary>The on-screen size limits of a world-size style: (min, max) pixels, 0 = none, max at least min.</summary>
    private static Vector2 PixelClamp(in DrawStyle s) {
        if (s.Size != SizeMode.World) { return Vector2.Zero; }
        float min = Positive(s.MinPixels) ? s.MinPixels : 0f, max = Positive(s.MaxPixels) ? s.MaxPixels : 0f;
        if (max > 0 && max < min) { max = min; }
        return new Vector2(min, max);
    }

    public void Billboard(Vector3 centre, float size, DrawStyle style) => BillboardAt(centre, null, size, style);
    public void Billboard(Anchor centre, float size, DrawStyle style) => BillboardAt(centre.Offset, Anc(centre), size, style);

    private void BillboardAt(Vector3 c, Anchor? anchor, float size, in DrawStyle style) {
        if (!Ok(c) || !Positive(size)) { Reject(); return; }
        BeginItem(style, StreamKind.Quads, ShaderKind.Color, false, false, anchor);
        Quad(c, new Vector2(size * 0.5f), Vector2.Zero, Vector2.One, Vector2.Zero, style.Size == SizeMode.World ? 1f : 0f);
        EndItem(c);
    }

    public void Icon(Vector3 position, IDraw3DTexture texture, float sizePx) => IconAt(position, null, texture, sizePx, Style);
    public void Icon(Vector3 position, IDraw3DTexture texture, float sizePx, DrawStyle style) => IconAt(position, null, texture, sizePx, style);
    public void Icon(Anchor position, IDraw3DTexture texture, float sizePx, DrawStyle style) =>
        IconAt(position.Offset, Anc(position), texture, sizePx, style);

    private void IconAt(Vector3 c, Anchor? anchor, IDraw3DTexture texture, float sizePx, in DrawStyle style) {
        if (!Ok(c) || !Positive(sizePx) || texture == null) { Reject(); return; }
        BeginItem(style with { Texture = texture }, StreamKind.Quads, ShaderKind.Color, true, false, anchor);
        float aspect = texture.Width > 0 && texture.Height > 0 ? (float)texture.Width / texture.Height : 1f;
        Quad(c, new Vector2(sizePx * aspect * 0.5f, sizePx * 0.5f), Vector2.Zero, Vector2.One, Vector2.Zero, 0f);
        EndItem(c);
    }

    // ---------------- text ----------------

    public void Text(Vector3 position, string text) => Text(position, text, default(TextStyle));
    public void Text(Vector3 position, string text, TextStyle style) => TextAt(position, null, text, style);
    public void Text(Anchor position, string text, TextStyle style) => TextAt(position.Offset, Anc(position), text, style);

    private static float TextSize(in TextStyle t) => LabelLayout.TextSize(t);
    private static Vector2 SafeOffset(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) ? v : Vector2.Zero;

    private void TextAt(Vector3 c, Anchor? anchor, string? text, in TextStyle t) {
        if (string.IsNullOrEmpty(text)) { return; }
        if (!Ok(c)) { Reject(); return; }
        float size = TextSize(t);
        Vector2 offset = SafeOffset(t.OffsetPx);
        var style = new DrawStyle { Depth = t.Depth, XRayAlpha = t.XRayAlpha, Layer = t.Layer };
        if (t.Background is Color4 bg && bg.A > 0) {
            Vector2 block = TextLayout.Measure(BitmapFont.Default, text, size);
            Vector2 pad = LabelLayout.BackgroundPadding(size);
            float x = t.Align switch { TextAlign.Left => block.X * 0.5f, TextAlign.Right => -block.X * 0.5f, _ => 0f };
            PlateAt(c, anchor, style, offset + new Vector2(x, 0), block * 0.5f + pad, bg, bg, 0, 0,
                    new Vector4(LabelLayout.CORNER_PX, 0, 0, 0));
        }
        GlyphsAt(c, anchor, text, size, t.Align, offset, style with { Color = t.Color ?? Color4.White }, t.Outline ?? OUTLINE);
    }

    /// <summary>One line block of glyphs centred (vertically) on <paramref name="offset"/> from the anchor's projected
    ///     point, aligned on it horizontally.</summary>
    private void GlyphsAt(Vector3 c, Anchor? anchor, string text, float size, TextAlign align, Vector2 offset, in DrawStyle style, Color4 outline) {
        int chars = Math.Min(text.Length, TextLayout.MAX_CHARS);
        if (_glyphs.Length < chars) { _glyphs = new PlacedGlyph[Math.Max(chars, _glyphs.Length * 2)]; }
        int n = TextLayout.Layout(BitmapFont.Default, text, size, align, _glyphs);
        BeginItem(style, StreamKind.Quads, ShaderKind.Text, true, false, anchor);
        _param = outline.ToRgba8();
        for (int i = 0; i < n; i++) {
            PlacedGlyph g = _glyphs[i];
            Vector2 half = (g.Max - g.Min) * 0.5f;
            Quad(c, half, g.UvMin, g.UvMax, offset + g.Min + half, 0f);
        }
        EndItem(c);
    }

    /// <summary>A plate: a rounded rectangle of <paramref name="half"/> pixels around <paramref name="centre"/>, its fill
    ///     shading from <paramref name="top"/> to <paramref name="bottom"/>, with a border and a left stripe
    ///     (<paramref name="shape"/>: corner, border and stripe widths).</summary>
    private void PlateAt(Vector3 c, Anchor? anchor, in DrawStyle style, Vector2 centre, Vector2 half, Color4 top, Color4 bottom,
                         uint border, uint stripe, Vector4 shape) {
        BeginItem(style with { Color = Color4.White }, StreamKind.Quads, ShaderKind.Plate, true, false, anchor);
        _param = border;
        _accent = stripe;
        _shape = shape;
        if (!_skip && Room(4)) {
            Vector3 x = X(c);
            FramePacket.Grow(ref _p.Quads, _p.QuadCount + 4);
            Span<QuadVert> q = _p.Quads.AsSpan(_p.QuadCount, 4);
            _rgba = top.ToRgba8();                    // y points down: corners 0 and 1 are the top edge
            q[0] = Qv(x, centre + new Vector2(-half.X, -half.Y), Vector2.Zero, 0f);
            q[1] = Qv(x, centre + new Vector2(half.X, -half.Y), new Vector2(1, 0), 0f);
            _rgba = bottom.ToRgba8();
            q[2] = Qv(x, centre + new Vector2(-half.X, half.Y), new Vector2(0, 1), 0f);
            q[3] = Qv(x, centre + new Vector2(half.X, half.Y), Vector2.One, 0f);
            _p.QuadCount += 4;
        }
        EndItem(c);
    }

    public void Label(Vector3 position, string text) => Label(position, text, default(LabelStyle));
    public void Label(Vector3 position, string text, LabelStyle style) => LabelAt(position, null, text, style);
    public void Label(Anchor position, string text, LabelStyle style) => LabelAt(position.Offset, Anc(position), text, style);

    private void LabelAt(Vector3 c, Anchor? anchor, string? text, in LabelStyle l) {
        if (string.IsNullOrEmpty(text)) { return; }
        if (!Ok(c)) { Reject(); return; }
        TextStyle t = l.Text;
        LabelGeometry g = LabelLayout.Compute(BitmapFont.Default, text, l);
        Vector2 shift = SafeOffset(t.OffsetPx);
        var style = new DrawStyle { Depth = t.Depth, XRayAlpha = t.XRayAlpha, Layer = t.Layer };
        Color4 colour = t.Color ?? Color4.White;
        if (!l.NoLeader && g.LeaderLength > 1f) {
            BeginItem(style with { Color = colour.WithAlpha(0.8f) }, StreamKind.Quads, ShaderKind.Color, true, false, anchor);
            Quad(c, new Vector2(1f, g.LeaderLength * 0.5f), Vector2.Zero, Vector2.One, shift + new Vector2(0, -g.LeaderLength * 0.5f), 0f);
            EndItem(c);
        }
        Color4 top = l.PlateTop ?? t.Background ?? PLATE, bottom = l.PlateBottom ?? top;
        uint border = g.Border > 0 ? l.Border!.Value.ToRgba8() : 0u, stripe = g.Stripe > 0 ? l.Stripe!.Value.ToRgba8() : 0u;
        if (top.A > 0 || bottom.A > 0 || border != 0 || stripe != 0) {
            PlateAt(c, anchor, style, shift + g.PlateCentre, g.PlateSize * 0.5f, top, bottom, border, stripe,
                    new Vector4(g.Corner, g.Border, g.Stripe, 0));
        }
        GlyphsAt(c, anchor, text, g.Size1, t.Align, shift + g.Line1, style with { Color = colour }, t.Outline ?? OUTLINE);
        if (g.Size2 > 0) {
            TextStyle s2 = l.SecondLineStyle;
            GlyphsAt(c, anchor, l.SecondLine!, g.Size2, t.Align, shift + g.Line2,
                     style with { Color = s2.Color ?? colour.WithAlpha(colour.A * 0.75f) }, s2.Outline ?? t.Outline ?? OUTLINE);
        }
    }

    // ---------------- volumes ----------------

    public void VolumeBox(Vector3 min, Vector3 max, DrawStyle style) {
        Color4 c = style.Color ?? Color4.Cyan;
        Box(min, max, Fill(style, c));
        WireBox(min, max, style with { Color = c });
    }

    public void VolumeSphere(Vector3 centre, float radius, DrawStyle style) {
        Color4 c = style.Color ?? Color4.Cyan;
        Sphere(centre, radius, Fill(style, c));
        WireSphere(centre, radius, style with { Color = c });
    }

    public void VolumeCylinder(Vector3 baseCentre, float radius, float height, DrawStyle style) {
        Color4 c = style.Color ?? Color4.Cyan;
        Cylinder(baseCentre, radius, height, Fill(style, c));
        WireCylinder(baseCentre, radius, height, style with { Color = c });
    }

    /// <summary>The translucent fill of a volume: 18 % of the colour's alpha, alpha-blended, both faces, no depth
    ///     write (so the far edges show through it).</summary>
    private static DrawStyle Fill(in DrawStyle s, Color4 c) => s with {
        Color = c.WithAlpha(c.A * 0.18f),
        Blend = BlendMode.Alpha,
        Cull = CullMode.None,
        Depth = s.Depth == DepthMode.TestWrite ? DepthMode.Test : s.Depth,
    };

    /// <summary>The camera before the first rendered frame.</summary>
    internal sealed class NullCamera : IDraw3DCamera {
        public static readonly NullCamera Instance = new();
        public bool IsValid => false;
        public SceneKind Kind => SceneKind.Other;
        public Matrix4x4 ViewProjection => Matrix4x4.Identity;
        public Vector3 Eye => Vector3.Zero;
        public Vector3 Forward => Vector3.UnitZ;
        public float Near => 1;
        public float Far => 1000;
        public float FovY => 1;
        public float Aspect => 16f / 9f;
        public Vector2 TargetSize => Vector2.Zero;
        public long Frame => 0;
        public long CutIndex => 0;
        public ScreenRect OutputRect => default;
        public bool WorldToScreen(Vector3 world, out Vector2 screenPx, out float depth) { screenPx = default; depth = 0; return false; }
        public bool ScreenToWorldRay(Vector2 screenPx, out Ray3 ray) { ray = default; return false; }
    }
}
