using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>A position that follows something in the game: the player, a field actor, a battle party member or
///     enemy, or a fixed point. draw3d resolves it every rendered frame from the same transform the game draws the
///     model with, so a marker stays on a character between game ticks too (fps-unlock). When the target does not
///     exist (no player in a menu, an empty slot) the draws using the anchor are skipped for that frame.</summary>
public readonly record struct Anchor {
    /// <summary>What the anchor follows.</summary>
    public AnchorKind Kind { get; init; }
    /// <summary>The actor index or slot for <see cref="AnchorKind.Actor"/>, <see cref="AnchorKind.PartyMember"/>
    ///     and <see cref="AnchorKind.Enemy"/>.</summary>
    public int Index { get; init; }
    /// <summary>Added to the followed position, in game space (y down: a negative y is above).</summary>
    public Vector3 Offset { get; init; }

    /// <summary>A fixed position.</summary>
    public static Anchor At(Vector3 game) => new() { Kind = AnchorKind.Position, Offset = game };
    /// <summary>The player character's feet plus <paramref name="offset"/>.</summary>
    public static Anchor Player(Vector3 offset) => new() { Kind = AnchorKind.Player, Offset = offset };
    /// <summary>The player character's feet.</summary>
    public static Anchor Player() => Player(Vector3.Zero);
    /// <summary>A field actor plus <paramref name="offset"/>.</summary>
    public static Anchor Actor(int actorIndex, Vector3 offset) => new() { Kind = AnchorKind.Actor, Index = actorIndex, Offset = offset };
    /// <summary>A battle party slot plus <paramref name="offset"/>.</summary>
    public static Anchor PartyMember(int slot, Vector3 offset) => new() { Kind = AnchorKind.PartyMember, Index = slot, Offset = offset };
    /// <summary>A battle enemy slot plus <paramref name="offset"/>.</summary>
    public static Anchor Enemy(int slot, Vector3 offset) => new() { Kind = AnchorKind.Enemy, Index = slot, Offset = offset };

    /// <summary>The same anchor moved by <paramref name="delta"/>.</summary>
    public Anchor Plus(Vector3 delta) => this with { Offset = Offset + delta };
}
