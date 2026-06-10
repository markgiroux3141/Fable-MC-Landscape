using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace FableTerrain.Tests
{
    /// <summary>
    /// CPU vs GPU parity for the compute shader port. Tolerances are inherent:
    /// Burst compiles with fast-math and the GPU contracts FMAs differently, so
    /// densities agree to ~1e-3 (the tolerance the CPU tests already use) and
    /// near-iso samples can flip local mesh topology — mesh comparisons assert
    /// a matched fraction, not exact equality. The exact-input marching cubes
    /// test is the discriminator: it must match (near-)perfectly because both
    /// sides consume bit-identical densities.
    /// </summary>
    public class GpuMeshBuilderTests
    {
        const string ShaderPath = "Assets/FableTerrain/Shaders/TerrainNodeBuild.compute";
        const int Resolution = 16;
        const int SamplesPerAxis = Resolution + 3;
        const int TotalSamples = SamplesPerAxis * SamplesPerAxis * SamplesPerAxis;

        static readonly float3 TestOrigin = new float3(100f, -20f, 350f);
        const float TestVoxelSize = 2f;

        static ComputeShader LoadShader()
        {
            Assume.That(SystemInfo.supportsComputeShaders, "Compute shaders unsupported on this device.");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            Assert.IsNotNull(shader, $"Missing compute shader at {ShaderPath}");
            return shader;
        }

        static float[] RunCpuDensity(in TerrainDensityData data)
        {
            var density = new NativeArray<float>(TotalSamples, Allocator.TempJob);
            new TerrainDensitySampleJob
            {
                Field = data,
                Origin = TestOrigin,
                VoxelSize = TestVoxelSize,
                SamplesPerAxis = SamplesPerAxis,
                Density = density,
            }.Schedule(TotalSamples, SamplesPerAxis).Complete();
            var result = density.ToArray();
            density.Dispose();
            return result;
        }

        static void SetNodeParams(ComputeShader shader, float3 origin, float voxelSize,
            int resolution, float iso, int seamMask, int maxVertices, float3 vertexOffset)
        {
            shader.SetVector("_Origin", new Vector4(origin.x, origin.y, origin.z, 0f));
            shader.SetFloat("_VoxelSize", voxelSize);
            shader.SetVector("_VertexOffset", new Vector4(vertexOffset.x, vertexOffset.y, vertexOffset.z, 0f));
            shader.SetFloat("_Iso", iso);
            shader.SetInt("_Resolution", resolution);
            shader.SetInt("_SamplesPerAxis", resolution + 3);
            shader.SetInt("_SeamMask", seamMask);
            shader.SetInt("_MaxVertices", maxVertices);
        }

        [Test]
        public void GpuDensity_MatchesCpuDensity()
        {
            var shader = LoadShader();
            var data = TerrainDensityData.From(new TerrainDensitySettings());
            float[] cpu = RunCpuDensity(data);

            var buffer = new ComputeBuffer(TotalSamples, sizeof(float));
            try
            {
                GpuDensityParams.From(data).Apply(shader);
                SetNodeParams(shader, TestOrigin, TestVoxelSize, Resolution, 0f, 0, 0, float3.zero);
                int kernel = shader.FindKernel("CSFillDensity");
                shader.SetBuffer(kernel, "_Density", buffer);
                shader.Dispatch(kernel, (TotalSamples + 63) / 64, 1, 1);

                var gpu = new float[TotalSamples];
                buffer.GetData(gpu);

                float maxError = 0f;
                for (int i = 0; i < TotalSamples; i++)
                    maxError = math.max(maxError, math.abs(cpu[i] - gpu[i]));
                Assert.Less(maxError, 1e-3f, "GPU density diverged from the CPU sample job.");
            }
            finally
            {
                buffer.Release();
            }
        }

        [Test]
        public void GpuSeamBlend_MatchesCpu()
        {
            var shader = LoadShader();
            var data = TerrainDensityData.From(new TerrainDensitySettings());
            float[] baseDensity = RunCpuDensity(data);
            const int seamMask = (1 << 0) | (1 << 3) | (1 << 4); // -X, +Y, -Z

            // CPU reference: SeamBlendJob in place on a copy.
            var cpuDensity = new NativeArray<float>(baseDensity, Allocator.TempJob);
            new SeamBlendJob
            {
                Density = cpuDensity,
                Resolution = Resolution,
                SeamMask = seamMask,
            }.Schedule().Complete();

            var buffer = new ComputeBuffer(TotalSamples, sizeof(float));
            try
            {
                buffer.SetData(baseDensity);
                SetNodeParams(shader, TestOrigin, TestVoxelSize, Resolution, 0f, seamMask, 0, float3.zero);
                int kernel = shader.FindKernel("CSSeamBlend");
                shader.SetBuffer(kernel, "_Density", buffer);
                int faceGroups = (Resolution + 1 + 7) / 8;
                shader.Dispatch(kernel, faceGroups, faceGroups, 6);

                var gpu = new float[TotalSamples];
                buffer.GetData(gpu);

                // Same averaging of bit-identical inputs: agreement should be
                // essentially exact.
                for (int i = 0; i < TotalSamples; i++)
                    Assert.AreEqual(cpuDensity[i], gpu[i], 1e-5f, $"Seam-blended sample {i} diverged.");
            }
            finally
            {
                buffer.Release();
                cpuDensity.Dispose();
            }
        }

        [Test]
        public void GpuMarch_MatchesCpu_OnExactInput()
        {
            var shader = LoadShader();

            // Sphere grid, same setup as BurstMesherTests: both meshers consume
            // bit-identical density, isolating the marching cubes port from
            // noise drift.
            const float radius = 10f;
            const float nodeSize = 32f;
            const int resolution = 32;
            var grid = new DensityGrid();
            grid.Sample(new SphereDensityField(float3.zero, radius), Vector3.one * (-nodeSize * 0.5f),
                nodeSize / resolution, resolution);

            Mesh cpuMesh = RunCpuMarch(grid);
            Mesh gpuMesh = RunGpuMarch(shader, grid);
            try
            {
                int cpuTris = cpuMesh.triangles.Length / 3;
                int gpuTris = gpuMesh.triangles.Length / 3;
                Assert.AreEqual(cpuTris, gpuTris, "Triangle counts must match on identical density input.");

                var result = MeshTriangleComparer.Compare(cpuMesh, gpuMesh, 1e-4f * nodeSize);
                Assert.GreaterOrEqual(result.MatchedFraction, 0.999f, $"Triangles diverged: {result}");
            }
            finally
            {
                Object.DestroyImmediate(cpuMesh);
                Object.DestroyImmediate(gpuMesh);
            }
        }

        /// <summary>
        /// Scans the density column at x=z=0 downward for the surface and
        /// centers a node on it, so the node is guaranteed to contain a
        /// crossing (the default settings put the surface around y≈40±40,
        /// nowhere near a node hardcoded at the origin).
        /// </summary>
        static OctreeNode FindSurfaceNode(in TerrainDensityData data, float size, int depth)
        {
            float top = data.CeilingHeight + math.abs(data.Height.amplitude) + 5f;
            float bottom = data.FloorHeight - math.abs(data.Height.amplitude) - 5f;
            for (float y = top; y >= bottom; y -= 1f)
            {
                if (data.Sample(new float3(0f, y, 0f)) > 0f)
                    return new OctreeNode { Center = new Vector3(0f, y, 0f), Size = size, Depth = depth };
            }
            Assert.Fail("No surface found in the density column at the origin.");
            return default;
        }

        [Test]
        public void GpuFullPipeline_MatchesCpu_Tolerant()
        {
            var shader = LoadShader();
            var settings = new TerrainDensitySettings();
            var data = TerrainDensityData.From(settings);
            var node = FindSurfaceNode(data, 64f, 2);
            const int seamMask = (1 << 1) | (1 << 2); // exercise the seam kernel too
            float voxelSize = node.Size / Resolution;

            var cpuBuilder = new NodeMeshBuilder();
            var gpuScheduler = new GpuNodeMeshScheduler(shader, 1, 65536, Resolution);
            Mesh cpuMesh = null, gpuMesh = null;
            try
            {
                cpuMesh = cpuBuilder.Build(data, node, Resolution, 0f, seamMask);
                gpuMesh = gpuScheduler.BuildImmediate(GpuDensityParams.From(data), data, node, 0f, seamMask, out bool overflowed);

                Assert.IsFalse(overflowed);
                Assert.IsNotNull(cpuMesh, "Surface node should mesh on the CPU.");
                Assert.IsNotNull(gpuMesh, "Surface node should mesh on the GPU.");

                int cpuTris = cpuMesh.triangles.Length / 3;
                int gpuTris = gpuMesh.triangles.Length / 3;
                Assert.LessOrEqual(math.abs(cpuTris - gpuTris), math.max(1, cpuTris / 100),
                    $"Triangle counts diverged: CPU {cpuTris} vs GPU {gpuTris}.");

                // Per-triangle matching can't reach ~100% here: corner samples
                // near iso 0 flip sign under the ~1e-3 CPU/GPU density drift,
                // re-triangulating those cells with differently-shaped triangles
                // (~2-6% of surface cells at these settings). The strict
                // invariants are the count and surface-area agreement above/below;
                // the matched fraction only guards against gross divergence.
                // The exact-input test (GpuMarch_MatchesCpu_OnExactInput) is the
                // strict check on the marching cubes port itself.
                var result = MeshTriangleComparer.Compare(cpuMesh, gpuMesh, 0.1f * voxelSize);
                Assert.GreaterOrEqual(result.MatchedFraction, 0.90f, $"Meshes diverged: {result}");
                Assert.Less(result.SurfaceAreaRelativeError, 0.005f, $"Surface area diverged: {result}");
            }
            finally
            {
                if (cpuMesh != null) Object.DestroyImmediate(cpuMesh);
                if (gpuMesh != null) Object.DestroyImmediate(gpuMesh);
                cpuBuilder.Dispose();
                gpuScheduler.Dispose();
            }
        }

        [Test]
        public void Gpu_EmptyNode_ProducesNullMesh()
        {
            var shader = LoadShader();
            var data = TerrainDensityData.From(new TerrainDensitySettings());
            var gpuScheduler = new GpuNodeMeshScheduler(shader, 1, 65536, Resolution);
            try
            {
                var skyNode = new OctreeNode { Center = new Vector3(0f, 5000f, 0f), Size = 64f, Depth = 2 };
                Assert.IsNull(gpuScheduler.BuildImmediate(GpuDensityParams.From(data), data, skyNode, 0f, 0, out _),
                    "Sky node should produce no mesh.");
            }
            finally
            {
                gpuScheduler.Dispose();
            }
        }

        [Test]
        public void Gpu_VertexBufferOverflow_IsFlagged()
        {
            var shader = LoadShader();
            var data = TerrainDensityData.From(new TerrainDensitySettings());
            // A surface node produces far more than 16 triangles.
            var gpuScheduler = new GpuNodeMeshScheduler(shader, 1, 16, Resolution);
            Mesh mesh = null;
            try
            {
                var node = FindSurfaceNode(data, 64f, 2);
                mesh = gpuScheduler.BuildImmediate(GpuDensityParams.From(data), data, node, 0f, 0, out bool overflowed);
                Assert.IsTrue(overflowed, "Tiny vertex buffer must report overflow so the manager falls back to the CPU.");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                gpuScheduler.Dispose();
            }
        }

        static Mesh RunCpuMarch(DensityGrid grid)
        {
            var tables = MarchingCubesNativeTables.Create(Allocator.TempJob);
            var density = new NativeArray<float>(grid.Values, Allocator.TempJob);
            var verts = new NativeList<float3>(Allocator.TempJob);
            var normals = new NativeList<float3>(Allocator.TempJob);
            var indices = new NativeList<int>(Allocator.TempJob);
            try
            {
                new MarchingCubesJob
                {
                    Density = density,
                    Resolution = grid.Resolution,
                    VoxelSize = grid.VoxelSize,
                    Iso = 0f,
                    VertexOffset = (float3)grid.Origin,
                    TriTable = tables.TriTable,
                    EdgeCorners = tables.EdgeCorners,
                    CornerOffsets = tables.CornerOffsets,
                    Vertices = verts,
                    Normals = normals,
                    Indices = indices,
                }.Schedule().Complete();

                var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(verts.AsArray().Reinterpret<Vector3>());
                mesh.SetNormals(normals.AsArray().Reinterpret<Vector3>());
                mesh.SetIndices(indices.AsArray(), MeshTopology.Triangles, 0);
                return mesh;
            }
            finally
            {
                tables.Dispose();
                density.Dispose();
                verts.Dispose();
                normals.Dispose();
                indices.Dispose();
            }
        }

        static Mesh RunGpuMarch(ComputeShader shader, DensityGrid grid)
        {
            int resolution = grid.Resolution;
            int samples = (resolution + 3) * (resolution + 3) * (resolution + 3);
            int maxVertices = 5 * resolution * resolution * resolution * 3;

            var managedTables = MarchingCubesNativeTables.Create(Allocator.Temp);
            var triTable = new ComputeBuffer(managedTables.TriTable.Length, sizeof(int));
            triTable.SetData(managedTables.TriTable);
            managedTables.Dispose();

            var density = new ComputeBuffer(samples, sizeof(float));
            var vertices = new ComputeBuffer(maxVertices, 24);
            var counter = new ComputeBuffer(2, sizeof(uint));
            try
            {
                density.SetData(grid.Values);
                counter.SetData(new uint[2]);
                SetNodeParams(shader, float3.zero, grid.VoxelSize, resolution, 0f, 0, maxVertices, (float3)grid.Origin);

                int kernel = shader.FindKernel("CSMarch");
                shader.SetBuffer(kernel, "_Density", density);
                shader.SetBuffer(kernel, "_Vertices", vertices);
                shader.SetBuffer(kernel, "_Counter", counter);
                shader.SetBuffer(kernel, "_TriTable", triTable);
                int groups = (resolution + 3) / 4;
                shader.Dispatch(kernel, groups, groups, groups);

                var counts = new uint[2];
                counter.GetData(counts);
                Assert.AreEqual(counts[0], counts[1], "GPU march overflowed an oversized buffer?");
                int written = (int)counts[0];
                Assert.Greater(written, 0, "GPU march produced no vertices.");

                var gpuVerts = new GpuVertex[written];
                vertices.GetData(gpuVerts, 0, 0, written);

                var positions = new Vector3[written];
                var normals = new Vector3[written];
                var indices = new int[written];
                for (int i = 0; i < written; i++)
                {
                    positions[i] = (Vector3)gpuVerts[i].Position;
                    normals[i] = (Vector3)gpuVerts[i].Normal;
                    indices[i] = i;
                }

                var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.vertices = positions;
                mesh.normals = normals;
                mesh.SetIndices(indices, MeshTopology.Triangles, 0);
                return mesh;
            }
            finally
            {
                triTable.Release();
                density.Release();
                vertices.Release();
                counter.Release();
            }
        }
    }
}
