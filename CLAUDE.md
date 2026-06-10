# Fable MC Landscape

Unity 6.4 (6000.4.10f1) / URP project: infinite chunk-streamed marching cubes
terrain with octree LODs, Burst-jobbed generation, first-person exploration.

**Read `Assets/FableTerrain/README.md` first** — it is the full architecture,
invariants, tuning, roadmap, and gotchas document, kept up to date. Everything
lives under `Assets/FableTerrain/` (Runtime / Editor / Tests / Shaders).

## Working conventions for this project

- The user keeps the Unity editor open: do NOT run Unity batch-mode CLI (the
  project lock makes it fail). Instead, write code, then ask the user to let it
  compile, run EditMode tests (Window > General > Test Runner), enter play mode,
  and report back — they readily provide screenshots and stats.
- Iterate in visually verifiable checkpoints: each layer has an editor preview
  or menu item under **Tools > Fable Terrain**; prefer extending those over
  asking the user to wire scenes manually.
- Hot-path code (density sampling, meshing) must stay Burst-compatible plain
  data — no managed objects. The GPU compute backend
  (`Shaders/TerrainNodeBuild.compute` + `GpuNodeMeshScheduler`) mirrors the
  same data layouts.
- The managed mesher is the readable reference; the Burst job mirrors it (exact
  parity test) and the compute kernels mirror the Burst jobs (tolerance-based
  parity tests + Tools > Fable Terrain > GPU Parity Check). Change every
  representation of an algorithm together.
- If you change the density model, update `TerrainDensityData.DensityRange`
  (analytic culling must stay conservative) and rename serialized fields if old
  scene values would conflict with new defaults.
- New Input System only; no `UnityEngine.Input`.
- Don't create `.meta` files; Unity generates them.
