using System.Collections.Immutable;
using System.Reflection;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text;
using Xertrov.Draw3D.Api;
using Xunit;
using Xunit.Abstractions;

namespace Xertrov.Draw3D.Tests;

/// <summary>The public API freeze (design section 3.1): within major 1 the API only grows. This writes one line per
///     public type and member of <c>Xertrov.Draw3D.Api</c> and checks every committed snapshot
///     (<c>tests/.../api-1.N.txt</c>, one per released minor) is a <b>subset</b> of them. An addition passes; a removed,
///     renamed, retyped or reordered member fails. After a version bump, write the new file with
///     <c>D3_API_SNAPSHOT=write dotnet test</c> and review the diff against the previous one: only additions are
///     allowed; the previous files are never rewritten. The test assembly compiles every *.Pure.cs file, so it
///     reflects over the types the mod ships; the game-side files add no public API (ApiSurfaceTests, by source).</summary>
public class ApiSnapshotTests {
    private static readonly NullabilityInfoContext Nullability = new();
    private const string NS = "Xertrov.Draw3D.Api";

    public ApiSnapshotTests(ITestOutputHelper output) { _output = output; }

    private readonly ITestOutputHelper _output;

    private static string Repo() {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Xertrov.Draw3D.slnx"))) { dir = Path.GetDirectoryName(dir)!; }
        return dir;
    }

    /// <summary>The snapshot of the current version (<see cref="ApiVersion.Text"/>).</summary>
    public static string SnapshotPath() =>
        Path.Combine(Repo(), "tests", "Xertrov.Draw3D.Tests", $"api-{ApiVersion.Text}.txt");

    /// <summary>Every committed snapshot, oldest version first.</summary>
    public static string[] SnapshotPaths() =>
        Directory.GetFiles(Path.GetDirectoryName(SnapshotPath())!, "api-*.txt").OrderBy(VersionOf).ToArray();

