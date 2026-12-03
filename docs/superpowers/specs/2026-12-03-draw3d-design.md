# ffx-draw3d (`xertrov.draw3d`): design

Date: 2026-12-03. Status: **revision 3**. Revisions 1 and 2 were each reviewed by a fresh independent reviewer
(Opus; both "approve with changes": round 1 had 1 blocker, 9 major and 6 minor findings; round 2 had 1 blocker, 9 major
and a group of minor ones, all checked against Ghidra). This revision applies every finding and the M1 live results.
Section 13 maps each finding to its change. The user set this as an autonomous goal, so the brainstorming approval
gate is an independent review (section 13).

## 1. Intent

What the user asked for (Max, 2026-12-03, the session goal):

- A Fahrenheit mod for FINAL FANTASY X HD Remaster (Steam build 25501027, Fahrenheit alpha12) that **lets other mods
  draw 3D things in the world** "essentially as though they are natively integrated into the game", **properly
  interacting with the depth buffer**.
- **Exports** for other plugins: visual indicators, real geometry with textures, possibly wireframes, debug utils.
  "A one-stop-shop for all things mods require to draw nicely in the world space."
- Builds on Fahrenheit and works well with it and with other mods. **No runtime dependency beyond Fahrenheit**;
  anything else (e.g. texture decoding) is bundled.
- Widerscreen (`/data/projects/ffx-widerscreen`) is the bar for "one of my ffx mods": exceed it.
- Its own git repo (`/data/projects/ffx-draw3d`, linked from ff33 as `mod/draw3d`), maintained by this lane.

Assumptions (not said by the user; the reviewer and the user can correct them):

- FFX only (not FFX-2 / Last Mission), as Widerscreen v1.
- Consumers are C# Fahrenheit mods. They reference draw3d compile-only and keep working when it is absent.
- First consumers: the multiplayer mod (xertrov.multiplayer: remote player markers, name plates, trails, fiend aggro
  cones, rally beacons; it asked on 2026-12-03 and will send exact API requests) and ff33's tools (ghost playthrough
  markers, route display, trigger-volume and nav-mesh debug views, battle target indicators).
- "Native" means: occluded by the world, under the HUD and menus, and (by choice per draw) either before the game's
  post-processing (the `World` layer: fades, blur and pause darkening apply as to the world) or after it but under
  the UI (the `AfterPost` layer: crisp text and icons).
- Stay compatible with Fahrenheit alpha13 (upstream main), which drops CsWin32 and DirectXTex and moves to .NET 11.

Success criteria:

1. A consumer adds a marker at a world position in 3 lines and it shows in the field and in battle, hidden behind
   walls, at the right place in every aspect ratio (Widerscreen wide/tall included).
2. Lines, wire shapes, filled shapes, textured meshes, billboards and world-space text all depth-test against the
   game, with `XRay` (hidden parts dimmed) and `Always` opt-outs.
3. No crash, leak or state corruption across room changes, battles, FMVs, the sphere grid, Esc menus, resize,
   Alt+Enter, soft reset and fps-unlock's redraw frames; the game renders pixel-identically with draw3d loaded and
   nothing drawn.
4. Cost: a frame with nothing to draw costs ~0 on both threads. A frame with 10 000 lines and 1 000 shapes costs
   under 1 ms on the render thread (GPU timestamps) and under 1 ms on the game thread (frame build), and the
   delegation callback itself stays under 50 µs.
5. Unit tests (no game) for all maths, geometry, batching and decoding; a sample mod; API docs built from the
   sample; CI including a build against Fahrenheit upstream main; a live proof with screenshots.

## 2. What we know about the game (research)

Facts with addresses and confidence: ff33 `research/ffx/2026-12-03-draw3d-injection.md` (this lane, including the M1
live results in its section 6) and `research/ffx/2026-12-03-d3d11-frame-depth-matrices.md` (ffx-widerscreen). The
design rests on:

- **Threads.** The main thread records each frame as 72-byte render commands; `PRenderThread_processRenderCommands`
  0x00615550 plays them on the render thread, which owns the D3D11 **immediate context**. The device itself was
  created without `D3D11_CREATE_DEVICE_SINGLETHREADED` (flags 0, call at 0x00595940), so device methods
  (`Create*`) are thread-safe and may run on a worker thread; only context calls must be on the render thread.
- **Callback command 0x2c.** `PRenderCommandQueue_queueCallback` 0x005b5880 (`thiscall(renderer = scene+0xd0; fn,
  data)`) queues `fn(&{&g_RenderInterface, data})` (cdecl), played in stream order on the render thread **one frame
  after recording**.
- **The injection point (live-verified).** In `PhyreScene_render` 0x00668930, between `PhyreScene_Draw3DWorld`
  (opaque + transparent world) and `endScene` (resolve), `RenderDelegationHelper_runFlag4000` (call 0x00669424) runs
  every delegation registered with flag 0x4000, on the main thread, **while holding the delegation mutex**
  (0x00cccaa0). At that point the main pass's targets are bound: colour pm+0x8c (slot 0, R8G8B8A8_UNORM), the
  normals target pm+0x94 (slot 1, R8G8B8A8_UNORM, read later by HDAO), depth-stencil pm+0x90 (D24_UNORM_S8_UINT on
  R24G8_TYPELESS, no MSAA by default). Live: exactly one callback per rendered frame at title, field and battle.
- **Flag 0x1000 is not usable (review round 2, Ghidra-verified).** It is the game's screen-fade channel:
  `graphicAddScreenFadeTask` 0x00639240 registers flags 0x1001; when any 0x1000 delegation ran,
  `RenderDelegationHelper_runFlag1000` 0x006ae450 returns 1 and every caller skips
  `PostProcessManager_renderScreenFade` 0x00697490 (and stores the result in `g_ScreenFadeDelegated` 0x00ccb9c1);
  it writes into the delegation's data block; `updateFFX` removes every 0x1000 record before each update
  (`graphicRemoveDelegations_0063dab0`); and it runs at four different places in `PhyreScene_render`. 0x800 and
  0x8000 are fade flags too. The `AfterPost` layer therefore needs a chaining hook on a single-caller post-AA
  function (section 6).
