using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The stats line's cost summary: p50, p99, mean, max and over-budget count per kind since the last line.</summary>
public class CostWindowTests {
    private static CostWindow Collecting() {
        var w = new CostWindow();
        w.SetCollecting(true);
        return w;
    }

    [Fact]
    public void summary_is_per_kind_then_resets() {
        var w = new CostWindow();
        Assert.Equal("", w.Summary());   // nothing since the last line: no text
        w.Add(CostWindow.BUILD, 100);
        w.Add(CostWindow.BUILD, 300);
        w.Add(CostWindow.STRESS_LINES, 1100);
        w.Add(CostWindow.STRESS_BULK, 500);
        w.Add(CostWindow.STRESS_BULK, 700);
        Assert.Equal(", build us p50/p99/mean/max 200/298/200/300 over 1000: 0 (2), "
                     + "stress Line phase: build us p50/p99/mean/max 1100/1100/1100/1100 over 1000: 1 (1), "
                     + "stress Lines(span) phase: build us p50/p99/mean/max 600/698/600/700 over 1000: 0 (2)", w.Summary());
        Assert.Equal("", w.Summary());
        w.Add(CostWindow.BUILD, 50);   // sums, maxima, counts and samples start again
        Assert.Equal(", build us p50/p99/mean/max 50/50/50/50 over 1000: 0 (1)", w.Summary());
    }

    [Fact]
    public void a_callback_records_inclusive_and_exclusive_time_and_a_fault_only_a_count() {
        var w = Collecting();
        w.Callback(totalUs: 340, buildUs: 300, faulted: false);   // built: exclusive = 40
        w.Callback(totalUs: 12, buildUs: 0, faulted: false);      // nothing built: all of it is the callback's own
        w.Callback(totalUs: 9000, buildUs: 0, faulted: true);     // a fault escaped: not a cost sample
        Assert.Equal(", build us p50/p99/mean/max 300/300/300/300 over 1000: 0 (1), "
                     + "delegation us (exclusive: the callback less the build) p50/p99/mean/max 26/40/26/40 over 50: 0 (2), "
                     + "delegation us (inclusive: the whole callback) p50/p99/mean/max 176/337/176/340 (2), "
                     + "faulted callbacks 1 (not timed)", w.Summary());
    }

    // The order the delegation callback uses (Draw3DModule.on_delegation and frame): BeginCallback, Built from the
    // build's finally, EndCallback after the whole callback.
    [Fact]
    public void a_fault_after_a_good_build_records_none_of_the_callbacks_samples() {
        var w = Collecting();
        w.BeginCallback();
        w.Built(CostWindow.STRESS_BULK, 700);       // the build finished
        w.EndCallback(900, faulted: true);          // then anchors or queueing threw
        Assert.Equal(", faulted callbacks 1 (not timed)", w.Summary());
    }

    [Fact]
    public void a_callback_that_built_nothing_does_not_reuse_the_previous_build() {
        var w = Collecting();
        w.BeginCallback();
        w.Built(CostWindow.BUILD, 500);
        w.EndCallback(520, faulted: false);
        w.BeginCallback();                          // early return: no camera, nothing to build
        w.EndCallback(8, faulted: false);
        Assert.Equal(", build us p50/p99/mean/max 500/500/500/500 over 1000: 0 (1), "
                     + "delegation us (exclusive: the callback less the build) p50/p99/mean/max 14/20/14/20 over 50: 0 (2), "
                     + "delegation us (inclusive: the whole callback) p50/p99/mean/max 264/515/264/520 (2)", w.Summary());
    }

    [Fact]
    public void nothing_is_recorded_while_not_collecting_and_a_restart_drops_the_old_window() {
        var w = new CostWindow();
        w.BeginCallback(); w.Built(CostWindow.BUILD, 400); w.EndCallback(420, faulted: false);
        Assert.Equal("", w.Summary());              // readout off: nothing collected
        Assert.True(w.SetCollecting(true));         // F7 on: a new window
        Assert.False(w.SetCollecting(true));        // still on: not a restart
        w.BeginCallback(); w.Built(CostWindow.BUILD, 999); w.EndCallback(1000, faulted: false);
        w.SetCollecting(false);                     // off for a while
        w.BeginCallback(); w.Built(CostWindow.BUILD, 777); w.EndCallback(800, faulted: false);
        Assert.True(w.SetCollecting(true));         // on again: the 999 µs window before it stopped is dropped
        w.BeginCallback(); w.Built(CostWindow.BUILD, 100); w.EndCallback(110, faulted: false);
        Assert.Equal(", build us p50/p99/mean/max 100/100/100/100 over 1000: 0 (1), "
                     + "delegation us (exclusive: the callback less the build) p50/p99/mean/max 10/10/10/10 over 50: 0 (1), "
                     + "delegation us (inclusive: the whole callback) p50/p99/mean/max 110/110/110/110 (1)", w.Summary());
    }

    [Fact]
    public void the_median_ignores_a_few_preempted_builds_and_the_tail_shows_them() {
        var w = new CostWindow();
        for (int i = 0; i < 97; i++) { w.Add(CostWindow.STRESS_BULK, 450); }
        for (int i = 0; i < 3; i++) { w.Add(CostWindow.STRESS_BULK, 15_000); }   // the OS took the thread away
        Assert.Equal(", stress Lines(span) phase: build us p50/p99/mean/max 450/15000/887/15000 over 1000: 3 (100)", w.Summary());
    }

    [Fact]
    public void reset_drops_a_window_collected_before_collection_stopped() {
        var w = new CostWindow();
        w.Add(CostWindow.BUILD, 999);
        w.Faulted();
        w.Reset();
        w.Add(CostWindow.BUILD, 10);
        Assert.Equal(", build us p50/p99/mean/max 10/10/10/10 over 1000: 0 (1)", w.Summary());
    }

    [Fact]
    public void past_the_sample_buffer_the_mean_counts_every_sample_and_the_percentiles_the_first() {
        var w = new CostWindow();
        for (int i = 0; i < CostWindow.SAMPLES; i++) { w.Add(CostWindow.BUILD, 100); }
        for (int i = 0; i < CostWindow.SAMPLES; i++) { w.Add(CostWindow.BUILD, 300); }
        Assert.Equal($", build us p50/p99/mean/max 100/100/200/300 over 1000: 0 ({2 * CostWindow.SAMPLES})", w.Summary());
    }

    [Theory]
    [InlineData(new[] { 3.0 }, 3.0)]
    [InlineData(new[] { 5.0, 1.0, 3.0 }, 3.0)]
    [InlineData(new[] { 4.0, 1.0, 3.0, 2.0 }, 2.5)]
    public void median_of_odd_and_even_counts(double[] values, double median) =>
        Assert.Equal(median, CostWindow.Median(values));

    [Fact]
    public void the_stress_phase_follows_the_scene_clock() {
        Assert.Equal(CostWindow.STRESS_LINES, CostWindow.StressKind(0));
        Assert.Equal(CostWindow.STRESS_BULK, CostWindow.StressKind(StressScene.PHASE_MS));
        Assert.Equal(CostWindow.STRESS_LINES, CostWindow.StressKind(2 * StressScene.PHASE_MS + 1));
    }
}
