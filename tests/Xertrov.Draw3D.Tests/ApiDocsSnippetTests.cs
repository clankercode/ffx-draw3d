using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;
using Xertrov.Draw3D.Api;

namespace Xertrov.Draw3D.Tests;

/// <summary>Plan task 13: every code snippet in docs/api.md is a region of the sample's source, so
///     the solution builds every line the document shows.</summary>
public class ApiDocsSnippetTests {
    private const string CSHARP = "```csharp", XML = "```xml";

    internal static string Repo() {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Xertrov.Draw3D.slnx"))) { dir = Path.GetDirectoryName(dir)!; }
        return dir;
    }

    private static string[] DocLines() => File.ReadAllLines(Path.Combine(Repo(), "docs", "api.md"));

    private static string[] SampleFiles() =>
        Directory.GetFiles(Path.Combine(Repo(), "samples", "Xertrov.Draw3D.Sample")).Where(f => f.EndsWith(".cs") || f.EndsWith(".csproj")).ToArray();

    /// <summary>The block's lines, each without trailing spaces and without the indentation the sample gives the
    ///     whole block (the document shows every snippet at the left margin).</summary>
    private static string Join(IEnumerable<string> lines) {
        string[] all = lines.Select(l => l.TrimEnd()).ToArray();
        int indent = all.Where(l => l.Length > 0).Select(l => l.Length - l.TrimStart(' ').Length).DefaultIfEmpty(0).Min();
        return string.Join('\n', all.Select(l => l.Length == 0 ? l : l[indent..]));
    }

    /// <summary>The document's snippets: a <c>```csharp</c> or <c>```xml</c> block whose first line is its marker
    ///     (<c>// docs:id</c>, or <c>&lt;!-- docs:id --&gt;</c>), and the lines up to the closing fence.</summary>
    private static Dictionary<string, string> Snippets() {
        string[] doc = DocLines();
        var snippets = new Dictionary<string, string>();
        int blocks = 0;
        for (int i = 0; i < doc.Length; i++) {
            if (doc[i].TrimEnd() != CSHARP && doc[i].TrimEnd() != XML) { continue; }
            blocks++;
            Assert.True(i + 1 < doc.Length, $"api.md line {i + 1}: an empty code block");
            Match id = Regex.Match(doc[i + 1], @"^(?://|<!--)\s*docs:([a-z0-9-]+)\s*(?:-->)?\s*$");
            Assert.True(id.Success, $"api.md line {i + 2}: a C# or XML block starts with a `// docs:<id>` marker (the id of a " +
                                    $"region in the sample); use ```text for a block that is not one");
            var lines = new List<string>();
            int j = i + 2;
            for (; j < doc.Length && doc[j].TrimEnd() != "```"; j++) { lines.Add(doc[j]); }
            Assert.True(j < doc.Length, $"api.md line {i + 1}: the block of {id.Groups[1].Value} is not closed");
            Assert.True(snippets.TryAdd(id.Groups[1].Value, Join(lines)), $"api.md: the snippet {id.Groups[1].Value} appears twice");
            i = j;
        }
        Assert.True(blocks > 0, "api.md shows no code");
        return snippets;
    }

    /// <summary>The sample's regions: the lines between <c>// docs:id begin</c> and <c>// docs:id end</c>.</summary>
    private static Dictionary<string, string> Regions() {
        var regions = new Dictionary<string, string>();
        foreach (string file in SampleFiles()) {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++) {
                Match begin = Regex.Match(lines[i], @"^\s*(?://|<!--)\s*docs:([a-z0-9-]+) begin\s*(?:-->)?\s*$");
                if (!begin.Success) { continue; }
                string id = begin.Groups[1].Value;
                int j = i + 1;
                while (j < lines.Length && !Regex.IsMatch(lines[j], $@"^\s*(?://|<!--)\s*docs:{Regex.Escape(id)} end\s*(?:-->)?\s*$")) { j++; }
                Assert.True(j < lines.Length, $"{Path.GetFileName(file)}: the region {id} is not closed");
                Assert.True(regions.TryAdd(id, Join(lines[(i + 1)..j])), $"{Path.GetFileName(file)}: the region {id} appears twice");
                i = j;
            }
        }
        return regions;
    }

    [Fact]
    public void every_snippet_in_the_document_is_a_region_of_the_sample() {
        Dictionary<string, string> snippets = Snippets(), regions = Regions();
        foreach ((string id, string shown) in snippets) {
            Assert.True(regions.ContainsKey(id), $"api.md shows a snippet {id} that the sample no longer has");
            if (shown != regions[id]) {
                int at = FirstDifference(shown, regions[id]);
                Assert.Fail($"api.md's snippet {id} differs from the sample's region at character {at}:\n--- document\n" +
                            shown + "\n--- sample\n" + regions[id]);
            }
        }
    }

    [Fact]
    public void every_region_of_the_sample_is_shown() {
        Dictionary<string, string> snippets = Snippets(), regions = Regions();
        Assert.Equal(regions.Keys.Order(), snippets.Keys.Order());           // no stale region, no missing snippet
        Assert.Contains("csproj", regions.Keys);
        Assert.Contains("marker", regions.Keys);                              // the document's first example
    }

    private static int FirstDifference(string a, string b) {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) { i++; }
        return i;
    }

    [Fact]
    public void the_document_has_its_sections_in_order_and_names_the_essentials() {
        string[] headings = DocLines().Where(l => l.StartsWith("## ", StringComparison.Ordinal)).ToArray();
        Assert.True(headings.Length >= 8, string.Join('\n', headings));
        for (int i = 1; i <= headings.Length; i++) { Assert.StartsWith($"## {i}. ", headings[i - 1]); }
        string doc = File.ReadAllText(Path.Combine(Repo(), "docs", "api.md"));
        foreach (string needed in new[] { "CreateContext", "AddFrameSource", "IDraw3DSourceHandle", "PushAnchor", "Anchor.ActorAt",
                                          "DepthMode.XRay", "Layer.AfterPost", "TryResolve", "OutputRect", "Billboards",
                                          "xertrov.draw3d-sample", "ApiMajor", "y points down", "main thread" }) {
            Assert.Contains(needed, doc);
        }
    }
}