- **Registration without a code hook.** `graphicRegisterDelegation` 0x006429f0 (cdecl: data*, size, flags, fn) adds
  a delegation; `PhyreScene_fieldMapInitialize` clears all of them on each map init (live: 6 re-registrations from
  boot to a battle). `clearDelegations` recycles records, so presence is detected by scanning for draw3d's `fn`.
- **Matrices (live-verified).** Main camera `*(g_PhyreScene 0x00ccb9d8 + 0xdc)`; view-projection at camera +0x74 (row
  vectors as System.Numerics stores them; the same bytes are a column-major matrix for column vectors), OpenGL clip z
  (-w..w). **Render space = game space with x and y negated.** draw3d's VP = `S(-1,-1,1) · VP_cam · Z`, Z: z' = 0.5z
  + 0.5w. Depth is standard (cleared to 1.0, near = 0). Game y points down.
- **2D rooms.** `PhyreScene_Draw3DWorld` 0x0064fbb0 writes `GetScreenAdjustedView` (projection × the 4/3 and shift
  matrix) into camera +0x34 and calls `updateViewMatrices` when scene +0xf9c7 == 0 and `g_PhyreScene3D` (0x00ccb9c0)
  == 0, so at the 0x4000 point camera +0x74 already is the matrix the 2D room's characters are drawn with. draw3d
  uses the +0x74 snapshot in every scene (deriving it again from +0x34 would apply the 4/3 scale twice; review
  round 2). Whether pre-rendered backgrounds write depth is open: until measured, occlusion by painted walls in 2D
  rooms is not promised.
- **Device.** Feature level 11_0 live (10_x possible): shaders target `vs_4_0` / `ps_4_0`. `g_RenderInterface`
  0x00c94f00: device +0x6c, context +0x70, bound RTVs +0x2b8 (count +0x2fc), DSV +0x2d8, target size +0x1334/+0x1338.
  Phyre caches its bound state, so draw3d restores everything it changes.
- **fps-unlock.** Tick, redraw and repeat frames all render, so the callback runs once per presented frame. The
  unlocker interpolates character roots and bones on redraws, so a position copied from `chr_pos_vec` steps at
  the tick rate while the model moves smoothly (`2026-12-01-fps-step-patterns.md`). **Updates are not one per
  frame** (review round 2): `updateFFX` 0x00822840 runs `Sg_MainLoop` in a loop while `g_VoiceHold` is non-zero,
  which fps-unlock sets to its catch-up count, and skips it on repeat frames; Fahrenheit's `PostUpdate` therefore
  fires N, 0 or 1 times per rendered frame.
