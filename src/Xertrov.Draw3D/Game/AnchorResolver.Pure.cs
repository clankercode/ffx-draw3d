using System.Numerics;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Game;

/// <summary>Reads game memory for <see cref="AnchorResolver"/> (the module reads the process; tests use a fake).</summary>
internal interface IGameMemory {
    /// <summary>The u32 at an absolute address (0 when unreadable).</summary>
    nint Pointer(nint address);
    /// <summary>The byte at an absolute address.</summary>
    byte Byte(nint address);
    /// <summary>Three floats at an absolute address.</summary>
    Vector3 Vector(nint address);
    /// <summary>A float at an absolute address (NaN when unreadable).</summary>
    float Float(nint address);
}

/// <summary>Where the game keeps actors this frame (absolute addresses, read once per frame by the caller).</summary>
internal readonly record struct ActorTables(nint PlayerActor, nint FieldActors, int FieldActorCount, nint BattleChrs, bool InBattle);

/// <summary>Resolves <see cref="Anchor"/>s to game-space positions every rendered frame (design 4.2). An anchor whose
///     actor is absent resolves to w = 0 and the items using it are skipped for that frame.
///     <list type="bullet">
///     <item>Player: <c>g_PlayerActor</c> → Actor +0x0C (field; in battle the party leader, party slot 0).</item>
///     <item>Actor(i) / ActorAt(chr): the character array <c>g_ChrArray</c>, slot i or the slot at chr (bounds-checked
///         against <see cref="ActorTables.FieldActorCount"/>; a free slot, +2 == 0, is absent).</item>
///     <item>PartyMember(slot) / Enemy(slot): battle Chr slot (party 0..0x13, enemies 0x14..0x1B) with
///         <c>in_battle</c> set → <c>Chr.actor</c>. Outside battle, PartyMember(0) is the player.</item>
///     </list>
///     A position is where the actor is drawn: the first drawn instance's translation (GameAddresses.ACTOR_INSTANCES;
///     interpolated between ticks under fps-unlock, so anchors move with the model at any frame rate), else the root
///     matrix translation (+0x200), else the simulated position (+0x0C).</summary>
internal static class AnchorResolver {
    public static void Resolve(IGameMemory mem, in ActorTables t, ReadOnlySpan<Anchor> anchors, Span<Vector4> positions) {
        for (int i = 0; i < anchors.Length; i++) {
            positions[i] = Resolve(mem, t, anchors[i], out Vector3 p) ? new Vector4(p, 1f) : Vector4.Zero;
        }
    }

    public static bool Resolve(IGameMemory mem, in ActorTables t, Anchor a, out Vector3 position) {
        position = default;
        nint actor = a.Kind switch {
            AnchorKind.Player => t.InBattle ? BattleActor(mem, t, GameAddresses.BTL_PARTY_FIRST) : t.PlayerActor,
            AnchorKind.Actor => FieldActor(mem, t, a.Index),
            AnchorKind.ActorAt => ActorSlot(mem, t, a.Address),
            AnchorKind.PartyMember => t.InBattle ? BattleSlot(mem, t, a.Index, GameAddresses.BTL_PARTY_FIRST, GameAddresses.BTL_PARTY_COUNT)
                                      : a.Index == 0 ? t.PlayerActor : 0,
            AnchorKind.Enemy => t.InBattle ? BattleSlot(mem, t, a.Index, GameAddresses.BTL_ENEMY_FIRST, GameAddresses.BTL_ENEMY_COUNT) : 0,
            _ => 0,
        };
        if (actor == 0) { return false; }
        return ActorPosition(mem, actor, out position);
    }

    /// <summary>Where the actor is drawn: its first drawn instance's translation (interpolated under fps-unlock) when
    ///     it is usable and near the root; else the root matrix translation; else the simulated position (when the
    ///     root row is not a plain translation: w ≠ 1, non-finite).</summary>
    public static bool ActorPosition(IGameMemory mem, nint actor, out Vector3 position) {
        Vector3 root = mem.Vector(actor + GameAddresses.ACTOR_DRAWN_POS);
        float w = mem.Float(actor + GameAddresses.ACTOR_DRAWN_W);
        if (!Finite(root) || MathF.Abs(w - 1f) >= 1e-3f) {
            root = mem.Vector(actor + GameAddresses.ACTOR_POS);
            if (!Finite(root)) { position = default; return false; }
        }
        position = DrawnInstance(mem, actor, out Vector3 drawn)
                   && MathF.Abs(drawn.Y - root.Y) <= GameAddresses.DRAWN_MAX_DY
                   && Vector3.DistanceSquared(drawn, root) <= GameAddresses.DRAWN_MAX_OFFSET * GameAddresses.DRAWN_MAX_OFFSET
            ? drawn : root;
        return true;
    }

