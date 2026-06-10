using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Pure math for the infinite chunk grid. Chunk (cx,cy,cz) covers world
    /// [coord * chunkSize, (coord + 1) * chunkSize) on each axis.
    /// </summary>
    public static class ChunkGrid
    {
        public static int3 WorldToChunk(Vector3 p, float chunkSize)
        {
            return new int3(
                (int)math.floor(p.x / chunkSize),
                (int)math.floor(p.y / chunkSize),
                (int)math.floor(p.z / chunkSize));
        }

        public static Vector3 ChunkCenter(int3 coord, float chunkSize)
        {
            return new Vector3(
                (coord.x + 0.5f) * chunkSize,
                (coord.y + 0.5f) * chunkSize,
                (coord.z + 0.5f) * chunkSize);
        }

        /// <summary>
        /// Horizontal (XZ) distance from a point to the nearest edge of a chunk's
        /// footprint; 0 when the point is above/below the chunk.
        /// </summary>
        public static float HorizontalDistance(Vector3 p, int3 coord, float chunkSize)
        {
            float minX = coord.x * chunkSize;
            float minZ = coord.z * chunkSize;
            float dx = math.max(0f, math.max(minX - p.x, p.x - (minX + chunkSize)));
            float dz = math.max(0f, math.max(minZ - p.z, p.z - (minZ + chunkSize)));
            return math.sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// All chunk coords whose footprint lies within viewDistance of the viewer
        /// (horizontally), across the [minChunkY, maxChunkY] vertical band.
        /// </summary>
        public static void CollectChunksInRange(
            Vector3 viewer, float viewDistance, float chunkSize,
            int minChunkY, int maxChunkY, List<int3> results)
        {
            results.Clear();
            int3 viewerChunk = WorldToChunk(viewer, chunkSize);
            int radius = (int)math.ceil(viewDistance / chunkSize);

            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    var flat = new int3(viewerChunk.x + dx, 0, viewerChunk.z + dz);
                    if (HorizontalDistance(viewer, flat, chunkSize) >= viewDistance)
                        continue;

                    for (int cy = minChunkY; cy <= maxChunkY; cy++)
                        results.Add(new int3(flat.x, cy, flat.z));
                }
            }
        }
    }
}
