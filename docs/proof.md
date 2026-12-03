# draw3d: the proof matrix

What has been shown, how, and what is still open, against the success criteria and live checks of the design
(`docs/superpowers/specs/2026-12-03-draw3d-design.md`, sections 1 and 10). "Live" means a scratch game instance under
Proton (DXVK, D3D11 feature level 0xB000) with Fahrenheit alpha12, fps-unlock at 60 fps, reached by save, `goto_room`
or `battle.start`. Screenshots are in the progress gallery (`~/served-html/ffx-draw3d/progress/`) unless a path is
given. Game addresses and their confidence are in ff33 `research/ffx/2026-12-03-draw3d-injection.md`.

Status: **done**, **partly** (some cases shown), **open** (not shown yet).

## Success criteria (design section 1)

| # | Criterion | Status | Evidence |
|---|---|---|---|
| 1 | A marker in 3 lines, shown in the field and in battle, hidden behind walls, right in every aspect ratio | partly | Sample `docs:marker` region (3 lines, README); field (Luca bridge, gate; Bevelle 182) and battle (Besaid beach) live; occlusion live (M1 spike, research section 6). Widerscreen wide/tall: an independent live check by ffx-widerscreen is running (notes `draw3d-widerscreen-check/`). |
| 2 | Lines, wire and filled shapes, textured meshes, billboards and text depth-test, with XRay and Always | partly | Lines, shapes, billboards, text, XRay (magenta marker) and Always live in the demo; RecorderTests cover the depth keys. Textured meshes: lane `tex` under review. |
| 3 | No crash, leak or state corruption across room changes, battles, FMVs, sphere grid, Esc, resize, Alt+Enter, soft reset, fps-unlock redraws; pixel-identical with nothing drawn | partly | 20-hop room soak (rooms 77/123): RSS flat 544-549 MB, 2 packets, 0 strays/faults. Battles, soft reset, Esc menu, pre-rendered room, fps-unlock 60: live, no faults. Live on/off toggle diff: off changes only draw3d's pixels (2.3 %, all inside drawn items). Open: FMV, sphere grid, resize, Alt+Enter, a 100-change leak run, the strict "loaded vs not loaded" pixel identity. |
| 4 | Cost: ~0 with nothing to draw; 10 000 lines + 1 000 shapes under 1 ms per thread; callback under 50 µs | partly | Measured with the debug readout (CPU stopwatch): sample 0.04-0.06 ms build; demo 0.40-0.48 ms field / 0.77 ms battle build, 0.06-0.12 ms render-thread draw; 60 fps kept. Nothing to draw: no packet is built or queued (`empty` counter). Open: the 10 000-line stress scene and GPU timestamps. |
| 5 | Unit tests, sample, docs from the sample, CI with Fahrenheit main, live proof with screenshots | done | 185 tests (`tests/Xertrov.Draw3D.Tests`), API snapshot, docs/sample sync test, x86 JIT check (wine locally, Windows in CI), upstream-main compile job, package job; sample mod; `docs/api.md` built from it; gallery. |

## Live checks (design section 10)

| Check | Status | Evidence |
|---|---|---|
| One callback per rendered frame (title, field, battle) | done | M1 spike (research section 6); `rendered == built` in every stats line since. |
| Occlusion (hidden behind a wall; XRay dimmed; Always shown) | done | M1 spike; demo markers. |
| Toggle diff (draws on vs off, same frame) | done | `enabled` applies live (694a1e3): Luca bridge on/off/on, only drawn pixels differ. |
| Pixel identity (loaded vs not loaded, nothing drawn) | open | Needs two launches and a paused identical frame. |
| Fades cover World drawings; `g_ScreenFadeDelegated` stays 0 | partly | By construction: World draws before `renderScreenFade` 0x0066a841 (research section 8); draw3d registers flag 0x4000 only. Not yet captured live. |
| Actor anchors in battle | done | Besaid battle: rings and beacons on enemies and party. |
| Anchors follow the drawn model at 60 fps | done | 9cca249: mid-run frame at Luca bridge, ring under the running model. |
| A pre-rendered (2D) room | done | Bevelle 182: `Field2D`, anchors and tags on the painted floor. |
| Overlay over the game's UI | done | 2dbffeb: overlay text over the battle command window. |
| Room changes (leak) | partly | 20 hops flat; 100 not run. |
| Soft reset | done | Soft reset from a battle, reload, draws resume, no faults. |
| Esc / field menu | partly | Full-screen menu: no 3D scene, nothing drawn (correct). The Esc menu over a 3D scene not captured. |
| Aspect sweep with Widerscreen (16:9, 21:9, 32:9, tall) | open | Running (ffx-widerscreen, instance 22). |
| MSAA on/off | open | |
| FMV, sphere grid, resize, Alt+Enter | open | |
| AfterPost layer (crisp text after post-processing) | open | Hook point found (`renderBright` 0x00695440, research section 8); brief in ff33 notes `draw3d-afterpost/`. |
| One far camera at Luca's gate hides drawings above the wall | open | Notes `draw3d-issues/sea-backdrop-occlusion.md`; needs the depth readback. |

## Reviews

| Round | Scope | Result |
|---|---|---|
| Core r1 | everything before textures | 14 findings; fixed: 1, 2, 5-8, 9a/b/c/e, 10, 12, 13b; waiting on the texture merge: 3, 4, 9d, 11 |
| Textures r1 | lane `tex` | running |
