# M1 spike (throwaway, never shipped)

Proved the injection point live on 2026-12-03: a RenderDelegationHelper flag-0x4000 delegation queues a render-command
0x2c callback that draws with the game's depth buffer. Results: ff33 `research/ffx/2026-12-03-draw3d-injection.md`
sections 6 and 7. Not part of the solution and not built by CI; kept as a reference for the backend. Build by hand:
`dotnet build -c Release spike/Xertrov.Draw3D.Spike.csproj` (deploys to `artifacts/spike/deploy/`).
