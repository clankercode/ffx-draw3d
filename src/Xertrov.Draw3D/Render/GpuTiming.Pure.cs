namespace Xertrov.Draw3D.Render;

/// <summary>The passes the debug readout times on the GPU (design 10 "Cost"; plan task 18).</summary>
internal enum GpuPass { World, Late, AfterPost, Overlay }

/// <summary>A coherent copy of <see cref="GpuTimingRing"/>'s results for another thread (the main thread's stats line):
///     the render thread publishes it after each read, under a lock both sides hold for a copy of a few fields; no
///     allocation.</summary>
internal struct GpuTimingSnapshot {
    public double World, Late, AfterPost, Overlay;
    public long Read, Dropped, Disjoint, Failed, Reversed;
}

/// <summary>Which slot of a small ring of GPU queries each frame uses, and the per-pass results (render thread only;
///     pure so the bookkeeping is testable). A frame begins a slot (its disjoint query), each pass writes a begin and
///     an end timestamp into it, and a later frame reads the slot back without waiting: results are a few frames old,
///     never a stall. A slot whose results are not ready when the ring comes round again is dropped (counted).</summary>
internal sealed class GpuTimingRing {
    /// <summary>Frames of GPU lag the ring tolerates before it drops a slot unread (DXVK lets the GPU run a few frames
    ///     behind; 8 leaves room).</summary>
    public const int SLOTS = 8;
    public const int PASSES = 4;

    private readonly bool[] _open = new bool[SLOTS];      // the slot's disjoint query has begun and not yet been read
    private readonly bool[] _ended = new bool[SLOTS];     // the slot's disjoint query has ended
    private readonly bool[,] _used = new bool[SLOTS, PASSES];   // the pass wrote both timestamps in that slot
    private readonly double[] _us = new double[PASSES];   // the last result per pass, microseconds (NaN = none yet)
    private int _current = -1;

    public GpuTimingRing() { Array.Fill(_us, double.NaN); }

    /// <summary>The slot this frame records into (-1 before the first <see cref="BeginFrame"/>).</summary>
    public int Current => _current;
    /// <summary>Slots dropped because the ring came round before their results were read.</summary>
    public long Dropped { get; private set; }
    /// <summary>Slots whose disjoint query said the timestamps are unreliable (clock change, power state).</summary>
    public long Disjoint { get; private set; }
    /// <summary>Slots read back with results.</summary>
    public long Read { get; private set; }
    /// <summary>Slots whose GetData failed (an error, not "not ready yet"); dropped.</summary>
    public long Failed { get; private set; }
    /// <summary>Pass results whose end timestamp came before the begin one (<see cref="REVERSED"/>): counted, shown as
    ///     no result rather than as 0 µs.</summary>
    public long Reversed { get; private set; }

    /// <summary>The ticks value a reader passes to <see cref="Complete"/> for a pass whose end timestamp is before its
    ///     begin.</summary>
    public const ulong REVERSED = ulong.MaxValue;

    private readonly object _publish = new();
    private GpuTimingSnapshot _published;

    /// <summary>Render thread: copies the current results for <see cref="Published"/>.</summary>
    public void Publish() {
        lock (_publish) {
            _published = new GpuTimingSnapshot {
                World = _us[0], Late = _us[1], AfterPost = _us[2], Overlay = _us[3],
                Read = Read, Dropped = Dropped, Disjoint = Disjoint, Failed = Failed, Reversed = Reversed,
            };
        }
    }

    /// <summary>Any thread: the results as of the last <see cref="Publish"/>, all from the same read.</summary>
    public GpuTimingSnapshot Published() {
        lock (_publish) { return _published; }
    }

    /// <summary>The GPU time of <paramref name="pass"/> in the last slot read, in microseconds; NaN when that slot did
    ///     not run the pass (it stopped, e.g. AfterPost after the MSAA give-up) or its timestamps were reversed.</summary>
    public double Microseconds(GpuPass pass) => _us[(int)pass];

    /// <summary>Starts a frame: moves to the next slot. Returns false when that slot is still waiting for results
    ///     (dropped and reused: the caller begins it again).</summary>
    public bool BeginFrame() {
        _current = (_current + 1) % SLOTS;
        bool clean = !_open[_current];
        if (!clean) { Dropped++; }
        _open[_current] = true;
        _ended[_current] = false;
        for (int p = 0; p < PASSES; p++) { _used[_current, p] = false; }
        return clean;
    }

    /// <summary>The pass wrote its two timestamps into the current slot.</summary>
    public void Used(GpuPass pass) {
        if (_current >= 0) { _used[_current, (int)pass] = true; }
    }

    /// <summary>The current slot's disjoint query ended (the frame's last timed pass is done).</summary>
    public void EndFrame() {
        if (_current >= 0) { _ended[_current] = true; }
    }

    /// <summary>The slots to try reading, oldest first, excluding the current one: ended and still open.</summary>
    public int Pending(Span<int> slots) {
        int n = 0;
        for (int k = 1; k <= SLOTS; k++) {
            int s = (_current + k) % SLOTS;
            if (s == _current || _current < 0) { continue; }
            if (_open[s] && _ended[s]) { slots[n++] = s; }
        }
        return n;
    }

    public bool UsedIn(int slot, GpuPass pass) => _used[slot, (int)pass];

    /// <summary>A slot that cannot be read (GetData returned an error): dropped and counted.</summary>
    public void Fail(int slot) {
        _open[slot] = false;
        Failed++;
    }

    /// <summary>Stores a slot's results: <paramref name="ticks"/> per pass (end - begin, only for passes used;
    ///     <see cref="REVERSED"/> for a reversed pair), <paramref name="frequency"/> ticks per second; a disjoint slot
    ///     is counted and its numbers dropped. A pass the slot did not run reads NaN afterwards, not its old time.</summary>
    public void Complete(int slot, ReadOnlySpan<ulong> ticks, ulong frequency, bool disjoint) {
        _open[slot] = false;
        if (disjoint || frequency == 0) { Disjoint++; return; }
        Read++;
        for (int p = 0; p < PASSES; p++) {
            if (!_used[slot, p]) { _us[p] = double.NaN; continue; }
            if (ticks[p] == REVERSED) { Reversed++; _us[p] = double.NaN; continue; }
            _us[p] = ticks[p] * 1e6 / frequency;
        }
    }
}