- **Main thread and render thread overlap.** The main thread records frame N+1 while the render thread plays frame
  N (including draw3d's queued callback); `syncRender` 0x005bc3f0 is the per-frame barrier.
- **Anchors.** Field actors: Fahrenheit `Globals.actors` (`*(Actor**)0x01FC44E4`, 0x880 bytes each, `chr_pos_vec`
  +0xC). Battle: `player_characters` / `monster_characters` (`*(Chr**)0x00D334D4` / `0x00D34468`, 0xF90 bytes,
  `Chr.actor` +0). The drawn (interpolated) root and a head point are M2 research items with confidence tags in
  ff33 `research/ffx/2026-12-03-draw3d-anchors.md`, settled before the anchor resolver is written.
- **Fahrenheit alpha12 vs alpha13.** alpha12's `fh.dll` exposes CsWin32 D3D11 types and Hexa.NET.DirectXTex;
  upstream main (alpha13) replaces CsWin32 with TerraFX.Interop.Windows, removes DirectXTex (WIC via an internal
  `FhImaging`) and targets .NET 11. draw3d therefore uses **no fh.dll D3D/DXGI/imaging type**.
- **The alpha12 JIT trap (live-verified).** alpha12's Stage 0 debugger continues every first-chance exception below
  0xC0000000, including clrjit's internal "implementation limit" exception, so any method the x86 JIT cannot
  optimise (silent MinOpts fallback) crashes the game with a stack overflow in clrjit (upstream fix eea6013, not
  tagged). Methods with several inlined CsWin32 COM wrapper calls trigger it; raw vtable calls of the same shape
  do not. draw3d checks every method offline (section 10).

## 3. Approaches considered

**A. Present hook + depth copy (overlay).** Hook `IDXGISwapChain::Present`, copy the scene depth earlier, draw into
the back buffer with a reprojected depth test. Rejected: the back buffer is post-processed, possibly pillarboxed and
scaled; depth needs a copy and a mapping per frame; it draws over the UI and menus. Not native.

**B. Code hook inside the 3D pass, drawing from the hook.** Rejected: those functions run on the main thread while
recording; context calls there race the render thread.

**C. Game delegation + render-thread callback (chosen, proven in M1).** A flag-0x4000 delegation (main thread,
right after the worlds are recorded) queues a 0x2c callback into the frame's command stream; the callback runs on
the render thread in order, with the world's colour and depth bound. No code hook. Fallback if the registry ever
proves unusable: a hook on `runFlag4000` that does the same queueing.

**C+ (M3).** An `AfterPost` layer for crisp text, icons and labels (no motion blur, DOF, distortion or post-AA, still
under the UI) needs a second point after post-AA. Flag 0x1000 is the game's fade channel and is rejected (section 2).
M3 adds a chaining hook on a single-caller function (`PhyreScene_renderPostAA` 0x006535b0, only caller 0x0066a6ed,
or `PostProcessManager_renderBright` 0x00695440, only caller 0x0066a704) that calls the original and then queues a
second 0x2c callback; the bound colour target after SMAA and FXAA is confirmed live first. Until it lands,
`AfterPost` draws on the World layer (the API keeps the enum; `Status` reports which layers are live). A third
`Overlay` layer (over everything, for debug text) uses ImGui's background draw list inside Fahrenheit's
`render_imgui`: no D3D state, no back-buffer reference held (so `ResizeBuffers`/Alt+Enter stay safe), fonts free.

## 4. Architecture

```
consumer mods (game thread; resources and retained objects from any thread)
   │  IDraw3D: immediate draws (frame sources) + retained scenes + resources
   ▼
Frontend (pure C#, no D3D, no Fahrenheit)       ── unit tests run here, Linux, no game
   recorder per source ─┐
   retained scenes      ├─► FrameBuilder: one FramePacket per rendered frame = vertex data in world space,
   resources            ─┘     draw items (layer, pass, pipeline key, texture, anchor), camera-independent
   ▲ build
Game glue (Draw3DModule, main thread, the 0x4000 delegation, once per rendered frame)
   snapshot camera → run frame sources into a free packet → resolve anchors → queueCallback(render_cb, packet)
   (empty packet: nothing queued). PostUpdate only counts ticks.
   │ 0x2c command, stream order, played while the main thread records the next frame
   ▼
Backend (render thread, D3D11 through draw3d's own raw COM interop)
   StateGuard: save every state draw3d touches; draw; restore (verified by a dev check)
   ResourceCache: GPU objects for frontend resources; immutable uploads made on a worker thread (thread-safe device)
   Pipelines: precompiled DXBC × state objects (blend/depth/raster/sampler)
   Rings: dynamic VB/IB/CB with Map NO_OVERWRITE (if supported) / DISCARD
```

### 4.1 Units (one purpose each)

| Unit | Files (`src/Xertrov.Draw3D/`) | Purpose | Depends on |
|---|---|---|---|
| Public API | `Api/*.Pure.cs` | interfaces, `readonly record struct` styles, enums consumers use | nothing |
| Maths | `Maths/*.Pure.cs` | camera snapshot, game↔render space, clip-z remap, world↔screen, frustum, screen ray, the game's projection (tests) | `System.Numerics` |
| Geometry | `Geometry/*.Pure.cs` | tessellation (circles, arcs, boxes, spheres, cylinders, cones, capsules, arrows, grids, frusta) into world-space vertices; line/billboard/text vertices carry expansion attributes, not screen positions | Maths |
| Recorder | `Frame/*.Pure.cs` | per-source recording, retained scenes, frame assembly, sorting, batching, limits, anchors | Geometry |
| Text | `Text/*.Pure.cs` | built-in bitmap font (our own, embedded), layout into glyph quads | Recorder |
| Imaging | `Imaging/*.Pure.cs` + `Imaging/Wic.cs` | DDS, PNG, TGA readers and CPU mips in pure C#; JPEG/BMP through WIC by draw3d's own COM calls | nothing / Win32 |
| Interop | `Interop/*.cs` | raw vtable function pointers for `ID3D11Device`, `ID3D11DeviceContext(1)`, resources, views, states, `IUnknown`; HRESULT checks; no fh.dll types | Win32 only |
| Game glue | `Draw3DModule*.cs`, `Game/*.cs` | Fahrenheit module, settings, delegations, camera and actor reads, publishing | Fahrenheit, game |
| D3D11 backend | `Render/*.cs` | state guard, resource cache, pipelines, rings, draw execution | Interop |
| Shaders | `Shaders/*.hlsl` + generated `Shaders/Dxbc.g.cs` | HLSL sources and their compiled DXBC (build step, committed) | — |

`*.Pure.cs` files use no Fahrenheit, game or Win32 type; the test project compiles them on Linux (Widerscreen's
pattern).

### 4.2 Threads and data flow

- **Consumers** register frame sources and draw3d calls them on the main thread; retained scenes and resources can
  be changed from any thread (lock-protected, cheap).
- **Frame build, once per rendered frame** (review round 2: `PostUpdate` fires N, 0 or 1 times per frame under
  fps-unlock). It runs inside draw3d's 0x4000 delegation fn (main thread, inside `PhyreScene_render`, after the
  world is recorded and after fps-unlock's interpolation): snapshot the camera (+0x74, eye, near/far, target size,
  scene kind); take a Free packet; run every frame source into it (each in its own try/catch; a throwing source is
  rolled back and disabled, logged once); append the retained objects; resolve anchors into the packet's anchor
  table; queue the render callback with the packet. A frame with nothing to draw queues nothing. The frame passed to
  sources carries `Camera`, `IsTick` (a game update ran since the last build), `TicksSinceLastBuild` and
  `FrameSeconds`, so consumers that smooth their own positions (remote players) get called on every drawn frame
  with the time step.
- **The delegation mutex.** The game calls delegation fns holding mutex 0x00cccaa0; consumer code therefore runs
  under it. Only the main thread takes that mutex (registration happens on the main thread, section 8), so a
  source that blocks only stalls the frame; sources must be quick, and the frame build has a soft budget the debug
  HUD reports per source. Consumers must not call `graphicRegisterDelegation` from a source.
- **Packets have owners** (review round 2: the render thread plays frame N while the main thread records N+1).
  States: Free → Building (main) → Queued (in the command stream) → Free again only from the render callback after
  drawing it. A packet whose callback never ran (the command was dropped, `queueCallback` returned 0xd) is returned
  by the main thread after the next `syncRender`-separated frame (the delegation sees its queue frame is two frames
  old). The pool grows on demand (normally 2–3 packets) and never recycles a Queued packet.
