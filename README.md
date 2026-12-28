# draw3d (`xertrov.draw3d`)

draw3d is a mod for **FINAL FANTASY X HD Remaster** (Steam) that lets other mods draw in the game's 3D world: markers,
rings, beams, paths, name tags, text, solid and wire shapes, billboards and textured meshes. They sit in the scene
like the game's own objects: hidden behind walls and characters (or seen dimmed through them), under the game's
menus and HUD, at the right place at every resolution and aspect ratio. It runs on the
[Fahrenheit](https://github.com/fahrenheit-crew/fahrenheit) mod framework.

draw3d shows nothing by itself. Install it when another mod asks for it (a multiplayer mod's player tags, a route
or debug view), or turn on its demo scene to see what it can do.

![The demo scene in a temple room at Bevelle: rings under the player, name tags, beams, a marker with a spiral of motes, a wire box and a lit sphere, all placed in the painted room](docs/images/bevelle-demo.jpg)

*draw3d's demo scene in a pre-rendered room at Bevelle. The rings, beams and tags follow the characters and are hidden
by the scenery in front of them.*

## What it does

- **Drawing that belongs in the scene.** Everything a mod draws is depth-tested against the game's own geometry: a
  marker behind a pillar is hidden by it, or drawn dimmed through it when the mod asks for x-ray.
- **Under the game's UI.** World drawings sit under the battle menus, message windows and the Esc menu, and fade
  with the game's screen fades. A separate overlay layer draws over everything, for debug readouts.
- **Glued to characters.** Markers and tags can follow the player, party members and enemies. With a frame-rate
  unlocker they follow the smoothly moving model at 60 fps and above, not the game's 30 Hz ticks.
- **Textures and models.** Mods load PNG, TGA and DDS images from their own folder (or make them in memory) and build
  meshes, then draw them lit and textured as solid models, billboards and icons. Loading happens in the background,
  so the game never waits for it.
- **Everywhere the game draws 3D.** Fields, pre-rendered rooms, battles (summons and Overdrives included) and
  in-engine story scenes, at any resolution, and together with [Widerscreen](https://github.com/clankercode/ffx-widerscreen)
  on wide and tall screens.
- **Light on the game.** draw3d draws through the game's own render delegation and two chaining hooks that act once
  per frame (after the game's water, after its post-processing), and leaves the graphics state exactly as it found
  it (checked live, 6 976 passes). Measured with its debug readout (Proton, 60 fps):

  | Scene | Drawings / vertices | Build (game thread) | Draw (render thread) | GPU |
  |---|---|---|---|---|
  | The sample mod (marker, tag, beacons) in a field | 13 / 436 | 0.04–0.06 ms | under 0.1 ms | |
  | The demo scene in a field | 47 / 4 924 | 0.40–0.48 ms | 0.09–0.12 ms | |
  | The demo scene in a battle | 137 / 7 932 | 0.77 ms | 0.12 ms | 0.04 ms |
  | Stress test: 10 000 lines and 1 000 shapes | 681 / 116 556 | 1.6–2.3 ms | 0.35–0.58 ms | 0.24 ms¹ |

  ¹ Measured with the stress test, the demo and the sample together (807 drawings, 124 024 vertices).

  The game kept its 60 fps in every case. The stress row shows the earlier live build; after the recorder
  optimisation, the same animated workload builds in **0.70 ms** with separate `Line` calls or **0.45 ms** with
  `Lines(span)` offline (Proton x86, .NET 10.0.15, best of five warm batches of 150 frames). Live (stress test alone, a busy machine, 7 679 frames),
  the typical frame builds in **0.76 ms** with `Lines(span)` and 0.99 ms with separate `Line` calls (medians), and
  draw3d's own work in the game's callback (camera, anchors, queueing) is **15 µs** (6 µs with nothing to draw). The
  tail is longer: a quarter of the `Lines(span)` frames and 1.4 % of the callbacks went over budget on that host, so
  the per-frame budget is met by the typical frame, not every frame ([proof](docs/proof.md), criterion 4).
  Most of the demo's build time is its own geometry (spheres, spirals,
  grids); a mod pays for what it draws.
- **Safe to switch off.** Turn it off in the settings and every drawing disappears at once; mods that use it keep
  working.

| Markers stay on a running character (60 fps) | Name tags over the scene, an overlay readout over the battle menu |
|:---:|:---:|
| ![The player running across the Luca bridge with the cyan ring under the model](docs/images/luca-bridge-running.jpg) | ![A battle on Besaid beach: rings under the party and enemies, enemy beacons, and a green overlay readout drawn over the command window](docs/images/battle-overlay.jpg) |

## Requirements

- **The game.** FINAL FANTASY X HD Remaster on Steam, build 25501027. FFX-2 is not supported.
- **Fahrenheit 1.1.0**, the mod framework draw3d runs on, with the .NET 11 runtime it needs (its
  installation guide lists everything). For Fahrenheit alpha12 use draw3d 0.1.0.
- **Windows or Linux.** draw3d has only been tested on Linux with Steam Proton (DXVK). It should work on native
  Windows (Direct3D 11), and reports are welcome.

draw3d needs nothing besides Fahrenheit: its shaders and its text font are built into the DLL, and it decodes PNG,
TGA and DDS images itself (JPEG and BMP through Windows' own decoder).

## Install

1. **Install Fahrenheit.** Download [Fahrenheit v1.1.0](https://github.com/fahrenheit-crew/fahrenheit/releases/tag/v1.1.0)
   and follow its [installation guide](https://github.com/fahrenheit-crew/fahrenheit/blob/main/docs/guides/guide-install.md).
2. **Add draw3d.** Download `xertrov.draw3d.zip`. Start Fahrenheit's launcher (`fhstart`), choose **Mods > Install Mod** and pick the zip, then enable the mod in the list.
   By hand: copy the zip's `xertrov.draw3d` folder into the `mods` folder of your Fahrenheit installation.
3. **Check the load order.** In the launcher's mod list, keep draw3d **below** every mod that uses it: the launcher
   loads its list from the bottom up. If you start `fhstage0.exe` yourself instead, add a line `xertrov.draw3d` to
   `mods/loadorder` (see [Load order](#load-order)).
4. **Start the game** through Fahrenheit. To see draw3d at work without another mod, turn on its demo scene (below).

To build it yourself instead, install the .NET 11 SDK, run `dotnet build Xertrov.Draw3D.slnx -c Release` in a copy
of this repository, and copy `artifacts/deploy/rel/mods/xertrov.draw3d` into `mods`.

## Settings

Press **F7** during play to open Fahrenheit's mod settings, then pick draw3d. The code after each name is the
setting's id.

| Setting | What it does | Default | Applies |
|---|---|---|---|
| **Enabled** `enabled` | Off: draw3d draws nothing. Mods that use it keep working, but their drawings are not shown. | On | On closing the menu |
| **Debug readout** `debug.hud` | A small window with draw3d's status, the frame's drawings, vertices and draw calls, anything dropped or rejected, the time each pass takes on the CPU and the GPU, the game's depth at the screen centre, under the player and under the mouse (with the world point it is), and one line per mod with its drawing time. | Off | On closing the menu |
| **Vertex limit per frame** `limits.max_vertices` | The most vertices all mods together may draw in one frame (4 per line or text character, 3 per triangle). Beyond it, further drawings are skipped for that frame and counted in the readout. | 262 144 | Restart |
| **Demo scene (dev)** `dev.demo` | One of each kind of drawing around the player, for testing and screenshots. | Off | Restart |
| **Stress scene (dev)** `dev.stress` | 10 000 lines and 1 000 shapes around the player, to measure draw3d's cost in the debug readout. | Off | Restart |
| **State check (dev)** `dev.state_check` | After each draw3d pass, reads the graphics state again and logs the first difference from before. For testing other graphics mods alongside draw3d. | Off | On closing the menu |

Fahrenheit saves the settings in `config/global/xertrov.draw3d/Xertrov.Draw3D.Draw3DModule.json` inside its
installation folder.

![draw3d's debug readout: status, counts and one line per mod](docs/images/debug-readout.png)

## Load order

draw3d works with any load order, but it should load before the mods that use it, so it is there when they look for
it. In the launcher's mod list that means **below** them; the launcher writes `mods/loadorder` from the bottom of its
list to the top each time you press Play. In the file itself, draw3d goes **above** them. With Widerscreen, either order works: draw3d hooks nothing Widerscreen hooks, and its
drawings follow Widerscreen's wider or taller view by themselves.

```text
xertrov.widerscreen
xertrov.draw3d
your.mod.using.draw3d
```

## Known limits

- **No drawing in full-screen menus, movies and loading screens.** There is no 3D scene there for a drawing to
  belong to.
- **Lines and rings under refractive water show over it.** The game draws some water (the sea at Luca, for one)
  after the world; draw3d draws its depth-writing shapes before that water, so water in front still covers them,
  and everything that writes no depth (lines, rings, beams, x-ray) after it, so the water never paints over them.
  A line that is really under the water's surface is the price.
- **With multisampling (MSAA) on, labels draw with the world.** Text and tags then go through the game's own
  post-processing (anti-aliasing, bloom) instead of being drawn after it, so they can look a little softer. Tested
  at 2x; the log says once that it happened.

### Not tested yet

- Native Windows.

## Reporting a bug

Please include your setup (resolution, screen mode, Windows or Linux with your Proton version), the mods you use
with draw3d, your Fahrenheit version and your `mods/loadorder`, and the log: Fahrenheit writes a new folder into its `logs` folder each time
the game starts; attach `Xertrov.Draw3D.Draw3DModule.log` from the newest one (its first line has the draw3d
version), and `core.log` too if the game crashed. A screenshot with the debug readout on helps.

After a crash, Fahrenheit also saves a crash log and a crash dump in its `crash` folder. Say that you have them, but do
not attach them to a public issue: they may contain personal information.

## For mod authors

draw3d's public API is `Xertrov.Draw3D.Api`: reference the DLL compile-only, register a frame source, and draw. A
marker on the player is three lines:

```csharp
_context = d3.CreateContext("my.mod", mod_context.Paths.ModDir.FullName);
_context.AddFrameSource(f => f.Marker(Anchor.Player(), new MarkerStyle { Color = Color4.Cyan }));
```

The reference is [docs/api.md](docs/api.md). Every example in it comes from the sample mod in
[samples/](samples/Xertrov.Draw3D.Sample), which uses only the public API and still runs when draw3d is not installed.
The API follows semantic versioning: within 1.x it only grows, and a snapshot test keeps it that way.
If you write your own D3D11 code inside the game, [docs/modding-notes.md](docs/modding-notes.md) has what draw3d learned
about the render thread, the passes after the world, MSAA, the x86 JIT trap and GPU timing. [docs/proof.md](docs/proof.md)
lists what has been checked live.

## Licence

draw3d's own code is released into the public domain under [the Unlicense](LICENSE). The built-in font is DejaVu Sans
Bold (Bitstream Vera licence, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). Fahrenheit has its own licence:
the [GNU Lesser General Public License, version 3.0 or later](https://github.com/fahrenheit-crew/fahrenheit/blob/main/COPYING.LESSER).

## Credits

draw3d is made by XertroV and built on [Fahrenheit](https://github.com/fahrenheit-crew/fahrenheit), © 2023–2026 The
Fahrenheit contributors.

draw3d is a fan-made mod and is not affiliated with Square Enix.
