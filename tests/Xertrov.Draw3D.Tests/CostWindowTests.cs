using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The stats line's build-cost summary: median, mean and max per kind of frame since the last line.</summary>
public class CostWindowTests {
    [Fact]
    public void summary_is_mean_and_max_per_kind_then_resets() {
        var w = new CostWindow();
        Assert.Equal("", w.Summary());   // nothing built since the last line: no text
        w.Add(CostWindow.BUILD, 100);
        w.Add(CostWindow.BUILD, 300);
        w.Add(CostWindow.STRESS_LINES, 900);
        w.Add(CostWindow.STRESS_BULK, 500);
        w.Add(CostWindow.STRESS_BULK, 700);
        Assert.Equal(", build us p50/mean/max 200/200/300 (2), stress Line phase: build us p50/mean/max 900/900/900 (1), "
                     + "stress Lines(span) phase: build us p50/mean/max 600/600/700 (2)", w.Summary());
        Assert.Equal("", w.Summary());
        w.Add(CostWindow.BUILD, 50);   // sum, max and samples start again too, not only the count
        Assert.Equal(", build us p50/mean/max 50/50/50 (1)", w.Summary());
    }

    [Fact]
    public void the_delegation_overhead_is_its_own_kind_after_the_builds() {
        var w = new CostWindow();
        w.Add(CostWindow.DELEGATION, 12);
        w.Add(CostWindow.BUILD, 300);
        Assert.Equal(", build us p50/mean/max 300/300/300 (1), delegation us p50/mean/max (the callback less the build) 12/12/12 (1)",
                     w.Summary());
    }

    [Fact]
    public void the_median_ignores_a_few_preempted_builds_that_move_the_mean() {
        var w = new CostWindow();
        for (int i = 0; i < 97; i++) { w.Add(CostWindow.STRESS_BULK, 450); }
        for (int i = 0; i < 3; i++) { w.Add(CostWindow.STRESS_BULK, 15_000); }   // the OS took the thread away
        Assert.Equal(", stress Lines(span) phase: build us p50/mean/max 450/887/15000 (100)", w.Summary());
    }

    [Fact]
    public void past_the_sample_buffer_the_mean_counts_every_build_and_the_median_the_first() {
        var w = new CostWindow();
        for (int i = 0; i < CostWindow.SAMPLES; i++) { w.Add(CostWindow.BUILD, 100); }
        for (int i = 0; i < CostWindow.SAMPLES; i++) { w.Add(CostWindow.BUILD, 300); }
        Assert.Equal($", build us p50/mean/max 100/200/300 ({2 * CostWindow.SAMPLES})", w.Summary());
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