    /// <summary>The translation of the actor's first drawn instance (GameAddresses.ACTOR_INSTANCES), game space.</summary>
    private static bool DrawnInstance(IGameMemory mem, nint actor, out Vector3 drawn) {
        drawn = default;
        nint list = mem.Pointer(actor + GameAddresses.ACTOR_INSTANCES);
        if (list == 0) { return false; }
        uint count = (uint)mem.Pointer(list) & 0x7FFFFFFFu;
        if (count == 0 || count > GameAddresses.INSTANCE_COUNT_MAX) { return false; }
        nint array = mem.Pointer(list + 4);
        nint mesh = array == 0 ? 0 : mem.Pointer(array);
        nint world = mesh == 0 ? 0 : mem.Pointer(mesh + GameAddresses.MESH_WORLD);
        if (world == 0) { return false; }
        Vector3 t = mem.Vector(world + GameAddresses.WORLD_TRANSLATION);
        if (!Finite(t)) { return false; }
        drawn = new Vector3(-t.X, t.Y, t.Z);
        return true;
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static nint FieldActor(IGameMemory mem, in ActorTables t, int index) =>
        t.FieldActors == 0 || index < 0 || index >= t.FieldActorCount ? 0 : InUse(mem, t.FieldActors + index * GameAddresses.ACTOR_SIZE);

    /// <summary>A slot address: only the start of a slot inside the array counts (a freed slot is absent).</summary>
    private static nint ActorSlot(IGameMemory mem, in ActorTables t, nint chr) {
        if (t.FieldActors == 0 || chr < t.FieldActors) { return 0; }
        long rel = (long)chr - t.FieldActors;
        if (rel % GameAddresses.ACTOR_SIZE != 0 || rel / GameAddresses.ACTOR_SIZE >= t.FieldActorCount) { return 0; }
        return InUse(mem, chr);
    }

    private static nint InUse(IGameMemory mem, nint chr) => mem.Byte(chr + GameAddresses.ACTOR_IN_USE) != 0 ? chr : 0;

    private static nint BattleSlot(IGameMemory mem, in ActorTables t, int slot, int first, int count) =>
        slot < 0 || slot >= count ? 0 : BattleActor(mem, t, first + slot);

    private static nint BattleActor(IGameMemory mem, in ActorTables t, int index) {
        if (t.BattleChrs == 0 || index < 0 || index >= GameAddresses.CHR_COUNT) { return 0; }
        nint chr = t.BattleChrs + index * GameAddresses.CHR_SIZE;
        if (mem.Byte(chr + GameAddresses.CHR_IN_BATTLE) == 0) { return 0; }
        return mem.Pointer(chr + GameAddresses.CHR_ACTOR);
    }
}

/// <summary>The scene kind from <c>g_PhyreScene3D</c> and <c>g_BtlStatus</c> (GameAddresses). Battle for any non-zero
///     status: the load (3..0x16 and MsBtlReadManage's 4..0x22), the fight (1, 2: summons and overdrives run inside it,
///     MsBattleProcess_Status 0x007917d0 only leaves 1/2 for the end) and the end (0x17..0x21: closing camera,
///     fanfare, fade) (V, decompile; research/ffx/2026-11-23-battle-phase.md section 5).</summary>
internal static class SceneKinds {
    public static SceneKind From(byte scene3d, sbyte btlStatus) =>
        btlStatus != 0 ? SceneKind.Battle : scene3d != 0 ? SceneKind.Field3D : SceneKind.Field2D;
}

/// <summary>Whether battle anchors resolve this frame, from <c>g_BtlStatus</c> (research/ffx/2026-11-23-battle-phase.md
///     section 5, V): the fight (1, 2) and, once the fight was seen, the end (0x17..0x21: closing camera, fanfare, the
///     fade out), whose actors stay on screen. Not the load (4..0x22 before the fight): its battle slots may still hold
///     the last battle's actors. Before this, anchored items vanished the moment an escape left status 2, a few frames
///     before the screen faded (draw3d AfterPost fade check, instance 27). Main thread.</summary>
internal struct BattleActorsLatch {
    private bool _fought;

    public bool Update(sbyte btlStatus) {
        if (btlStatus == 0) { _fought = false; return false; }
        if (btlStatus is 1 or 2) { _fought = true; return true; }
        return _fought;
    }
}
