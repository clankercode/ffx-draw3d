using System.Numerics;
using System.Runtime.InteropServices;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Game;
using Xertrov.Draw3D.Maths;
using Xunit;

namespace Xertrov.Draw3D.Tests;

public unsafe class GameGlueTests {
    [Fact]
    public void scan_finds_fn_among_records_and_ignores_nulls() {
        // records: {data*, block, size, flags, fn}
        nint* a = (nint*)NativeMemory.AllocZeroed(5, (nuint)sizeof(nint));
        nint* b = (nint*)NativeMemory.AllocZeroed(5, (nuint)sizeof(nint));
        try {
            *(nint*)((byte*)a + DelegationScan.RECORD_FN) = 0x1111;
            *(nint*)((byte*)b + DelegationScan.RECORD_FN) = 0x2222;
            nint[] records = [0, (nint)a, (nint)b];
            Assert.True(DelegationScan.Contains(records, 0x2222));
            Assert.False(DelegationScan.Contains(records, 0x3333));
            Assert.False(DelegationScan.Contains([], 0x2222));
        } finally {
            NativeMemory.Free(a);
            NativeMemory.Free(b);
        }
    }

    private sealed class FakeMemory : IGameMemory {
        public readonly Dictionary<nint, nint> Pointers = [];
        public readonly Dictionary<nint, byte> Bytes = [];
        public readonly Dictionary<nint, Vector3> Vectors = [];
        public nint Pointer(nint address) => Pointers.GetValueOrDefault(address);
        public byte Byte(nint address) => Bytes.GetValueOrDefault(address);
        public readonly Dictionary<nint, float> Floats = [];
        public Vector3 Vector(nint address) => Vectors.TryGetValue(address, out Vector3 v) ? v : new Vector3(float.NaN);
        public float Float(nint address) => Floats.TryGetValue(address, out float f) ? f : float.NaN;
    }

    [Fact]
    public void scene_views_are_on_the_render_target_itself() {
        // research section 8 (createViews 0x00591460, bindRenderTargets 0x0058c830): render target rt (kind byte
        // [rt+4] == 0, 2D) -> RTV [rt+0x10], DSV [rt+0x14]; [rt] is the texture, not a level of indirection. The first
        // live run read [[rt]+0x10] and found no view in any frame.
        var mem = new FakeMemory();
        const nint pm = 0x1000, colour = 0x2000, depth = 0x3000, texture = 0x4000;
        mem.Pointers[colour] = texture; mem.Pointers[colour + 0x10] = 0xC0FFEE;
        mem.Pointers[texture + 0x10] = 0xBAD;           // a texture field: must not be read as the view
        mem.Pointers[pm + 0x90] = depth; mem.Pointers[depth + 0x14] = 0xDE9;
        Assert.Equal((nint)0xC0FFEE, SceneTargets.ColourView(mem, colour));
        Assert.Equal((nint)0xDE9, SceneTargets.DepthView(mem, pm));
        Assert.False(SceneTargets.Multisampled(mem, colour));
        mem.Bytes[colour + 5] = 1;                       // MSAA on: views are TEXTURE2DMS (review r1 S1)
        Assert.True(SceneTargets.Multisampled(mem, colour));
        Assert.False(SceneTargets.Multisampled(mem, 0));
        mem.Bytes[colour + 4] = 2;                       // a cube target: its views are per face, not used
        Assert.Equal((nint)0, SceneTargets.ColourView(mem, colour));
        Assert.Equal((nint)0, SceneTargets.ColourView(mem, 0));
        Assert.Equal((nint)0, SceneTargets.DepthView(mem, 0));
        mem.Pointers.Remove(pm + 0x90);
        Assert.Equal((nint)0, SceneTargets.DepthView(mem, pm));
    }

    [Fact]
    public void battle_anchors_last_through_the_end_but_not_the_load() {
        // g_BtlStatus (research battle-phase section 5): load 4..0x22, fight 1/2, end 0x17..0x21 (an escape: 1, 2, 0x1f, 0)
        var latch = new BattleActorsLatch();
        Assert.False(latch.Update(0));
        Assert.False(latch.Update(0x0C));     // loading: the slots may hold the last battle's actors
        Assert.False(latch.Update(0x22));
        Assert.True(latch.Update(1));
        Assert.True(latch.Update(2));
        Assert.True(latch.Update(0x1F));      // the escape fade: actors still on screen
        Assert.True(latch.Update(0x17));
        Assert.False(latch.Update(0));        // the field is back
        Assert.False(latch.Update(0x1F));     // a new battle's load reusing an end value: not yet fought
        Assert.True(latch.Update(1));
    }

