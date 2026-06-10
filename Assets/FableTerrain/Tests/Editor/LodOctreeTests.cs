using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace FableTerrain.Tests
{
    public class LodOctreeTests
    {
        static List<OctreeNode> Collect(Vector3 viewer, float rootSize = 256f, int maxDepth = 4, float splitFactor = 1.2f)
        {
            var leaves = new List<OctreeNode>();
            LodOctree.CollectLeaves(Vector3.zero, rootSize, maxDepth, viewer, splitFactor, leaves);
            return leaves;
        }

        [Test]
        public void FarViewer_GivesSingleRootLeaf()
        {
            var leaves = Collect(new Vector3(100000f, 0f, 0f));
            Assert.AreEqual(1, leaves.Count);
            Assert.AreEqual(0, leaves[0].Depth);
            Assert.AreEqual(256f, leaves[0].Size);
        }

        [Test]
        public void NearViewer_ReachesMaxDepth()
        {
            var leaves = Collect(Vector3.zero, maxDepth: 4);
            Assert.Greater(leaves.Count, 1);

            int deepest = 0;
            foreach (var leaf in leaves)
                deepest = Mathf.Max(deepest, leaf.Depth);
            Assert.AreEqual(4, deepest, "Viewer at the center should drive subdivision to max depth.");
        }

        [Test]
        public void Leaves_NeverExceedMaxDepth()
        {
            var leaves = Collect(Vector3.zero, maxDepth: 3, splitFactor: 100f);
            foreach (var leaf in leaves)
                Assert.LessOrEqual(leaf.Depth, 3);
        }

        [Test]
        public void Leaves_ExactlyTileTheRootVolume()
        {
            var leaves = Collect(new Vector3(10f, 20f, -5f));

            double totalVolume = 0;
            foreach (var leaf in leaves)
                totalVolume += (double)leaf.Size * leaf.Size * leaf.Size;

            double rootVolume = 256.0 * 256.0 * 256.0;
            Assert.AreEqual(rootVolume, totalVolume, rootVolume * 1e-6,
                "Leaf volumes must sum to the root volume (no gaps, no overlaps).");
        }

        [Test]
        public void LeafDepthAt_AgreesWithCollectedLeaves()
        {
            var viewers = new[]
            {
                new Vector3(10f, 20f, -5f),
                new Vector3(120f, -40f, 90f),
                new Vector3(5000f, 0f, 0f),
            };

            foreach (var viewer in viewers)
            {
                var leaves = Collect(viewer);
                foreach (var leaf in leaves)
                {
                    int depth = LodOctree.LeafDepthAt(Vector3.zero, 256f, 4, viewer, 1.2f, leaf.Center);
                    Assert.AreEqual(leaf.Depth, depth,
                        $"LeafDepthAt at {leaf.Center} should match the collected leaf depth (viewer {viewer}).");
                }
            }
        }

        [Test]
        public void CloserViewer_ProducesMoreLeaves()
        {
            int far = Collect(new Vector3(5000f, 0f, 0f)).Count;
            int near = Collect(new Vector3(10f, 0f, 0f)).Count;
            Assert.GreaterOrEqual(near, far);
        }
    }
}
