namespace Xertrov.Draw3D.Game;

/// <summary>Finds draw3d's delegation among the game's records (design 8): each record is a pointer to
///     {data*, data block, size, flags, fn}, so its fn is the u32 at +0x10.</summary>
internal static unsafe class DelegationScan {
    public const int RECORD_FN = 0x10;

    public static bool Contains(ReadOnlySpan<nint> records, nint fn) {
        foreach (nint r in records) {
            if (r != 0 && *(nint*)(r + RECORD_FN) == fn) { return true; }
        }
        return false;
    }
}
