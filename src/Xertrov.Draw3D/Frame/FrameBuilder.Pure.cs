using Xertrov.Draw3D.Render;
using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Geometry;

namespace Xertrov.Draw3D.Frame;

/// <summary>What the debug readout shows per source or scene.</summary>
internal readonly record struct SourceStats(string Owner, string Kind, int Order, bool Disabled, int Items, int Vertices, double Microseconds);

/// <summary>Owns the consumers' contexts, frame sources and retained scenes, and builds one <see cref="FramePacket"/>
///     per rendered frame from them (design 4.2, plan task 7). <see cref="Build"/> runs on the game's main thread;
///     registration and disposal are safe from any thread.</summary>
internal sealed class FrameBuilder {
    private readonly object _lock = new();
    private readonly List<Entry> _entries = [];
    private Entry[] _snapshot = [];
    private bool _dirty;
    private long _registrations;
    private readonly Recorder _recorder = new();
    private readonly List<SourceStats> _stats = [];

    /// <summary>Receives one line per disabled source.</summary>
    public Action<string>? Log { get; set; }
    /// <summary>Vertex limit per frame (all sources together).</summary>
    public RecorderLimits Limits { get; set; } = RecorderLimits.Default;
    /// <summary>Texture and mesh ids (the backend's resource cache); null in tests without resources.</summary>
    public IResourceIds? Resources { get; set; }
    /// <summary>Stats of the last <see cref="Build"/> (main thread).</summary>
    public IReadOnlyList<SourceStats> Stats => _stats;
    /// <summary>Set to time each source (debug readout); off by default.</summary>
    public bool Timing { get; set; }

    public IDraw3DContext CreateContext(string owner, string modFolder) =>
        new Context(this, string.IsNullOrWhiteSpace(owner) ? "unnamed" : owner, modFolder ?? "");

    /// <summary>Whether any source or visible scene exists (a frame with none skips the build entirely). Refreshes the
    ///     snapshot when registrations changed, so a source added before the first build counts (main thread).</summary>
    public bool HasWork {
        get {
            foreach (Entry e in Snapshot()) { if (e.Active) { return true; } }
            return false;
        }
    }

    /// <summary>Runs every source and appends every visible retained object into <paramref name="target"/>
    ///     (main thread). A source that throws is rolled back and disabled.</summary>
    public void Build(FramePacket target, IDraw3DCamera camera, FrameInfo info) {
        Entry[] entries = Snapshot();
        _stats.Clear();
        long t0 = 0;
        foreach (Entry e in entries) {
            if (e.Disabled && !e.Removed) {
                _stats.Add(new SourceStats(e.Context.Owner, e is SourceEntry ? "source" : "scene", e.Order, true, 0, 0, 0));
                continue;
            }
            if (!e.Active) { continue; }
            if (Timing) { t0 = System.Diagnostics.Stopwatch.GetTimestamp(); }
            PacketMark mark = target.Mark();
            int items = target.ItemCount, verts = target.TotalVertices;
            switch (e) {
                case SourceEntry s:
                    _recorder.Begin(target, camera, info, Limits, Resources, s.Order);
                    try {
                        s.Draw(_recorder);
                    } catch (Exception ex) {
                        target.Rollback(mark);
                        s.Fail($"{ex.GetType().Name}: {ex.Message}");
                        Log?.Invoke($"frame source of '{s.Context.Owner}' threw and is disabled: {ex.GetType().Name}: {ex.Message}");
                    }
                    break;
                case SceneEntry sc:
                    sc.Scene.AppendTo(target, Limits);
                    break;
            }
            double us = Timing ? System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds : 0;
            _stats.Add(new SourceStats(e.Context.Owner, e is SourceEntry ? "source" : "scene", e.Order, e.Disabled,
                                       target.ItemCount - items, target.TotalVertices - verts, us));
        }
    }