- **Render thread** callback: reads only render-side state (`OMGetRenderTargets`, `RSGetViewports`), uploads the
  packet into the rings, draws, restores state, frees the packet.
- **Immediate draws are per rendered frame**: sources are asked once per drawn frame (tick, redraw and repeat frames
  alike), so the per-frame-updates rule holds at any frame rate. Retained objects stay until disposed.
- **Smoothness under fps-unlock.** Camera-relative work (line widths, billboards, text facing, pixel sizes) is done
  in the vertex shader with the camera constants of the frame actually drawn, so nothing swims. Positions that
  follow characters use **anchors** (`Anchor.Player`, `Anchor.Actor(index)`, `Anchor.PartyMember(slot)` with an
  offset), resolved in the delegation from the interpolated transforms, so markers move with the model. Positions
  given as plain vectors are drawn where they are given (consumers smooth their own with `FrameSeconds`, e.g.
  remote players).

### 4.3 Space and conventions

- **API space = game world space**: the units and axes of `chr_pos_vec`, nav meshes and trigger volumes, **y down**.
  Consumers pass what they read from game memory. `GameSpace.Up` = (0, -1, 0) (renamed from `Draw3D` after M2: the class name collided with the namespace).
- Backend VP = `S · VP_cam · Z` (one matrix per frame, built on the CPU in pure tested code).
- Colours are `Color4` (straight alpha, 0..1) with byte/hex helpers; textures sampled as stored.
- Sizes: `World` units or screen `Pixels` (per primitive, `SizeMode`). Pixel sizes use the live viewport, so they
  look the same at any resolution; the expansion happens in the vertex shader.

## 5. Public API (v1)

Namespace `Xertrov.Draw3D.Api`; module `Xertrov.Draw3D.Draw3DModule` implements `IDraw3D`. Additive only within major
1 (Widerscreen's rules plus: records are `readonly record struct` or classes **without positional constructors**,
**no optional parameters are ever added to an existing method** (a binary break; add an overload), a snapshot test
pins the surface).

### 5.1 Entry

```csharp
public interface IDraw3D {
    int ApiMajor { get; }  int ApiMinor { get; }
    Draw3DStatus Status { get; }                 // Ready / Starting / Unavailable(reason) / Disabled
    string? StatusReason { get; }
    IDraw3DCamera Camera { get; }                // last snapshot (any thread)
    IDraw3DContext CreateContext(string owner, string modFolder);   // one per consumer (review round 2)
}

public interface IDraw3DContext : IDisposable {  // disposing frees everything the consumer made
    string Owner { get; }
    IDisposable AddFrameSource(Action<IDraw3DFrame> draw);        // called once per rendered frame
    IDisposable AddFrameSource(Action<IDraw3DFrame> draw, int order);
    IDraw3DScene CreateScene();                   // retained group: visible flag, order; disposing frees all
    IDraw3DTexture LoadTexture(string path);      // relative to modFolder; dds, png, tga (pure), jpg/bmp (WIC)
    IDraw3DTexture LoadTexture(string path, TextureOptions options);
    IDraw3DTexture CreateTexture(TextureData data);                   // RGBA8 pixels from memory
    IDraw3DMesh CreateMesh(MeshData data);        // positions (+normals, uvs, colours), indices, topology
}
```

A consumer calls `CreateContext(Manifest.Id, mod_context.Paths.ModDir.FullName)` once. `LoadTexture` resolves a
relative path against that folder (an absolute path is used as is); the context names the owner in logs and the HUD.
The camera's `WorldToScreen` / `ScreenToWorldRay` work in **scene-target pixels** (the 3D target's size,
`TargetSize`); `IDraw3DCamera.OutputRect` maps them to window pixels (the 16:9 or Widerscreen output rectangle,
computed from f32 0x00c34154 the way `setNon16By9Viewport` 0x00698750 does, with no link to Widerscreen).
**Consumers never implement draw3d's interfaces** (stated in the docs and the XML docs), so members can be added
within major 1.

**Absent draw3d:** consumers reference draw3d compile-only (`Private=false`) and resolve it at runtime with
`FhModuleHandle<Draw3DModule>`. A method whose body names any draw3d type throws `FileNotFoundException` when the
DLL is absent, so every such call site lives in methods that run only after the handle resolved; fallbacks live in
methods that name no draw3d type. The docs, the sample and a test (a source scan of the sample) enforce this.

### 5.2 Immediate frame (`IDraw3DFrame`)

Every call has an overload taking a `DrawStyle` (`readonly record struct`: colour, thickness, `SizeMode`,
`DepthMode`, `DepthBias`, `Blend`, `Layer`, `Lighting`, `Cull`, `Texture`, `Outline`); without it the frame's current
style applies. Positions take a `Vector3` or an `Anchor`.

- **Lines:** `Line`, `Polyline(points, closed)`, `Ray`, `Arrow`, `Axes`, `Grid`, `Path(points, dash)`, and bulk
  `Lines(ReadOnlySpan<LineVertex>)` / `Points(ReadOnlySpan<PointVertex>)` (no allocation).
- **Wire shapes:** `WireBox` (AABB/OBB), `WireSphere`, `WireCircle`, `WireArc`, `WireCylinder`, `WireCone`,
  `WireCapsule`, `WireFrustum`, `WireMesh`.
- **Solid shapes:** `Box`, `Sphere`, `Cylinder`, `Cone`, `Capsule`, `Disc`, `Quad`, `Triangle(s)`,
  `Mesh(mesh, transform, material)`.
- **Markers / indicators:** `Marker(position, MarkerStyle)` (ground ring + pillar + floating icon, pulse), `Ring`,
  `Beacon`, `Billboard`, `Icon`, `Text(position, string, TextStyle)` (camera-facing, pixel or world size, outline),
  `Label` (text + plate + leader line), `Point`.
