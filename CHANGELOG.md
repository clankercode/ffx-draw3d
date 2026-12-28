# Changelog

## [0.2.0] - 2026-12-28

Needs Fahrenheit 1.1.0 and FINAL FANTASY X HD Remaster (Steam build 25501027). It does not run on Fahrenheit alpha12:
keep version 0.1.0 there.

- Built for Fahrenheit 1.1.0 (.NET 11). The public API stays 1.0; mods that use draw3d must be rebuilt for Fahrenheit
  1.1.0 themselves.
- Shorter help texts that fit the new F7 menu.
- The download is now `xertrov.draw3d.zip`, laid out as Fahrenheit's distribution guide asks, so the mod manager's **Install Mod**
  takes it as it is.
- Fahrenheit 1.1.0 stores settings under new names, so values you changed under alpha12 are not
  read: set them again once.

## [0.1.0] - 2026-12-04

First release. Needs Fahrenheit 1.0.0-alpha12 (FFX). API 1.0 is frozen from this release: within major 1 the API only
grows, and `tests/Xertrov.Draw3D.Tests/api-1.0.txt` pins it. Live checks and what is not proven: `docs/proof.md`.

- Project scaffold: build layout, module, tests, the x86 JIT check, the upstream-main compile check, CI.
- Immediate-mode drawing (lines, paths, arrows, wire and solid shapes, ground shapes, markers, beacons, points,
  billboards, text, labels), retained scenes, per-mod contexts, frame sources with rollback on throw.
- D3D11 backend at the game's world pass (render delegation 0x4000): depth-tested against the game's own depth
  buffer, drawn before the post-processing and the UI; x-ray two-pass drawing; SDF text; lit solids.
- Anchors that follow the player, field actors, battle party and enemies; `PushAnchor`/`PopAnchor` scopes;
  `Anchor.ActorAt(chr)` for characters held by pointer (spawned actors).
- `IDraw3DFrame.TimeMs` (one clock for every source); `DrawStyle.XRayAlpha` (also on `MarkerStyle`, `TextStyle`);
  `DrawStyle.Softness` for points; `Path(points, DashStyle, style)` with gap and offset (marching dashes).
- `AddFrameSource` returns an `IDraw3DSourceHandle` (`Disabled`, `DisabledReason`) instead of a bare
  `IDisposable` (source-compatible; recompile against this version).
- `IDraw3D.TryResolve(anchor, out position)`: where an anchor is now (main thread), for ImGui tags and readouts.
- `Billboards(span, style)` (one draw for many camera-facing squares, each with size, colour and rotation) and
  `DrawStyle.MinPixels`/`MaxPixels` for world sizes on screen.
- The game-space constants class is `GameSpace` (`GameSpace.Up`, `GameSpace.GroundDepthBias`); it was `Draw3D`,
  which collided with the `Xertrov.Draw3D` namespace in consumers' code.
- The sample mod `xertrov.draw3d-sample` and `docs/api.md`, whose code blocks are the sample's source.
- `Beam(from, to, width, fromColor, toColor, style)`: a camera-facing strip with a colour gradient (glows with
  additive blend and `Softness`). `DrawStyle.Softness` now also fades lines and beams across their width.
- Faster recording of wire spheres, boxes, circles and arcs, and of discs: reserve output space in batches and reuse each disc's
  transformed normal and rim vertices. The stress scene now rotates precomputed line directions rather than
  evaluating trigonometry for every line on every frame.
- Fixed: `Lines(span)` drew each line in its first vertex's colour; it now shades to the second's.
- `LabelStyle` plate fields for name tags: `PlateTop`/`PlateBottom` (gradient), `Border`, `Stripe`, `CornerPx`,
  `BorderPx`, `StripePx`, `PaddingPx`, `SecondLine` and `SecondLineStyle`; `IDraw3D.MeasureText` and
  `IDraw3D.MeasureLabel` (draw3d pixels, any thread).
- The `AfterPost` layer is live: text, labels and icons draw after the game's post-processing (anti-aliasing, blur,
  bright) and under its UI and screen fade, depth-tested against the scene, through a chaining hook on
  `PostProcessManager_renderBright`. Without the hook, or after 120 frames in a row without its callback, they draw
  with the World layer and the log says why. AfterPost never writes depth (`TestWrite` acts as `Test`). With MSAA
  on in the game's settings (checked live at 2x) they draw with the World layer too (the scene is resolved before the AfterPost point;
  the log says so once). A missed AfterPost frame no longer drops that frame's Overlay items. The debug readout and
  the stats line show the AfterPost counts, its render-thread cost, and why it is off when it is.
- The game's refractive water (drawn after the world, e.g. the sea at Luca) no longer paints over draw3d's lines,
  rings, beams and x-ray markers: World items that write no depth now draw after the game's water pass (a second
  callback before glow and post-processing); depth-writing shapes still draw before it, so water in front hides
  them. The debug readout shows the late pass's counts and cost.
- Fixed: drawings anchored to battle actors vanished a few frames before the screen faded at the end of a battle (an
  escape); they now stay until the battle scene is gone, fading with it.
