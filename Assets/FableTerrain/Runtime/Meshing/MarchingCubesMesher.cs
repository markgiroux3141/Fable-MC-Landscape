using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// CPU marching cubes. Consumes a padded <see cref="DensityGrid"/> and appends
    /// triangles to a <see cref="MeshBuffers"/>.
    ///
    /// Normals come from the density field gradient (central differences), which
    /// gives smooth shading across LOD levels without vertex welding, and triangle
    /// winding is oriented to agree with those normals, so the table's native
    /// winding convention never matters.
    /// </summary>
    public static class MarchingCubesMesher
    {
        /// <param name="grid">Padded density samples for one node.</param>
        /// <param name="iso">Iso level; surface where density crosses this value.</param>
        /// <param name="vertexOffset">Added to every vertex, e.g. to center the mesh on its GameObject.</param>
        public static void Generate(DensityGrid grid, float iso, Vector3 vertexOffset, MeshBuffers output)
        {
            int res = grid.Resolution;
            var corners = MarchingCubesTables.CornerOffsets;

            // Per-cell caches for the 12 possible edge vertices.
            var edgePos = new float3[12];
            var edgeNormal = new float3[12];
            var cornerDensity = new float[8];
            int computedEdges = 0;

            for (int z = 0; z < res; z++)
            {
                for (int y = 0; y < res; y++)
                {
                    for (int x = 0; x < res; x++)
                    {
                        int cubeIndex = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            int3 c = corners[i];
                            // +1 converts cell-corner coords to padded grid coords.
                            cornerDensity[i] = grid.Get(x + c.x + 1, y + c.y + 1, z + c.z + 1);
                            if (cornerDensity[i] < iso)
                                cubeIndex |= 1 << i;
                        }

                        int[] tris = MarchingCubesTables.TriTable[cubeIndex];
                        if (tris.Length == 0)
                            continue;

                        computedEdges = 0;

                        for (int t = 0; t < tris.Length; t += 3)
                        {
                            int e0 = tris[t];
                            int e1 = tris[t + 1];
                            int e2 = tris[t + 2];

                            ComputeEdgeVertex(grid, x, y, z, e0, iso, cornerDensity, edgePos, edgeNormal, ref computedEdges);
                            ComputeEdgeVertex(grid, x, y, z, e1, iso, cornerDensity, edgePos, edgeNormal, ref computedEdges);
                            ComputeEdgeVertex(grid, x, y, z, e2, iso, cornerDensity, edgePos, edgeNormal, ref computedEdges);

                            float3 a = edgePos[e0];
                            float3 b = edgePos[e1];
                            float3 c = edgePos[e2];

                            // Skip degenerate triangles (can occur when corners sit exactly on iso).
                            float3 geomNormal = math.cross(b - a, c - a);
                            if (math.lengthsq(geomNormal) < 1e-14f)
                                continue;

                            float3 fieldNormal = edgeNormal[e0] + edgeNormal[e1] + edgeNormal[e2];

                            int baseIndex = output.Vertices.Count;
                            output.Vertices.Add((Vector3)a + vertexOffset);
                            output.Vertices.Add((Vector3)b + vertexOffset);
                            output.Vertices.Add((Vector3)c + vertexOffset);
                            output.Normals.Add((Vector3)edgeNormal[e0]);
                            output.Normals.Add((Vector3)edgeNormal[e1]);
                            output.Normals.Add((Vector3)edgeNormal[e2]);

                            // Orient winding so the rendered front face matches the field normal.
                            if (math.dot(geomNormal, fieldNormal) >= 0f)
                            {
                                output.Indices.Add(baseIndex);
                                output.Indices.Add(baseIndex + 1);
                                output.Indices.Add(baseIndex + 2);
                            }
                            else
                            {
                                output.Indices.Add(baseIndex);
                                output.Indices.Add(baseIndex + 2);
                                output.Indices.Add(baseIndex + 1);
                            }
                        }
                    }
                }
            }
        }

        static void ComputeEdgeVertex(
            DensityGrid grid, int x, int y, int z, int edge, float iso,
            float[] cornerDensity, float3[] edgePos, float3[] edgeNormal, ref int computedMask)
        {
            int bit = 1 << edge;
            if ((computedMask & bit) != 0)
                return;
            computedMask |= bit;

            int2 ec = MarchingCubesTables.EdgeCorners[edge];
            int3 ca = MarchingCubesTables.CornerOffsets[ec.x];
            int3 cb = MarchingCubesTables.CornerOffsets[ec.y];

            float da = cornerDensity[ec.x];
            float db = cornerDensity[ec.y];
            float denom = db - da;
            float t = math.abs(denom) > 1e-8f ? math.saturate((iso - da) / denom) : 0.5f;

            float voxel = grid.VoxelSize;
            float3 pa = new float3(x + ca.x, y + ca.y, z + ca.z) * voxel;
            float3 pb = new float3(x + cb.x, y + cb.y, z + cb.z) * voxel;
            edgePos[edge] = math.lerp(pa, pb, t);

            float3 na = CornerGradientNormal(grid, x + ca.x + 1, y + ca.y + 1, z + ca.z + 1);
            float3 nb = CornerGradientNormal(grid, x + cb.x + 1, y + cb.y + 1, z + cb.z + 1);
            float3 n = math.lerp(na, nb, t);
            edgeNormal[edge] = math.normalizesafe(n, new float3(0f, 1f, 0f));
        }

        /// <summary>
        /// Outward surface normal at a padded grid coordinate: minus the density
        /// gradient, because density increases toward the inside of the solid.
        /// </summary>
        static float3 CornerGradientNormal(DensityGrid grid, int x, int y, int z)
        {
            float gx = grid.Get(x + 1, y, z) - grid.Get(x - 1, y, z);
            float gy = grid.Get(x, y + 1, z) - grid.Get(x, y - 1, z);
            float gz = grid.Get(x, y, z + 1) - grid.Get(x, y, z - 1);
            return -new float3(gx, gy, gz);
        }
    }
}
