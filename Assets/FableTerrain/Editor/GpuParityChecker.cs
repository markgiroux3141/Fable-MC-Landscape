using System.Text;
using UnityEditor;
using UnityEngine;

namespace FableTerrain.EditorTools
{
    /// <summary>
    /// Tools > Fable Terrain > GPU Parity Check — builds a handful of real
    /// terrain nodes with both backends (CPU Burst reference, GPU compute via a
    /// blocking readback) and logs a per-node comparison table. Uses the scene
    /// manager's settings when present so it checks the world you actually see.
    /// No play mode required.
    /// </summary>
    public static class GpuParityChecker
    {
        const string ShaderPath = "Assets/FableTerrain/Shaders/TerrainNodeBuild.compute";
        const int MaxNodes = 10;

        [MenuItem("Tools/Fable Terrain/GPU Parity Check")]
        public static void Run()
        {
            if (!GpuNodeMeshScheduler.IsSupported)
            {
                Debug.LogError("GPU parity check: compute shaders / async readback unsupported on this device.");
                return;
            }

            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            if (shader == null)
            {
                Debug.LogError($"GPU parity check: missing compute shader at {ShaderPath}");
                return;
            }

            var manager = Object.FindFirstObjectByType<TerrainChunkManager>();
            var settings = manager != null ? manager.settings : new TerrainWorldSettings();
            var field = TerrainDensityData.From(settings.density);
            var gpuField = GpuDensityParams.From(field);

            var cpuBuilder = new NodeMeshBuilder();
            var scheduler = new GpuNodeMeshScheduler(shader, 1, settings.maxGpuTrianglesPerNode, settings.voxelsPerNode);

            var report = new StringBuilder();
            report.AppendLine("GPU parity check (CPU Burst vs compute shader):");
            report.AppendLine("node center | depth | mask | cpuTris | gpuTris | matched | maxErr | cpuMs | gpuMs(wall, incl. readback stall)");

            int checkedNodes = 0;
            int failures = 0;
            try
            {
                foreach (var node in EnumerateSurfaceNodes(settings, field))
                {
                    // Exercise the seam kernel on every third node; parity only
                    // needs both backends to apply the same mask, not a real
                    // coarser neighbor.
                    int seamMask = checkedNodes % 3 == 2 ? (1 << 1) | (1 << 3) | (1 << 4) : 0;

                    Mesh cpuMesh = null, gpuMesh = null;
                    try
                    {
                        cpuMesh = cpuBuilder.Build(field, node, settings.voxelsPerNode, settings.isoLevel, seamMask);

                        float gpuStart = Time.realtimeSinceStartup;
                        gpuMesh = scheduler.BuildImmediate(gpuField, field, node, settings.isoLevel, seamMask, out bool overflowed);
                        float gpuMs = (Time.realtimeSinceStartup - gpuStart) * 1000f;

                        float voxelSize = node.Size / settings.voxelsPerNode;
                        // 10% of a voxel: matches the tolerance reasoning in
                        // GpuMeshBuilderTests — noise drift on shallow-gradient
                        // edges shifts vertices a few percent of a voxel.
                        var result = MeshTriangleComparer.Compare(cpuMesh, gpuMesh, 0.1f * voxelSize);
                        // Near-iso corner flips re-triangulate a few percent of
                        // surface cells, so per-triangle matching tops out
                        // around 93-97%; counts and surface area are the strict
                        // invariants (see GpuMeshBuilderTests).
                        bool pass = !overflowed
                            && result.MatchedFraction >= 0.90f
                            && result.SurfaceAreaRelativeError < 0.005f
                            && Mathf.Abs(result.TrianglesA - result.TrianglesB) <= Mathf.Max(1, result.TrianglesA / 100);
                        if (!pass)
                            failures++;

                        report.AppendLine(
                            $"{node.Center} | d{node.Depth} | {seamMask:X2} | {result.TrianglesA} | {result.TrianglesB} | " +
                            $"{result.MatchedFraction:P2} | {result.MaxMatchedCentroidError:G3} | " +
                            $"{cpuBuilder.LastBuildMs:F2} | {gpuMs:F2}" +
                            (overflowed ? " | OVERFLOW" : "") + (pass ? "" : "  <-- MISMATCH"));
                    }
                    finally
                    {
                        if (cpuMesh != null) Object.DestroyImmediate(cpuMesh);
                        if (gpuMesh != null) Object.DestroyImmediate(gpuMesh);
                    }

                    if (++checkedNodes >= MaxNodes)
                        break;
                }
            }
            finally
            {
                cpuBuilder.Dispose();
                scheduler.Dispose();
            }

            if (checkedNodes == 0)
                Debug.LogWarning("GPU parity check: found no surface nodes to compare (unexpected density settings?).");
            else if (failures == 0)
                Debug.Log($"GPU parity check PASSED on {checkedNodes} nodes.\n{report}");
            else
                Debug.LogError($"GPU parity check: {failures}/{checkedNodes} nodes mismatched.\n{report}");
        }

        /// <summary>
        /// Yields non-culled (surface-crossing) nodes near the origin across a
        /// few depths, scanning each column's vertical band for the first node
        /// the analytic cull cannot reject.
        /// </summary>
        static System.Collections.Generic.IEnumerable<OctreeNode> EnumerateSurfaceNodes(
            TerrainWorldSettings settings, TerrainDensityData field)
        {
            float heightAmp = Mathf.Abs(settings.density.heightNoise.amplitude);
            float minY = settings.density.floorHeight - heightAmp;
            float maxY = settings.density.ceilingHeight + heightAmp;

            foreach (int depth in new[] { 2, 3, settings.maxDepth })
            {
                float size = settings.chunkSize / (1 << depth);
                for (int i = 0; i < 4; i++)
                {
                    float x = (i + 0.5f) * size;
                    for (float y = minY; y <= maxY; y += size)
                    {
                        var node = new OctreeNode { Center = new Vector3(x, y, 0.5f * size), Size = size, Depth = depth };
                        if (!NodeMeshBuilder.IsProvablyEmpty(field, node, settings.voxelsPerNode, settings.isoLevel))
                        {
                            yield return node;
                            break; // one surface node per column is enough
                        }
                    }
                }
            }
        }
    }
}
