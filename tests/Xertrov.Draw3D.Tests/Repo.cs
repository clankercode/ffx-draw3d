namespace Xertrov.Draw3D.Tests;

/// <summary>Paths in the repository, found from the test assembly's folder.</summary>
internal static class Repo {
    public static string Root {
        get {
            string dir = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(dir, "Xertrov.Draw3D.slnx"))) { dir = Path.GetDirectoryName(dir)!; }
            return dir;
        }
    }

    public static string Src => Path.Combine(Root, "src", "Xertrov.Draw3D");

    public static IEnumerable<string> SourceFiles(string dir) =>
        Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                 .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                          && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
}