- **Volumes:** `Volume(box/sphere/cylinder)`: translucent fill + wire edges.
- **State:** `PushStyle/PopStyle`, `PushTransform/PopTransform` (game-space `Matrix4x4`).

Ground-hugging shapes (`Ring`, `Disc`, marker rings, volume floors, `Grid`) default to a small `DepthBias` (M1
showed exact z-fighting at the floor); every style can override it.

### 5.3 Retained objects

`scene.Add(Action<IDraw3DFrame> build)` records the build once into static GPU buffers and returns an
`IDraw3DObject` (`Transform`, `Visible`, `Style` override, `Rebuild(Action<IDraw3DFrame>)`, `Dispose()`). The same
vocabulary as immediate mode, no per-shape descriptor types. A retained object costs a dirty check per frame.

### 5.4 Styles and modes

- `DepthMode`: `Test` (default: hidden behind the world, writes no depth), `TestWrite`, `XRay` (hidden parts drawn
  dimmed in a second pass with depth `GREATER`, visible parts normal), `Always`.
- `Blend`: `Opaque`, `Alpha` (default), `Additive`, `Premultiplied`.
- `Layer`: `World` (default for geometry: before VFX and post-process), `AfterPost` (default for `Text`, `Label`,
  `Icon`, marker icons: after post-AA, under the UI, depth-tested against the scene depth; M3, drawn on `World`
  until then), `Overlay` (ImGui background list: over everything, no depth; for debug text).
- Text: the built-in font covers printable ASCII and Latin-1 (U+0020..U+007E, U+00A0..U+00FF); any other character
  draws the fallback glyph `?`. Consumers with other scripts use textures (icons) for now.
- `Lighting`: `Unlit` (default) or `SimpleLit` (key light + ambient from the camera direction).
- `Cull`: `None` (default), `Back`, `Front`.
- Pixel-size lines, points, billboards and text are expanded **in the vertex shader** (`vs_4_0`, no geometry shader)
  from per-vertex attributes (other endpoint, side, width or corner), using the viewport and VP from a constant
  buffer.
- Fog: not in v1 (section 12); the style struct can gain it additively.

### 5.5 Camera (`IDraw3DCamera`)

`ViewProjection` (game space → D3D clip), `Eye`, `Forward`, `Near`, `Far`, `FovY`, `Aspect`, `TargetSize`,
`SceneKind` (`Field3D` / `Field2D` / `Battle` / `Other`), `IsValid` (false only when there is no camera at all:
FMV, loading, title before the first scene), `Frame`, `OutputRect`. In every scene the VP is the camera's +0x74
snapshot (in `Field2D` that already is the 2D-adjusted matrix, section 2); parity with
`Project3DPointOntoScreen`'s 2D branch is checked live in M2 in one 2D room. Consumers that want
their own fallback in 2D rooms check `SceneKind`.

## 6. Native integration details

- **World layer:** flag 0x4000 (live-verified). Binds nothing new: the game's slot 0, slot 1 and DSV stay bound.
  Draw3d's blend state writes slot 0 only (`IndependentBlendEnable`, RT1..7 write mask 0), so the normals target
  pm+0x94 keeps the world's values (HDAO reads it later). The draw3d pixel shaders output `SV_Target0` only.
