using System.Reflection;
using System.Runtime.CompilerServices;

// jitcheck <mod.dll> <fahrenheit bin dir>: JIT-compiles every method of every type in the DLL (nothing runs) and
// prints the methods marked NoOptimization (those are compiled MinOpts on purpose). Run with
// DOTNET_TieredCompilation=0, DOTNET_JitStdOutFile=<file> and DOTNET_JitDisasmSummary=1; scripts/jitcheck.sh reads
// the summary.
if (args.Length < 2) { Console.Error.WriteLine("usage: jitcheck <mod.dll> <fahrenheit bin dir>"); return 2; }
string modDir = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
// the mod's folder, Fahrenheit's bin, then sibling mod folders (a consumer's dependencies, e.g. a mod that uses draw3d)
string[] siblings = Directory.Exists(Path.GetDirectoryName(modDir)) ? Directory.GetDirectories(Path.GetDirectoryName(modDir)!) : [];
string[] probe = [modDir, args[1], .. siblings];
AppDomain.CurrentDomain.AssemblyResolve += (_, e) => {
    foreach (string dir in probe) {
        string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
        if (File.Exists(path)) { return Assembly.LoadFrom(path); }
    }
    return null;
};

const BindingFlags ALL = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                       | BindingFlags.DeclaredOnly;
Assembly asm = Assembly.LoadFrom(args[0]);
Type[] types;
try { types = asm.GetTypes(); }
catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
int compiled = 0, failed = 0;
foreach (Type t in types) {
    if (t.ContainsGenericParameters) { continue; }
    IEnumerable<MethodBase> methods = t.GetMethods(ALL).Cast<MethodBase>().Concat(t.GetConstructors(ALL));
    foreach (MethodBase m in methods) {
        if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null) { continue; }
        if ((m.MethodImplementationFlags & MethodImplAttributes.NoOptimization) != 0) {
            Console.WriteLine($"NOOPT {t.FullName}:{m.Name}");
        }
        try { RuntimeHelpers.PrepareMethod(m.MethodHandle); compiled++; }
        catch (Exception e) { failed++; Console.WriteLine($"FAIL {t.FullName}:{m.Name}: {e.GetType().Name}: {e.Message}"); }
    }
}
foreach (string ns in types.Select(t => t.Namespace).OfType<string>().Where(n => n.Length > 0).Distinct()) { Console.WriteLine($"NS {ns}"); }
Console.WriteLine($"compiled {compiled}, failed {failed}");
return failed == 0 ? 0 : 1;
