using System.Text.RegularExpressions;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>Fahrenheit skips the game's whole input update while ImGui wants the mouse or keyboard (alpha12
///     runtime/imgui.cs h_pinput). A draw3d or sample ImGui window under the pointer therefore froze the game's keys
///     (live 2026-12-04: the Esc pause menu never opened with the debug readout on). Every window draw3d ships must
///     ignore input.</summary>
public class ImGuiInputTests {
    [Fact]
    public void every_imgui_window_in_draw3d_and_the_sample_ignores_input() {
        string[] dirs = [Repo.Src, Path.Combine(Repo.Root, "samples")];
        int windows = 0;
        foreach (string file in dirs.SelectMany(Repo.SourceFiles)) {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"ImGui\.Begin\((?<args>[^;]*)\)")) {
                windows++;
                // the flags are either inline or a FLAGS constant declared in the same file
                bool noInputs = m.Groups["args"].Value.Contains("NoInputs")
                             || (m.Groups["args"].Value.Contains("FLAGS") && Regex.IsMatch(text, @"FLAGS\s*=[^;]*NoInputs"));
                Assert.True(noInputs, $"{Path.GetFileName(file)}: ImGui.Begin({m.Groups["args"].Value}) lacks NoInputs");
            }
        }
        Assert.True(windows >= 1);   // the debug readout
    }
}
