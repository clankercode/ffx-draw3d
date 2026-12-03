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
}

/// <summary>Where the game keeps actors this frame (absolute addresses, read once per frame by the caller).</summary>
internal readonly record struct ActorTables(nint PlayerActor, nint FieldActors, int FieldActorCount, nint BattleChrs, bool InBattle);

/// <summary>Resolves <see cref="Anchor"/>s to game-space positions every rendered frame (design 4.2). An anchor whose
///     actor is absent resolves to w = 0 and the items using it are skipped for that frame.
///     <list type="bullet">
///     <item>Player: <c>g_PlayerActor</c> → Actor +0x0C (field; in battle the party leader, party slot 0).</item>
///     <item>Actor(i): the field actor array, entry i (bounds-checked against <see cref="ActorTables.FieldActorCount"/>).</item>
///     <item>PartyMember(slot) / Enemy(slot): battle Chr slot (party 0..0x13, enemies 0x14..0x1B) with
///         <c>in_battle</c> set → <c>Chr.actor</c> → +0x0C. Outside battle, PartyMember(0) is the player.</item>
///     </list>
///     Positions are the simulated actor positions (they step at the game's tick rate under a frame-rate unlocker);
///     following the interpolated draw transform is a refinement tracked in the anchors research note.</summary>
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
            AnchorKind.Actor => FieldActor(t, a.Index),
            AnchorKind.PartyMember => t.InBattle ? BattleSlot(mem, t, a.Index, GameAddresses.BTL_PARTY_FIRST, GameAddresses.BTL_PARTY_COUNT)
                                      : a.Index == 0 ? t.PlayerActor : 0,
            AnchorKind.Enemy => t.InBattle ? BattleSlot(mem, t, a.Index, GameAddresses.BTL_ENEMY_FIRST, GameAddresses.BTL_ENEMY_COUNT) : 0,
            _ => 0,
        };
        if (actor == 0) { return false; }
        Vector3 p = mem.Vector(actor + GameAddresses.ACTOR_POS);
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) { return false; }
        position = p;
        return true;
    }

    private static nint FieldActor(in ActorTables t, int index) =>
        t.FieldActors == 0 || index < 0 || index >= t.FieldActorCount ? 0 : t.FieldActors + index * GameAddresses.ACTOR_SIZE;

    private static nint BattleSlot(IGameMemory mem, in ActorTables t, int slot, int first, int count) =>
        slot < 0 || slot >= count ? 0 : BattleActor(mem, t, first + slot);

    private static nint BattleActor(IGameMemory mem, in ActorTables t, int index) {
        if (t.BattleChrs == 0 || index < 0 || index >= GameAddresses.CHR_COUNT) { return 0; }
        nint chr = t.BattleChrs + index * GameAddresses.CHR_SIZE;
        if (mem.Byte(chr + GameAddresses.CHR_IN_BATTLE) == 0) { return 0; }
        return mem.Pointer(chr + GameAddresses.CHR_ACTOR);
    }
}

/// <summary>The scene kind from <c>g_PhyreScene3D</c> and <c>g_BtlStatus</c> (GameAddresses).</summary>
internal static class SceneKinds {
    public static SceneKind From(byte scene3d, sbyte btlStatus) =>
        btlStatus is >= 1 and <= 0x16 ? SceneKind.Battle : scene3d != 0 ? SceneKind.Field3D : SceneKind.Field2D;
}
