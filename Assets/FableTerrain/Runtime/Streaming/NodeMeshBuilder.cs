using System;
using System.Diagnostics;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace FableTerrain
{
    /// <summary>
    /// Builds the mesh for one octree node via Burst jobs (parallel density
    /// sampling, then marching cubes), reusing native buffers across calls.
    ///
    /// Nodes whose vertical slab provably cannot contain the surface are culled
    /// analytically before any sampling happens — for heightmap-like terrain
    /// that's the majority of all nodes (sky and deep underground).
    /// </summary>
    public sealed class NodeMeshBuilder : IDisposable
    {
        MarchingCubesNativeTables _tables;
        NativeArray<float> _density;
        NativeList<float3> _vertices;
        NativeList<float3> _normals;
        NativeList<int> _indices;

        public float LastBuildMs { get; private set; }
        public int CulledCount { get; private set; }

        public NodeMeshBuilder()
        {
            _tables = MarchingCubesNativeTables.Create(Allocator.Persistent);
            _vertices = new NativeList<float3>(8192, Allocator.Persistent);
            _normals = new NativeList<float3>(8192, Allocator.Persistent);
            _indices = new NativeList<int>(16384, Allocator.Persistent);
        }

        public void Dispose()
        {
            _tables.Dispose();
            if (_density.IsCreated) _density.Dispose();
            if (_vertices.IsCreated) _vertices.Dispose();
            if (_normals.IsCreated) _normals.Dispose();
            if (_indices.IsCreated) _indices.Dispose();
        }

        /// <summary>
        /// Analytic cull shared by the CPU and GPU backends: true when the node's
        /// vertical slab provably cannot contain the iso surface. Pads by one voxel
        /// because the grid samples slightly beyond the node bounds for gradients.
        /// </summary>
        public static bool IsProvablyEmpty(in TerrainDensityData field, OctreeNode node, int voxelsPerNode, float iso)
        {
            float voxelSize = node.Size / voxelsPerNode;
            float half = node.Size * 0.5f;
            field.DensityRange(node.Center.y - half - voxelSize, node.Center.y + half + voxelSize,
                out float minDensity, out float maxDensity);
            return maxDensity < iso || minDensity > iso;
        }

        /// <param name="seamMask">Faces bordering a coarser neighbor (see <see cref="SeamBlendJob"/>).</param>
        /// <returns>A mesh centered on the node, or null when the node is entirely air or solid.</returns>
        public Mesh Build(in TerrainDensityData field, OctreeNode node, int voxelsPerNode, float iso, int seamMask = 0)
        {
            var sw = Stopwatch.StartNew();

            float voxelSize = node.Size / voxelsPerNode;
            float half = node.Size * 0.5f;

            if (IsProvablyEmpty(field, node, voxelsPerNode, iso))
            {
                CulledCount++;
                sw.Stop();
                LastBuildMs = (float)sw.Elapsed.TotalMilliseconds;
                return null;
            }

            int samplesPerAxis = voxelsPerNode + 3;
            int totalSamples = samplesPerAxis * samplesPerAxis * samplesPerAxis;
            if (!_density.IsCreated || _density.Length != totalSamples)
            {
                if (_density.IsCreated) _density.Dispose();
                _density = new NativeArray<float>(totalSamples, Allocator.Persistent);
            }

            _vertices.Clear();
            _normals.Clear();
            _indices.Clear();

            var sampleJob = new TerrainDensitySampleJob
            {
                Field = field,
                Origin = (float3)node.Center - half,
                VoxelSize = voxelSize,
                SamplesPerAxis = samplesPerAxis,
                Density = _density,
            };

            var meshJob = new MarchingCubesJob
            {
                Density = _density,
                Resolution = voxelsPerNode,
                VoxelSize = voxelSize,
                Iso = iso,
                VertexOffset = new float3(-half),
                TriTable = _tables.TriTable,
                EdgeCorners = _tables.EdgeCorners,
                CornerOffsets = _tables.CornerOffsets,
                Vertices = _vertices,
                Normals = _normals,
                Indices = _indices,
            };

            JobHandle handle = sampleJob.Schedule(totalSamples, samplesPerAxis * samplesPerAxis);
            if (seamMask != 0)
            {
                handle = new SeamBlendJob
                {
                    Density = _density,
                    Resolution = voxelsPerNode,
                    SeamMask = seamMask,
                }.Schedule(handle);
            }
            handle = meshJob.Schedule(handle);
            handle.Complete();

            Mesh mesh = null;
            if (_vertices.Length > 0)
            {
                mesh = new Mesh { name = $"Node d{node.Depth} {node.Center}" };
                mesh.indexFormat = _vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(_vertices.AsArray().Reinterpret<Vector3>());
                mesh.SetNormals(_normals.AsArray().Reinterpret<Vector3>());
                mesh.SetIndices(_indices.AsArray(), MeshTopology.Triangles, 0);
                mesh.RecalculateBounds();
            }

            sw.Stop();
            LastBuildMs = (float)sw.Elapsed.TotalMilliseconds;
            return mesh;
        }
    }
}
