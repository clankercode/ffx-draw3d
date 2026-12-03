# ffx-draw3d (`xertrov.draw3d`): design

Date: 2026-12-03. Status: design, approved by an independent review (the user set this as an autonomous goal, so
the brainstorming approval gate runs as an independent review, section 13).

## 1. Intent

What the user asked for (Max, 2026-12-03, the session goal):

- A Fahrenheit mod for FINAL FANTASY X HD Remaster (Steam build 25501027, Fahrenheit alpha12) that **lets other mods
  draw 3D things in the world**: "essentially as though they are natively integrated into the game", **properly
  interacting with the depth buffer**.
- **Exports** for other plugins: visual indicators, real geometry with textures, possibly wireframes, debug utils.
  "A one-stop-shop for all things mods require to draw nicely in the world space."
- Builds on Fahrenheit and works well with it and with other mods. **No runtime dependency beyond Fahrenheit**;
  anything else (e.g. texture decoding) bundled.
- Widerscreen (`/data/projects/ffx-widerscreen`) is the bar for "one of my ffx mods": exceed it.
- Its own git repo (`/data/projects/ffx-draw3d`, linked from ff33 as `mod/draw3d`), maintained by this lane.

Assumptions (not said by the user; the reviewer and the user can correct them):

- FFX only (not FFX-2 / Last Mission), like Widerscreen v1.
- Consumers are C# Fahrenheit mods. They reference draw3d compile-only and must keep working when it is absent.
- The first consumers are ff33's own tools (ghost playthrough markers, route/waypoint display, debug overlays of
  trigger volumes and nav meshes, battle target indicators) and the multiplayer mod (other players' positions).
- "Native" means: occluded by the world, lit and fogged like it when asked, under the HUD and menus, and drawn before
  the game's post-processing (so screen fades, blur and the pause darkening apply to it as to the world).

Success criteria:

1. A consumer adds a marker at a world position in 3 lines and it shows in the field and in battle, hidden behind
   walls, at the right place in every aspect ratio (Widerscreen wide/tall included).
2. Lines, wire shapes, filled shapes, textured meshes, billboards and world-space text all depth-test against the
   game (with an opt-out "always visible" / "x-ray" mode).
3. No crash, leak or state corruption across room changes, battles, FMVs, the sphere grid, Esc menus, resize,
   Alt+Enter, soft reset and fps-unlock's redraw frames; the game renders identically with draw3d loaded and nothing
   drawn.
4. A frame with nothing to draw costs ~0; a frame with 10 000 lines and 1 000 shapes costs well under 1 ms of render
   thread time.
5. Unit tests (no game) for all maths and batching; a sample mod; API docs built from the sample; CI; a live proof
   with screenshots.

## 2. What we know about the game (research)

Full facts with addresses and confidence: ff33 `research/ffx/2026-12-03-draw3d-injection.md`. The design rests on:

- **Render thread.** The main thread records each frame as 72-byte render commands; `PRenderThread_processRenderCommands`
  0x00615550 plays them on the render thread, which owns the D3D11 immediate context (device created with flags 0:
  single-threaded). Every D3D11 call draw3d makes must be on that thread, inside the command stream.
- **Callback command 0x2c.** `PRenderCommandQueue_queueCallback` 0x005b5880 (`thiscall(renderer = scene+0xd0; fn,
  data)`) queues `fn(&{&g_RenderInterface, data})` (cdecl) to run in stream order on the render thread.
- **The injection point.** In `PhyreScene_render` 0x00668930, between `PhyreScene_Draw3DWorld` (opaque + transparent
  world) and `endScene` (resolve), `RenderDelegationHelper_runFlag4000` runs every delegation registered with flag
  0x4000, on the main thread. At that moment the main pass's targets are bound: colour pm+0x8c (slot 0), a second
  target pm+0x94 (slot 1), depth-stencil pm+0x90. The VFX, post-process (glow, blur, motion blur, distortion, USM,
  post-AA, fades) and all UI come after.
- **Registration without a code hook.** `graphicRegisterDelegation` 0x006429f0 (cdecl wrapper of
  `RenderDelegationHelper_registerDelegation` 0x006ade20, args data*, size, flags, fn) adds a delegation;
  `PhyreScene_fieldMapInitialize` clears all delegations on each map init, so draw3d re-registers when it is gone.
- **Matrices.** Main camera `*(g_PhyreScene 0x00ccb9d8 + 0xdc)`; view-projection at camera +0x74, row-vector,
  OpenGL clip z (-w..w); render space = game world with x and y negated. D3D11 wants z in 0..w: draw3d remaps.
  Depth is standard (cleared to 1.0, near = 0). Game world y points down.
- **Device.** Feature level 11_0, 10_1 or 10_0: shaders target `vs_4_0` / `ps_4_0`. Renderer object 0x00c94f00:
  device +0x6c, context +0x70, swapchain +0x74, bound RTVs +0x2b8 (count +0x2fc), DSV +0x2d8, target size
  +0x1334/+0x1338. Phyre caches its own bound state, so draw3d must restore everything it changes.
- **Fahrenheit.** `fh.dll` exposes CsWin32's D3D11/DXGI types publicly and Hexa.NET.DirectXTex (DDS/PNG/TGA/JPEG/WIC
  decode). `IFhPlatformUser` is internal, so draw3d reads the device from the renderer object. Hooks are queued in
  `init` and installed after; check them on the first update.

