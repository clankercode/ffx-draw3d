# xertrov.draw3d

A standalone Fahrenheit mod for FINAL FANTASY X HD Remaster (Steam build 25501027, Fahrenheit 1.1.0) that lets
other mods draw 3D things in the game world: lines, wire and solid shapes, markers, labels, text, billboards and
textured meshes, depth-tested against the game's own geometry. The design is
`docs/superpowers/specs/2026-12-03-draw3d-design.md`; the plan is `docs/superpowers/plans/2026-12-03-draw3d.md`.

`README.md` is for players and mod authors at a glance. The API reference is `docs/api.md` (built from the sample).
Lessons for other mod authors (render thread, state, the JIT trap) go in `docs/modding-notes.md`.

## Where things live

- `src/Xertrov.Draw3D/`: `Api/` (public, additive only), `Maths/`, `Geometry/`, `Text/`, `Frame/` (pure, tested on
  Linux), `Imaging/`, `Interop/` (draw3d's own raw D3D11/WIC COM calls), `Game/` (addresses, delegations, camera and
  anchor reads), `Render/` (render-thread backend), `Shaders/` (HLSL + generated DXBC), `Draw3DModule*.cs`.
- `tests/Xertrov.Draw3D.Tests/`: xunit over every `*.Pure.cs` plus source-scan rules. `tests/jitcheck/`: the x86 JIT
  harness for `scripts/jitcheck.sh`. `tests/upstream/`: builds the source against Fahrenheit upstream main (.NET 11).
- `samples/Xertrov.Draw3D.Sample/`: a consumer mod; every `docs/api.md` snippet is a region of it.
- `spike/`: the throwaway M1 spike (not built by CI). `tools/fxcw/`: the D3DCompile wrapper for wine.
- Game facts (addresses, formats, live results) live in ff33 (`/data/projects/ff33`, which links here as
  `mod/draw3d`): `research/ffx/2026-12-03-draw3d-injection.md` and its companions, each fact with an address and a
  confidence. ff33's `AGENTS.md` has the toolchain, `tmc` instance and achievement-block rules; they apply here.

## Rules

- The mod ID `xertrov.draw3d` and the module type `Xertrov.Draw3D.Draw3DModule` are permanent (settings ids, the
  lang folder and consumers' `FhModuleHandle<Draw3DModule>` depend on them).
- The public API (`src/Xertrov.Draw3D/Api/`) is additive only within a major version: new types, members, enum
  values and overloads. Records have no positional constructor; styles are `readonly record struct`; never add an
  optional parameter to an existing method (add an overload). `tests/.../api-1.N.txt` pins every released minor. `api-1.0.txt` has been frozen since the 0.1.0 release (2026-12-04): never rewrite it; a new minor writes its own `api-1.N.txt` with `D3_API_SNAPSHOT=write`.
- No graphics or imaging type from fh.dll (`Windows.Win32.Graphics.*`, `Hexa.NET.DirectXTex`, `TerraFX`): upstream
  Fahrenheit replaces them. Every D3D11/DXGI/WIC call goes through `Interop/`. A test enforces it.
- Render-thread and delegation code: small methods, `AggressiveOptimization`, pre-compiled in `init`, no allocation
  on the hot path. Run `scripts/jitcheck.sh <built dll>` before every release and after any change to `Interop/`,
  `Render/` or `Game/`: a method the x86 JIT cannot optimise crashed the game under Fahrenheit alpha12 (fixed in 1.0.0) and is slow under any version.
- The delegation callbacks run inside the game's render recording, under its delegation mutex: no consumer code,
  no logging, no allocation there.
- The sample is a consumer like any other: public API only, compile-only reference, no copy of draw3d in its
  publish folder, every draw3d-typed call in methods that run only after the module handle resolved.
- Ship code only: no game files, extracted data or game text. Fonts and other assets must be ours or licensed for
  redistribution, with the licence in `THIRD-PARTY-NOTICES.md`.
- Live tests run on scratch `tmc` instances only (never instance 21), with `--holder ffx-draw3d --note ...`; test
  spots are reached by save, `goto_room` or `battle.start`; screenshots with `import -silent`. Stop the instance when
  done.
- The upstream is `origin`, github.com/clankercode/ffx-draw3d. Push `main` after each feature merges into it. Commits
  by Max Kaye <m@xk.io>, no AI attribution or co-author lines. Any GitHub issue, PR or comment starts "Posted by an AI
  agent on behalf of Max (XertroV)."
- The promo site (`site/`) is not hosted yet: `.github/workflows/pages.yml` runs only by hand until GitHub Pages and
  its domain are set up (Max's call).

## Build and test

```sh
dotnet build Xertrov.Draw3D.slnx -c Release -warnaserror      # mod -> artifacts/deploy/rel/mods/xertrov.draw3d/
dotnet test tests/Xertrov.Draw3D.Tests -c Release
scripts/jitcheck.sh artifacts/deploy/rel/mods/xertrov.draw3d/xertrov.draw3d.dll
(cd tests/upstream && dotnet build -p:FhCore=<fahrenheit main>/src/core/Fahrenheit.csproj)   # .NET 11 SDK
```

On this machine use `~/tools/dotnet-sdk-10/dotnet` (and `-11` for the upstream check), under
`nice -n 15 systemd-run --user --scope -q -p CPUQuota=200% -p MemoryMax=4G ... -m:2`.
