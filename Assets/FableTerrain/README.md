# Fable Terrain

Infinite chunk-streamed voxel terrain for Unity 6.4 / URP. Each chunk is an octree
of marching cubes meshes: every octree level halves node size at constant voxel
resolution, so detail doubles as the viewer approaches. Density comes from fractal
3D Perlin noise. CPU generation is fully Burst-jobbed. **Status: all of the below
is implemented, tested (31 EditMode tests), and verified in play mode.**

## Current capabilities

- Infinite horizontal streaming, configurable vertical chunk band
- Octree LOD that re-resolves as the viewer moves, with crack-free LOD seams
- Caves, overhangs, floating islands via a vertical-bias density model
- First-person walking (colliders on finest-LOD nodes only) + fly camera
- Triplanar grass/rock material (procedurally generated, tileable textures)
- ~0.6 ms per node mesh build (Burst), 8 ms/frame budgeted build queue
- **GPU compute backend** (`meshBackend = GpuCompute`): noise + seam blend +
  marching cubes in a compute shader, async readback to normal Meshes, up to
  `maxGpuBuildsInFlight` nodes pipelined. Awaiting first in-editor verification.

## Architecture: five layers, each independently testable

```
TerrainDensityData (Burst struct)        <- the world definition
        | TerrainDensitySampleJob (IJobParallelFor, padded grid)
        v
NativeArray<float> density               <- (voxelsPerNode+3)^3 samples
        | SeamBlendJob (only on faces bordering coarser LODs)
        | MarchingCubesJob (IJob)
        v
NativeLists verts/normals/indices        <- NodeMeshBuilder wraps all three jobs
        v
TerrainChunk (octree leaf diffing)  <->  LodOctree (pure LOD selection)
        v
TerrainChunkManager (chunk grid, build queue, budget)
```

| Layer | Code | Tested by |
|---|---|---|
| Density | `Runtime/Core`, `Runtime/Noise` | `FractalNoiseTests`, preview |
| Meshing | `Runtime/Meshing` | `MarchingCubesTests`, `BurstMesherTests`, `SeamBlendTests` |
| GPU meshing | `Shaders/TerrainNodeBuild.compute`, `Runtime/Streaming/GpuNodeMeshScheduler` | `GpuMeshBuilderTests`, GPU Parity Check menu |
| Octree LOD | `Runtime/Octree` | `LodOctreeTests` |
| Streaming | `Runtime/Streaming` | `ChunkGridTests` + play mode |
| Player/preview | `Runtime/Player`, `Runtime/Preview` | play mode |

Editor tooling lives in `Editor/` (menu: **Tools > Fable Terrain**), the triplanar
shader in `Shaders/`, generated assets in `Textures/` + `Materials/`.

## Invariants and design decisions (do not break casually)

1. **Density convention**: `density > 0` = solid, surface at iso 0. Normals are
   `-gradient` via central differences, which is why grids are padded by one
   sample per side: `(voxelsPerNode + 3)^3`, sample (x,y,z) at
   `origin + (xyz - 1) * voxelSize`.
2. **Triangle winding is auto-oriented to the field gradient** in both meshers,
   so the MC table convention/handedness can never produce inside-out meshes.
3. **The managed mesher (`MarchingCubesMesher`) is the readable reference**; the
   Burst `MarchingCubesJob` must stay algorithmically identical
   (`BurstMesherTests.BurstJob_MatchesManagedMesher` enforces vertex-for-vertex parity).
4. **LOD selection is a pure function of viewer position** (`LodOctree`). This is
   load-bearing: seam masks work because any chunk can recompute any neighbor's
   leaf depth via `LeafDepthAt` and provably agree, with zero shared state.
5. **Build identity is (OctreeNode, seamMask)**. Chunks diff desired pairs against
   built pairs; a neighbor's LOD change rebuilds the bordering node with a new mask.
6. **Removals are deferred**: obsolete leaf meshes are destroyed only when a chunk
   has no in-flight builds — LOD transitions briefly overlap, never leave holes.
7. **Analytic empty-node culling**: `TerrainDensityData.DensityRange` bounds
   density from a node's Y-slab (bias monotone in y, noises bounded by amplitude).
   Most nodes (sky/deep rock) are culled before any sampling. If you change the
   density model, you MUST update `DensityRange` to stay conservative.
