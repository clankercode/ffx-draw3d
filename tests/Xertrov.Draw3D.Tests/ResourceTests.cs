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
        } else { pool.Rendered(packet); }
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

    private sealed class Payload : IDisposable {
        public int Releases { get; private set; }
        public void Dispose() => Releases++;
    }
}
