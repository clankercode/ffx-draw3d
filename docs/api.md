# draw3d for mod authors

draw3d (`xertrov.draw3d`) lets your Fahrenheit mod draw in FINAL FANTASY X's 3D world: lines, paths, rings,
markers, labels, text, billboards, solid and wire shapes, textured meshes. Everything is depth-tested against the
game's own geometry (a marker behind a pillar is hidden by it, or seen dimmed through it with x-ray) and is drawn
before the game's post-processing and UI, so it sits in the scene like the game's own objects.

Every code block on this page is a region of the sample mod `samples/Xertrov.Draw3D.Sample`
(`xertrov.draw3d-sample`), which builds with the solution; a test keeps the page and the sample in step.

## 1. Referencing draw3d

Reference draw3d compile-only: Fahrenheit shares one copy of a mod's assembly with every mod that references it, so
your mod must not ship its own `xertrov.draw3d.dll`. In this repository the sample uses the project; elsewhere,
reference the release zip's `xertrov.draw3d.dll` with the same two lines (`Private` false, `ExcludeAssets`).

```xml
<!-- docs:csproj -->
<!--
    xertrov.draw3d-sample: a consumer of draw3d's public API (docs/api.md). The reference to draw3d is
    compile-only: Fahrenheit shares a mod's assembly with every mod that references it, so a second copy of
    xertrov.draw3d.dll must never ship here (the types would differ). Without draw3d loaded, this mod falls back
    to ImGui and logs one line.
-->
<PropertyGroup>
    <D3IsMod>true</D3IsMod>
    <AssemblyName>xertrov.draw3d-sample</AssemblyName>
    <AssemblyTitle>draw3d sample</AssemblyTitle>
    <Description>An example mod on draw3d's public API: a marker and label on the player, x-ray beacons on enemies, a retained ring and a camera readout.</Description>
    <Version>0.2.0</Version>
    <Authors>XertroV</Authors>
    <FhManifestFlags>NONE</FhManifestFlags>
    <RootNamespace>Xertrov.Draw3D.Sample</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
</PropertyGroup>

<ItemGroup>
    <!-- in this repository: the project. Elsewhere: a Reference to the release zip's xertrov.draw3d.dll with the
         same two lines (docs/api.md, "Referencing draw3d") -->
    <ProjectReference Include="../../src/Xertrov.Draw3D/Xertrov.Draw3D.csproj">
        <Private>false</Private>
        <ExcludeAssets>runtime;native</ExcludeAssets>
    </ProjectReference>
</ItemGroup>
```

List `xertrov.draw3d` in `mods/loadorder` before your mod (below it in the launcher's list, which is written to that
file from the bottom up).

## 2. When draw3d is not installed

Your mod has to load without draw3d. A method whose body names any draw3d type (a local, a field it reads, a
parameter of a method it calls) fails to compile at run time when `xertrov.draw3d.dll` is missing, whatever branch
would run. So: look draw3d up by id in `init`, and keep every draw3d type in methods that run only after it was
found, never inlined into `init` (`[MethodImpl(MethodImplOptions.NoInlining)]`). The sample keeps them all in
`SampleModule.Draw.cs`; a test checks that `SampleModule.cs` names none.

```csharp
// docs:absent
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
```

Then find the module by its type and check the API major:

```csharp
// docs:find
/// <summary>The module by its type, then its API major: draw3d 1.x or null. Only start() calls this, so it never
///     runs without xertrov.draw3d.dll.</summary>
private IDraw3D? find_draw3d() =>
    new FhModuleHandle<Xertrov.Draw3D.Draw3DModule>(this).try_get_module(out var module)
    && module.ApiMajor == ApiVersion.Major ? module : null;
```

`ApiMajor` changes only for a breaking change; `ApiMinor` grows when members are added. Consumers never implement
draw3d's interfaces, so draw3d may add members to them within major 1.

## 3. Your context and frame source

