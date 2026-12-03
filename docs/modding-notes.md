# Notes for mod authors: drawing inside FFX's renderer

What draw3d learned about putting your own D3D11 draws inside FINAL FANTASY X HD Remaster (Steam build 25501027)
under Fahrenheit alpha12. Each point says how it was found. The game facts (addresses, structures, live results)
are in ff33's `research/ffx/2026-12-03-draw3d-injection.md`, `2026-12-03-draw3d-late-draw.md` and
`2026-12-03-d3d11-frame-depth-matrices.md`. Each fact there has an address and a confidence.

If you only want to draw in the world, use draw3d's API (`docs/api.md`): it does all of this for you.

## 1. Two threads, one ring

- The game records its frame on the **main thread**: `PhyreScene_render` writes 0x48-byte commands into a ring. The
  **render thread** plays them back later, in order (`processRenderCommands` 0x00615550). Every D3D11 context call
  must happen on the render thread. Calling the immediate context from the main thread races the game.
- To run code on the render thread at a given point in the frame, record a callback command (`queueCallback`
  0x005b5880, command 0x2c) from the main thread at that point. draw3d records these:
  - one from a render delegation (flag 0x4000, inside the world pass);
  - one from a chaining hook on `PhyreScene_isGlowAfterVFX` 0x0065efa0 (after the refractive water);
  - one from a chaining hook on `renderBright` 0x00695440 (after post-processing).
- The callback's token is the only data that crosses over. draw3d sends a packet *serial*, not a pointer. A callback
  that arrives after its packet was reclaimed then finds nothing, instead of drawing into a reused packet.
- Delegation callbacks run while the game holds its delegation mutex. Never take that mutex from the render thread:
  `queueCallback` hands off to it, so the two threads deadlock. Re-register only from the main thread.

## 2. Leave the context as you found it

- The game's renderer caches what it has bound (`PRendererD3D11`). Anything you change and do not restore corrupts
  its later passes, usually far away from your code. draw3d saves and restores the whole input assembler, every
  shader stage it touches (and nulls GS/HS/DS for its own draws), constant buffer, SRV and sampler slots, the
  rasteriser state with every viewport and scissor, blend state with factor and sample mask, and depth-stencil
  state with stencil ref (`Render/StateGuard.cs`). A pass that binds targets saves and restores them too.
- Read the viewport inside the callback (`RSGetViewports`): it is the scene target's size, which differs from the
  window under Widerscreen and during a resize.

## 3. Depth and the passes after yours

- In the 0x4000 world callback the bound depth is the scene depth (D24S8, 1 sample unless MSAA is on). Depth tests
  against it are exact: draw3d's M1 lines hid behind Tidus's legs.
- **The game draws more world after that callback.** `postTransparent` draws refractive water (the sea at Luca's
  bridge) into the scene colour, tested against the scene depth. Anything you drew there without writing depth gets
  painted over. draw3d draws depth-writing items in the world callback, then queues a second callback after the
  water (§1) for everything else. Found live: the room 77 test columns stopped at the wall top.
- After `renderBright` the scene colour holds the finished, anti-aliased picture, still before the UI and the screen
  fade. That is draw3d's `AfterPost` point for crisp text. The views come from the render target itself: rt+0x10 is
  the RTV and rt+0x14 the DSV, where rt = [pm+0x8c] / [pm+0x90]. draw3d first read them one pointer too deep and
  found nothing for 1 938 frames.

## 4. MSAA

- With MSAA on, the scene targets are multisampled and resolved by `endScene`. Drawing into the colour after the
  resolve (the AfterPost point) misses the picture. draw3d checks the target's sample count (byte rt+5) and draws
  those items with the world instead.
- **Turning MSAA on for a test:** `MSAA=2` in GameSetting.ini alone does nothing. `Settings_Parse` 0x00401e00 resets
  keys 11..18 (MSAA among them) to the `Quality` preset unless `Quality=VQ_CUSTOM`. `g_Settings` 0x022fb504 is a
  pointer: the MSAA word is `[0x022fb504]+0x38`.
- D3D11 copies a depth-stencil resource only whole (no sub-rectangle copy). To read a depth pixel, copy the whole
  resource to a staging texture, or sample it in a shader. draw3d's debug readout copies it about four times a
  second and maps the copy a few frames later with `DO_NOT_WAIT`. It skips the copy when the depth is multisampled.

## 5. The x86 JIT and Fahrenheit alpha12's Stage 0

