namespace Xertrov.Draw3D.Frame;

/// <summary>Build costs (main thread, µs) since the last stats line, per kind of frame: the stats line logs their mean
///     and max, so a live run's log shows the cost without reading the HUD frame by frame. Under <c>dev.stress</c> the
///     two phases of the stress scene are kept apart (10 000 <c>Line</c> calls, then one <c>Lines(span)</c> call).
///     Main thread only; no allocation per frame.</summary>
internal sealed class CostWindow {
    public const int BUILD = 0, STRESS_LINES = 1, STRESS_BULK = 2;
    // every source's build that frame (under dev.stress: the stress scene plus anything else drawing), µs
    private static readonly string[] NAMES =
        ["build us mean/max", "stress Line phase: build us mean/max", "stress Lines(span) phase: build us mean/max"];

    private readonly double[] _sum = new double[3], _max = new double[3];
    private readonly int[] _n = new int[3];

    /// <summary>The stress scene's phase at <paramref name="timeMs"/> (the same clock the scene reads).</summary>
    public static int StressKind(long timeMs) => StressScene.Bulk(timeMs) ? STRESS_BULK : STRESS_LINES;

    public void Add(int kind, double us) {
        _sum[kind] += us;
        _n[kind]++;
        if (us > _max[kind]) { _max[kind] = us; }
    }

    /// <summary>", build us mean/max 200/300 (2), …" (the whole frame's build, every source) for the kinds seen since
    ///     the last call (empty when none), then
    ///     starts a new window.</summary>
    public string Summary() {
        string s = "";
        for (int k = 0; k < 3; k++) {
            if (_n[k] == 0) { continue; }
            s += $", {NAMES[k]} {_sum[k] / _n[k]:0}/{_max[k]:0} ({_n[k]})";
            _sum[k] = 0; _max[k] = 0; _n[k] = 0;
        }
        return s;
    }
}
