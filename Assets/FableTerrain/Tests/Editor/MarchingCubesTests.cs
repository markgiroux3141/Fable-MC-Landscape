using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain.Tests
{
    public class MarchingCubesTests
    {
        static MeshBuffers MeshSphere(float radius, float nodeSize, int resolution, out DensityGrid grid)
        {
            var field = new SphereDensityField(float3.zero, radius);
            grid = new DensityGrid();
            float voxelSize = nodeSize / resolution;
            Vector3 origin = Vector3.one * (-nodeSize * 0.5f);
            grid.Sample(field, origin, voxelSize, resolution);

            var buffers = new MeshBuffers();
            MarchingCubesMesher.Generate(grid, 0f, origin, buffers);
            return buffers;
        }

        [Test]
        public void Sphere_ProducesTriangles()
        {
            var buffers = MeshSphere(10f, 32f, 32, out _);
            Assert.Greater(buffers.TriangleCount, 100, "Sphere should produce a substantial number of triangles.");
            Assert.AreEqual(buffers.Vertices.Count, buffers.Normals.Count);
            Assert.AreEqual(0, buffers.Indices.Count % 3);
        }

        [Test]
        public void Sphere_VerticesLieOnSurface()
        {
            const float radius = 10f;
            const float nodeSize = 32f;
            const int resolution = 32;
            float voxelSize = nodeSize / resolution;

            var buffers = MeshSphere(radius, nodeSize, resolution, out _);

            foreach (var v in buffers.Vertices)
            {
                float dist = v.magnitude;
                Assert.AreEqual(radius, dist, voxelSize,
                    $"Vertex {v} should lie within one voxel of the sphere surface.");
            }
        }

        [Test]
        public void Sphere_NormalsPointOutward()
        {
            var buffers = MeshSphere(10f, 32f, 32, out _);

            for (int i = 0; i < buffers.Vertices.Count; i++)
            {
                Vector3 outward = buffers.Vertices[i].normalized;
                float dot = Vector3.Dot(buffers.Normals[i], outward);
                Assert.Greater(dot, 0.8f,
                    $"Normal {buffers.Normals[i]} at vertex {buffers.Vertices[i]} should point away from the sphere center.");
            }
        }

        [Test]
        public void Sphere_WindingMatchesNormals()
        {
            var buffers = MeshSphere(10f, 32f, 32, out _);

            for (int i = 0; i < buffers.Indices.Count; i += 3)
            {
                Vector3 a = buffers.Vertices[buffers.Indices[i]];
                Vector3 b = buffers.Vertices[buffers.Indices[i + 1]];
                Vector3 c = buffers.Vertices[buffers.Indices[i + 2]];
                Vector3 geometric = Vector3.Cross(b - a, c - a);
                Vector3 outward = (a + b + c).normalized;
                Assert.Greater(Vector3.Dot(geometric.normalized, outward), 0f,
                    "Triangle winding should face away from the sphere center.");
            }
        }

        [Test]
        public void Generation_IsDeterministic()
        {
            var a = MeshSphere(10f, 32f, 32, out _);
            var b = MeshSphere(10f, 32f, 32, out _);
            Assert.AreEqual(a.Vertices.Count, b.Vertices.Count);
            Assert.AreEqual(a.Indices.Count, b.Indices.Count);
            for (int i = 0; i < a.Vertices.Count; i++)
                Assert.AreEqual(a.Vertices[i], b.Vertices[i]);
        }

        [Test]
        public void EmptyField_ProducesNoTriangles()
        {
            var field = new SphereDensityField(new float3(1000f, 0f, 0f), 1f);
            var grid = new DensityGrid();
            grid.Sample(field, Vector3.one * -16f, 1f, 32);

            var buffers = new MeshBuffers();
            MarchingCubesMesher.Generate(grid, 0f, Vector3.zero, buffers);
            Assert.AreEqual(0, buffers.TriangleCount);
        }

        [Test]
        public void TriTable_HasValidStructure()
        {
            Assert.AreEqual(256, MarchingCubesTables.TriTable.Length);
            Assert.AreEqual(0, MarchingCubesTables.TriTable[0].Length);
            Assert.AreEqual(0, MarchingCubesTables.TriTable[255].Length);

            for (int i = 0; i < 256; i++)
            {
                var row = MarchingCubesTables.TriTable[i];
                Assert.AreEqual(0, row.Length % 3, $"Row {i} should hold whole triangles.");

                // An edge is crossed by the surface iff its two corners have
                // different signs in this configuration. Every row must use
                // exactly the crossed edges - no more, no fewer.
                int expectedMask = 0;
                for (int e = 0; e < 12; e++)
                {
                    var ec = MarchingCubesTables.EdgeCorners[e];
                    bool a = (i & (1 << ec.x)) != 0;
                    bool b = (i & (1 << ec.y)) != 0;
                    if (a != b)
                        expectedMask |= 1 << e;
                }

                int actualMask = 0;
                foreach (int e in row)
                {
                    Assert.IsTrue(e >= 0 && e < 12, $"Row {i} has invalid edge index {e}.");
                    actualMask |= 1 << e;
                }

                Assert.AreEqual(expectedMask, actualMask,
                    $"Row {i} edge set {actualMask:X3} does not match the crossed edges {expectedMask:X3} for this configuration.");
            }
        }
    }
}
