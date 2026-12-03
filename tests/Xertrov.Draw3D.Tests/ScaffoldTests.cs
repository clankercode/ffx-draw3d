using Xunit;

namespace Xertrov.Draw3D.Tests;

/// <summary>The permanent identifiers and the dependency rule (design sections 8 and 2): draw3d uses no graphics or
///     imaging type from fh.dll, so the same source builds against Fahrenheit alpha12 and alpha13.</summary>
public class ScaffoldTests {
    [Fact]
    public void mod_csproj_has_the_permanent_ids() {
        string csproj = File.ReadAllText(Path.Combine(Repo.Src, "Xertrov.Draw3D.csproj"));
        Assert.Contains("<AssemblyName>xertrov.draw3d</AssemblyName>", csproj);
        Assert.Contains("Fahrenheit.Sdk/1.0.0-alpha12", csproj);
        string module = File.ReadAllText(Path.Combine(Repo.Src, "Draw3DModule.cs"));
        Assert.Contains("namespace Xertrov.Draw3D;", module);
        Assert.Contains("public sealed unsafe partial class Draw3DModule : FhModule", module);
    }

    [Theory]
    [InlineData("Windows.Win32.Graphics")]
    [InlineData("Hexa.NET.DirectXTex")]
    [InlineData("TerraFX")]
    public void no_fh_graphics_types_in_source(string forbidden) {
        foreach (string file in Repo.SourceFiles(Repo.Src)) {
            Assert.False(File.ReadAllText(file).Contains(forbidden, StringComparison.Ordinal),
                         $"{Path.GetRelativePath(Repo.Root, file)} uses {forbidden}");
        }
    }
}
