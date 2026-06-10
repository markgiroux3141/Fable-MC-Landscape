using System;
using UnityEngine;

namespace FableTerrain
{
    public enum ColliderMode
    {
        None,
        FinestLodOnly,
    }

    public enum MeshBuildBackend
    {
        /// <summary>Synchronous Burst jobs on the CPU (the reference path).</summary>
        CpuBurst,
        /// <summary>Compute shader + async GPU readback, many node builds in flight.</summary>
        GpuCompute,
    }

    /// <summary>
    /// All knobs for the streamed terrain world.
    /// Effective finest voxel size = chunkSize / 2^maxDepth / voxelsPerNode.
    /// Defaults: 256 / 16 / 16 = 1m voxels at the finest LOD.
    /// </summary>
    [Serializable]
    public class TerrainWorldSettings
    {
        [Header("Octree")]
        [Tooltip("World size of one root chunk cube.")]
        public float chunkSize = 256f;
        [Range(0, 8)] public int maxDepth = 4;
        [Range(8, 64)]
        [Tooltip("Voxels per axis in every node, regardless of LOD.")]
        public int voxelsPerNode = 16;
        [Range(0.5f, 4f)]
        [Tooltip("A node splits when the viewer is closer than splitFactor * nodeSize.")]
        public float splitFactor = 1.2f;

        [Header("Streaming")]
        [Tooltip("Horizontal radius (world units) within which root chunks exist.")]
        public float viewDistance = 600f;
        [Tooltip("Chunks despawn beyond viewDistance * despawnMargin to avoid thrashing at the boundary.")]
        public float despawnMargin = 1.25f;
        [Tooltip("Vertical chunk band, inclusive. y=-1..0 covers world Y in [-chunkSize, +chunkSize].")]
        public int minChunkY = -1;
        public int maxChunkY = 0;
        [Tooltip("Viewer must move this far before LOD/chunk sets are recomputed.")]
        public float lodMoveThreshold = 4f;

        [Header("Generation")]
        [Tooltip("Where node meshes are generated. GpuCompute falls back to CpuBurst when unsupported.")]
        public MeshBuildBackend meshBackend = MeshBuildBackend.CpuBurst;
        [Tooltip("Compute shader implementing the GPU mesher (TerrainNodeBuild.compute). Auto-assigned by Create Terrain World.")]
        public ComputeShader nodeBuildShader;
        [Range(1, 32)]
        [Tooltip("GPU node builds dispatched concurrently; each holds one pooled buffer set.")]
        public int maxGpuBuildsInFlight = 8;
        [Tooltip("Vertex buffer capacity per GPU build. Overflowing nodes are rebuilt on the CPU (correct, just slower).")]
        public int maxGpuTrianglesPerNode = 65536;
        [Tooltip("Main-thread milliseconds per frame spent building node meshes.")]
        public float buildBudgetMs = 8f;
        [Tooltip("Close cracks between LOD levels by blending boundary-face densities toward the coarser neighbor's grid.")]
        public bool stitchLodSeams = true;
        public ColliderMode colliders = ColliderMode.None;
        public float isoLevel = 0f;

        [Header("Density")]
        public TerrainDensitySettings density = new TerrainDensitySettings();
    }
}
