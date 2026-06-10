using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace FableTerrain
{
    /// <summary>
    /// Fills a padded density grid for one node, parallel across samples.
    /// Same layout as <see cref="DensityGrid"/>: sample (x,y,z) is at
    /// origin + (xyz - 1) * voxelSize, with (resolution + 3) samples per axis.
    /// </summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    public struct TerrainDensitySampleJob : IJobParallelFor
    {
        public TerrainDensityData Field;
        public float3 Origin;
        public float VoxelSize;
        public int SamplesPerAxis;
        [WriteOnly] public NativeArray<float> Density;

        public void Execute(int index)
        {
            int n = SamplesPerAxis;
            int x = index % n;
            int y = (index / n) % n;
            int z = index / (n * n);
            float3 p = Origin + new float3(x - 1, y - 1, z - 1) * VoxelSize;
            Density[index] = Field.Sample(p);
        }
    }

    /// <summary>
    /// LOD seam stitching in density space. On node faces that border a coarser
    /// neighbor, odd-index samples are overwritten with the average of their
    /// even-index neighbors, making the face's density the bilinear interpolation
    /// of the coarse samples (which coincide with the even fine samples). Both
    /// LODs then triangulate the same contour on the shared face, closing cracks.
    ///
    /// Face bits: 0:-X 1:+X 2:-Y 3:+Y 4:-Z 5:+Z. Requires even resolution.
    /// In-place is safe: written (odd) samples only read even-index samples.
    /// </summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    public struct SeamBlendJob : IJob
    {
        public NativeArray<float> Density;
        public int Resolution;
        public int SeamMask;

        public void Execute()
        {
            for (int face = 0; face < 6; face++)
            {
                if ((SeamMask & (1 << face)) == 0)
                    continue;
                int axis = face >> 1;
                // Padded coordinate of the boundary face along its axis.
                int a = (face & 1) == 1 ? Resolution + 1 : 1;
                BlendFace(axis, a);
            }
        }

        void BlendFace(int axis, int a)
        {
            for (int v = 0; v <= Resolution; v++)
            {
                for (int u = 0; u <= Resolution; u++)
                {
                    bool oddU = (u & 1) == 1;
                    bool oddV = (v & 1) == 1;
                    if (!oddU && !oddV)
                        continue; // coincides with a coarse sample, keep

                    int pu = u + 1;
                    int pv = v + 1;
                    float value;
                    if (oddU && oddV)
                        value = 0.25f * (Get(axis, a, pu - 1, pv - 1) + Get(axis, a, pu + 1, pv - 1) +
                                         Get(axis, a, pu - 1, pv + 1) + Get(axis, a, pu + 1, pv + 1));
                    else if (oddU)
                        value = 0.5f * (Get(axis, a, pu - 1, pv) + Get(axis, a, pu + 1, pv));
                    else
                        value = 0.5f * (Get(axis, a, pu, pv - 1) + Get(axis, a, pu, pv + 1));

                    Density[Map(axis, a, pu, pv)] = value;
                }
            }
        }

        float Get(int axis, int a, int u, int v) => Density[Map(axis, a, u, v)];

        int Map(int axis, int a, int u, int v)
        {
            int n = Resolution + 3;
            int x, y, z;
            switch (axis)
            {
                case 0: x = a; y = u; z = v; break;
                case 1: x = u; y = a; z = v; break;
                default: x = u; y = v; z = a; break;
            }
            return x + n * (y + n * z);
        }
    }

    /// <summary>
    /// Burst port of <see cref="MarchingCubesMesher"/> — identical algorithm:
    /// gradient normals from central differences, winding oriented to the
    /// field gradient. Runs as a single job per node.
    /// </summary>
    [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
    public struct MarchingCubesJob : IJob
    {
        [ReadOnly] public NativeArray<float> Density;
        public int Resolution;
        public float VoxelSize;
        public float Iso;
        public float3 VertexOffset;

        [ReadOnly] public NativeArray<int> TriTable;
        [ReadOnly] public NativeArray<int2> EdgeCorners;
        [ReadOnly] public NativeArray<int3> CornerOffsets;

        public NativeList<float3> Vertices;
        public NativeList<float3> Normals;
        public NativeList<int> Indices;

        int SamplesPerAxis => Resolution + 3;

        float Get(int x, int y, int z)
        {
            int n = SamplesPerAxis;
            return Density[x + n * (y + n * z)];
        }

        public void Execute()
        {
            var edgePos = new NativeArray<float3>(12, Allocator.Temp);
            var edgeNormal = new NativeArray<float3>(12, Allocator.Temp);
            var cornerDensity = new NativeArray<float>(8, Allocator.Temp);

            for (int z = 0; z < Resolution; z++)
            {
                for (int y = 0; y < Resolution; y++)
                {
                    for (int x = 0; x < Resolution; x++)
                    {
                        int cubeIndex = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            int3 c = CornerOffsets[i];
                            cornerDensity[i] = Get(x + c.x + 1, y + c.y + 1, z + c.z + 1);
                            if (cornerDensity[i] < Iso)
                                cubeIndex |= 1 << i;
                        }

                        int rowStart = cubeIndex * MarchingCubesNativeTables.RowStride;
                        if (TriTable[rowStart] < 0)
                            continue;

                        int computedEdges = 0;

                        for (int t = 0; t < MarchingCubesNativeTables.RowStride && TriTable[rowStart + t] >= 0; t += 3)
                        {
                            int e0 = TriTable[rowStart + t];
                            int e1 = TriTable[rowStart + t + 1];
                            int e2 = TriTable[rowStart + t + 2];

                            ComputeEdgeVertex(x, y, z, e0, cornerDensity, edgePos, edgeNormal, ref computedEdges);
                            ComputeEdgeVertex(x, y, z, e1, cornerDensity, edgePos, edgeNormal, ref computedEdges);
                            ComputeEdgeVertex(x, y, z, e2, cornerDensity, edgePos, edgeNormal, ref computedEdges);

                            float3 a = edgePos[e0];
                            float3 b = edgePos[e1];
                            float3 c = edgePos[e2];

                            float3 geomNormal = math.cross(b - a, c - a);
                            if (math.lengthsq(geomNormal) < 1e-14f)
                                continue;

                            float3 fieldNormal = edgeNormal[e0] + edgeNormal[e1] + edgeNormal[e2];

                            int baseIndex = Vertices.Length;
                            Vertices.Add(a + VertexOffset);
                            Vertices.Add(b + VertexOffset);
                            Vertices.Add(c + VertexOffset);
                            Normals.Add(edgeNormal[e0]);
                            Normals.Add(edgeNormal[e1]);
                            Normals.Add(edgeNormal[e2]);

                            if (math.dot(geomNormal, fieldNormal) >= 0f)
                            {
                                Indices.Add(baseIndex);
                                Indices.Add(baseIndex + 1);
                                Indices.Add(baseIndex + 2);
                            }
                            else
                            {
                                Indices.Add(baseIndex);
                                Indices.Add(baseIndex + 2);
                                Indices.Add(baseIndex + 1);
                            }
                        }
                    }
                }
            }

            edgePos.Dispose();
            edgeNormal.Dispose();
            cornerDensity.Dispose();
        }

        void ComputeEdgeVertex(
            int x, int y, int z, int edge,
            NativeArray<float> cornerDensity, NativeArray<float3> edgePos,
            NativeArray<float3> edgeNormal, ref int computedMask)
        {
            int bit = 1 << edge;
            if ((computedMask & bit) != 0)
                return;
            computedMask |= bit;

            int2 ec = EdgeCorners[edge];
            int3 ca = CornerOffsets[ec.x];
            int3 cb = CornerOffsets[ec.y];

            float da = cornerDensity[ec.x];
            float db = cornerDensity[ec.y];
            float denom = db - da;
            float t = math.abs(denom) > 1e-8f ? math.saturate((Iso - da) / denom) : 0.5f;

            float3 pa = new float3(x + ca.x, y + ca.y, z + ca.z) * VoxelSize;
            float3 pb = new float3(x + cb.x, y + cb.y, z + cb.z) * VoxelSize;
            edgePos[edge] = math.lerp(pa, pb, t);

            float3 na = CornerGradientNormal(x + ca.x + 1, y + ca.y + 1, z + ca.z + 1);
            float3 nb = CornerGradientNormal(x + cb.x + 1, y + cb.y + 1, z + cb.z + 1);
            edgeNormal[edge] = math.normalizesafe(math.lerp(na, nb, t), new float3(0f, 1f, 0f));
        }

        float3 CornerGradientNormal(int x, int y, int z)
        {
            float gx = Get(x + 1, y, z) - Get(x - 1, y, z);
            float gy = Get(x, y + 1, z) - Get(x, y - 1, z);
            float gz = Get(x, y, z + 1) - Get(x, y, z - 1);
            return -new float3(gx, gy, gz);
        }
    }
}
