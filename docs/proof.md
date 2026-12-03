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
| 1 | A marker in 3 lines, shown in the field and in battle, hidden behind walls, right in every aspect ratio | done | Sample `docs:marker` region (3 lines, README); field (Luca bridge, gate; Bevelle 182) and battle (Besaid beach) live; occlusion live (M1 spike, research section 6). Aspect sweep with Widerscreen by ffx-widerscreen (notes `draw3d-widerscreen-check/verdict.md`, draw3d fbe3df1 + Widerscreen 789c1ee): world anchors, window coordinates and no stretch PASS at 1920x1080, 3440x1440, 5120x1440 and 1080x1440 in Luca 123, Bevelle 182 (pre-rendered inset) and a Besaid battle. |
| 2 | Lines, wire and filled shapes, textured meshes, billboards and text depth-test, with XRay and Always | done | Lines, shapes, billboards, text, XRay (magenta marker) and Always live in the demo; RecorderTests cover the depth keys. Textures and meshes (lane `tex`, merged 50c4431): the sample's checker texture on a billboard and an icon and its lit textured pyramid mesh, live at Luca 123, Bevelle 182 and in a Besaid battle (depth-tested among the party), 8da6115; decoders byte-exact against Pillow/ImageMagick and fuzzed (review). |
| 3 | No crash, leak or state corruption across room changes, battles, FMVs, sphere grid, Esc, resize, Alt+Enter, soft reset, fps-unlock redraws; pixel-identical with nothing drawn | partly | 100-hop room soak (rooms 123/77): RSS settles at 544-547 MB, 2 packets, 0 strays/faults over 15 764 frames. Battles, soft reset, Esc menu, pre-rendered room, fps-unlock 60: live, no faults. Live on/off toggle diff: off changes only draw3d's pixels (2.3 %, all inside drawn items). Open: FMV, sphere grid, resize, Alt+Enter, the strict "loaded vs not loaded" pixel identity. |
| 4 | Cost: ~0 with nothing to draw; 10 000 lines + 1 000 shapes under 1 ms per thread; callback under 50 µs | partly | Debug readout (CPU stopwatch), live Proton x86 at 60 fps: sample 0.04-0.06 ms build; demo 0.40-0.48 ms field / 0.77 ms battle build, 0.06-0.12 ms draw. Stress scene (`dev.stress`, 10 000 lines + 1 000 shapes, 116 556 vertices, 680 draws; 39a962d, Bevelle 182): build 1.6-2.3 ms on the game thread (was 3.5-4.7 ms before 39a962d), draw 0.35-0.58 ms and overlay 10-28 µs on the render thread, 60 fps kept, 0 dropped. Offline x64 recording: 0.98 ms with 10 000 separate `Line` calls, 0.65 ms with one `Lines(span)` call (the scene's own trigonometry is 0.07 ms of it). So the render thread meets the target, the game thread does not: about 2x over live on x86 (the JIT's x86 code is about 2x slower than x64 here). Where the game-thread time goes (offline x64): a separate `Line` call costs about 48 ns, of which its vertices are about 5 ns; the rest is per-call bookkeeping (style, anchor, merging). One `Lines(span)` call for the same 10 000 lines takes a third of the time, which is what the docs recommend. A one-record-per-segment line format would save about 15 % here (measured share of vertex writing) and is not planned for 1.0. Nothing to draw: no packet is built or queued (`empty` counter). Open: GPU timestamps. |
| 5 | Unit tests, sample, docs from the sample, CI with Fahrenheit main, live proof with screenshots | done | 185 tests (`tests/Xertrov.Draw3D.Tests`), API snapshot, docs/sample sync test, x86 JIT check (wine locally, Windows in CI), upstream-main compile job, package job; sample mod; `docs/api.md` built from it; gallery. |

## Live checks (design section 10)