- Fixed: plate corners were rounded from the wrong size (the plate's lift was counted in); text outlines now dim with
  the x-ray hidden pass like the text.
- `LineVertex.Color`, `PointVertex.Color` and `BillboardInstance.Color` are `Color4?`: null takes the style's colour
  (before, a vertex without a colour was transparent black and drew nothing).
- The built-in font covers Latin-1 (U+00A0..U+00FF: accented names), as the design promised.
- Fixed: wire capsule caps bulged into the body; a rejected middle point could give an item a NaN sort centre; a
  source that threw kept its dropped/rejected counts; `Lines(span)` with an odd count now counts the unpaired vertex
  as rejected.
- Anchors follow the drawn model (the character's first drawn instance): under a frame-rate unlocker they move with
  the interpolated model between ticks instead of stepping at 30 Hz half a step ahead of it.
- `IDraw3DCamera.CutIndex`: counts camera cuts. `SceneKind.Battle` now covers the whole battle (load, fight with
  summons and overdrives, closing camera, fanfare and fade); it was Field3D from the battle's end status on.
- The `enabled` setting applies live (F7, no restart): off reports `Disabled`, builds and queues nothing and skips
  frame sources, while `Camera` stays current; on returns to `Ready`.
- The `Overlay` layer draws: over the game's UI and menus, under mod windows, with no depth test, inside the picture's
  rectangle of the window (an ImGui draw-list callback in Fahrenheit's Present; no back-buffer reference is kept).
  It used to be recorded and never drawn. `TextStyle.Layer` puts text and labels on any layer.
- `IDraw3DCamera.OutputRect` is in window pixels (it was letterboxed into the 3D target's size).
- Fixed: a render callback that ran after its packet was reclaimed could free the packet while it was queued again
  (the callback's token is now the packet's serial; the pool ignores a stale one, and a packet being drawn is never
  reclaimed; no GC handle per frame); a source that threw could leave an earlier source's merged item covering
  vertices it no longer had (items never merge across sources).
- The debug readout (`debug.hud`): a small window with draw3d's status, the frame's items, vertices, draw calls and
  anchors, dropped/rejected draws and faults, the packet pool and the Overlay layer, and one line per frame source and
  retained scene with its build time.
- The debug readout shows the frame's costs: build time on the game thread, draw and overlay time on the render thread.
- Faster drawing: circles, discs, spheres, cylinders, cones and capsules reuse cached sine and cosine tables (the same
  points as before), line segments are written in place, repeated anchors are found at once, and the render thread
  skips state and constant updates an item shares with the one before it. The stress case (10 000 separate lines and
  1 000 shapes) records in about half the time.
- `dev.stress` (dev setting): the design's cost case, 10 000 lines and 1 000 shapes around the player, alternating
  every 5 seconds between separate `Line` calls and one `Lines(span)` call, for the debug readout's timings.
- Fixed: after a window resize, the Overlay layer could be placed for the old window size for a frame (off to the
  side, or off the screen); it now fits the picture into the back buffer it draws to. The readout's overlay counter
  says "superseded" for packets a newer frame replaced before a Present (not a loss).
- Fixed: a retained scene's drawings and a frame source's with the same order swapped places from the second frame
  on (each scene object counted its own drawings from zero); the frame now numbers them all in the order they are
  added.
- Textured spheres and capsules show their texture: every corner has its own texture coordinates (u around the
  axis, v from pole to pole or tip to tip); before, a sphere's triangle sampled one texel and a capsule's were all
  zero.
- The sample mod shows textures and meshes (`sample.textures`): a texture made in memory on a billboard and an icon,
  and a turning, lit, textured pyramid from `CreateMesh`; `docs/api.md` section 10 takes its code from there.
- The resource loader's log lines are written on the game's main thread (the log has no lock).
- The debug readout shows each pass's GPU time (timestamp queries, read back a few frames later without waiting)
  and a depth probe: the depth the game drew at the screen centre, under the player's feet (next to the feet's own
  depth, so it shows whether something of the game's is in front) and under the mouse, each with the game-space point
  it is. Both run only while the readout is on; under MSAA the probe is off and says so.
- Fixed: `IDraw3D.Camera` stayed valid with the last field camera while the game drew no 3D frame (the sphere grid,
  full-screen menus), so mods placing ImGui text from it kept showing it over the menu. The camera is now invalid
  once no 3D frame has run for half a second; the debug readout says when its numbers are the last frame's.
- `dev.state_check` (dev setting): after each pass draw3d reads the graphics state and bound targets again and
  compares them with what was there before, logging the first difference per pass. Live: 6 976 checks, 0
  differences. GPU time of the stress scene (10 000 lines + 1 000 shapes): about 0.24 ms per frame.
- Fixed: with the debug readout on, no key or pad button reached the game while the pointer was over the readout's
  window (Fahrenheit skips the game's input update while ImGui wants the mouse): the PC Esc pause menu never opened.
  The readout window now ignores input; a test checks every ImGui window draw3d and its sample open.
- A stale `IDraw3D.Camera` keeps its `OutputRect`, `TargetSize`, `Kind` and `CutIndex`; only `IsValid` turns false
  (it had dropped them to zero, which collapsed `MeasureText` sizing in menus and reset `CutIndex`).
- The readout's GPU line shows `-` for a pass that did not run in the last frame read (it kept the old time), prints
  one decimal place, and counts reversed timestamp pairs instead of showing them as 0 µs.
- The stats line logs, per 10 s window, each cost's p50, p99, mean, max and the count over its budget: the frame build
  (per stress phase), the delegation callback's own work (exclusive: the callback less the build) and the whole
  callback (inclusive: the time the game's delegation mutex is held), all three recorded together when the callback
  ends. A callback a fault escaped (even after its build finished) is counted, not timed; the window starts again
  when logging is switched back on. Live, the stress scene alone (7 679 frames, a
  busy host): build median 0.76 ms with `Lines(span)`, 0.99 ms with separate `Line` calls; the callback's own work
  15 µs (1.4 % over 50 µs); 6 µs with nothing to draw. The tail goes over 1 ms (27 % of `Lines(span)` frames), so
  criterion 4 is recorded as met by the typical frame only.
- The debug readout's GPU line and the stats line read one snapshot the render thread publishes, so their figures
  come from the same frame.
