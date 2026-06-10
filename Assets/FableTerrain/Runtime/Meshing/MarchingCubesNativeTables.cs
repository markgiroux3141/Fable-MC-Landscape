using System;
using Unity.Collections;
using Unity.Mathematics;

namespace FableTerrain
{
    /// <summary>
    /// The marching cubes lookup tables flattened into native arrays so Burst
    /// jobs can read them. TriTable rows are padded to 16 entries with -1.
    /// </summary>
    public struct MarchingCubesNativeTables : IDisposable
    {
        public const int RowStride = 16;

        [ReadOnly] public NativeArray<int> TriTable;
        [ReadOnly] public NativeArray<int2> EdgeCorners;
        [ReadOnly] public NativeArray<int3> CornerOffsets;

        public bool IsCreated => TriTable.IsCreated;

        public static MarchingCubesNativeTables Create(Allocator allocator)
        {
            var tables = new MarchingCubesNativeTables
            {
                TriTable = new NativeArray<int>(256 * RowStride, allocator),
                EdgeCorners = new NativeArray<int2>(MarchingCubesTables.EdgeCorners, allocator),
                CornerOffsets = new NativeArray<int3>(MarchingCubesTables.CornerOffsets, allocator),
            };

            for (int row = 0; row < 256; row++)
            {
                var src = MarchingCubesTables.TriTable[row];
                for (int i = 0; i < RowStride; i++)
                    tables.TriTable[row * RowStride + i] = i < src.Length ? src[i] : -1;
            }

            return tables;
        }

        public void Dispose()
        {
            if (TriTable.IsCreated) TriTable.Dispose();
            if (EdgeCorners.IsCreated) EdgeCorners.Dispose();
            if (CornerOffsets.IsCreated) CornerOffsets.Dispose();
        }
    }
}
