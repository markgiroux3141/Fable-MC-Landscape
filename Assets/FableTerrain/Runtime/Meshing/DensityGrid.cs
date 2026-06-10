using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// A cube of density samples covering one octree node, padded by one sample on
    /// every side so the mesher can compute gradient normals with central differences.
    ///
    /// For a node of <c>resolution</c> voxels per axis there are resolution+1 corner
    /// samples per axis, plus 2 padding, giving (resolution+3)^3 floats.
    /// Sample (x,y,z) corresponds to world position origin + (xyz - 1) * voxelSize.
    /// </summary>
    public sealed class DensityGrid
    {
        public float[] Values;
        public int Resolution;
        public float VoxelSize;
        public Vector3 Origin;

        public int SamplesPerAxis => Resolution + 3;

        public int Index(int x, int y, int z)
        {
            int n = SamplesPerAxis;
            return x + n * (y + n * z);
        }

        public float Get(int x, int y, int z) => Values[Index(x, y, z)];

        /// <summary>
        /// Fills the grid from a density field. This is the hot loop that later
        /// moves to a Burst job and then a compute shader; everything downstream
        /// only depends on the float array.
        /// </summary>
        public void Sample(IDensityField field, Vector3 origin, float voxelSize, int resolution)
        {
            Resolution = resolution;
            VoxelSize = voxelSize;
            Origin = origin;

            int n = SamplesPerAxis;
            int total = n * n * n;
            if (Values == null || Values.Length != total)
                Values = new float[total];

            for (int z = 0; z < n; z++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float3 p = (float3)origin + new float3(x - 1, y - 1, z - 1) * voxelSize;
                        Values[Index(x, y, z)] = field.Sample(p);
                    }
                }
            }
        }
    }
}