| Check | Status | Evidence |
|---|---|---|
| One callback per rendered frame (title, field, battle) | done | M1 spike (research section 6); `rendered == built` in every stats line since. |
| Occlusion (hidden behind a wall; XRay dimmed; Always shown) | done | M1 spike; demo markers. |
| Toggle diff (draws on vs off, same frame) | done | `enabled` applies live (694a1e3): Luca bridge on/off/on, only drawn pixels differ. |
| Pixel identity (loaded vs not loaded, nothing drawn) | open | Needs two launches and a paused identical frame. |
| Fades cover World and AfterPost drawings; `g_ScreenFadeDelegated` stays 0 | done | A battle escape (Besaid, instance 27, reached by `battle.start`): enemy beams and rings (World) and enemy tags (AfterPost) darken with the scene to black over 6 frames, the Overlay readout stays on top. The first capture found the anchored drawings gone 3 frames before the fade (anchors stopped at `g_BtlStatus` 0x1f); fixed: battle anchors resolve through the battle's end phase once the fight was seen, never during the load (`BattleActorsLatch`, `GameGlueTests`). `goto_room` hops have no fade. |
| Actor anchors in battle | done | Besaid battle: rings and beacons on enemies and party. |
| Anchors follow the drawn model at 60 fps | done | 9cca249: mid-run frame at Luca bridge, ring under the running model. |
| A pre-rendered (2D) room | done | Bevelle 182: `Field2D`, anchors and tags on the painted floor. |
| Overlay over the game's UI | done | 2dbffeb: overlay text over the battle command window. |
| Room changes (leak) | done | 100 `goto_room` hops between Luca rooms 123 and 77 (3bbe1bb, demo and sample on, instance 27): RSS 621 MB after the first hop, settling to 544-547 MB from hop 50 on (no growth); 15 764 frames built, queued and rendered; 2 packets, 0 reclaimed, 0 strays, 0 queue failures, 0 faults; no error or warning in the log. |
| Soft reset | done | Soft reset from a battle, reload, draws resume, no faults. |
| Esc / field menu | partly | Full-screen menu: no 3D scene, nothing drawn (correct). The Esc menu over a 3D scene not captured. |
| Aspect sweep with Widerscreen (16:9, 21:9, 32:9, tall) | done | ffx-widerscreen (instance 22, `draw3d-widerscreen-check/verdict.md`): every settled case PASS. One transient FAIL (the first capture after a 5120 to 1080 resize in battle put the overlay 2020 px right, off screen) was the overlay using the previous Present's window size; fixed in 39a962d (the overlay letterboxes into the back buffer it draws to; `GameGlueTests.a_stale_window_explains_the_widerscreen_resize_offset`). Not reached: actor rings in the added side strips; the overlay over the command window at wide sizes. Open: a live re-run of the resize. |
| MSAA on/off | open | |
| FMV, sphere grid, resize, Alt+Enter | open | |
| AfterPost layer (crisp text after post-processing) | done | Chaining hook on `renderBright` 0x00695440 queues a second render callback per frame; instance 27, demo and sample on, Luca 123, room 77 and a Besaid battle: `after post 2513/2513/0` (queued/drawn/missed), 2 packets, 0 reclaimed, 0 strays, 0 faults; labels and tags drawn, AfterPost pass 23-25 us on the render thread. MSAA and post-AA were off in that prefix (`MSAA=0`, `PostAA=PAA_OFF`); with MSAA on AfterPost draws with World (review r1 S1; decided from the scene target's multisample byte +5, which `PostProcessManager_setMSAA` 0x00697e10 sets). FXAA live (instance 27, `PostAA=PAA_FXAA`): World draws are anti-aliased with the scene, AfterPost labels stay sharp, after post 2046/2046/0. MSAA live: open. `MSAA=2` in GameSetting.ini left `g_Settings`+0x38 at 0 and the World pass targets at 1 sample (logged: `world pass targets: colour 1 sample(s), depth 1 sample(s)`); next: enable it from the in-game video settings (`FFEscMenu_applyVideoSettings` 0x006ff290 maps the menu choice through [0, 2, 4, 8] into that word). The first run found no scene view in any frame (the view chain was one pointer too deep, research section 8 corrected); 120 misses in a row now put AfterPost back on the World layer and log why. |
| The game's water pass painted over World drawings that write no depth (room 77 sea) | done | Cause: `postTransparent` (refractive water) after the 0x4000 callback (ff33 research `2026-12-03-draw3d-late-draw.md`). Fix: the World layer split by depth write; non-depth-writing items draw in a late callback queued from the `isGlowAfterVFX` 0x0065efa0 join between the game's `beginScene(0)` and `endScene(1)`. Live, instance 27, room 77: Test, TestWrite, XRay and AfterPost columns all full height over the sea (notes s20 before, s30 after); late 3061/3061/0, after post 3061/3061/0, 2 packets, 0 reclaimed, 0 strays, 0 faults; late pass 21-46 us. |

## Reviews

| Round | Scope | Result |
|---|---|---|
| Core r1 | everything before textures | 14 findings; fixed: 1, 2, 5-8, 9a-e, 10, 11, 12, 13b; with the texture merge: 3 (retained textures and meshes), 4 (meshes in anchor scopes) |
| Textures r1 | lane `tex` 312f266 | merge after fixes: 5 should-fix (anchored retained meshes, textured points, decode memory, retained icon aspect, loader guard) and the late-callback lease case (S6, covered by the serial-token pool) |
| Textures r2 | lane `tex` 14bd371 | merge: all fixed and pinned (3 mutation checks), 228 tests, jitcheck ok; the nits done on main in 8da6115 |