- **AfterPost layer (M3):** a chaining hook on `PhyreScene_renderPostAA` 0x006535b0 (single caller) or
  `PostProcessManager_renderBright` 0x00695440 (single caller), chosen live; it calls the original and queues a
  second 0x2c callback with the same packet (the packet's Queued count is 2 for that frame). Draw3d binds the bound
  colour target and a read-only DSV on the scene depth pm+0x90 and sets the viewport explicitly from the RTV's size
  (the DSV bound at that point is the window depth, a different size under render scaling). **MSAA:** D3D11 cannot
  resolve D24S8, so when the RTV and pm+0x90 sample counts differ, AfterPost draws with `Always` depth and logs it
  once (a sample-0 depth-resolve pass is a later option). Confirmed live before it ships: the bound target after SMAA
  and FXAA, that VFX and post passes leave pm+0x90 as the world left it, and that `g_ScreenFadeDelegated`
  0x00ccb9c1 stays 0.
- **World, split by depth write (task 20, 2026-12-03):** after the 0x4000 callback the game records a `postTransparent`
  pass (`beginScene(0)` 0x00669774, no clear; `renderWorld` on the map and character worlds; `endScene(1)` 0x0066982c)
  that draws refractive water into the scene colour, depth-tested against the scene depth (ff33 research
  `2026-12-03-draw3d-late-draw.md`, V for the recording). Draws that did not write depth are painted over where the
  water is (live: room 77 sea; Test and XRay cut, TestWrite and AfterPost whole). So the World layer is drawn in two
  callbacks, like any engine's opaque-then-transparent order:
  - **World early** (0x4000, as now): items whose depth mode writes depth (`TestWrite`). Water in front still covers
    them, as it covers the game's own models.
  - **World late:** items that write no depth (`Test`, `XRay`, `Always`). A chaining hook on `PhyreScene_isGlowAfterVFX`
    0x0065efa0 (fastcall(scene), result in AL), acting only on the call returning to 0x00669842 (the join after
    `postTransparent`, reached on both its run and skip branches before glow; the second caller 0x00669ec9 is after
    the VFX), records `beginScene(0)` (binds the selected scene colour pm+0x8c and depth pm+0x90 without a clear: on
    the skip branch they were selected but never bound), the 0x2c callback for the same packet, and `endScene(1)` (a
    fresh resolve after draw3d's pixels, which MSAA needs). The packet is held between the two like AfterPost holds
    it (a pool state per pass; stale reclaim covers it). Without the hook, or until it is seen to work, late items
    draw in the early callback, as today.
  - Trade-off: a line or ring under the surface of refractive water shows over the water. Depth-writing solids do not.
- **Overlay layer:** ImGui background draw list in `render_imgui`; positions from `WorldToScreen` mapped through
  `IDraw3DCamera.OutputRect`.
- **MSAA (World):** state objects do not depend on sample count; only the rasterizer's `MultisampleEnable` and
  alpha-to-coverage follow the bound targets' sample count (read live).
- **Pause/menus/fades:** World and AfterPost are under the Esc menu and the UI by construction; draw3d never touches
  the fade delegations (0x800, 0x1000, 0x8000).
- **HDAO:** `TestWrite` and opaque meshes write depth but not normals (slot 1 masked); HDAO reads pm+0x94, so a live
  check looks for AO halos around depth-writing draw3d geometry; if present, opaque depth-writing draws also write
  a flat normal into slot 1.
- **Widerscreen:** nothing to do; the camera and target size already include its changes. Draw3d hooks nothing
  Widerscreen hooks.

## 7. Backend details (render thread)

- **Interop:** `Interop/` defines the vtable slots draw3d calls (about 45: device creation methods, context
  IA/VS/PS/GS/HS/DS/RS/OM get/set, Map/Unmap, Draw*, `*SetConstantBuffers1` on `ID3D11DeviceContext1`, `GetDesc`,
  `QueryInterface`/`AddRef`/`Release`) as `delegate* unmanaged[Stdcall]` calls with HRESULT checks. It compiles
  against no fh.dll type, so the same source builds for alpha12 (.NET 10) and alpha13 (.NET 11). All render-thread
  methods are small, `AggressiveOptimization`, pre-compiled at `init`, and pass the JIT check (section 10).
- **Device/context:** read from `g_RenderInterface` (+0x6c, +0x70) at the first callback, checked against
  `GetDevice`, AddRef'd once; `ID3D11DeviceContext1` queried (fallback: plain context, no CB windows).
- **StateGuard:** saves and restores IA (topology, layout, VB slots used, IB), VS/PS shaders, CB slots used (with
  `*GetConstantBuffers1`/`*SetConstantBuffers1` first-constant/count windows when available), SRV and sampler slots
  used, GS/HS/DS (nulled for draw3d's draws, restored after), RS state + every viewport and scissor rectangle, OM
  blend (factor, sample mask), depth-stencil (stencil ref), and RTVs/DSV plus UAVs
  (`OMGetRenderTargetsAndUnorderedAccessViews`) when a layer rebinds them. `SwapDeviceContextState` is evaluated
  in M2 as an alternative guard; the `Get*` before/after comparison stays as the dev check either way.
- **Near plane:** every vertex-shader expansion (lines, points, billboards, glyphs) clips its segment or centre to
  w ≥ ε before dividing (each line vertex carries both endpoints; a corner whose own end is behind the camera moves
  to the clipped point; a quad whose centre is behind the camera collapses); pixel offsets scale by w. The C# mirror
  (`LineExpansion`) is tested with w ≤ 0 ends.
- **Shaders (DXBC vs_4_0/ps_4_0):** `vs_line` (expands a segment to a quad in clip space), `vs_point`,
  `vs_billboard` (icons, text glyphs), `vs_mesh` (position/normal/uv/colour, per-draw world + colour), `ps_color`,
  `ps_tex`, `ps_lit`, `ps_text` (smoothed bitmap font), `ps_xray`. Built by `scripts/build-shaders.sh` with Microsoft's
  d3dcompiler_47 under wine (fxcw helper in `tools/fxcw`, no compiler DLL committed); `Shaders/Dxbc.g.cs` holds the
  bytes and the SHA-256 of each HLSL source, and a test fails when HLSL changes without a rebuild.
- **Buffers:** dynamic VB/IB/CB rings start at 1 MB each and grow to an 8 MB cap (32-bit process; DXVK maps dynamic
  buffers into the address space); a full ring splits the draw. `Map(NO_OVERWRITE)` on dynamic constant buffers only
  when `D3D11_FEATURE_D3D11_OPTIONS.MapNoOverwriteOnDynamicConstantBuffer` is set; else `DISCARD`. Static meshes and
  retained objects in `IMMUTABLE` buffers created on a worker thread.
- **Textures (review round 2):** DDS, PNG (inflate via `ZLibStream`) and TGA decoded in pure C# (Windows' WIC has no
  TGA codec; Wine's does); JPEG and BMP through draw3d's own WIC calls on a dedicated loader thread that called
  `CoInitializeEx(MTA)`; mips generated on the CPU on that thread (box filter, sRGB-unaware like the game's UI);
  textures created `IMMUTABLE` with all mips as initial data on the loader thread (thread-safe device); SRVs cached;
  handles reference-counted; releases deferred until no Queued packet references them.
- **Batching:** items sorted by (layer, pass: opaque → alpha back-to-front → x-ray), pipeline key, texture;
  contiguous items with the same key become one `DrawIndexed`.
- **Failure:** any HRESULT failure or exception in the render callback disables the backend for the session, logs
  once with the reason, restores state; `Status` turns `Unavailable`. A consumer exception in a frame source
  disables that source only (logged once).

## 8. Fahrenheit integration and robustness

- Module `Xertrov.Draw3D.Draw3DModule`, mod `xertrov.draw3d`, `[FhLoad(FhGameId.FFX)]`; settings provider made in the
  constructor.
- **Settings** (tiers in `settings.tiers.json`): `enabled` (standard), `layers.world`, `layers.after_post`,
  `layers.overlay`, `limits.max_vertices` (advanced), `debug.hud` (advanced: ImGui readout of sources, draw counts,
  ring use, GPU and CPU timings), `dev.state_check`, `dev.demo` (dev: a demo scene around the player), `dev.timing`.
  Only setting kinds the alpha13 settings rework keeps (bool, number, choice).
- **Hooks:** none in the hot path. Fallback hook on `runFlag4000` only if the registry ever fails; any hook is
  checked on the first update (alpha12 rule).
- **Registration (main thread only; review round 2):** each `PostUpdate` checks for draw3d's `fn` in the helper's
  records under the mutex and re-registers when absent. The render thread never touches the registry (it would
  deadlock against `queueCallback`'s hand-off); when it sees no callback for a while it only sets a "missing" flag
  the HUD shows. The data block carries a magic and a generation; a frame counter dedupes, so a duplicate
  registration never draws twice. Flag 0x4000 records never get +8 written (verified), unlike 0x1000 ones.
- **Achievement block:** draw3d and its sample do no automated play; neither carries the ff33 block (as Widerscreen).
- **Load order:** independent; the API is usable from first use (lazy). Under alpha13 the runtime loads last;
  draw3d does not depend on the order.
- **No unload:** Fahrenheit has none; GPU objects are released at process exit.

## 9. Repository layout and standards

```
ffx-draw3d/
  AGENTS.md, CLAUDE.md (@AGENTS.md), README.md (players + mod authors), CHANGELOG.md, LICENSE (Unlicense)
  Directory.Build.props/.targets, global.json, Xertrov.Draw3D.slnx, .gitignore
  src/Xertrov.Draw3D/            the mod (Api/, Maths/, Geometry/, Frame/, Text/, Imaging/, Interop/, Game/, Render/,
                                 Shaders/, lang/, settings.tiers.json)
  tests/Xertrov.Draw3D.Tests/    xunit: maths, geometry, recorder, batching, font, DDS, API snapshot, docs snippets,
                                 sample rules (docs:absent), shader hashes, source-scan rules
  tests/jitcheck/                x86 console harness: JIT every method, fail on MinOpts (run under wine)
  samples/Xertrov.Draw3D.Sample/ consumer mod (compile-only reference): every docs snippet lives here
  docs/api.md (from the sample), docs/architecture.md, docs/modding-notes.md (render-thread lessons), docs/superpowers/
  scripts/ package.sh, package-sample.sh, docs-snippets.py, build-shaders.sh, jitcheck.sh, changelog-section.sh
  tools/fxcw/ fxcw.c (D3DCompile wrapper for wine; no compiler DLL committed)
  .github/workflows/ ci.yml (alpha12 build + tests + upstream-main build job), release.yml
```

Beyond Widerscreen: the JIT check, a CI build against Fahrenheit upstream main, a live visual harness, GPU
timestamps for the cost budget, and `docs/modding-notes.md` for the render-thread lessons (threading, state guard,
the Stage 0 JIT trap).

## 10. Testing

- **Pure unit tests:** camera maths against hand values and a re-implementation of `Project3DPointOntoScreen` (3D
  and 2D branches); clip-z remap; tessellation (counts, closure, normals, winding); vertex-shader expansion maths
  mirrored in C# and compared; batching keys and sort order; packet assembly and limits; font layout; DDS parsing
  on generated files; API surface snapshot; docs-snippet equality; sample docs:absent scan; shader hash check.
- **JIT check (CI and pre-release):** `scripts/jitcheck.sh` JIT-compiles every method of the built DLL (compiler-
  generated types and closed generic instantiations included) with the x86 .NET runtime Fahrenheit alpha12 ships
  (10.0.15, where the trap was measured) and `DOTNET_TieredCompilation=0`, `DOTNET_JitStdOutFile`,
  `DOTNET_JitDisasmSummary=1`, and fails on any `MinOpts` (except methods marked `NoOptimization`). Under wine
  locally; on a Windows runner in CI.
- **Interop slot test:** the ~45 vtable slot indices draw3d calls are pinned against the order of the SDK headers'
  methods (a table in the test, checked by hand once against `d3d11.h`).
- **Live checks (scratch tmc instance, never 21; test spots by save, goto_room or battle.start):**
  - **Pixel identity:** draw3d loaded with nothing drawn vs not loaded, same paused frame.
  - **Toggle diff:** the same paused frame with draw3d's draws on and off, with SMAA/FXAA, blur and DOF off (they
    spread draw3d's pixels legitimately); only draw3d's pixels (dilated by 2 px) may differ.
  - **Fades:** a room-change fade and a battle-in fade still draw with draw3d loaded; 0x00ccb9c1 stays 0.
  - Occlusion proof (a marker behind a wall hidden; `XRay` dimmed; `Always` shown); aspect sweep with Widerscreen
    (16:9, 21:9, 32:9, 4:3); battle with actor anchors; MSAA on/off; Esc menu; room change; soft reset; fps-unlock
    at 60/120 (anchored marker moves with the model); FMV; a 2D room (VP parity).
  - **Leak run:** 100 room changes; GPU object count, ring size and delegation count stay flat.
  - **Cost:** GPU timestamp queries around draw3d's work; CPU stopwatch for the frame build and the delegation.
- **Review:** a fresh independent reviewer per round (ffx-mod-review skill + a D3D state/threading pass), plus a
  mutation spot-check on the tests.

## 11. Milestones

- **M0 Scaffold:** repo, build, CI, empty module, tests, sample project, docs skeleton, JIT check.
- **M1 Spike (live): done 2026-12-03.** Delegation + 0x2c callback, once per frame, targets and formats logged,
  render space confirmed, occlusion confirmed (research note section 6).
- **M2 First consumers:** maths, geometry, recorder, interop, backend (state guard, rings, shaders), lines (VS
  expansion), wire and solid shapes, depth modes incl. XRay, depth bias, anchors, text (built-in font), markers,
  rings, beacons, labels, paths, immediate API, contexts, camera API incl. 2D rooms (live parity check), anchors
  from the anchors research note, per-frame build with packet ownership, sample + docs.
- **M3 Rich:** the `AfterPost` layer (chaining hook, live checks of section 6), textures (DDS/PNG/TGA pure, JPEG/BMP
  WIC), meshes, billboards and icons with textures, volumes, retained scenes, `Overlay` layer, simple lighting,
  debug HUD, dev demo.
- **M4 Proof and polish:** live proof matrix, toggle-diff and pixel-identity harness, leak run, cost budget,
  README with screenshots, CHANGELOG, packaging, review rounds until clean.

## 12. Out of scope for v1

FFX-2 / Last Mission; shadows cast by draw3d geometry; the game's lighting and fog constants (unless found cheaply);
skinned or animated meshes; loading the game's own models; GPU picking; drawing into the minimap; consumer
post-process effects.

## 13. Review gate and finding map

The user is away under an explicit autonomous goal. Revision 1 was reviewed by a fresh independent reviewer given the
spec and the research note. Every finding is applied:

| # | Finding | Change |
|---|---|---|
| 1 | alpha13 drops CsWin32/DirectXTex | own raw interop (§4.1 Interop, §7), DDS reader + own WIC (§7), upstream-main CI build (§9) |
| 2 | device not single-threaded; camera race; delegation under mutex; catch-all | §2, §4.2 (snapshot in the delegation, render reads render-side state only, frame build in PostUpdate, catch-all, budget), worker-thread uploads (§7) |
| 3 | CPU line expansion couples packets to the camera | VS expansion (§5.4, §7) |
| 4 | fps-unlock stepping; missing companion note | anchors (§4.2, §5.2); note linked (§2) |
| 5 | StateGuard gaps | CB windows, GS/HS/DS, sample mask, stencil ref, `SwapDeviceContextState` evaluation, NO_OVERWRITE feature check (§7) |
| 6 | slot 1 under DXVK | write mask 0 on RT1..7, `SV_Target0` only (§6); live: no damage |
| 7 | back-buffer overlay breaks resizes; add AfterPost | Overlay via ImGui background list; `AfterPost` at flag 0x1000 in v1 (§3, §5.4, §6) |
| 8 | 2D rooms use another VP; contradiction | 2D branch VP and parity test; `IsValid` defined (§2, §5.5) |
| 9 | ground shapes z-fight | `DepthBias` with defaults (§5.2); live-confirmed |
| 10 | descriptor-per-shape API | `scene.Add(Action<IDraw3DFrame>)`, bulk spans, `readonly record struct`, no optional params (§5) |
| 11 | MSAA pipelines | §6 |
| 12 | 64 MB rings | 1 MB → 8 MB cap, split draws (§7) |
| 13 | record reuse | fn scan + magic + generation + frame dedupe (§8) |
| 14 | docs:absent, texture paths | §5.1 |
| 15 | flaky masks | toggle diff, pixel identity, leak run, GPU timestamps (§10) |
| 16 | M3 overloaded; header claimed approval | text/markers/labels/AfterPost in M2 (§11); header fixed |

Revision 2 went to a second fresh reviewer (Opus, with Ghidra; "approve with changes"). Every finding is applied:

| # | Finding | Change |
|---|---|---|
| R2-1 | flag 0x1000 is the fade channel: disables fades, removed each update, writes the data block, four call sites | AfterPost moves to M3 on a chaining hook of a single-caller post-AA function; drawn on World until then; fade check in the live tests (§2, §3, §5.4, §6, §10, §11) |
| R2-2 | PostUpdate fires N/0/1 times per frame | one build per rendered frame inside the 0x4000 delegation; PostUpdate only counts ticks; `IsTick`, `TicksSinceLastBuild`, `FrameSeconds` (§2, §4, §4.2) |
| R2-3 | pool recycles a packet the render thread reads | Free → Building → Queued → Free-by-render-callback; dropped commands reclaimed after the barrier; never recycle Queued (§4.2) |
| R2-4 | render-thread watchdog would deadlock on the registry mutex | registration on the main thread only; render thread sets a flag (§8) |
| R2-5 | 2D-room VP applied twice; 2D occlusion unproven | +0x74 snapshot everywhere; 2D occlusion not promised until measured (§2, §5.5) |
| R2-6 | AfterPost depth with MSAA; viewport | sample-count check with `Always` fallback; explicit viewport; live checks (§6) |
| R2-7 | VS expansion has no near-plane handling | clip to w ≥ ε in every VS expansion; mirror tests with w ≤ 0 (§7) |
| R2-8 | WIC has no TGA on Windows; GenerateMips is context-only | pure DDS/PNG/TGA, WIC for JPEG/BMP on an MTA loader thread, CPU mips, IMMUTABLE creation (§7) |
| R2-9 | `LoadTexture` cannot know its caller | `IDraw3D.CreateContext(owner, modFolder)`; resources and sources hang off the context (§5.1) |
| R2-10 | anchors rest on unlocated transforms | anchors research note before the resolver; addresses in §2 |
| R2-11 | minor: Overlay rect without Widerscreen, WorldToScreen space, font coverage, interfaces not implementable, HDAO halos, toggle diff under post-AA, JIT runtime pin, vtable slot test, UAVs and all viewports, empty frames | §5.1 (`OutputRect`, scene-target pixels, no consumer implementations), §5.4 (font coverage), §6 (HDAO), §10 (toggle diff, runtime pin, slot test), §7 (UAVs, viewports), §4.2 (empty frames queue nothing) |

Round 2 also confirmed: device flags 0 (thread-safe device), delegation fn cdecl(data), flag-0x4000 records never
written at +8, Fahrenheit's `render_imgui` on the render thread inside the Present hook (unchanged on upstream main),
`PostUpdate` in both alpha12 and main, the `FhModuleHandle` absent-consumer pattern. Under the autonomous goal, the
two review rounds are the approval gate; revision 3 proceeds to implementation (the plan is updated to match).
