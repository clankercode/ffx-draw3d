namespace Xertrov.Draw3D.Frame;

/// <summary>Main-thread costs (µs) since the last stats line, per kind: the stats line logs each kind's p50, p99, mean
///     and max and how many samples went over the kind's budget, so a live run's log shows the cost without reading
///     the HUD frame by frame. Under <c>dev.stress</c> the two phases of the stress scene are kept apart (10 000
///     <c>Line</c> calls, then one <c>Lines(span)</c> call). Two kinds time the 0x4000 delegation callback itself:
///     inclusive (everything it does while the game holds the delegation mutex, the frame build included) and
///     exclusive (that less the frame build: draw3d's own camera, anchor, queue and packet work). The median is the
///     figure to read on a busy machine: a build the OS pre-empts reads long, which moves the tail but not the typical
///     frame; the p99 and the over-budget count show the tail. Main thread only; no allocation per frame (the
///     percentiles sort a fixed buffer when the line is written).</summary>
internal sealed class CostWindow {
    public const int BUILD = 0, STRESS_LINES = 1, STRESS_BULK = 2, DELEGATION = 3, DELEGATION_INCLUSIVE = 4;
    private const int KINDS = 5;
    /// <summary>Samples kept per kind for the percentiles: a 10 s window at up to ~100 fps. Past it the percentiles are
    ///     of the window's first <see cref="SAMPLES"/> samples (the mean, max and over-budget count still count all).</summary>
    public const int SAMPLES = 1024;
    /// <summary>Design criterion 4's budgets: the frame build 1 ms, the delegation callback 50 µs.</summary>
    public const double BUILD_BUDGET_US = 1000, CALLBACK_BUDGET_US = 50;

    private static readonly string[] NAMES = [
        "build us",
        "stress Line phase: build us",
        "stress Lines(span) phase: build us",
        "delegation us (exclusive: the callback less the build)",
        "delegation us (inclusive: the whole callback)",
    ];
    private static readonly double[] BUDGETS =
        [BUILD_BUDGET_US, BUILD_BUDGET_US, BUILD_BUDGET_US, CALLBACK_BUDGET_US, double.PositiveInfinity];

    private readonly double[] _sum = new double[KINDS], _max = new double[KINDS];
    private readonly int[] _n = new int[KINDS], _over = new int[KINDS];
    private readonly double[][] _samples = [new double[SAMPLES], new double[SAMPLES], new double[SAMPLES], new double[SAMPLES], new double[SAMPLES]];
    /// <summary>Callbacks left out of every kind because a fault escaped them (their time is not a cost sample).</summary>
    private int _faulted;
    /// <summary>This callback's frame build, held until the callback ends: a callback a fault escapes records none of its
    ///     samples, the build included (<see cref="EndCallback"/>).</summary>
    private int _pending_kind = -1;
    private double _pending_us;
    /// <summary>Costs are collected only while the stats line is on (<see cref="SetCollecting"/>).</summary>
    public bool Collecting { get; private set; }

    /// <summary>The stress scene's phase at <paramref name="timeMs"/> (the same clock the scene reads).</summary>
    public static int StressKind(long timeMs) => StressScene.Bulk(timeMs) ? STRESS_BULK : STRESS_LINES;

    public void Add(int kind, double us) {
        if (_n[kind] < SAMPLES) { _samples[kind][_n[kind]] = us; }
        _sum[kind] += us;
        _n[kind]++;
        if (us > _max[kind]) { _max[kind] = us; }
        if (us > BUDGETS[kind]) { _over[kind]++; }
    }

    /// <summary>A callback a fault escaped: counted, not timed.</summary>
    public void Faulted() => _faulted++;

    /// <summary>Turns collection on or off (main thread, each frame). Turning it on after it was off drops what was
    ///     collected before it stopped, so the next line covers only its own window. Returns true when it just started.</summary>
    public bool SetCollecting(bool on) {
        bool started = on && !Collecting;
        if (started) { Reset(); }
        Collecting = on;
        return started;
    }

    /// <summary>The start of one delegation callback: no build is held from an earlier one.</summary>
    public void BeginCallback() => _pending_kind = -1;

    /// <summary>This callback built a frame of <paramref name="kind"/> in <paramref name="us"/>; held until
    ///     <see cref="EndCallback"/>. Also called for a build that threw, so its time is still taken out of the exclusive
    ///     time (the callback then faults and records nothing).</summary>
    public void Built(int kind, double us) { _pending_kind = kind; _pending_us = us; }

    /// <summary>The end of the callback begun by <see cref="BeginCallback"/>: <paramref name="totalUs"/> is the whole
    ///     callback. While collecting, records the build (if one ran), the inclusive time and the exclusive time (the
    ///     callback less the build) together, or only a fault count when a fault escaped the callback.</summary>
    public void EndCallback(double totalUs, bool faulted) {
        int kind = _pending_kind;
        _pending_kind = -1;
        if (!Collecting) { return; }
        if (faulted) { Faulted(); return; }
        double build = kind >= 0 ? _pending_us : 0;
        if (kind >= 0) { Add(kind, build); }
        Add(DELEGATION_INCLUSIVE, totalUs);
        Add(DELEGATION, totalUs - build);
    }

    /// <summary>One whole callback at once (<see cref="BeginCallback"/>, <see cref="Built"/>, <see cref="EndCallback"/>):
    ///     <paramref name="buildUs"/> is its frame build of kind <see cref="BUILD"/>, 0 when it built nothing.</summary>
    public void Callback(double totalUs, double buildUs, bool faulted) {
        BeginCallback();
        if (buildUs > 0) { Built(BUILD, buildUs); }
        EndCallback(totalUs, faulted);
    }

    /// <summary>Drops what was collected (collection stopped and restarted: the next line covers only its own window).</summary>
    public void Reset() {
        Array.Clear(_sum); Array.Clear(_max); Array.Clear(_n); Array.Clear(_over);
        _faulted = 0;
    }

    /// <summary>", build us p50/p99/mean/max 150/290/200/300 over 1000: 0 (2), …" for the kinds seen since the last call
    ///     (empty when none), then starts a new window. "over …: n" counts samples above the kind's budget (none for the
    ///     inclusive callback, whose budget is the build's plus the exclusive one's).</summary>
    public string Summary() {
        string s = "";
        for (int k = 0; k < KINDS; k++) {
            if (_n[k] == 0) { continue; }
            Span<double> v = _samples[k].AsSpan(0, Math.Min(_n[k], SAMPLES));
            v.Sort();
            string over = double.IsInfinity(BUDGETS[k]) ? "" : $" over {BUDGETS[k]:0}: {_over[k]}";
            s += $", {NAMES[k]} p50/p99/mean/max {Percentile(v, 0.50):0}/{Percentile(v, 0.99):0}/{_sum[k] / _n[k]:0}/{_max[k]:0}{over} ({_n[k]})";
        }
        if (_faulted > 0) { s += $", faulted callbacks {_faulted} (not timed)"; }
        Reset();
        return s;
    }

    /// <summary>The median of <paramref name="values"/> (sorts them in place; the mean of the middle two for an even
    ///     count).</summary>
    public static double Median(Span<double> values) {
        values.Sort();
        return Percentile(values, 0.5);
    }

    /// <summary>The <paramref name="q"/> quantile of already sorted <paramref name="sorted"/>, by linear interpolation
    ///     between closest ranks (the median of an even count is the mean of the middle two).</summary>
    public static double Percentile(ReadOnlySpan<double> sorted, double q) {
        if (sorted.Length == 0) { return double.NaN; }
        double pos = q * (sorted.Length - 1);
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }
}
