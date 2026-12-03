using System.Numerics;
using Xunit;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Frame;
using Xertrov.Draw3D.Geometry;
using Xertrov.Draw3D.Render;

namespace Xertrov.Draw3D.Tests;

public sealed class ResourceTests {
    [Fact]
    public void relative_paths_resolve_against_consumer_folder() {
        string modFolder = Path.GetFullPath("other-mod-folder");
        string absolute = Path.GetFullPath("share/icon.png");
        Assert.Equal(Path.Combine(modFolder, "assets", "icon.png"), ResourcePaths.Resolve(modFolder, "assets/icon.png"));
        Assert.Equal(absolute, ResourcePaths.Resolve(modFolder, absolute));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void texture_release_waits_for_queued_packets(bool stale) {
        using var texture = new TextureHandle(default);
        var stub = new Payload();
        texture.Publish(stub, 2, 1);
        var pool = new PacketPool();
        FramePacket packet = pool.Rent();
        Assert.Equal(0, ResourceIds.Shared.TextureId(packet, texture));
        Assert.Equal(0, ResourceIds.Shared.TextureId(packet, texture));
        Assert.Single(packet.Textures);
        pool.Queued(packet, 30);
        texture.Dispose();
        Assert.False(texture.IsReady);
        Assert.Equal(0, stub.Releases);
        if (stale) {
            pool.ReclaimStale(32);
            Assert.Equal(0, stub.Releases);
            pool.ReclaimStale(33);
        } else { Assert.Same(packet, pool.TakeForRender(packet.Serial)); pool.Rendered(packet); }
        Assert.Equal(1, stub.Releases);
    }

    [Fact]
    public void disposed_texture_rejects_worker_publication_and_releases_payload_once() {
        var texture = new TextureHandle(default);
        texture.Dispose();
        var payload = new Payload();
        texture.Publish(payload, 2, 1);
        Assert.False(texture.IsReady);
        Assert.Equal(1, payload.Releases);
        texture.Dispose();
        Assert.Equal(1, payload.Releases);
    }

    [Fact]
    public void recorder_resolves_ready_texture_ids_and_skips_unavailable_draws() {
        var packet = new FramePacket();
        var recorder = new Recorder();
        using var waiting = new TextureHandle(default);
        using var ready = new TextureHandle(default);
        ready.Publish(new Payload(), 4, 2);
        recorder.Begin(packet, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ResourceIds.Shared, 0);
        Vector3 p = new(1, 2, 3);
        recorder.Icon(p, waiting, 16, default);
        Assert.Equal(0, packet.ItemCount);
        recorder.Icon(p, ready, 16, default);
        Assert.Equal(1, packet.ItemCount);
        Assert.Equal(0, packet.Items[0].Texture);
        Assert.Equal(ShaderKind.Textured, packet.Items[0].Key.Shader);
        packet.Reset();
    }

    [Fact]
    public void marker_with_a_loading_icon_draws_the_diamond() {
        // texture review N1/F2: a marker whose icon is not ready keeps its head (the default diamond)
        var packet = new FramePacket();
        var recorder = new Recorder();
        using var loading = new TextureHandle(default);
        recorder.Begin(packet, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ResourceIds.Shared, 0);
        recorder.Marker(Vector3.Zero, default(MarkerStyle));
        int plain = packet.ItemCount;
        packet.Reset();
        recorder.Begin(packet, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ResourceIds.Shared, 0);
        recorder.Marker(Vector3.Zero, new MarkerStyle { Icon = loading });
        Assert.Equal(plain, packet.ItemCount);
        Assert.All(packet.Items.AsSpan(0, packet.ItemCount).ToArray(), it => Assert.Equal(-1, it.Texture));
        packet.Reset();
    }

    [Fact]
    public void a_loading_mesh_is_skipped_without_counting_rejected() {
        // texture review N2/F2: a mesh that is still loading is not bad input
        var packet = new FramePacket();
        var recorder = new Recorder();
        using var loading = new MeshHandle(MeshTopology.Triangles);
        recorder.Begin(packet, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ResourceIds.Shared, 0);
        recorder.Mesh(loading, Matrix4x4.Identity, default);
        recorder.WireMesh(loading, Matrix4x4.Identity, default);
        Assert.Equal(0, packet.ItemCount);
        Assert.Equal(0, packet.Rejected);
        packet.Reset();
    }

    [Fact]
    public void mesh_defaults_flat_normals_white_zero_uv() {
        var data = new MeshData {
            Positions = new Vector3[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ },
            Indices = new int[] { 0, 1, 2, 0, 3, 1 },
        };
        PreparedMesh mesh = PreparedMesh.Build(data);
        Assert.Equal(6, mesh.Vertices.Length);
        Assert.Equal(new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY }, mesh.Vertices.Select(v => v.N));
        Assert.All(mesh.Vertices, v => {
            Assert.Equal(0xFFFFFFFFu, v.Rgba);
            Assert.Equal(Vector2.Zero, v.Uv);
            Assert.Equal(Pack.NO_ANCHOR, v.Anchor);
        });
    }