    [Fact]
    public void anchors_prefer_the_drawn_root_position() {
        // the root matrix row 3 is the root Ch_DrawMain submits; +0x0C is the simulated position
        var mem = new FakeMemory();
        mem.Vectors[0x5000 + GameAddresses.ACTOR_POS] = new Vector3(1, 2, 3);
        mem.Vectors[0x5000 + GameAddresses.ACTOR_DRAWN_POS] = new Vector3(1.5f, 2, 3.5f);
        mem.Floats[0x5000 + GameAddresses.ACTOR_DRAWN_W] = 1f;
        var t = new ActorTables(0x5000, 0, 0, 0, false);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Player(), out Vector3 p));
        Assert.Equal(new Vector3(1.5f, 2, 3.5f), p);
        mem.Floats[0x5000 + GameAddresses.ACTOR_DRAWN_W] = 0f;          // not a plain translation row: the tick position
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Player(), out p));
        Assert.Equal(new Vector3(1, 2, 3), p);
    }

    /// <summary>Lays out a drawn instance the way the game does (live, room 123): actor +0x830 -> list {count, array},
    ///     array[0] -> mesh, mesh +4 -> a 3x4 world block whose floats 8..10 are the translation with x negated.</summary>
    private static void DrawnMesh(FakeMemory mem, nint actor, Vector3 drawn, uint count = 1, int skip = 0) {
        nint list = actor + 0x10000, array = list + 0x100, mesh = list + 0x200, world = list + 0x300;
        mem.Pointers[actor + GameAddresses.ACTOR_INSTANCES] = list;
        mem.Pointers[list] = (nint)count;
        mem.Pointers[list + 4] = array;
        mem.Pointers[array] = mesh;
        mem.Pointers[mesh + GameAddresses.MESH_WORLD] = world;
        mem.Vectors[world + GameAddresses.WORLD_TRANSLATION] = new Vector3(-drawn.X, drawn.Y, drawn.Z);
        _ = skip;
    }

    [Fact]
    public void anchors_follow_the_drawn_instance_between_ticks() {
        // live (instance 27, room 123, fixed 60 fps): walking, the drawn mesh trails the root by half a step; at rest
        // the three agree. The drawn instance is where the model is on screen.
        var mem = new FakeMemory();
        const nint ACTOR = 0x5000;
        mem.Vectors[ACTOR + GameAddresses.ACTOR_POS] = new Vector3(-459.91f, 0, 33.59f);
        mem.Vectors[ACTOR + GameAddresses.ACTOR_DRAWN_POS] = new Vector3(-459.91f, 0, 31.70f);
        mem.Floats[ACTOR + GameAddresses.ACTOR_DRAWN_W] = 1f;
        DrawnMesh(mem, ACTOR, new Vector3(-459.91f, 0, 27.65f));
        var t = new ActorTables(ACTOR, 0, 0, 0, false);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Player(), out Vector3 p));
        Assert.Equal(new Vector3(-459.91f, 0, 27.65f), p);
    }

    [Fact]
    public void drawn_instance_falls_back_to_the_root_when_unusable() {
        var mem = new FakeMemory();
        const nint ACTOR = 0x5000;
        Vector3 root = new(10, -2, 30);
        mem.Vectors[ACTOR + GameAddresses.ACTOR_DRAWN_POS] = root;
        mem.Floats[ACTOR + GameAddresses.ACTOR_DRAWN_W] = 1f;
        var t = new ActorTables(ACTOR, 0, 0, 0, false);
        // no instance list
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Player(), out Vector3 p));
        Assert.Equal(root, p);
        // an empty list, a list with a silly count, a non-finite translation, a translation far from the root
        foreach (Action<FakeMemory> bad in new Action<FakeMemory>[] {
            m => DrawnMesh(m, ACTOR, new Vector3(11, -2, 30), count: 0),
            m => DrawnMesh(m, ACTOR, new Vector3(11, -2, 30), count: 100000),
            m => DrawnMesh(m, ACTOR, new Vector3(float.NaN, 0, 0)),
            m => DrawnMesh(m, ACTOR, root + new Vector3(40, 0, 0)),         // too far for interpolation lag
            m => DrawnMesh(m, ACTOR, root + GameSpace.Up * 15),             // a model part (a head mesh first)
        }) {
            var m = new FakeMemory();
            m.Vectors[ACTOR + GameAddresses.ACTOR_DRAWN_POS] = root;
            m.Floats[ACTOR + GameAddresses.ACTOR_DRAWN_W] = 1f;
            bad(m);
            Assert.True(AnchorResolver.Resolve(m, t, Anchor.Player(), out p));
            Assert.Equal(root, p);
        }
        // the high bit of the count is a flag, not part of the count
        var f = new FakeMemory();
        f.Vectors[ACTOR + GameAddresses.ACTOR_DRAWN_POS] = root;
        f.Floats[ACTOR + GameAddresses.ACTOR_DRAWN_W] = 1f;
        DrawnMesh(f, ACTOR, new Vector3(11, -2, 30), count: 0x80000001);
        Assert.True(AnchorResolver.Resolve(f, t, Anchor.Player(), out p));
        Assert.Equal(new Vector3(11, -2, 30), p);
    }

    [Fact]
    public void actor_at_resolves_a_slot_pointer_inside_the_array_and_in_use() {
        var mem = new FakeMemory();
        const nint ARRAY = 0x9000;
        nint chr = ARRAY + 3 * GameAddresses.ACTOR_SIZE;
        mem.Bytes[chr + GameAddresses.ACTOR_IN_USE] = 1;
        mem.Vectors[chr + GameAddresses.ACTOR_POS] = new Vector3(7, 8, 9);
        var t = new ActorTables(0, ARRAY, 8, 0, false);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(chr, Vector3.Zero), out Vector3 p));
        Assert.Equal(new Vector3(7, 8, 9), p);
        mem.Bytes[chr + GameAddresses.ACTOR_IN_USE] = 0;                  // freed slot: absent
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(chr, Vector3.Zero), out _));
        mem.Bytes[chr + GameAddresses.ACTOR_IN_USE] = 1;
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(chr + 4, Vector3.Zero), out _));           // not a slot start
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(ARRAY + 8 * GameAddresses.ACTOR_SIZE, Vector3.Zero), out _));  // past the count
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(ARRAY - GameAddresses.ACTOR_SIZE, Vector3.Zero), out _));      // before the array
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.ActorAt(0, Vector3.Zero), out _));
    }

    [Fact]
    public void actor_index_anchor_needs_the_slot_in_use() {
        var mem = new FakeMemory();
        const nint ARRAY = 0x9000;
        mem.Vectors[ARRAY + 2 * GameAddresses.ACTOR_SIZE + GameAddresses.ACTOR_POS] = new Vector3(4, 5, 6);
        var t = new ActorTables(0, ARRAY, 8, 0, false);
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Actor(2, Vector3.Zero), out _));
        mem.Bytes[ARRAY + 2 * GameAddresses.ACTOR_SIZE + GameAddresses.ACTOR_IN_USE] = 1;
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Actor(2, Vector3.Zero), out _));
    }

    [Fact]
    public void player_anchor_resolves_in_the_field() {
        var mem = new FakeMemory();
        mem.Vectors[0x5000 + GameAddresses.ACTOR_POS] = new Vector3(1, 2, 3);
        var t = new ActorTables(0x5000, 0, 0, 0, false);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Player(), out Vector3 p));
        Assert.Equal(new Vector3(1, 2, 3), p);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.PartyMember(0, Vector3.Zero), out _));
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.PartyMember(1, Vector3.Zero), out _));
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Enemy(0, Vector3.Zero), out _));
    }

    [Fact]
    public void missing_player_resolves_to_absent() {
        var mem = new FakeMemory();
        Span<Vector4> pos = stackalloc Vector4[1];
        AnchorResolver.Resolve(mem, new ActorTables(0, 0, 0, 0, false), [Anchor.Player()], pos);
        Assert.Equal(0f, pos[0].W);
    }

    [Fact]
    public void battle_slots_need_in_battle_and_an_actor() {
        var mem = new FakeMemory();
        const nint CHRS = 0x100000;
        nint enemy0 = CHRS + GameAddresses.BTL_ENEMY_FIRST * GameAddresses.CHR_SIZE;
        nint party1 = CHRS + 1 * GameAddresses.CHR_SIZE;
        mem.Bytes[enemy0 + GameAddresses.CHR_IN_BATTLE] = 1;
        mem.Pointers[enemy0 + GameAddresses.CHR_ACTOR] = 0x7000;
        mem.Vectors[0x7000 + GameAddresses.ACTOR_POS] = new Vector3(9, 8, 7);
        mem.Pointers[party1 + GameAddresses.CHR_ACTOR] = 0x7100;   // present actor but not in battle
        mem.Vectors[0x7100 + GameAddresses.ACTOR_POS] = new Vector3(1, 1, 1);
        var t = new ActorTables(0x5000, 0, 0, CHRS, true);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Enemy(0, Vector3.Zero), out Vector3 e));
        Assert.Equal(new Vector3(9, 8, 7), e);
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.PartyMember(1, Vector3.Zero), out _));
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Enemy(GameAddresses.BTL_ENEMY_COUNT, Vector3.Zero), out _));
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Enemy(-1, Vector3.Zero), out _));
    }

    [Fact]
    public void field_actor_index_is_bounds_checked() {
        var mem = new FakeMemory();
        mem.Vectors[0x9000 + 2 * GameAddresses.ACTOR_SIZE + GameAddresses.ACTOR_POS] = new Vector3(4, 5, 6);
        mem.Bytes[0x9000 + 2 * GameAddresses.ACTOR_SIZE + GameAddresses.ACTOR_IN_USE] = 1;
        var t = new ActorTables(0, 0x9000, 3, 0, false);
        Assert.True(AnchorResolver.Resolve(mem, t, Anchor.Actor(2, Vector3.Zero), out Vector3 p));
        Assert.Equal(new Vector3(4, 5, 6), p);
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Actor(3, Vector3.Zero), out _));
        Assert.False(AnchorResolver.Resolve(mem, t, Anchor.Actor(-1, Vector3.Zero), out _));
    }

    [Fact]
    public void non_finite_actor_position_is_absent() {
        var mem = new FakeMemory();
        mem.Vectors[0x5000 + GameAddresses.ACTOR_POS] = new Vector3(float.NaN, 0, 0);
        Assert.False(AnchorResolver.Resolve(mem, new ActorTables(0x5000, 0, 0, 0, false), Anchor.Player(), out _));
    }

    [Theory]
    [InlineData(1920, 1080, 16f / 9f, 0, 0, 1920, 1080)]
    [InlineData(2560, 1080, 16f / 9f, 320, 0, 1920, 1080)]
    [InlineData(1920, 1200, 16f / 9f, 0, 60, 1920, 1080)]
    [InlineData(2560, 1080, 2560f / 1080f, 0, 0, 2560, 1080)]
    public void letterbox_matches_the_games_output_rect(float w, float h, float aspect, float x, float y, float rw, float rh) {
        ScreenRect r = SnapshotCamera.Letterbox(new Vector2(w, h), aspect);
        Assert.Equal(x, r.X, 2);
        Assert.Equal(y, r.Y, 2);
        Assert.Equal(rw, r.Width, 2);
        Assert.Equal(rh, r.Height, 2);
    }

    [Fact]
    public void a_stale_window_explains_the_widerscreen_resize_offset() {
        // the Widerscreen check (notes draw3d-widerscreen-check): after 5120x1440 -> 1080x1440 the overlay was 2020 px
        // right of its anchor. Letterboxing the new 3:4 picture into the old window gives exactly that offset; the
        // Overlay layer therefore letterboxes into the size of the back buffer it draws to (draw_overlay)
        const float tall = 1080f / 1440f;
        ScreenRect stale = SnapshotCamera.Letterbox(new Vector2(5120, 1440), tall);
        ScreenRect fresh = SnapshotCamera.Letterbox(new Vector2(1080, 1440), tall);
        Assert.Equal(2020f, stale.X - fresh.X, 2);
        Assert.Equal(new ScreenRect { Width = 1080, Height = 1440 }, fresh);
    }

    [Fact]
    public void the_overlay_letterboxes_at_present() {
        // source scan: draw_overlay must not use the main thread's rectangle while ImGui reports a display size
        string src = File.ReadAllText(Path.Combine(ApiDocsSnippetTests.Repo(), "src", "Xertrov.Draw3D", "Draw3DModule.Overlay.cs"));
        Assert.Contains("SnapshotCamera.Letterbox(_display, p.OutputAspect)", src);
    }

    [Fact]
    public void snapshot_camera_projects_like_camera_math() {
        Matrix4x4 gameVp = CameraMathTests.GameVp(new Vector3(0, -20, -50), new Vector3(0, -5, 40));
        CameraSnapshot s = CameraSnapshot.From(gameVp, new Vector2(1920, 1080), SceneKind.Field3D, 7, 1, 2000, 0.87f, 16f / 9f);
        var cam = new SnapshotCamera(s, default);
        Assert.True(cam.IsValid);
        Assert.True(cam.WorldToScreen(new Vector3(0, -5, 40), out Vector2 px, out float depth));
        Assert.Equal(960f, px.X, 1);
        Assert.InRange(depth, 0f, 1f);
        Assert.True(cam.ScreenToWorldRay(px, out Ray3 ray));
        Assert.Equal(0f, Vector3.Cross(ray.Direction, Vector3.Normalize(new Vector3(0, -5, 40) - ray.Origin)).Length(), 3);
        Assert.False(SnapshotCamera.None.WorldToScreen(Vector3.Zero, out _, out _));
    }

    [Fact]
    public void scene_kind_from_globals() {
        Assert.Equal(SceneKind.Field3D, Targets_Kind(1, 0));
        Assert.Equal(SceneKind.Field2D, Targets_Kind(0, 0));
        Assert.Equal(SceneKind.Battle, Targets_Kind(1, 2));
        Assert.Equal(SceneKind.Battle, Targets_Kind(1, 0x10));
        // the battle's closing camera, fanfare and fade (0x17..0x21) are still the battle (R9: Kind stays Battle
        // until the status is 0; summons and overdrives run inside status 1, MsBattleProcess_Status 0x007917d0)
        Assert.Equal(SceneKind.Battle, Targets_Kind(1, 0x17));
        Assert.Equal(SceneKind.Battle, Targets_Kind(1, 0x21));
        Assert.Equal(SceneKind.Battle, Targets_Kind(0, 0x22));             // whatever the 3D flag says
        Assert.Equal(SceneKind.Battle, Targets_Kind(1, -1));               // any non-zero status
    }

    private static SceneKind Targets_Kind(byte s3d, sbyte btl) => SceneKinds.From(s3d, btl);

    [Fact]
    public void addresses_match_their_sources_as_offsets() {
        // Fahrenheit offsets are VA - 0x400000. G_ACTORS once subtracted the base twice (0x1BC44E4): Anchor.Actor read
        // the wrong memory. Pinned against the VAs in the research notes and Fahrenheit alpha12 gstate.cs.
        const long BASE = 0x400000;
        Assert.Equal(0x023C44E4, GameAddresses.G_ACTORS + BASE);         // g_ChrArray; Fahrenheit Globals.actors 0x1FC44E4
        Assert.Equal(0x023C44E0, GameAddresses.G_ACTOR_COUNT + BASE);    // g_ChrCount (fps-unlock Game.cs)
        Assert.Equal(0x011334D4, GameAddresses.G_BTL_CHR_TOP + BASE);    // Fahrenheit Btl.player_characters 0xD334D4
        Assert.Equal(0x01300788, GameAddresses.G_PLAYER_ACTOR + BASE);
        Assert.Equal(0x0112A8E0, GameAddresses.G_BTL_STATUS + BASE);
        Assert.Equal(0x00CCB9D8, GameAddresses.G_PHYRE_SCENE + BASE);
        Assert.Equal(0x00CCB9C0, GameAddresses.G_SCENE_3D + BASE);
        Assert.Equal(0x006429F0, GameAddresses.REGISTER_DELEGATION + BASE);
        Assert.Equal(0x00CCCA98, GameAddresses.G_DELEGATION_HELPER + BASE);
        Assert.Equal(0x00CCCAA0, GameAddresses.G_DELEGATION_MUTEX + BASE);
        Assert.Equal(0x005B5880, GameAddresses.QUEUE_CALLBACK + BASE);
        Assert.Equal(0x00C34154, GameAddresses.G_OUTPUT_ASPECT + BASE);
    }

    [Theory]
    [InlineData(true, true, 0u, true)]
    [InlineData(true, true, 1u, true)]
    [InlineData(true, true, 2u, false)]   // menu capture: renderBright is skipped this frame (review late N1)
    [InlineData(false, true, 0u, false)]
    [InlineData(true, false, 0u, false)]
    public void afterpost_is_planned_only_when_renderbright_will_run(bool hooked, bool hasItems, uint capture, bool expected) =>
        Assert.Equal(expected, Xertrov.Draw3D.Game.AfterPostPlan.Decide(hooked, hasItems, capture));
}