- Stage 0 debugs the game and continues every first-chance exception below 0xC0000000. On x86, the .NET JIT handles
  an optimisation it cannot finish by raising and catching its own exception, then recompiling with MinOpts.
  Under Stage 0 its handler never runs and the game dies with a stack overflow. Fixed upstream after alpha12.
- What triggers it (measured offline): a method with several inlined CsWin32 COM wrapper calls. Raw vtable calls
  (`delegate* unmanaged[Stdcall]`) and small methods avoid it.
- Check every build offline. `scripts/jitcheck.sh <dll>` compiles every method the way the game would and fails on
  any MinOpts fallback. draw3d runs it after every change to `Interop/`, `Render/` or `Game/`.

## 6. Interop constants: check them against the header

- A hand-written enum value cannot be caught by the compiler. draw3d had `D3D11_QUERY_TIMESTAMP_DISJOINT = 1`,
  which is `OCCLUSION`. Every `GetData` then failed with E_INVALIDARG, because the data size was wrong for the
  query kind. A failure counter in the readout found it: the first guess, "the GPU is too far behind", was wrong.
  `InteropTests` pins every vtable slot against the SDK order, and `DebugReadoutTests` pins the query kinds; every
  constant in `Interop/D3D11Types.Pure.cs` was checked against mingw-w64's `d3d11.h`.
- Pin struct sizes the API checks. `D3D11_QUERY_DATA_TIMESTAMP_DISJOINT` must be 16 bytes; it has an explicit layout.

## 7. GPU timing without stalls

- Timestamp queries need a disjoint query around them. Read them with `D3D11_ASYNC_GETDATA_DONOTFLUSH` a few frames
  later, never in a wait loop. Under DXVK the GPU runs a few frames behind; draw3d keeps 8 slots and counts every
  slot it drops, finds disjoint, or fails to read. Live, in a Besaid battle with 139 items: world 6, late 17,
  AfterPost 11, Overlay 13 µs.

## 8. What a camera means when nothing is rendered

- The sphere grid, full-screen menus, movies and loads run no 3D frame, so draw3d's callbacks stop. A cached camera
  then describes a picture that is not on screen. ImGui text placed from it stays over the menu with stale numbers:
  a teammate's live run caught draw3d's sample doing exactly that. `IDraw3D.Camera` now turns invalid after half a
  second without a 3D frame. Do the same with any cache you keep.

## 9. An ImGui window can take the game's keyboard

- Fahrenheit alpha12 skips the game's whole input update (`Phyre_PFramework_PInput_Update`) while ImGui wants the
  mouse or the keyboard (`runtime/imgui.cs`, `h_pinput`). Any ImGui window under the pointer, or holding focus,
  therefore freezes every key and pad button in the game, not only the ones aimed at the window.
- draw3d's own debug readout did this. It is a plain text window, auto-sized from (12, 120), and on a 1920x1080
  screen it covered the pointer in the middle. With it on, the PC Esc pause menu never opened, in the field or in
  battle. With draw3d unloaded, or the readout off, the same input opened it on the first press (live, instance 27,
  2026-12-04). The readout now passes `ImGuiWindowFlags.NoInputs`, and a test checks that every `ImGui.Begin` in
  draw3d and its sample does too.
- For your own mod: a window that only shows information should pass `NoInputs`, or draw straight to
  `ImGui.GetForegroundDrawList()` the way the sample's readout line does. Keep focusable windows for settings the
  player opens on purpose.

## 10. Things the test harness cannot do (yet)

- Key events sent through XTEST (`xdotool`) do not reach the game on the harness's kwin/Xwayland display: the first
  key moves X focus to another window. The control's in-game `key` command works.
- Without Widerscreen, the windowed client's size hints pin min = max, so the window cannot be resized from outside.
- The stock game turns DXGI's Alt+Enter off (`DXGI_MWA_NO_ALT_ENTER`, set in `PRendererD3D11_createDeviceAndSwapChain`
  0x00595800), so Alt+Enter does nothing without Widerscreen. Widerscreen's shortcut needs the game window in the
  foreground, which XTEST cannot give it here (above).
- Movies need a story-flag write to reach without playing.
- Save slot 0 is the game's autosave. Room jumps (`goto_room`) and normal room changes rewrite it, so a test that
  loads slot 0 starts wherever the last run ended. draw3d's run scripts load a control checkpoint instead
  (`checkpoint.load`), which copies a fixed save into a free slot of 200 or above.

`docs/proof.md` lists what is proven live and what is still open.