    private Entry[] Snapshot() {
        if (!Volatile.Read(ref _dirty)) { return _snapshot; }
        lock (_lock) {
            _entries.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Registration.CompareTo(b.Registration));
            _snapshot = [.. _entries];
            _dirty = false;
            return _snapshot;
        }
    }

    private void AddEntry(Entry e) {
        lock (_lock) {
            e.Registration = ++_registrations;
            _entries.Add(e);
            _dirty = true;
        }
    }

    private void RemoveEntry(Entry e) {
        lock (_lock) {
            if (_entries.Remove(e)) { _dirty = true; }
        }
    }

    private void Resort() { lock (_lock) { _dirty = true; } }

    // ---------------- entries ----------------

    internal abstract class Entry {
        public required Context Context { get; init; }
        public long Registration;
        public volatile bool Disabled;
        public volatile bool Removed;
        public abstract int Order { get; }
        public virtual bool Active => !Disabled && !Removed;
    }

    internal sealed class SourceEntry : Entry, IDraw3DSourceHandle {
        public required Action<IDraw3DFrame> Draw { get; init; }
        public required int SourceOrder { get; init; }
        public override int Order => SourceOrder;
        private volatile string? _reason;
        bool IDraw3DSourceHandle.Disabled => Disabled || Removed;
        public string? DisabledReason => _reason;
        public void Fail(string reason) { _reason ??= reason; Disabled = true; }
        public void Dispose() {
            if (Removed) { return; }
            _reason ??= "removed";
            Removed = true;
            Context.Builder.RemoveEntry(this);
        }
    }

    internal sealed class SceneEntry : Entry {
        public required Scene Scene { get; init; }
        public override int Order => Scene.Order;
        public override bool Active => base.Active && Scene.Visible;
    }

    // ---------------- context ----------------

    internal sealed class Context(FrameBuilder builder, string owner, string modFolder) : IDraw3DContext {
        private readonly List<IDisposable> _owned = [];
        private bool _disposed;
        public FrameBuilder Builder => builder;
        public string Owner => owner;
        public string ModFolder => modFolder;

        public IDraw3DSourceHandle AddFrameSource(Action<IDraw3DFrame> draw) => AddFrameSource(draw, 0);

        public IDraw3DSourceHandle AddFrameSource(Action<IDraw3DFrame> draw, int order) {
            ArgumentNullException.ThrowIfNull(draw);
            var e = new SourceEntry { Context = this, Draw = draw, SourceOrder = order };
            Own(e);
            builder.AddEntry(e);
            return e;
        }

        public IDraw3DScene CreateScene() {
            var scene = new Scene(this);
            Own(scene);
            builder.AddEntry(scene.Entry);
            return scene;
        }

        public IDraw3DTexture LoadTexture(string path) => LoadTexture(path, default);
        private IResourceFactory Factory => (IResourceFactory?)builder.Resources ?? throw new InvalidOperationException("resource loader unavailable");
        public IDraw3DTexture LoadTexture(string path, TextureOptions options) => OwnResource(() => Factory.LoadTexture(Owner, ModFolder, path, options));
        public IDraw3DTexture CreateTexture(TextureData data) => OwnResource(() => Factory.CreateTexture(Owner, data));
        public IDraw3DMesh CreateMesh(MeshData data) => OwnResource(() => Factory.CreateMesh(Owner, data));

        private T OwnResource<T>(Func<T> create) where T : class, IDisposable {
            lock (_owned) {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _owned.RemoveAll(static d => d is ResourceHandle { Disposed: true });
                T resource = create();
                _owned.Add(resource);
                return resource;
            }
        }

        private void Own(IDisposable d) {
            lock (_owned) {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _owned.Add(d);
            }
        }

        public void Dispose() {
            IDisposable[] all;
            lock (_owned) {
                if (_disposed) { return; }
                _disposed = true;
                all = [.. _owned];
                _owned.Clear();
            }
            foreach (IDisposable d in all) { d.Dispose(); }
        }
    }

    // ---------------- retained scenes ----------------

    /// <summary>A retained scene: objects record once into their own packet; <see cref="AppendTo"/> copies them into
    ///     each frame's packet with the object's transform and tint applied (CPU, v1).</summary>
    internal sealed class Scene : IDraw3DScene {
        private readonly Context _context;
        private readonly List<RetainedObject> _objects = [];
        private RetainedObject[] _snapshot = [];
        private int _order;
        private volatile bool _visible = true;
        private bool _dirty;
        public SceneEntry Entry { get; }
        public IResourceIds? Resources => _context.Builder.Resources;

        public Scene(Context context) {
            _context = context;
            Entry = new SceneEntry { Context = context, Scene = this };
        }

        public bool Visible { get => _visible; set => _visible = value; }

        public int Order {
            get => Volatile.Read(ref _order);
            set { Volatile.Write(ref _order, value); _context.Builder.Resort(); }
        }

        public IDraw3DObject Add(Action<IDraw3DFrame> build) {
            ArgumentNullException.ThrowIfNull(build);
            var o = new RetainedObject(this);
            o.Rebuild(build);
            lock (_objects) {
                ObjectDisposedException.ThrowIf(Entry.Removed, this);
                _objects.Add(o);
                _dirty = true;
            }
            return o;
        }

        public void Remove(RetainedObject o) {
            lock (_objects) {
                if (_objects.Remove(o)) { _dirty = true; }
            }
        }

        public void AppendTo(FramePacket target, RecorderLimits limits) {
            RetainedObject[] objects;
            lock (_objects) {
                if (_dirty) { _snapshot = [.. _objects]; _dirty = false; }
                objects = _snapshot;
            }
            foreach (RetainedObject o in objects) { o.AppendTo(target, limits, Order); }
        }

        public void Dispose() {
            if (Entry.Removed) { return; }
            Entry.Removed = true;
            _context.Builder.RemoveEntry(Entry);
            RetainedObject[] all;
            lock (_objects) { all = [.. _objects]; _objects.Clear(); _dirty = true; }
            foreach (RetainedObject o in all) { o.Dispose(); }
        }
    }

    /// <summary>A retained object: its own recorded packet plus a transform, tint and visibility.</summary>
    internal sealed class RetainedObject : IDraw3DObject {
        private readonly Scene? _scene;
        private readonly object _lock = new();
        private FramePacket _recorded = new();
        private Matrix4x4 _transform = Matrix4x4.Identity;
        private Color4 _tint = Color4.White;
        private volatile bool _visible = true;
        private bool _disposed;
        private int _version;

        internal RetainedObject(Scene scene) { _scene = scene; }

        /// <summary>An object outside a scene (tests).</summary>
        internal RetainedObject() { }

        /// <summary>Increments on every <see cref="Rebuild"/>.</summary>
        public int Version => Volatile.Read(ref _version);

        public Matrix4x4 Transform {
            get { lock (_lock) { return _transform; } }
            set { lock (_lock) { _transform = value; } }
        }

        public bool Visible { get => _visible; set => _visible = value; }

        public Color4 Tint {
            get { lock (_lock) { return _tint; } }
            set { lock (_lock) { _tint = value; } }
        }

        public void Rebuild(Action<IDraw3DFrame> build) {
            ArgumentNullException.ThrowIfNull(build);
            var packet = new FramePacket { Retained = true };
            var r = new Recorder();
            r.Begin(packet, Recorder.NullCamera.Instance, default, RecorderLimits.Default, _scene?.Resources, 0);
            build(r);
            lock (_lock) {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _recorded = packet;
            }
            Interlocked.Increment(ref _version);
        }

        /// <summary>Copies the recorded geometry into <paramref name="target"/>: positions through the transform
        ///     (anchored geometry: rotation and scale only), item tints multiplied by the object's tint.</summary>
        public void AppendTo(FramePacket target, RecorderLimits limits, int order) {
            if (!_visible) { return; }
            FramePacket src;
            Matrix4x4 t;
            Color4 tint;
            lock (_lock) {
                if (_disposed) { return; }
                src = _recorded;
                t = _transform;
                tint = _tint;
            }
            if (target.TotalVertices + src.TotalVertices > limits.MaxVertices) {
                target.Dropped += src.TotalVertices;
                return;
            }
            bool identity = t.IsIdentity;
            int lineBase = target.LineCount / 4, quadBase = target.QuadCount / 4, triBase = target.TriCount;
            Span<int> anchorMap = stackalloc int[Recorder.MAX_ANCHORS];   // the table never holds more (no per-frame allocation)
            int anchorsBefore = target.AnchorCount;
            for (int i = 0; i < src.AnchorCount; i++) {
                anchorMap[i] = AnchorSlot(target, src.Anchors[i]);
                if (anchorMap[i] < 0) {          // the frame's anchor table is full: skip the whole object
                    target.AnchorCount = anchorsBefore;
                    target.Rejected++;
                    return;
                }
            }

            FramePacket.Grow(ref target.Lines, target.LineCount + src.LineCount);
            for (int i = 0; i < src.LineCount; i++) {
                LineVert v = src.Lines[i];
                bool anchored = v.Anchor >= 0;
                if (!identity) { v.P = Xf(v.P, t, anchored); v.Other = Xf(v.Other, t, anchored); }
                v.Anchor = anchored ? anchorMap[(int)v.Anchor] : v.Anchor;
                target.Lines[target.LineCount++] = v;
            }
            FramePacket.Grow(ref target.Quads, target.QuadCount + src.QuadCount);
            for (int i = 0; i < src.QuadCount; i++) {
                QuadVert v = src.Quads[i];
                bool anchored = v.Anchor >= 0;
                if (!identity) { v.Centre = Xf(v.Centre, t, anchored); }
                v.Anchor = anchored ? anchorMap[(int)v.Anchor] : v.Anchor;
                target.Quads[target.QuadCount++] = v;
            }
            FramePacket.Grow(ref target.Tris, target.TriCount + src.TriCount);
            for (int i = 0; i < src.TriCount; i++) {
                MeshVert v = src.Tris[i];
                bool anchored = v.Anchor >= 0;
                if (!identity) { v.P = Xf(v.P, t, anchored); v.N = Shapes.SafeNormal(Vector3.TransformNormal(v.N, t), GameSpace.Up); }
                v.Anchor = anchored ? anchorMap[(int)v.Anchor] : v.Anchor;
                target.Tris[target.TriCount++] = v;
            }
            FramePacket.Grow(ref target.Items, target.ItemCount + src.ItemCount);
            for (int i = 0; i < src.ItemCount; i++) {
                DrawItem item = src.Items[i];
                item.First += item.Key.Stream switch {
                    StreamKind.Lines => lineBase, StreamKind.Quads => quadBase, StreamKind.Triangles => triBase, _ => 0,
                };
                IResourceIds? ids = _scene?.Resources;
                if (item.Texture >= 0) {
                    item.Texture = ids?.TextureId(target, src.Textures[item.Texture] as IDraw3DTexture) ?? -1;
                    if (item.Texture < 0) { continue; }
                }
                if (item.Mesh >= 0) {
                    item.Mesh = ids?.MeshId(target, (IDraw3DMesh)src.Meshes[item.Mesh]) ?? -1;
                    if (item.Mesh < 0) { continue; }
                    Matrix4x4 meshTransform = t;
                    if (item.Anchor >= 0) { meshTransform.Translation = Vector3.Zero; }
                    item.Transform *= meshTransform;
                }
                bool anchored = item.Anchor >= 0;
                item.Anchor = anchored ? anchorMap[item.Anchor] : -1;
                if (!identity) {
                    item.Centre = Xf(item.Centre, t, anchored);
                    if (item.Plane != Vector3.Zero) { item.Plane = Shapes.SafeNormal(Vector3.TransformNormal(item.Plane, t), item.Plane); }
                }
                item.Tint = Mul(item.Tint, tint);
                item.Order = order;
                item.Sequence = target.NextSequence++;   // the frame's order, not the object's own recording order
                target.Items[target.ItemCount++] = item;
            }
        }

        private static Vector3 Xf(Vector3 p, in Matrix4x4 t, bool anchored) =>
            anchored ? Vector3.TransformNormal(p, t) : Vector3.Transform(p, t);

        private static Color4 Mul(Color4 a, Color4 b) => Color4.Rgba(a.R * b.R, a.G * b.G, a.B * b.B, a.A * b.A);

        private static int AnchorSlot(FramePacket p, Anchor a) {
            for (int i = 0; i < p.AnchorCount; i++) { if (p.Anchors[i] == a) { return i; } }
            if (p.AnchorCount >= Recorder.MAX_ANCHORS) { return -1; }
            FramePacket.Grow(ref p.Anchors, p.AnchorCount + 1);
            p.Anchors[p.AnchorCount] = a;
            return p.AnchorCount++;
        }

        public void Dispose() {
            lock (_lock) {
                if (_disposed) { return; }
                _disposed = true;
            }
            _scene?.Remove(this);
        }
    }
}