    private static (int Major, int Minor) VersionOf(string path) {
        string[] parts = Path.GetFileName(path)["api-".Length..^".txt".Length].Split('.');
        return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Every public API type in a stable order (namespace, then full name).</summary>
    public static ImmutableArray<Type> PublicTypes() =>
        typeof(ApiVersion).Assembly.GetTypes()
            .Where(t => t.Namespace == NS && (t.IsPublic || t.IsNestedPublic))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToImmutableArray();

    [Fact]
    public void snapshot_records_source_compatibility_metadata() {
        string[] lines = Lines();
        Assert.Contains("M IDraw3DContext IDraw3DSourceHandle AddFrameSource(System.Action<IDraw3DFrame>)", lines);
        Assert.Contains("M DrawStyle Color4? Color { get; init; }", lines);
        Assert.Contains("M MeshData required System.ReadOnlyMemory<System.Numerics.Vector3> Positions { get; init; }", lines);
    }

    [Fact]
    public void api_has_no_optional_parameters() {
        // adding an optional parameter later is a binary break, so the API starts and stays without them
        string[] withDefaults = Lines().Where(l => l.Contains(" = ", StringComparison.Ordinal) && l.Contains('(')).ToArray();
        Assert.True(withDefaults.Length == 0, "optional parameters in the API:\n" + string.Join('\n', withDefaults));
    }

    [Fact]
    public void styles_are_readonly_record_structs_whose_zero_is_the_default() {
        foreach (Type t in new[] { typeof(DrawStyle), typeof(TextStyle), typeof(LabelStyle), typeof(MarkerStyle), typeof(TextureOptions) }) {
            Assert.True(t.IsValueType, t.Name);
            Assert.True(t.IsDefined(typeof(IsReadOnlyAttribute), false), $"{t.Name} is not readonly");
            Assert.DoesNotContain(t.GetConstructors(), c => c.GetParameters().Length > 0);   // no positional constructor
        }
        Assert.Equal(DrawStyle.Default, default(DrawStyle));
    }

    [Fact]
    public void every_committed_snapshot_is_a_subset_of_the_current_api() {
        string[] paths = SnapshotPaths();
        Assert.NotEmpty(paths);
        Assert.Equal(Path.GetFileName(SnapshotPath()), Path.GetFileName(paths[^1]));   // the newest file is this version's
        HashSet<string> current = Lines().ToHashSet(StringComparer.Ordinal);
        var missing = new List<string>();
        for (int i = 0; i < paths.Length; i++) {
            string[] committed = ReadSnapshot(paths[i]);
            _output.WriteLine($"{Path.GetFileName(paths[i])}: {committed.Length} lines committed, {current.Count} now");
            missing.AddRange(committed.Where(l => !current.Contains(l))
                .Select(l => $"{Path.GetFileName(paths[i])}: {l}"));
            if (i > 0) {
                // the API only grows: every member of an older version is in the next snapshot too (so an older file
                // was not rewritten with something else)
                HashSet<string> newer = ReadSnapshot(paths[i]).ToHashSet(StringComparer.Ordinal);
                missing.AddRange(ReadSnapshot(paths[i - 1]).Where(l => !newer.Contains(l))
                    .Select(l => $"{Path.GetFileName(paths[i - 1])} has it, {Path.GetFileName(paths[i])} does not: {l}"));
            }
        }
        Assert.True(missing.Count == 0,
            "the API changed or shrank; these committed members are gone or different:\n" + string.Join('\n', missing) +
            "\n(within major 1 nothing is removed, renamed, retyped or reordered)");
    }

    [Fact]
    public void the_current_snapshot_names_every_public_type() {
        // additions are allowed, but a new type must be recorded in the same change, not left out by accident
        HashSet<string> committed_types = ReadSnapshot().Where(l => l.StartsWith("T ", StringComparison.Ordinal))
            .Select(l => l[2..].Split(' ')[0]).ToHashSet(StringComparer.Ordinal);
        string[] unlisted = PublicTypes().Select(t => t.Name).Where(n => !committed_types.Contains(n)).ToArray();
        Assert.True(unlisted.Length == 0, "public types missing from the snapshot (run with D3_API_SNAPSHOT=write):\n" +
            string.Join('\n', unlisted));
    }

    [Fact]
    public void no_public_type_outside_the_api() {
        // L3, for the *.Pure.cs files the test assembly compiles. The mod's types sit in "Xertrov.Draw3D" or a
        // namespace under it; the test assembly's own classes (Xertrov.Draw3D.Tests) are not the mod. The
        // game-side sources are scanned by ApiSurfaceTests.
        const string MOD = "Xertrov.Draw3D";
        string[] outside = typeof(ApiVersion).Assembly.GetTypes()
            .Where(t => t.IsPublic || t.IsNestedPublic)
            .Where(t => InMod(t.Namespace))
            .Where(t => t.Namespace != NS).Select(t => t.FullName!).ToArray();
        Assert.True(outside.Length == 0, "public outside Xertrov.Draw3D.Api: " + string.Join(", ", outside));

        static bool InMod(string? ns) => ns == MOD || (ns != null && ns.StartsWith(MOD + ".", StringComparison.Ordinal)
            && !ns.StartsWith(MOD + ".Tests", StringComparison.Ordinal));
    }

    [Fact]
    public void write_snapshot_when_asked() {
        if (Environment.GetEnvironmentVariable("D3_API_SNAPSHOT") != "write") { return; }
        string[] lines = Lines();
        File.WriteAllLines(SnapshotPath(), lines, new UTF8Encoding(false));
        _output.WriteLine($"wrote {lines.Length} lines to {SnapshotPath()}");
    }

    private static string[] ReadSnapshot(string path) {
        Assert.True(File.Exists(path), $"{Path.GetFileName(path)} is missing: run the tests with D3_API_SNAPSHOT=write");
        return File.ReadAllLines(path).Where(l => l.Length > 0).ToArray();
    }

    private static string[] ReadSnapshot() => ReadSnapshot(SnapshotPath());

    // ---- the line format: "T <type> <kind> : <bases>" and "M <type> <member>" ----
    // Only what a source declaration states. Left out on purpose, so the file does not move with the compiler: the
    // record members the compiler synthesises (<Clone>$, the object overrides Equals/GetHashCode/ToString, and the
    // positional value types' Deconstruct). Enum members carry their value: renumbering a released value is a break too.

    public static string[] Lines() {
        var lines = new List<string>();
        foreach (Type t in PublicTypes()) {
            string kind = t.IsEnum ? "enum" : t.IsInterface ? "interface" : t.IsValueType ? "struct"
                         : typeof(Delegate).IsAssignableFrom(t) ? "delegate"
                         : t.IsAbstract && t.IsSealed ? "static class" : t.IsAbstract ? "abstract class" : "class";
            List<string> bases = [];
            if (t.BaseType is { } b && b != typeof(object) && b != typeof(ValueType) && b != typeof(Enum) && b != typeof(MulticastDelegate)) {
                bases.Add(Sig(b));
            }
            bases.AddRange(t.GetInterfaces().Select(Sig).OrderBy(n => n, StringComparer.Ordinal));
            lines.Add($"T {Sig(t)} {kind}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : "")}");
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            if (t.IsEnum) {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Static)) {
                    lines.Add($"M {Sig(t)} {f.Name} = {Convert.ToInt64(f.GetRawConstantValue())}");
                }
                continue;
            }
            if (typeof(Delegate).IsAssignableFrom(t)) {
                MethodInfo invoke = t.GetMethod("Invoke")!;
                lines.Add($"M {Sig(t)} {Sig(invoke.ReturnType, Nullability.Create(invoke.ReturnParameter))} ({Params(invoke.GetParameters())})");
                continue;
            }
            foreach (FieldInfo f in t.GetFields(flags).OrderBy(f => f.Name, StringComparer.Ordinal)) {
                if (f.IsSpecialName || !f.IsPublic) { continue; }
                lines.Add($"M {Sig(t)} {(f.IsLiteral ? "const " : "static ")}{Sig(f.FieldType, Nullability.Create(f))} {f.Name}");
            }
            foreach (PropertyInfo p in t.GetProperties(flags).OrderBy(p => p.Name, StringComparer.Ordinal)) {
                MethodInfo? g = p.GetMethod, s = p.GetSetMethod();
                bool init = s?.ReturnParameter.GetRequiredCustomModifiers()
                    .Any(m => m.Name == "IsExternalInit") == true;
                string required = p.IsDefined(typeof(RequiredMemberAttribute), false) ? "required " : "";
                lines.Add($"M {Sig(t)} {required}{Sig(p.PropertyType, Nullability.Create(p))} {p.Name} {{ {(g?.IsPublic == true ? "get; " : "")}" +
                          $"{(s == null ? "" : s.IsPublic ? (init ? "init;" : "set;") : "private set;")} }}".TrimEnd());
            }
            foreach (EventInfo e in t.GetEvents(flags).OrderBy(e => e.Name, StringComparer.Ordinal)) {
                lines.Add($"M {Sig(t)} event {Sig(e.EventHandlerType!, Nullability.Create(e))} {e.Name}");
            }
            foreach (ConstructorInfo c in t.GetConstructors(flags).OrderBy(c => Params(c.GetParameters()), StringComparer.Ordinal)) {
                lines.Add($"M {Sig(t)} new({Params(c.GetParameters())})");
            }
            foreach (MethodInfo m in t.GetMethods(flags)
                         .Where(m => !m.IsSpecialName && !m.Name.Contains('<') && m.Name != "Deconstruct"
                                     && m.GetBaseDefinition().DeclaringType != typeof(object))
                         .OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => Params(m.GetParameters()), StringComparer.Ordinal)) {
                lines.Add($"M {Sig(t)} {(m.IsStatic ? "static " : "")}{Sig(m.ReturnType, Nullability.Create(m.ReturnParameter))} {m.Name}({Params(m.GetParameters())})");
            }
        }
        return lines.ToArray();
    }

    private static string Params(ParameterInfo[] ps) =>
        string.Join(", ", ps.Select(p => (p.ParameterType.IsByRef ? (p.IsIn ? "in " : p.IsOut ? "out " : "ref ") : "")
            + Sig(p.ParameterType, Nullability.Create(p)) + (p.HasDefaultValue ? $" = {Default(p.DefaultValue)}" : "")));

    private static string Default(object? value) => value switch {
        null => "null", bool b => b ? "true" : "false", string s => JsonSerializer.Serialize(s),
        char c => JsonSerializer.Serialize(c.ToString()), _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    /// <summary>The API's own types by simple name; the BCL's by their C# keyword or full name, unqualified by assembly.</summary>
    private static string Sig(Type t) => Sig(t, null);

    private static string Sig(Type t, NullabilityInfo? info) {
        string nullable = !t.IsValueType && info?.ReadState == NullabilityState.Nullable ? "?" : "";
        if (t.IsByRef) { return Sig(t.GetElementType()!, info); }
        if (t.IsArray) { return Sig(t.GetElementType()!, info?.ElementType) + "[]" + nullable; }
        if (t.IsGenericType) {
            Type def = t.GetGenericTypeDefinition();
            string name = Name(def);
            if (name.StartsWith("System.Nullable`", StringComparison.Ordinal)) { return Sig(t.GetGenericArguments()[0], null) + "?"; }
            int tick = name.IndexOf('`');
            if (tick > 0) { name = name[..tick]; }
            NullabilityInfo[] args = info?.GenericTypeArguments ?? [];
            return $"{name}<{string.Join(", ", t.GetGenericArguments().Select((arg, i) => Sig(arg, i < args.Length ? args[i] : null)))}>{nullable}";
        }
        return Name(t) + nullable;
    }

    private static string Name(Type t) => t.IsNested ? Name(t.DeclaringType!) + "." + t.Name
        : Keyword(t) ?? (t.Namespace == NS ? t.Name : t.FullName ?? t.Name);

    private static string? Keyword(Type t) => t.FullName switch {
        "System.Int32" => "int", "System.Int64" => "long", "System.Single" => "float", "System.Double" => "double",
        "System.Boolean" => "bool", "System.String" => "string", "System.Object" => "object", "System.Void" => "void",
        _ => null,
    };
}