Create one context for your mod with `IDraw3D.CreateContext(owner, modFolder)`. Everything you make (frame sources,
scenes, textures, meshes) belongs to it; disposing it removes all of it. `AddFrameSource` registers a callback that
draw3d calls once per rendered frame, on the game's main thread, to record that frame's draws:

```csharp
// docs:context
// One context per mod: it names your mod in draw3d's log and debug readout, resolves relative texture paths
// against your folder, and frees everything you made when disposed.
_ctx = d3.CreateContext("xertrov.draw3d-sample", modFolder);
_source = _ctx.AddFrameSource(draw_frame);     // called once per rendered frame on the game's main thread
```

- **Immediate mode.** Each call records draws for this frame only; the next frame starts empty. Under a frame-rate
  unlocker the game draws several frames per game update: `IDraw3DFrame.IsTick` says whether the game updated since
  your last call, `FrameSeconds` is the time since the previous frame and `TimeMs` is draw3d's frame clock (one clock
  for every source).
- **Keep it quick.** Your callback runs inside the game's frame. Recording allocates nothing once warm.
- **Exceptions.** A source that throws is disabled for the session (logged once), and what it recorded in that frame
  is dropped. The `IDraw3DSourceHandle` that `AddFrameSource` returns tells you:

```csharp
// docs:disabled
// A frame source that throws is disabled (the frame it was recording is dropped); the handle says why.
_logger.Error($"draw3d sample: our frame source stopped: {_source.DisabledReason}");
```

- **Order.** `AddFrameSource(draw, order)`: sources and scenes draw in ascending order (ties: registration order).
- **Threads.** `CreateContext`, `AddFrameSource`, scenes and `Dispose` are safe from any thread. `TryResolve` is for
  the game's main thread only (frame sources, game updates, ImGui rendering).

## 4. Coordinates, anchors and styles

Positions are **game space**: the same x, y, z the game stores for actors (`Actor +0x0C`), where **y points down**
(`GameSpace.Up` is (0, -1, 0); a point 30 units above the feet is `feet + GameSpace.Up * 30`). Tidus is about 18 units
tall.

An `Anchor` is a position that follows something in the game, resolved every rendered frame:

| Anchor | Follows |
|---|---|
| `Anchor.Player()` | the player character (in battle: party slot 0) |
| `Anchor.Actor(i, offset)` | slot `i` of the game's character array (field actors, spawned actors, battle actors); absent while the slot is free |
| `Anchor.ActorAt(chr, offset)` | the character whose slot starts at address `chr` (what `TkCh_Allocate` returns); absent when the slot is free or `chr` is not a slot |
| `Anchor.PartyMember(slot, offset)` | battle slot = character id (0 Tidus, 1 Yuna, 2 Auron, 3 Kimahri, 4 Wakka, 5 Lulu, 6 Rikku), not the front-line position |
| `Anchor.Enemy(slot, offset)` | battle enemy slot 0 to 7 |
| `Anchor.At(position)` | a fixed point |

When an anchor's target is absent (no player in a menu, an empty slot), every draw using it is skipped for that frame.
Positions are where the character's model is drawn (its root: the feet for most models; flying and swimming enemies
hover above it). Under a frame-rate unlocker anchors follow the interpolated model between the game's ticks, so
markers stay glued to a running character at 60 fps and above.

Calls that take an `Anchor` (marker, ring, beacon, billboard, icon, point, text, label) follow it. For anything
else, an **anchor scope** makes positions relative: between `PushAnchor(anchor)` and `PopAnchor()`, every position
of a call without its own anchor is an offset from the anchor's position this frame (translation only).

A `DrawStyle` says how a draw looks. Every field's zero value is its default, so `default` and
`new DrawStyle { Thickness = 3 }` are complete styles: white, 2 px, hidden behind the world, alpha-blended. The
important fields: `Color`, `Thickness` with `Size` (`SizeMode.Pixels` or `SizeMode.World`), `Depth`, `Blend`,
`Layer`, `Lighting`, `Texture`, `XRayAlpha`, `Softness` (points), `MinPixels`/`MaxPixels` (world sizes on screen).
`PushStyle`/`PopStyle` set the style of calls that take none; `PushTransform`/`PopTransform` transform positions.