Open (checked live in milestone M1, section 11): the DSV format and sample count (R24G8 seen in a capture; MSAA
setting), what the slot-1 target pm+0x94 holds, that the delegation fires once per rendered frame (fps-unlock
redraws: the companion note `2026-12-03-draw3d-depth-viewport-fps.md` by ffx-widerscreen), and the viewport during
the pass under Widerscreen.

## 3. Approaches considered

**A. Present hook + depth copy (overlay).** Hook `IDXGISwapChain::Present` (as Fahrenheit's ImGui does), copy the
scene depth earlier, draw into the back buffer with a reprojected depth test. Rejected: the back buffer is the
post-processed, possibly pillarboxed, upscaled picture; the depth would need a copy each frame and a mapping from
the scene target to the window; it draws over the UI and menus and after fades. Not "native".

**B. Code hook on a function inside the 3D pass, then draw from that hook.** Hook `Draw3DWorld` or
`runFlag4000`, and from the hook issue D3D11 calls. Rejected as stated: those functions run on the **main** thread
while recording; D3D11 calls there race the render thread and the single-threaded device.

**C. Game delegation + render-thread callback (chosen).** A flag-0x4000 delegation (main thread, right after the
worlds are recorded) queues a 0x2c callback into the frame's command stream; the callback runs on the render thread
in order, with the world's colour and depth bound, and draws there. No code hook needed for the hot path. Fallback
when the delegation registry is unusable: a hook on `RenderDelegationHelper_runFlag4000` (always chains) that does
the same queueing.

**C+.** Same as C, plus optional extra layers at other points of the frame through the same mechanism: an "after
VFX, before post-process" layer (flag 0x40 or `beforeVFX`/`beforeEffects`) and an "overlay" layer at the end of
the frame (back buffer, no depth, over the UI) for debug text that must never hide. v1 ships the world layer and
the overlay layer; other layers are additive later.

## 4. Architecture

```
consumer mods (game thread, any thread for resource creation requests)
   │  IDraw3D: immediate draws (this frame) + retained objects (until disposed)
   ▼
Frontend (pure C#, no D3D)          ── tests run here, Linux, no game
   immediate recorder per consumer ─┐
   retained scene (handles)         ├─► FrameBuilder: one immutable FramePacket per game update
   resources (meshes, textures)     ─┘     (vertex/index arrays, draw items sorted by layer/pass/state, camera)
   │ publish (volatile swap, newest wins)
   ▼
Game-side glue (Draw3DModule, game thread)
   delegation flag 0x4000 registered / re-registered; on fire → queueCallback(render_cb, packet slot)
   │ 0x2c command, stream order
   ▼
Backend (render thread, D3D11)
   StateGuard: save all state draw3d touches; draw; restore
   ResourceCache: create/upload/release GPU objects for frontend resources (deferred releases)
   Pipeline: precompiled DXBC shaders × state objects (blend/depth/raster/sampler)
   DynamicRing: vertex/index/constant ring buffers (Map WRITE_DISCARD / NO_OVERWRITE)
```

### 4.1 Units (one purpose each)

| Unit | Files (`src/Xertrov.Draw3D/`) | Purpose | Depends on |
|---|---|---|---|
| Public API | `Api/*.Pure.cs` | interfaces and records consumers use | nothing |
| Maths | `Math/*.Pure.cs` | camera snapshot, game↔render space, clip-z remap, world→screen, frustum, ray from screen | `System.Numerics` |
| Geometry | `Geometry/*.Pure.cs` | tessellation: lines (thick quads), circles, arcs, boxes, spheres, cylinders, cones, capsules, arrows, grids, frusta, text glyph quads | Maths |
| Recorder | `Frame/*.Pure.cs` | immediate-mode command recording per consumer, retained objects, frame assembly, sorting, batching, limits | Geometry |
| Font | `Text/*.Pure.cs` | built-in bitmap font (embedded, our own), layout, billboard text | Recorder |
| Game glue | `Draw3DModule*.cs` | Fahrenheit module, settings, delegation registration, camera reads, state publishing | Fahrenheit, game |
| D3D11 backend | `Render/*.cs` | state guard, resource cache, shaders, rings, draw execution | CsWin32 types from fh.dll |
| Shaders | `Shaders/*.hlsl` + generated `Shaders/Dxbc.g.cs` | HLSL sources and their compiled DXBC bytes (build step, checked in) | — |

`*.Pure.cs` files use no Fahrenheit or game type; the test project compiles them on Linux (the Widerscreen pattern).

### 4.2 Threads and data flow

- **Consumers** call the API from the game thread (Fahrenheit `PreUpdate`/`PostUpdate`, hooks on game functions) or,
  for resource creation and retained objects, any thread (lock-protected, cheap).
- **Frame build** happens on the game thread when the delegation fires (it runs inside `PhyreScene_render`, i.e.
  after this update's game logic): draw3d snapshots the camera (+0x74, +0x34, eye, near/far, target size), asks
  each `IDraw3DFrameSource` callback for immediate draws, merges retained objects, builds one immutable
  `FramePacket`, and queues the render callback with the packet's id.
- **Render thread** callback: looks up the packet, uploads it (rings), draws, restores state, and marks the packet
  consumed. Packets are kept in a small pool (3) so the game thread never waits on the render thread; when the pool
  is full the oldest unconsumed packet is dropped (the render thread is behind; it will draw the newest).
- **Immediate draws are per frame.** A consumer submits them every frame it wants them visible (Max's
  per-frame-updates rule). Retained objects stay until disposed, with their transform updatable any time.
- **fps-unlock redraw frames.** If `PhyreScene_render` runs on a redraw without a game update, the delegation still
  fires (it is part of the render): draw3d re-uses the last immediate draws, rebuilds with the live camera (which
  fps-unlock interpolates), so markers stay glued to the world at any frame rate. Consumers can also opt into an
  interpolation hint (`Draw3DFrameContext.Alpha`) when the companion research shows a reliable source.

### 4.3 Space and conventions

- **API space = game world space**: the units and axes of `Actor.chr_pos_vec`, nav meshes and trigger volumes, **y
  down** (smaller y is higher). Consumers pass what they read from game memory. `Draw3D.Up` = (0, -1, 0) helps.
- Render space = (-x, -y, z) (Project3DPointOntoScreen). The backend's view-projection constant is
  `S · VP_cam · Z` where S negates x and y and Z remaps clip z from -w..w to 0..w (z' = 0.5 z + 0.5 w). Both are
  folded into one matrix per frame on the CPU (pure, tested).
- Colours are `Color4` (straight alpha, 0..1 floats) with helpers from bytes/hex; textures sampled as stored.
- Sizes: world units (`World`) or screen pixels at the target (`Pixels`), chosen per primitive (`SizeMode`). Pixel
  sizes use the live target size so they look the same at any resolution.

## 5. Public API (v1.0)

Namespace `Xertrov.Draw3D.Api`, module `Xertrov.Draw3D.Draw3DModule` (implements `IDraw3D`). Additive only within
major 1 (Widerscreen's rules: records without positional constructors, snapshot test of the surface).

### 5.1 Entry

```csharp
public interface IDraw3D {
    int ApiMajor { get; }  int ApiMinor { get; }
    Draw3DStatus Status { get; }                   // Ready / Starting / Unavailable(reason) / Disabled
    IDraw3DCamera Camera { get; }                  // last camera snapshot (any thread)

    // immediate mode: a source is called once per rendered frame on the game thread to record that frame's draws
    IDisposable AddFrameSource(string owner, Action<IDraw3DFrame> draw, int order = 0);

    // retained mode: persistent objects
    IDraw3DScene CreateScene(string owner);         // a group: visible flag, draw order, owner; disposing it frees all

    // resources (any thread; GPU objects are made on the render thread later, transparently)
    IDraw3DTexture LoadTexture(string path, TextureOptions? options = null);   // dds/png/tga/jpg/bmp, via DirectXTex
    IDraw3DTexture CreateTexture(TextureData data, TextureOptions? options = null);  // RGBA8 pixels from memory
    IDraw3DMesh CreateMesh(MeshData data);           // positions (+normals, uvs, colours), indices, topology

    // helpers
    bool WorldToScreen(Vector3 world, out Vector2 screenPx, out float depth);   // uses the current camera
    Ray3 ScreenToWorldRay(Vector2 screenPx);
}
```

### 5.2 Immediate frame (`IDraw3DFrame`)

Every call takes an optional `DrawStyle` (record: colour, thickness, `SizeMode`, `DepthMode`, `Blend`, `Layer`,
`Lighting`, `Cull`, `Texture`, `Outline`), defaulting to the frame's current style. Methods (grouped):

- **Lines:** `Line(a, b)`, `Polyline(points, closed)`, `Ray(origin, dir, length)`, `Arrow(from, to, headSize)`,
  `Axes(transform, size)`, `Grid(centre, size, cells, normal)`, `Path(points)` (with optional dashes).
- **Wire shapes:** `WireBox(box/ obb)`, `WireSphere(c, r)`, `WireCircle(c, r, normal)`, `WireArc(...)`,
  `WireCylinder`, `WireCone`, `WireCapsule`, `WireFrustum(matrix)`, `WireMesh(mesh, transform)`.
- **Solid shapes:** `Box`, `Sphere`, `Cylinder`, `Cone`, `Capsule`, `Disc`, `Quad`, `Triangle(s)`, `Mesh(mesh,
  transform, material)`.
- **Markers / indicators:** `Marker(position, MarkerStyle)` (ground ring + pillar + floating icon, pulse), `Ring`,
  `Beacon` (vertical beam), `Billboard(position, size, texture/colour, rotation)`, `Icon(position, texture, px)`,
  `Text(position, string, TextStyle)` (world-anchored, camera-facing, pixel or world size, outline), `Label`
  (text with a backing plate and a leader line), `Point(position, px)`.
- **Volumes:** `Volume(box/sphere/cylinder)` = translucent fill + wire edges, the common "trigger zone" look.
- **State:** `PushStyle/PopStyle`, `PushTransform/PopTransform` (a `Matrix4x4` in game space).

### 5.3 Retained objects (`IDraw3DScene` → `IDraw3DObject`)

`scene.Add(primitive descriptor)` returns an `IDraw3DObject` with `Transform`, `Visible`, `Style`, `Dispose()`.
Descriptors are the same shapes as the immediate calls (`MarkerDesc`, `MeshDesc`, `TextDesc`, `LineSetDesc`, ...).
Retained objects cost nothing per frame on the game thread except a dirty check; their geometry is built once.

### 5.4 Styles and modes

- `DepthMode`: `Test` (default: hidden behind the world, writes no depth), `TestWrite` (solid geometry that occludes
  other draw3d geometry), `XRay` (draws hidden parts dimmed/dashed, visible parts normal: two passes), `Always`
  (ignores depth).
- `Blend`: `Opaque`, `Alpha` (default), `Additive`, `Premultiplied`.
- `Layer`: `World` (before post-process, default), `Overlay` (after the UI, on the back buffer, no depth: debug
  text that must be readable). v1.x may add `AfterVfx`.
- `Lighting`: `Unlit` (default) or `SimpleLit` (a fixed key light + ambient from the camera direction; the game's own
  lighting constants are not reused in v1).
- Fog: not in v1 (section 12). The style record has room to add it later without a break.
- `Cull`: `None` (default for thin shapes), `Back`, `Front`.
- Pixel-size lines and points are expanded on the CPU into camera-facing quads (no geometry shader: FL10 and DXVK
  friendly), so thickness works everywhere.

### 5.5 Camera (`IDraw3DCamera`)

`ViewProjection` (game space, D3D clip), `Eye`, `Forward`, `Near`, `Far`, `FovY`, `Aspect`, `TargetSize`,
`IsValid` (false in pre-rendered 2D rooms, FMVs and loading, where there is no 3D camera to draw against),
`SceneKind` (Field3D / Field2D / Battle / Other, from `g_PhyreScene3D` and the battle flag), `FrameIndex`.

## 6. Native integration details

- **Where:** world layer = the flag-0x4000 point (after the world's opaque and transparent draws, before the
  resolve). Overlay layer: draw3d's own callback drawing 3D-projected geometry into the **back buffer** without
  depth, after the game's UI and before `Present`. M1 picks the queue point by one rule: the last delegation flag
  that `PhyreScene_render` runs after `DrawNormalUI` and `setNon16By9Viewport` (candidates `runFlag800`, `runFlag1000`
  in the decompile); if none is after the copy to the back buffer, the overlay callback is queued from Fahrenheit's
  `render_imgui` instead (that runs inside the Present hook, on the render thread, so it draws directly without a
  0x2c command). The overlay uses the output viewport (the copy's rect, from `setNon16By9Viewport`'s maths, i.e.
  Widerscreen's `Coordinates.OutputViewport` when present, else the stock 16:9 pillarbox) to map scene-target pixels
  to the window.
- **Depth:** the world layer binds the game's own DSV (read from the renderer +0x2d8 at callback time) and its
  colour RTV (+0x2b8 slot 0). It does **not** write slot 1 (pm+0x94) unless M1 shows it holds a value draw3d must
  match (e.g. linear depth for HDAO/fog/DOF), in which case TestWrite geometry writes it too (an MRT pixel shader
  variant).
- **MSAA:** pipelines are created per (sample count) of the bound targets; the DSV/RTV sample count is read live.
- **2D rooms:** the pre-rendered rooms draw a painted background with a scripted camera; draw3d's world layer still
  runs there when the main camera is valid, but depth is the painting's (often none). `Camera.SceneKind` lets
  consumers decide; the default for `Test` in a 2D room is "draw without depth" with a setting.
- **Pause/menus/fades:** world-layer draws are under the Esc menu and fades by construction (drawn before them).
- **Widerscreen:** nothing to do: the camera's +0x74 and the target size already include its changes; draw3d reads
  them at callback time. draw3d hooks nothing Widerscreen hooks.

## 7. Backend details (render thread)

- **Device/context:** read from `g_RenderInterface` 0x00c94f00 (+0x6c device, +0x70 context) at the first callback;
  verified against `ID3D11DeviceContext::GetDevice`. AddRef'd once.
- **StateGuard:** saves and restores IA (topology, layout, VB slot 0..1, IB), VS/PS shaders + CB slots used +
  SRV/sampler slots used, RS state + viewport + scissor, OM blend (factor, mask) + depth-stencil (ref) + RTVs/DSV.
  Restored in reverse with targets before SRVs. Tested by a debug setting that compares `Get*` before/after (dev).
- **Shaders (precompiled DXBC, vs_4_0/ps_4_0):** `vs_lines` (pixel-width quads expanded on CPU, so a plain VS),
  `vs_mesh` (position/normal/uv/colour, per-draw world + colour in a CB), `vs_billboard`, `ps_color`, `ps_tex`,
  `ps_lit`, `ps_text` (alpha-tested/smoothed bitmap font), `ps_xray` (dimmed/dashed by screen position).
  Compiled by `scripts/build-shaders.sh` with Microsoft's d3dcompiler_47 under wine (fxcw helper in `tools/`), output
  `Shaders/Dxbc.g.cs` (byte arrays + SHA-256) is committed so builds need no compiler; a test checks the hashes
  match the HLSL (rebuild when HLSL changes).
- **Buffers:** one dynamic VB ring (start 4 MB, grows to a 64 MB cap), one dynamic IB ring, one CB ring; written with
  `Map(WRITE_NO_OVERWRITE)` then `DISCARD` on wrap (Phyre itself uses this pattern). Static meshes in IMMUTABLE /
  DEFAULT buffers made on first use.
- **Textures:** decoded off the render thread with DirectXTex (bundled with Fahrenheit) into RGBA8 / BC as stored;
  GPU objects created on the render thread; `SRV` cached; mipmaps generated for PNG/TGA/JPEG (DirectXTex
  `GenerateMipMaps`). Texture handles are reference-counted; releases are deferred two frames.
- **Batching:** draw items sorted by (layer, pass: opaque → alpha by back-to-front distance → x-ray), then pipeline
  key, then texture; contiguous items with the same key become one `DrawIndexed`. Immediate geometry lives in the
  rings; retained geometry in static buffers with a per-object CB.
- **Failure:** any HRESULT failure or exception in the render callback disables the backend for the session, logs
  once with the reason, restores state, and `Status` says `Unavailable`. A consumer exception in a frame source
  disables that source only (logged once).

## 8. Fahrenheit integration and robustness

- Module `Xertrov.Draw3D.Draw3DModule` in mod `xertrov.draw3d`; `[FhLoad(FhGameId.FFX)]`; settings provider made in
  the constructor.
- **Settings** (with tiers, `settings.tiers.json`): `enabled` (standard), `world.enabled`, `overlay.enabled`,
  `max_lines_per_frame` (advanced), `2d_rooms.depth` (advanced), `debug.hud` (advanced: an ImGui readout of
  sources, draw counts, ring use, timings), `dev.state_check`, `dev.demo` (dev: a built-in demo scene around the
  player: markers, wire shapes, text, a textured quad), `dev.timing` (dev).
- **Hooks:** none needed in the hot path (delegations). If M1 shows the registry is unreliable, one hook on
  `RenderDelegationHelper_runFlag4000` (always chains). Every hook is checked on the first update (alpha12 rule).
- **Re-registration:** each game update checks the delegation is still in the helper (it is cleared by
  `fieldMapInitialize`) and re-registers; the delegation's data block carries a magic + generation so a stale
  callback is ignored.
- **Achievement block:** draw3d does no automated play; the sample is a public example. Neither carries the ff33
  block (as Widerscreen's sample).
- **Load order:** independent; consumers after draw3d is conventional but not required (lazy API: Fahrenheit builds
  every module before any `init`; the API works from first use).
- **No unload:** Fahrenheit has none; draw3d releases GPU objects at process exit only.

## 9. Repository layout and standards (Widerscreen's, then more)

```
ffx-draw3d/
  AGENTS.md, CLAUDE.md (@AGENTS.md), README.md (players + mod authors), CHANGELOG.md, LICENSE (Unlicense, as Widerscreen)
  Directory.Build.props/.targets, global.json, Xertrov.Draw3D.slnx, .gitignore
  src/Xertrov.Draw3D/            the mod (Api/, Math/, Geometry/, Frame/, Text/, Render/, Shaders/, lang/, settings.tiers.json)
  tests/Xertrov.Draw3D.Tests/    xunit: maths, geometry, recorder, batching, font, API snapshot, docs snippets, sample rules, shader hashes, source-scan rules
  samples/Xertrov.Draw3D.Sample/ consumer mod (compile-only reference): every docs snippet lives here
  docs/api.md (from the sample), docs/architecture.md, docs/superpowers/{specs,plans}/
  scripts/ package.sh, package-sample.sh, docs-snippets.py, build-shaders.sh, changelog-section.sh
  tools/fxcw/ fxcw.c (the D3DCompile wrapper for wine; no compiler DLL committed)
  .github/workflows/ ci.yml, release.yml
```

Beyond Widerscreen: a visual regression harness (M4: a scripted live check that loads a fixed test save on a scratch
instance, places known primitives at known world points, screenshots, and compares against expected masks with a
tolerance), a per-frame cost budget test (the frame builder benchmarked in CI with a fixed scene), and the API
reference generated from the sample (Widerscreen does this) plus an architecture document with the research
citations.

## 10. Testing

- **Pure unit tests:** camera maths against values computed by hand and against the game's own formula
  (`Project3DPointOntoScreen` re-implemented); clip-z remap; tessellation (vertex counts, closure, normals, winding);
  pixel-width line expansion; batching keys and sort order; frame packet assembly and limits; font layout; API
  surface snapshot; docs-snippet equality; sample-uses-public-API-only scan; cached-hook-link scan (if any hooks);
  shader hash check.
- **Live checks (scratch tmc instance, never 21, private display, own saves; reached by save/goto_room/battle.start):**
  M1 spike facts; per milestone screenshots at fixed spots with expected results stated in advance; occlusion proof
  (a marker behind a wall is hidden; `Always` shows it); aspect sweep with Widerscreen (16:9, 21:9, 32:9, 4:3); battle;
  MSAA on/off; Esc menu; room change; soft reset; fps-unlock at 60; FMV and 2D room (no draw or no depth, as specified).
- **Review:** fresh independent reviewer per round (ffx-mod-review skill + a D3D state/threading pass), plus a mutation
  spot-check on the tests.

## 11. Milestones

- **M0 Scaffold:** repo, build, CI, empty module, tests project, sample project, docs skeleton.
- **M1 Spike (live):** delegation + 0x2c callback draws one hard-coded coloured triangle at the player's feet with
  the game's DSV; log the DSV/RTV formats, sample counts, slot-1 format, viewport, call counts per frame. Record the
  results in the research note. Decide the overlay point and slot-1 handling.
- **M2 Core:** maths, geometry, recorder, backend (state guard, rings, shaders), lines + wire shapes + solid shapes,
  depth modes, immediate API, camera API, sample + docs for those.
- **M3 Rich:** textures (DirectXTex), meshes, billboards, icons, text (built-in font), markers/labels/volumes,
  retained scenes, x-ray, overlay layer, simple lighting, debug HUD, dev demo.
- **M4 Proof and polish:** live proof matrix, visual regression harness, cost budget, README with screenshots,
  CHANGELOG, release packaging, review rounds until clean.

## 12. Out of scope for v1

FFX-2 / Last Mission; shadows cast by draw3d geometry; reading the game's lighting/fog constants (unless M3 finds
them cheaply); skinned/animated meshes; loading the game's own models (a later extension through Phyre clusters);
GPU picking; drawing into the minimap; per-pixel post-process effects of the consumer's own.

## 13. Review gate

The user is away under an explicit autonomous goal. This spec is reviewed by an independent reviewer (fresh agent,
given the spec and the research note, not my conclusions) before the implementation plan; its findings are applied
or answered in the spec. The user can still change anything later; the spec records assumptions in section 1.
