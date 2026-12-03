// xertrov.draw3d: the Fahrenheit module. Design: docs/superpowers/specs/2026-12-03-draw3d-design.md.

namespace Xertrov.Draw3D;

/// <summary>The draw3d module. Its full type name is permanent: Fahrenheit keys settings and the lang folder on it,
///     and consumers find it with <c>FhModuleHandle&lt;Draw3DModule&gt;</c>.</summary>
[FhLoad(FhGameId.FFX)]
public sealed unsafe partial class Draw3DModule : FhModule {
    public override bool init(FhModContext mod_context, FileStream global_state_file) {
        _logger.Info($"xertrov.draw3d {mod_context.Manifest.Version}");
        return true;
    }
}