    [Theory]
    [InlineData(3)]
    [InlineData(-1)]
    public void mesh_rejects_out_of_range_indices(int invalid) {
        var data = new MeshData { Positions = new Vector3[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }, Indices = new[] { 0, 1, invalid } };
        Assert.Throws<ArgumentException>(() => PreparedMesh.Build(data));
    }

    [Fact]
    public void terminal_failure_prevents_an_inflight_upload_from_publishing() {
        using var texture = new TextureHandle(default);
        Assert.True(texture.Fail("draw3d renderer unavailable: test failure"));
        var payload = new Payload();
        texture.Publish(payload, 1, 1);
        Assert.Equal("draw3d renderer unavailable: test failure", texture.Error);
        Assert.False(texture.IsReady);
        Assert.Equal(1, payload.Releases);
    }

    [Fact]
    public void late_callback_cannot_release_a_new_generations_texture() {
        using var tex = new TextureHandle(default);
        var payload = new Payload(); tex.Publish(payload, 1, 1);
        var pool = new PacketPool(); var p = pool.Rent();
        long old = p.Serial;
        Assert.Equal(0, ResourceIds.Shared.TextureId(p, tex)); pool.Queued(p, 10);
        pool.ReclaimStale(13); Assert.Same(p, pool.Rent());
        Assert.Equal(0, ResourceIds.Shared.TextureId(p, tex)); pool.Queued(p, 13);
        tex.Dispose(); Assert.Null(pool.TakeForRender(old)); Assert.Equal(0, payload.Releases);
        Assert.Same(p, pool.TakeForRender(p.Serial)); pool.Rendered(p); Assert.Equal(1, payload.Releases);
    }

    [Fact]
    public void overlay_drawing_holds_texture_through_stale_reclaim() {
        using var tex = new TextureHandle(default);
        var payload = new Payload(); tex.Publish(payload, 1, 1);
        var pool = new PacketPool(); var p = pool.Rent();
        Assert.Equal(0, ResourceIds.Shared.TextureId(p, tex)); pool.Queued(p, 10);
        Assert.Same(p, pool.TakeForRender(p.Serial)); Assert.True(pool.HoldForOverlay(p));
        Assert.True(pool.BeginOverlay(p)); tex.Dispose(); pool.ReclaimStale(100);
        Assert.Equal(0, payload.Releases); pool.OverlayDone(p); Assert.Equal(1, payload.Releases);
    }

    [Fact]
    public void point_ignores_loading_and_ready_style_textures() {
        using var tex = new TextureHandle(default);
        var r = new Recorder(); var p = new FramePacket();
        r.Begin(p, Recorder.NullCamera.Instance, default, RecorderLimits.Default, ResourceIds.Shared, 0);
        var style = new DrawStyle { Texture = tex, Softness = 0.5f };
        r.Point(new Vector3(1, 2, 3), style);
        Assert.Equal(1, p.ItemCount);
        tex.Publish(new Payload(), 1, 1);
        r.Point(new Vector3(3, 2, 1), style);
        Assert.Empty(p.Textures);
        Assert.Equal(-1, p.Items[0].Texture);
        Assert.Equal(0.5f, p.Items[0].Softness);
    }

    [Fact]
    public void retained_anchored_mesh_ignores_object_translation() {
        var r = new FrameBuilder { Resources = ResourceIds.Shared };
        using var c = r.CreateContext("test", "");
        using var scene = c.CreateScene();
        using var mesh = new MeshHandle(MeshTopology.Triangles);
        mesh.Complete(new MeshPayload());
        using var item = scene.Add(f => {
            f.PushAnchor(Anchor.Player()); f.Mesh(mesh, Matrix4x4.CreateTranslation(2, 0, 0), default); f.PopAnchor();
        });
        item.Transform = Matrix4x4.CreateScale(3) * Matrix4x4.CreateTranslation(10, 0, 0);
        var p = new FramePacket(); r.Build(p, Recorder.NullCamera.Instance, default);
        Assert.Equal(1, p.ItemCount); Assert.Equal(0, p.Items[0].Anchor);
        Assert.Equal(new Vector3(6, 0, 0), p.Items[0].Transform.Translation);
        p.Reset();
    }

    private sealed class MeshPayload : IMeshPayload {
        public PreparedMesh Geometry => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class Payload : IDisposable {
        public int Releases { get; private set; }
        public void Dispose() => Releases++;
    }
}