Two kinds of pixel: `Thickness` in `SizeMode.Pixels`, a label's `SizePx` and `LiftPx`, and the sizes `MeasureLabel`
and `MeasureText` return are **draw3d pixels**, given for a 1080-line target and scaled by the target's height / 1080,
so they look the same at any resolution. `MinPixels`/`MaxPixels` are **real target pixels**, not scaled: the clamp
compares the size actually drawn. To keep a clamp the same at every resolution, scale it yourself:
`MinPixels = 2 * _d3.Camera.TargetSize.Y / 1080f`.

## 5. Markers, labels and text

A marker is a ground ring, a pillar and a floating diamond, gently pulsing:

```csharp
// docs:marker
// A marker on the player: a ground ring, a pillar and a floating diamond, gently pulsing. Anchor.Player()
// follows the player character every frame; with no player (a menu, a movie) it draws nothing.
f.Marker(Anchor.Player(), new MarkerStyle { Color = Color4.Cyan });
```

A label is text on a plate with a leader line down to its anchor; `Text` is the same text without the plate:

```csharp
// docs:label
// A label 30 game units above the feet (y points down in game space: GameSpace.Up is (0, -1, 0)). Text and labels
// draw after the world, hidden behind walls unless their style says otherwise.
f.Label(Anchor.Player(GameSpace.Up * 30), "you", new LabelStyle { Text = new TextStyle { Color = Color4.White } });
```

Labels take plate fields for name tags: `PlateTop`/`PlateBottom` (a vertical gradient), `Border`, `Stripe` (a team
or status colour on the left edge), `CornerPx`, `BorderPx`, `StripePx`, `PaddingPx`, and a `SecondLine` with its own
`SecondLineStyle`:

```csharp
// docs:tag
// A name tag: a plate shading from top to bottom, a border, a team stripe on its left edge and a second line.
// Sizes are draw3d pixels (a 1080-line target), so the tag looks the same at any resolution.
f.Label(Anchor.Player(GameSpace.Up * 30), "player 2", new LabelStyle {
    Text = new TextStyle { Color = Color4.White, SizePx = 16 }, LiftPx = 64,
    PlateTop = Color4.Rgba(0.10f, 0.22f, 0.36f, 0.85f), PlateBottom = Color4.Rgba(0.03f, 0.07f, 0.14f, 0.85f),
    Border = Color4.Rgba(0.55f, 0.80f, 1f, 0.9f), Stripe = Color4.Orange, StripePx = 4,
    SecondLine = "Lv 18", NoLeader = true,
});
```

`MeasureText` and `MeasureLabel` on `IDraw3D` say how big text and plates are, for laying out ImGui beside them:

```csharp
// docs:measure
// MeasureLabel and MeasureText give draw3d pixels (a 1080-line target); scale them to the window with the
// output rectangle's height.
Vector2 tag = _d3.MeasureLabel("player 2", new LabelStyle { Text = new TextStyle { SizePx = 16 }, SecondLine = "Lv 18", Stripe = Color4.Orange, StripePx = 4 });
float toWindow = _d3.Camera.OutputRect.Size.Y / 1080f;
```

Text and labels use draw3d's signed-distance-field font (DejaVu Sans Bold, Latin-1), sharp from about 11 px up, with
an outline. They draw on `Layer.AfterPost` by default; everything else draws on `Layer.World`.

Three layers decide where in the frame a draw happens (`DrawStyle.Layer`, `TextStyle.Layer` for text and labels):

| Layer | When | Depth | For |
|---|---|---|---|
| `World` | with the world, before the game's post-processing (fades, blur and the pause darkening apply); depth-writing items before the game's water, the rest after it | tested | shapes, lines, beams, markers |
| `AfterPost` | after post-processing (anti-aliasing, blur, bright), under the game's UI and screen fade; never writes depth (`TestWrite` acts as `Test`). With MSAA on, drawn with `World` | tested | text, labels, icons |
| `Overlay` | over everything, the game's menus included, under mod windows (ImGui) | none: `Depth` is ignored | debug readouts that must stay readable |