8. **`voxelsPerNode` must be even** (seam blending relies on odd/even sample
   alignment with the coarse lattice). Manager `OnValidate` enforces this.
9. **Everything in the hot path is plain data** (structs, NativeArrays, no
   UnityEngine objects), deliberately, so the GPU port only replaces the inside
   of `NodeMeshBuilder.Build`.

## Density model

```
density(p) = bias(y - heightNoise2D(x,z)) + shapeNoise3D(p)
bias(y):  +verticalBias below floorHeight (solid)  ->  -verticalBias above ceilingHeight (air), linear between
```

Tuning: `verticalBias` low (≈1) = heavy overhangs/floating islands, high (2–3) =
heightmap-like. `shapeNoise.frequency` sets cave/feature size. `heightNoise` moves
the whole band per column (mountains/valleys); amplitude 0 disables.
**Gotcha**: the vertical chunk band (`minChunkY..maxChunkY`, in chunk units of
`chunkSize`) must contain `ceilingHeight + heightNoise.amplitude`, or peaks get
silently clipped at the band top.

## GPU compute backend

`settings.meshBackend = GpuCompute` moves the whole per-node build to
`Shaders/TerrainNodeBuild.compute` (kernels `CSFillDensity` / `CSSeamBlend` /
`CSMarch`), dispatched by `GpuNodeMeshScheduler`: up to `maxGpuBuildsInFlight`
builds run concurrently, each completing over ~2+ frames via two-stage
`AsyncGPUReadback` (counter first, then exactly the vertices written). Results
land in normal Meshes, so colliders and all chunk/LOD plumbing are unchanged;
the manager re-checks `StillWanted` at completion time, so the (node, seamMask)
contract survives the latency. The CPU Burst path is untouched and remains the
reference; switch backends live via the inspector + "Rebuild All Chunks".

Invariants/gotchas:

- The HLSL noise (`Shaders/FableNoise.hlsl`) is a token-for-token port of
  `Unity.Mathematics` cnoise; `mod289` must stay floor-mod (HLSL `fmod`
  truncates and breaks for the negative coords our ±10000 seed offsets create).
  Per-seed offsets are precomputed in `GpuDensityParams` (no Random on GPU).
- Each compute kernel mirrors its Burst job exactly; change them together.
  Parity is tolerance-based (fast-math vs GPU FMA): density agrees to ~1e-3,
  and near-iso samples can flip local topology, so mesh parity asserts a
  matched-triangle fraction (`MeshTriangleComparer`), not equality.
- The analytic `DensityRange` cull still runs on the CPU before any dispatch.
- Vertex capacity = `min(5·N³, maxGpuTrianglesPerNode)` per slot. Overflow is
  detected on the GPU (`_Counter[1]`) and that node is rebuilt on the CPU —
  geometry is never silently dropped.
- The GPU writes non-indexed, winding-corrected vertices; the index buffer is
  a shared sequential ramp. `mesh.bounds` is set analytically (node cube).
- Readback errors / unsupported platforms fall back to the CPU path (warned
  once). Every dispatched build resolves to exactly one of
  `OnBuildCompleted`/`OnBuildSkipped`, or chunk removals would stall.

## Seam stitching (LOD cracks)

On a fine-node face bordering a 1-level-coarser neighbor, `SeamBlendJob` rewrites
odd-index face samples as averages of their even-index neighbors (which coincide
exactly with the coarse samples). Both sides then triangulate the same contour.
Toggle: `settings.stitchLodSeams` + context menu "Rebuild All Chunks" to A/B.
Known residuals (sub-voxel, rarely visible): >1-level LOD jumps (no 2:1 balancing
yet) and shared edges where 3+ LOD regions meet.

## Editor workflow

- **Tools > Fable Terrain > Create Terrain World** — manager + fly camera
- **... > Create Terrain Material (grass + rock)** — generates textures/material, auto-assigns
- **... > Create First Person Player** — walker, colliders on, spawns at sampled ground height
- **... > Create Density Mesh Preview** — single-node mesh of sphere/noise/terrain fields
- **... > Create Octree LOD Preview** — gizmo-only LOD subdivision check
- **... > GPU Parity Check** — builds ~10 real nodes with both backends, logs a
  per-node comparison table (no play mode needed)
