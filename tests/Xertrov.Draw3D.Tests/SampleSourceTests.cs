using System.Text.RegularExpressions;
using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>Plan task 13: the sample is a model consumer. It uses the public API only, ships no copy of draw3d, and
///     keeps every draw3d type out of the methods that run without draw3d (Fahrenheit loads the sample even when
///     xertrov.draw3d.dll is missing; a method naming one of its types then fails to compile).</summary>
public class SampleSourceTests {
    private const string PROJECT = "Xertrov.Draw3D.Sample";

    private static string Repo() {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Xertrov.Draw3D.slnx"))) { dir = Path.GetDirectoryName(dir)!; }
        return dir;
    }

    private static string SampleDir => Path.Combine(Repo(), "samples", PROJECT);

    [Fact]
    public void the_sample_project_is_the_designed_one() {
        string csproj = File.ReadAllText(Path.Combine(SampleDir, PROJECT + ".csproj"));
        Assert.StartsWith("""<Project Sdk="Fahrenheit.Sdk/1.0.0-alpha12">""", csproj);
        Assert.Contains("<AssemblyName>xertrov.draw3d-sample</AssemblyName>", csproj);
        Assert.Contains("<Private>false</Private>", csproj);
        Assert.Contains("<ExcludeAssets>runtime;native</ExcludeAssets>", csproj);
        Assert.Contains("ProjectReference Include=\"../../src/Xertrov.Draw3D/Xertrov.Draw3D.csproj\"", csproj);
        Assert.Contains("<D3IsMod>true</D3IsMod>", csproj);
        Assert.Contains($"samples/{PROJECT}/{PROJECT}.csproj", File.ReadAllText(Path.Combine(Repo(), "Xertrov.Draw3D.slnx")));
    }

    [Fact]
    public void the_sample_uses_the_public_api_only() {
        string[] sources = Directory.GetFiles(SampleDir, "*.cs");
        Assert.NotEmpty(sources);
        foreach (string file in sources) {
            string src = File.ReadAllText(file);
            string rel = Path.GetRelativePath(Repo(), file);
            Assert.DoesNotContain("using Xertrov.Draw3D;", src);
            foreach (Match m in Regex.Matches(src, @"Xertrov\.Draw3D\.([A-Za-z0-9_]+)")) {
                string first = m.Groups[1].Value;
                Assert.True(first is "Api" or "Sample" or "Draw3DModule", $"{rel}: Xertrov.Draw3D.{first} is not public API");
            }
            foreach (string banned in new[] { "System.Reflection", "BindingFlags", "GetField(", "GetMethod(", "Marshal.", "unsafe " }) {
                Assert.False(src.Contains(banned, StringComparison.Ordinal), $"{rel}: {banned} (a consumer stays on the API)");
            }
        }
        foreach (string file in Directory.GetFiles(Path.Combine(Repo(), "src", "Xertrov.Draw3D"), "*.cs", SearchOption.AllDirectories)) {
            Assert.DoesNotContain("InternalsVisibleTo(\"Xertrov.Draw3D.Sample", File.ReadAllText(file));
        }
    }

    [Fact]
    public void draw3d_types_only_in_the_guarded_file() {
        // SampleModule.cs runs without draw3d: it names no draw3d type and no API namespace. Everything typed is in
        // SampleModule.Draw.cs, whose entry points (start, readout_line) are NoInlining and called only after the
        // mod was found.
        string plain = File.ReadAllText(Path.Combine(SampleDir, "SampleModule.cs"));
        string code = string.Join('\n', plain.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        Assert.DoesNotContain("Xertrov.Draw3D.Api", code);
        foreach (string type in new[] { "IDraw3D", "Anchor", "DrawStyle", "Color4", "Draw3DModule", "IDraw3DFrame", "MarkerStyle" }) {
            Assert.False(Regex.IsMatch(code, $@"\b{type}\b"), $"SampleModule.cs names {type}: move it to SampleModule.Draw.cs");
        }
        string typed = File.ReadAllText(Path.Combine(SampleDir, "SampleModule.Draw.cs"));
        foreach (string entry in new[] { "private bool start(", "private string readout_line(" }) {
            int at = typed.IndexOf(entry, StringComparison.Ordinal);
            Assert.True(at > 0, entry);
            string before = typed[Math.Max(0, at - 200)..at];
            Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]", before);
        }
    }

    [Fact]
    public void the_sample_logs_one_line_when_draw3d_is_absent() {
        string module = File.ReadAllText(Path.Combine(SampleDir, "SampleModule.cs"));
        Assert.Contains("\"draw3d absent: it is not loaded", module);
        Assert.DoesNotContain("SteamUserStats", module);                         // a public example, not automated play
    }
}
