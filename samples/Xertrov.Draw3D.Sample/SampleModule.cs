// Xertrov.Draw3D.Sample: a consumer of draw3d's public API, and the source of the code snippets in docs/api.md
// (each sits between a `// docs:<id> begin` and a `// docs:<id> end` marker; a test keeps the page and the sample in
// step). Public API only: everything it uses of draw3d is in Xertrov.Draw3D.Api or is the module type.
//
// While draw3d is loaded it:
//   - draws a marker with a label on the player and a retained ring under them (sample.marker),
//   - in battle, puts an x-ray beacon and a ring on every enemy (sample.enemies),
//   - shows one ImGui line with draw3d's status and where the player is on screen (sample.readout),
//   - outside battle, draws a texture made in memory on a billboard and an icon, and a turning textured pyramid
//     mesh (sample.textures).
// Without draw3d it shows only the readout line ("draw3d absent") and logs one line.
//
// The reference to draw3d is compile-only. This file names no draw3d type: init and render_imgui run without
// xertrov.draw3d.dll too, and a method that names one of its types anywhere fails to compile at run time when the
// assembly is missing. Everything typed lives in SampleModule.Draw.cs, in methods only called once draw3d was found.
//
// A public example, not an automated-play mod: it carries no ff33 achievement block.

using System.Numerics;
using System.Runtime.CompilerServices;
using Hexa.NET.ImGui;

namespace Xertrov.Draw3D.Sample;

[FhLoad(FhGameId.FFX)]
public sealed partial class SampleModule : FhModule {
    private sealed class SampleSettings : FhSettingProvider<SampleModule> {
        public readonly FhSettingToggle marker = new("sample.marker", true);
        public readonly FhSettingToggle enemies = new("sample.enemies", true);
        public readonly FhSettingToggle readout = new("sample.readout", true);
        public readonly FhSettingToggle textures = new("sample.textures", true);

        protected override IEnumerable<FhSetting> get() => [marker, enemies, readout, textures];
    }

    private readonly SampleSettings? _settings;
    private bool _started;                 // draw3d was found and the sample registered its drawing: Draw.cs owns the state
    private string _readout = "draw3d absent";

    /// <summary>Fahrenheit takes a settings provider from the module's constructor only.</summary>
    public SampleModule() { _settings = new SampleSettings(); }

    public override bool init(FhModContext mod_context, FileStream global_state_file) {
        // docs:absent begin
        // The reference to draw3d is compile-only. init runs without draw3d too, so it names none of its types: it looks
        // the mod up by id, then calls start(), whose signature is type-free (it lives in SampleModule.Draw.cs).
        bool loaded = FhApi.Mods.get_mods().Any(m => m.Manifest.Id == "xertrov.draw3d");
        if (!loaded) {
            _logger.Info("draw3d absent: it is not loaded, so the sample shows only its ImGui readout; " +
                         "list xertrov.draw3d in mods/loadorder");
            return true;
        }
        try { _started = start(mod_context.Paths.ModDir.FullName); }
        catch (Exception e) {                    // not the draw3d this was compiled against: say so, run on
            _logger.Error($"draw3d sample: could not start with the draw3d that is loaded: {e}");
        }
        return true;
        // docs:absent end
    }

    public override void render_imgui() {
        if (_settings?.readout.get() != true) { return; }
        if (_started) { _readout = readout_line() + "  " + measure_line(); }   // typed, in Draw.cs; the fallback below names no draw3d type
        ImDrawListPtr dl = ImGui.GetForegroundDrawList();
        dl.AddText(new Vector2(12, 12), 0xFFFFFFFF, _readout);
    }
}