- Tests: Window > General > Test Runner > EditMode (37 tests)
- Manager inspector has live stats: activeChunks / builtNodes / queueLength /
  lastBuildMs / gpuBuildsInFlight / lastGpuNodeMs (GPU value is wall latency
  dispatch→readback, includes pipeline delay — judge throughput, not node cost)
- Defaults: 256 m chunks, depth 4, 16³ voxels/node → 1 m finest voxels, 600 m view radius

## Performance history & expectations

- Managed C# node build: ~62 ms (dominated by managed `noise.cnoise`)
- Burst + analytic culling: **~0.6 ms per surface node**; initial world fill a few seconds
- Build queue: nearest-first, 8 ms/frame budget, always ≥1 node/frame
- First play after a script change includes Burst async compilation (briefly slow)
- CPU vs GPU backend, measured 2026-06 while walking (small bursts, default
  settings, 8 GPU slots): CPU ~800–1100 nodes/s but 12–14 ms frames (the 8 ms
  budget steals main-thread time); GPU ~350–680 nodes/s at **4–5 ms frames**
  (main thread nearly free). The GPU path is readback-latency-bound
  (~3 frames/node, throughput ≈ slots ÷ latency), not compute-bound — raise
  `maxGpuBuildsInFlight` (~1.5 MB VRAM each) to scale completions per frame.

## Future work (roughly prioritized)

1. ~~**GPU compute port**~~ — DONE (see "GPU compute backend" above): readback
   variant. Possible follow-ups: fully GPU-resident rendering for distant LODs
   (`Graphics.DrawProceduralIndirect`, the kernels are reusable as-is), and
   `CSMarch` occupancy tuning (drop the 12-entry edge caches if profiling says so).
2. **Async CPU builds across frames** — the GPU path is already async; the Burst
   path still `Complete()`s same-frame. Schedule N node-builds, complete next
   frame; needs per-request buffer sets instead of the single reused scratch set.
3. **Vertex welding** — meshes are currently non-indexed (3 verts/tri, ~6x
   inflation). Weld via edge-keyed vertex cache (classic MC edge reuse: each cell
   reuses edges from -x/-y/-z neighbors). Big memory + GPU win.
4. **2:1 octree balancing** — post-pass on `CollectLeaves` forcing face neighbors
   within 1 level; removes the residual seam cases.
5. **Collider cost** — `MeshCollider` bake happens on assign (main thread); use
   `Physics.BakeMesh` in a job if it ever shows in the profiler.
6. **Pooling** — node GameObjects and Meshes are created/destroyed per build;
   pool them if GC/instantiation shows up.
7. **LOD hysteresis** — split/merge thresholds differ slightly to stop flicker
   when the viewer sits exactly at a split distance.
8. **Terrain editing (dig/build)** — store player edits as a sparse density delta
   field (hashmap of modified regions) added in `TerrainDensityData.Sample`;
   chunks intersecting an edit re-enqueue. The (node, mask) rebuild plumbing
   already supports targeted rebuilds.
9. **Biomes / richer density** — domain warp, ravines, blend multiple
   `TerrainDensitySettings` by region; update `DensityRange` conservatively.
10. **Shading** — triplanar normal maps, slope/altitude color variation, detail
    textures, possibly splat from density features (e.g. cave darkening by AO).

## Gotchas for future sessions

- The Unity editor is usually open on the user's machine — batch-mode CLI (tests,
  builds) will fail on the project lock. Ask the user to run tests / enter play
  mode and report back (they're happy to screenshot).
- asmdefs: Runtime references Mathematics/Collections/Burst/InputSystem; Editor
  references Runtime + Mathematics; Tests reference Runtime + Mathematics +
  Collections (+ `Unity.Jobs` is a core module but test files need `using Unity.Jobs;`).
- Renaming serialized fields intentionally drops old scene values (used when the
  density model changed); keeping a name means old serialized values override new
  class defaults in existing scenes.
- Project uses the new Input System ONLY (`activeInputHandler: 1`) — no legacy
  `UnityEngine.Input`.
- MC meshes have no UVs; all texturing must be triplanar/world-space.
