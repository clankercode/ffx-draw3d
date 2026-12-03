using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The stats line's cost summary: p50, p99, mean, max and over-budget count per kind since the last line.</summary>
public class CostWindowTests {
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
        var w = new CostWindow();
        w.Callback(totalUs: 340, buildUs: 300, faulted: false);   // built: exclusive = 40
        w.Callback(totalUs: 12, buildUs: 0, faulted: false);      // nothing built: all of it is the callback's own
        w.Callback(totalUs: 9000, buildUs: 0, faulted: true);     // a fault escaped: not a cost sample
        Assert.Equal(", delegation us (exclusive: the callback less the build) p50/p99/mean/max 26/40/26/40 over 50: 0 (2), "
                     + "delegation us (inclusive: the whole callback) p50/p99/mean/max 176/337/176/340 (2), "
                     + "faulted callbacks 1 (not timed)", w.Summary());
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