Overlay draws into the picture's rectangle of the window (`Camera.OutputRect`), so they line up with the world they
point at under every aspect ratio and with Widerscreen.

## 6. Lines, paths, shapes and billboards

```csharp
// docs:lines
// Lines, a dashed path that marches along, and an arrow, all in one anchor scope: positions inside it are
// offsets from the player's position this frame.
f.PushAnchor(Anchor.Player());
f.Line(new Vector3(0, -1, 0), new Vector3(20, -1, 0), DrawStyle.Of(Color4.Red, 2));
ReadOnlySpan<Vector3> path = [new(0, -1, 0), new(10, -1, 25), new(-10, -1, 50), new(0, -1, 75)];
f.Path(path, new DashStyle { On = 4, Off = 2, Offset = f.TimeMs * 0.01f }, DrawStyle.Of(Color4.Yellow, 3));
f.Arrow(new Vector3(0, -1, 75), new Vector3(0, -1, 90), 5, DrawStyle.Of(Color4.Yellow, 3));
f.PopAnchor();
```

- Lines: `Line`, `Polyline`, `Lines(span)` (many independent lines, one draw, each shading from its first colour to
  its second), `Path` (dashes; `DashStyle` with a gap and an `Offset` that marches the dashes when you grow it),
  `Arrow`. `Softness` fades a line across its width.
- Beams: `Beam(from, to, width, fromColor, toColor)`, a world-width strip that turns about its axis to face the
  camera and shades from one colour to the other; with `Blend = Additive` and `Softness = 1` it glows. Many beams
  with one style are one draw.
- Wire shapes: `WireBox`, `WireSphere`, `WireCircle`, `WireArc`, `WireCylinder`, `Axes`, `Grid`.
- Ground shapes (drawn on the floor without flicker): `Ring`, `Disc`, `Sector`, `Grid` with an up normal. World-width
  ground bands are widened within their plane, so they lie flat on the floor at any angle.
- Solid shapes: `Box`, `Sphere`, `Cylinder`, `Quad`, `Triangle`, `Disc`, with `Lighting = Lighting.SimpleLit` for a
  lit look; volumes (`VolumeBox`, ...) are a translucent fill plus edges.
- Points and billboards: `Point`, `Points(span)` (round, `Softness` for a soft edge), `Billboard`,
  `Billboards(span)` (many camera-facing squares in one draw, each with its own size, colour and rotation).
  `MinPixels`/`MaxPixels` keep world-size motes from vanishing far away or swelling up close; they are real target
  pixels, not 1080-line draw3d pixels (section 4).

## 7. Depth and x-ray

`DrawStyle.Depth` decides how a draw meets the game's depth buffer:

| `DepthMode` | Effect |
|---|---|
| `Test` (default) | hidden behind the world; writes no depth |
| `TestWrite` | hidden behind the world and hides later draw3d geometry behind it (solid shapes) |
| `XRay` | visible parts drawn normally, hidden parts drawn solid at `XRayAlpha` (default 0.4) |
| `Always` | on top of the world (still under the game's UI) |

```csharp
// docs:xray
// In battle: a beacon and a ring on every enemy slot (absent slots draw nothing). XRay keeps them visible
// through walls and other models, at XRayAlpha where hidden.
for (int slot = 0; slot < 8; slot++) {
    Anchor enemy = Anchor.Enemy(slot, Vector3.Zero);
    f.Beacon(enemy, 40, new DrawStyle { Color = Color4.Red, Depth = DepthMode.XRay, XRayAlpha = 0.5f });
    f.Ring(enemy, 10, new DrawStyle { Color = Color4.Red, Thickness = 3, Depth = DepthMode.XRay });
}
```

Ground shapes get a small automatic depth bias (`GameSpace.GroundDepthBias`) so they do not flicker against the floor;
`DrawStyle.DepthBias` overrides it. The bias pulls a draw towards the camera by a fraction of its distance without
moving it on screen.

## 8. Retained scenes

Geometry you do not want to record every frame goes in a scene: recorded once, drawn every frame until disposed.
Anchored draws in it still follow their anchor; `Transform`, `Tint` and `Visible` change an object without
recording it again, and `Rebuild` records it anew.

```csharp
// docs:scene
// Retained geometry: recorded once, drawn every frame until disposed. Anchored draws in it follow their anchor;
// Transform, Tint and Visible change it without recording again.
_scene = ctx.CreateScene();
IDraw3DObject ring = _scene.Add(f => {
    f.Ring(Anchor.Player(), 18, new DrawStyle { Color = Color4.Cyan.WithAlpha(0.5f), Thickness = 1.5f, Size = SizeMode.World });
});
ring.Tint = Color4.White;
```

## 9. The camera and the screen

`IDraw3D.Camera` is the camera of the last rendered frame (any thread; `IsValid` turns false when the game has drawn
no 3D frame for half a second, e.g. in the sphere grid, so text placed from it hides with draw3d's drawings, while
`OutputRect`, `TargetSize`, `Kind` and `CutIndex` keep their last values, so `MeasureText` sizing still works in a
menu): `IsValid`, `Kind` (`Field3D`, `Field2D` for
pre-rendered rooms, `Battle` from a battle's first frame to its fade-out, summon, overdrive and closing cameras
included), `Eye`, `Forward`, the view-projection, `TargetSize` (the 3D target in pixels) and `OutputRect` (where that
target sits in the window, letterboxing and Widerscreen included). `CutIndex` grows by one on every camera cut (a jump,
a sharp turn, a zoom, a new scene kind, a camera coming back); when it changes, snap anything you smooth on screen
instead of sliding it from the old view. `WorldToScreen` gives
3D-target pixels and a depth; map them to window pixels (ImGui's) with `OutputRect`. `TryResolve` tells you where an
anchor is now, on the main thread:

```csharp
// docs:camera
// The camera of the last rendered frame. WorldToScreen gives pixels of the 3D target; OutputRect maps them to
// window pixels (ImGui's), letterboxing and Widerscreen included.
IDraw3DCamera cam = _d3.Camera;
if (!cam.IsValid) { return $"draw3d {_d3.Status}: no camera"; }
if (!_d3.TryResolve(Anchor.Player(), out Vector3 feet)) { return $"draw3d {_d3.Status}, {cam.Kind}: no player"; }
if (cam.WorldToScreen(feet, out Vector2 px, out float depth)) {
    ScreenRect r = cam.OutputRect;
    Vector2 window = r.Position + px * r.Size / cam.TargetSize;
    return $"draw3d {_d3.Status}, {cam.Kind}: player at {window.X:0},{window.Y:0} (depth {depth:0.000})";
}
return $"draw3d {_d3.Status}, {cam.Kind}: player off screen";
```

## 10. Textures and meshes

`IDraw3DContext.LoadTexture(path)` loads DDS, PNG and TGA (decoded in draw3d, no dependency) and JPEG and BMP
(Windows' decoder), relative to your mod folder; `CreateTexture(TextureData)` takes RGBA8 pixels from memory;
`CreateMesh(MeshData)` takes positions with optional normals, UVs, colours and indices. Loading happens on draw3d's
loader thread: a texture or mesh is drawn once `IsReady`, and `Error` says why it failed. Use them through
`DrawStyle.Texture` (billboards, icons, quads, solid shapes) and `IDraw3DFrame.Mesh` / `WireMesh`. Draws that
specify an unavailable resource are skipped. To use a texture or mesh in a retained scene while it is still loading,
record the textured geometry or triangle mesh as usual; it starts drawing once ready. For `WireMesh` or line topology,
record after `IsReady` (or rebuild once ready), because draw3d expands the edges through its width-aware line path.
Record retained icons after `IsReady` as well, so their aspect ratio is known. Textures are limited to 4096² total
pixels and 8192 pixels on either side. While draw3d is disabled, resource loads wait until it is enabled.
You can dispose a handle when it is no longer needed; packets already queued may still draw it.

```csharp
// docs:texture
// A texture from pixels in memory (LoadTexture("icons/x.png") loads a file from your mod folder instead).
// It loads on draw3d's loader thread: draws that use it start once IsReady, and Error says why it failed.
const int N = 64;
byte[] rgba = new byte[N * N * 4];
for (int y = 0; y < N; y++) {
    for (int x = 0; x < N; x++) {
        bool light = ((x / 8) + (y / 8)) % 2 == 0;
        int i = (y * N + x) * 4;
        rgba[i] = light ? (byte)255 : (byte)40;
        rgba[i + 1] = light ? (byte)200 : (byte)90;
        rgba[i + 2] = light ? (byte)60 : (byte)160;
        rgba[i + 3] = 255;
    }
}
_checker = ctx.CreateTexture(new TextureData { Width = N, Height = N, Rgba8 = rgba });
```

```csharp
// docs:mesh
// A mesh: a four-sided pyramid with texture coordinates, in its own space (y down, so the apex is at -1).
// Front faces wind so that (b - a) x (c - a) points out of the shape. Without normals draw3d computes flat
// ones; indices are optional (here every three positions are a triangle).
Vector3 apex = new(0, -1, 0), a = new(-0.5f, 0, -0.5f), b = new(0.5f, 0, -0.5f), c = new(0.5f, 0, 0.5f), d = new(-0.5f, 0, 0.5f);
Vector2 top = new(0.5f, 0), left = new(0, 1), right = new(1, 1);
_pyramid = ctx.CreateMesh(new MeshData {
    Positions = new[] { apex, a, b, apex, b, c, apex, c, d, apex, d, a, a, c, b, a, d, c },
    Uvs = new[] { top, left, right, top, left, right, top, left, right, top, left, right, left, top, right, left, right, top },
});
```

```csharp
// docs:textured
// The texture on a billboard and an icon, and the mesh lit, textured and turning, beside the player. Until a
// resource is ready its draws are skipped, so there is nothing to wait for. MaxPixels keeps the world-size
// billboard from filling a close camera's view.
f.PushAnchor(Anchor.Player());
f.Billboard(new Vector3(-30, -25, 0), 8, new DrawStyle { Texture = _checker, Size = SizeMode.World, MaxPixels = 120 });
f.Icon(new Vector3(0, -55, 0), _checker, 24);
Matrix4x4 place = Matrix4x4.CreateScale(14) * Matrix4x4.CreateRotationY(f.TimeMs * 0.001f) * Matrix4x4.CreateTranslation(30, -1, 0);
f.Mesh(_pyramid, place, new DrawStyle { Texture = _checker, Lighting = Lighting.SimpleLit, Depth = DepthMode.TestWrite });
f.PopAnchor();
```

## 11. Status and limits

- `IDraw3D.Status`: `Starting` until the first frame is drawn, then `Ready`; `Unavailable` (with `StatusReason`) if
  the graphics backend failed and draw3d turned itself off for the session; `Disabled` while the player has it
  switched off (the `enabled` setting applies at once, no restart; `Camera` stays current). Your mod keeps working in
  every state; draws are simply not shown, and frame sources are not called while disabled.
- A frame holds at most `limits.max_vertices` vertices from all mods together (262 144 by default; 4 per line or
  character, 3 per triangle). Beyond it, further draws are skipped for that frame and counted.
- Anchors and characters: up to 256 different anchors per frame.
- Cost: you pay for what you draw, on the game thread while your frame source runs (the debug readout shows it per
  mod). A single call costs a few tens of nanoseconds on top of its vertices, so for thousands of lines prefer
  `Polyline` or `Lines(span)` (about three times cheaper per line than separate `Line` calls), and put draws that
  share a style and an anchor next to each other: they merge into one draw.
