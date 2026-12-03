using System.Numerics;

namespace Xertrov.Draw3D.Api;

/// <summary>A position that follows something in the game: the player, a field actor, a battle party member or
///     enemy, or a fixed point. draw3d resolves it every rendered frame from the character's root transform (the one
///     the game draws the model with). Under a frame-rate unlocker it currently moves at the game's tick rate;
///     following the interpolated model between ticks is planned, with no API change. When the target does not
///     exist (no player in a menu, an empty slot) the draws using the anchor are skipped for that frame.</summary>
public readonly record struct Anchor {
    /// <summary>What the anchor follows.</summary>
    public AnchorKind Kind { get; init; }
    /// <summary>The actor index or slot for <see cref="AnchorKind.Actor"/>, <see cref="AnchorKind.PartyMember"/>
    ///     and <see cref="AnchorKind.Enemy"/>.</summary>
    public int Index { get; init; }
    /// <summary>Added to the followed position, in game space (y down: a negative y is above).</summary>
    public Vector3 Offset { get; init; }
    /// <summary>For <see cref="AnchorKind.ActorAt"/>: the character's slot address in the game's character array.</summary>
    public nint Address { get; init; }

    /// <summary>A fixed position.</summary>
    public static Anchor At(Vector3 game) => new() { Kind = AnchorKind.Position, Offset = game };
    /// <summary>The player character's feet plus <paramref name="offset"/>.</summary>
    public static Anchor Player(Vector3 offset) => new() { Kind = AnchorKind.Player, Offset = offset };
    /// <summary>The player character's feet.</summary>
    public static Anchor Player() => Player(Vector3.Zero);
    /// <summary>The character in slot <paramref name="actorIndex"/> of the game's character array (field actors, and
    ///     spawned and battle actors share it) plus <paramref name="offset"/>; absent while the slot is free.</summary>
    public static Anchor Actor(int actorIndex, Vector3 offset) => new() { Kind = AnchorKind.Actor, Index = actorIndex, Offset = offset };
    /// <summary>The character whose slot starts at <paramref name="chr"/> (an address in the game's character array,
    ///     as <c>TkCh_Allocate</c> returns it) plus <paramref name="offset"/>. Absent while the slot is free or when the
    ///     address is not a slot of the array, so a freed and reused slot never crashes.</summary>
    public static Anchor ActorAt(nint chr, Vector3 offset) => new() { Kind = AnchorKind.ActorAt, Address = chr, Offset = offset };
    /// <summary>A battle party character by battle slot (the character id, <see cref="AnchorKind.PartyMember"/>)
    ///     plus <paramref name="offset"/>.</summary>
    public static Anchor PartyMember(int slot, Vector3 offset) => new() { Kind = AnchorKind.PartyMember, Index = slot, Offset = offset };
    /// <summary>A battle enemy slot plus <paramref name="offset"/>.</summary>
    public static Anchor Enemy(int slot, Vector3 offset) => new() { Kind = AnchorKind.Enemy, Index = slot, Offset = offset };

    /// <summary>The same anchor moved by <paramref name="delta"/>.</summary>
    public Anchor Plus(Vector3 delta) => this with { Offset = Offset + delta };
}
