using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain.Tests
{
    public class ChunkGridTests
    {
        [Test]
        public void WorldToChunk_FloorsNegativeCoordinates()
        {
            Assert.AreEqual(new int3(0, 0, 0), ChunkGrid.WorldToChunk(new Vector3(10f, 10f, 10f), 256f));
            Assert.AreEqual(new int3(-1, -1, -1), ChunkGrid.WorldToChunk(new Vector3(-10f, -10f, -10f), 256f));
            Assert.AreEqual(new int3(-1, 0, 1), ChunkGrid.WorldToChunk(new Vector3(-0.001f, 0f, 256f), 256f));
        }

        [Test]
        public void ChunkCenter_RoundTripsWithWorldToChunk()
        {
            var coords = new[] { new int3(0, 0, 0), new int3(-3, 1, 7), new int3(100, -2, -50) };
            foreach (var c in coords)
            {
                Vector3 center = ChunkGrid.ChunkCenter(c, 256f);
                Assert.AreEqual(c, ChunkGrid.WorldToChunk(center, 256f));
            }
        }

        [Test]
        public void CollectChunksInRange_ContainsViewerColumn()
        {
            var viewer = new Vector3(1000f, 50f, -2000f);
            var results = new List<int3>();
            ChunkGrid.CollectChunksInRange(viewer, 600f, 256f, -1, 1, results);

            int3 viewerChunk = ChunkGrid.WorldToChunk(viewer, 256f);
            for (int y = -1; y <= 1; y++)
                CollectionAssert.Contains(results, new int3(viewerChunk.x, y, viewerChunk.z));
        }

        [Test]
        public void CollectChunksInRange_RespectsVerticalBandAndDistance()
        {
            var viewer = Vector3.zero;
            var results = new List<int3>();
            ChunkGrid.CollectChunksInRange(viewer, 600f, 256f, -1, 0, results);

            Assert.IsNotEmpty(results);
            foreach (var c in results)
            {
                Assert.IsTrue(c.y >= -1 && c.y <= 0, $"Chunk {c} outside vertical band.");
                Assert.Less(ChunkGrid.HorizontalDistance(viewer, c, 256f), 600f,
                    $"Chunk {c} outside view distance.");
            }
        }

        [Test]
        public void CollectChunksInRange_HasNoDuplicates()
        {
            var results = new List<int3>();
            ChunkGrid.CollectChunksInRange(new Vector3(37f, 0f, -113f), 600f, 256f, -1, 1, results);
            var unique = new HashSet<int3>(results);
            Assert.AreEqual(unique.Count, results.Count);
        }

        [Test]
        public void HorizontalDistance_IsZeroInsideFootprint()
        {
            var coord = new int3(2, 0, 3);
            Vector3 inside = ChunkGrid.ChunkCenter(coord, 256f) + new Vector3(0f, 5000f, 0f);
            Assert.AreEqual(0f, ChunkGrid.HorizontalDistance(inside, coord, 256f));
        }
    }
}
