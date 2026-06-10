using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain.Tests
{
    public class BurstMesherTests
    {
        const float Radius = 10f;
        const float NodeSize = 32f;
        const int Resolution = 32;

        static DensityGrid SampleSphereGrid()
        {
            var field = new SphereDensityField(float3.zero, Radius);
            var grid = new DensityGrid();
            grid.Sample(field, Vector3.one * (-NodeSize * 0.5f), NodeSize / Resolution, Resolution);
            return grid;
        }

        static void RunJob(DensityGrid grid, out NativeList<float3> verts, out NativeList<float3> normals, out NativeList<int> indices, MarchingCubesNativeTables tables)
        {
            var density = new NativeArray<float>(grid.Values, Allocator.TempJob);
            verts = new NativeList<float3>(Allocator.TempJob);
            normals = new NativeList<float3>(Allocator.TempJob);
            indices = new NativeList<int>(Allocator.TempJob);

            var job = new MarchingCubesJob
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
            };
            job.Schedule().Complete();
            density.Dispose();
        }

        [Test]
        public void BurstJob_MatchesManagedMesher()
        {
            var grid = SampleSphereGrid();

            var managed = new MeshBuffers();
            MarchingCubesMesher.Generate(grid, 0f, grid.Origin, managed);

            var tables = MarchingCubesNativeTables.Create(Allocator.TempJob);
            RunJob(grid, out var verts, out var normals, out var indices, tables);

            try
            {
                Assert.AreEqual(managed.Vertices.Count, verts.Length, "Vertex counts should match.");
                Assert.AreEqual(managed.Indices.Count, indices.Length, "Index counts should match.");

                for (int i = 0; i < verts.Length; i++)
                {
                    float dist = math.distance((float3)managed.Vertices[i], verts[i]);
                    Assert.Less(dist, 1e-3f, $"Vertex {i} diverged between managed and Burst meshers.");
                }
            }
            finally
            {
                verts.Dispose();
                normals.Dispose();
                indices.Dispose();
                tables.Dispose();
            }
        }

        [Test]
        public void BurstJob_SphereVerticesOnSurfaceWithOutwardNormals()
        {
            var grid = SampleSphereGrid();
            var tables = MarchingCubesNativeTables.Create(Allocator.TempJob);
            RunJob(grid, out var verts, out var normals, out var indices, tables);

            try
            {
                Assert.Greater(indices.Length / 3, 100);
                float voxelSize = NodeSize / Resolution;
                for (int i = 0; i < verts.Length; i++)
                {
                    Assert.AreEqual(Radius, math.length(verts[i]), voxelSize);
                    Assert.Greater(math.dot(normals[i], math.normalize(verts[i])), 0.8f);
                }
            }
            finally
            {
                verts.Dispose();
                normals.Dispose();
                indices.Dispose();
                tables.Dispose();
            }
        }

        [Test]
        public void SampleJob_MatchesManagedDensity()
        {
            var settings = new TerrainDensitySettings();
            var data = TerrainDensityData.From(settings);
            var managedField = new TerrainDensityField(settings);

            int samplesPerAxis = 16 + 3;
            int total = samplesPerAxis * samplesPerAxis * samplesPerAxis;
            var density = new NativeArray<float>(total, Allocator.TempJob);

            var job = new TerrainDensitySampleJob
            {
                Field = data,
                Origin = new float3(100f, -20f, 350f),
                VoxelSize = 2f,
                SamplesPerAxis = samplesPerAxis,
                Density = density,
            };
            job.Schedule(total, samplesPerAxis).Complete();

            try
            {
                // Spot-check a scattering of samples against the managed path.
                for (int i = 0; i < total; i += 97)
                {
                    int x = i % samplesPerAxis;
                    int y = (i / samplesPerAxis) % samplesPerAxis;
                    int z = i / (samplesPerAxis * samplesPerAxis);
                    float3 p = job.Origin + new float3(x - 1, y - 1, z - 1) * job.VoxelSize;
                    Assert.AreEqual(managedField.Sample(p), density[i], 1e-3f);
                }
            }
            finally
            {
                density.Dispose();
            }
        }

        [Test]
        public void NodeMeshBuilder_CullsSkyAndSolidNodes_KeepsSurfaceNodes()
        {
            // Explicit band with no height offset: below -10 provably solid,
            // above +10 provably air, so the surface node must contain a crossing.
            var settings = new TerrainDensitySettings
            {
                floorHeight = -10f,
                ceilingHeight = 10f,
                verticalBias = 2f,
            };
            settings.heightNoise.amplitude = 0f;
            settings.shapeNoise.amplitude = 1f;
            var data = TerrainDensityData.From(settings);
            var builder = new NodeMeshBuilder();

            try
            {
                var skyNode = new OctreeNode { Center = new Vector3(0f, 5000f, 0f), Size = 64f, Depth = 2 };
                var deepNode = new OctreeNode { Center = new Vector3(0f, -5000f, 0f), Size = 64f, Depth = 2 };
                var surfaceNode = new OctreeNode { Center = new Vector3(0f, 0f, 0f), Size = 64f, Depth = 2 };

                Assert.IsNull(builder.Build(data, skyNode, 16, 0f), "Sky node should be culled.");
                Assert.IsNull(builder.Build(data, deepNode, 16, 0f), "Deep solid node should be culled.");
                Assert.AreEqual(2, builder.CulledCount);

                var mesh = builder.Build(data, surfaceNode, 16, 0f);
                Assert.IsNotNull(mesh, "Node containing the surface should produce a mesh.");
                Assert.Greater(mesh.vertexCount, 0);
                Object.DestroyImmediate(mesh);
            }
            finally
            {
                builder.Dispose();
            }
        }
    }
}
