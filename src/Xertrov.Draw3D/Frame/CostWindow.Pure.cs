namespace Xertrov.Draw3D.Frame;

/// <summary>Build costs (main thread, µs) since the last stats line, per kind of frame: the stats line logs their
///     median, mean and max, so a live run's log shows the cost without reading the HUD frame by frame. Under
///     <c>dev.stress</c> the two phases of the stress scene are kept apart (10 000 <c>Line</c> calls, then one
///     <c>Lines(span)</c> call). The median is the figure to read on a busy machine: a build the OS pre-empts reads
///     long, which moves the mean and the max but not the typical frame. Main thread only; no allocation per frame (the
///     median sorts a fixed buffer when the line is written).</summary>
internal sealed class CostWindow {
    public const int BUILD = 0, STRESS_LINES = 1, STRESS_BULK = 2, DELEGATION = 3;
    private const int KINDS = 4;
    /// <summary>Builds kept per kind for the median: a 10 s window at up to ~100 fps. Past it the median is of the
    ///     window's first <see cref="SAMPLES"/> builds (the mean and max still count every build).</summary>
    public const int SAMPLES = 1024;
    // every source's build that frame (under dev.stress: the stress scene plus anything else drawing), µs
    private static readonly string[] NAMES =
        ["build us p50/mean/max", "stress Line phase: build us p50/mean/max", "stress Lines(span) phase: build us p50/mean/max",
         "delegation us p50/mean/max (the callback less the build)"];

    private readonly double[] _sum = new double[KINDS], _max = new double[KINDS];
    private readonly int[] _n = new int[KINDS];
    private readonly double[][] _samples = [new double[SAMPLES], new double[SAMPLES], new double[SAMPLES], new double[SAMPLES]];

    /// <summary>The stress scene's phase at <paramref name="timeMs"/> (the same clock the scene reads).</summary>
    public static int StressKind(long timeMs) => StressScene.Bulk(timeMs) ? STRESS_BULK : STRESS_LINES;

    public void Add(int kind, double us) {
        if (_n[kind] < SAMPLES) { _samples[kind][_n[kind]] = us; }
        _sum[kind] += us;
        _n[kind]++;
        if (us > _max[kind]) { _max[kind] = us; }
    }

    /// <summary>", build us p50/mean/max 150/200/300 (2), …" (the whole frame's build, every source) for the kinds seen
    ///     since the last call (empty when none), then starts a new window.</summary>
    public string Summary() {
        string s = "";
        for (int k = 0; k < KINDS; k++) {
            if (_n[k] == 0) { continue; }
            s += $", {NAMES[k]} {Median(_samples[k].AsSpan(0, Math.Min(_n[k], SAMPLES))):0}/{_sum[k] / _n[k]:0}/{_max[k]:0} ({_n[k]})";
            _sum[k] = 0; _max[k] = 0; _n[k] = 0;
        }
        return s;
    }

    /// <summary>The median of <paramref name="values"/> (sorts them in place; the mean of the middle two for an even
    ///     count).</summary>
    public static double Median(Span<double> values) {
        values.Sort();
        int n = values.Length;
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }
}
