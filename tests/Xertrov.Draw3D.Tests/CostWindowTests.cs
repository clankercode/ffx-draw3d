using Xertrov.Draw3D.Frame;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The stats line's build-cost summary: mean and max per kind of frame since the last line.</summary>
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
        Assert.Equal(", build us mean/max 200/300 (2), stress Line phase: build us mean/max 900/900 (1), "
                     + "stress Lines(span) phase: build us mean/max 600/700 (2)", w.Summary());
        Assert.Equal("", w.Summary());
        w.Add(CostWindow.BUILD, 50);   // sum and max start again too, not only the count
        Assert.Equal(", build us mean/max 50/50 (1)", w.Summary());
    }

    [Fact]
    public void the_stress_phase_follows_the_scene_clock() {
        Assert.Equal(CostWindow.STRESS_LINES, CostWindow.StressKind(0));
        Assert.Equal(CostWindow.STRESS_BULK, CostWindow.StressKind(StressScene.PHASE_MS));
        Assert.Equal(CostWindow.STRESS_LINES, CostWindow.StressKind(2 * StressScene.PHASE_MS + 1));
    }
}
