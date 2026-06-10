using System;
using System.Collections.Generic;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Identifies one octree node: where it is, how big it is, how deep it sits.
    /// Depth 0 is the chunk root; every level halves the size. Because voxel
    /// resolution per node is constant, each level doubles the effective detail.
    /// </summary>
    [Serializable]
    public struct OctreeNode : IEquatable<OctreeNode>
    {
        public Vector3 Center;
        public float Size;
        public int Depth;

        public Bounds Bounds => new Bounds(Center, Vector3.one * Size);

        public bool Equals(OctreeNode other) =>
            Center == other.Center && Size == other.Size && Depth == other.Depth;

        public override bool Equals(object obj) => obj is OctreeNode n && Equals(n);

        public override int GetHashCode() => HashCode.Combine(Center, Depth);
    }

    /// <summary>
    /// Pure LOD-selection logic: given a viewer position, produce the leaf set of
    /// an octree rooted on a chunk. Stateless on purpose — the chunk streamer
    /// diffs consecutive leaf sets to decide which meshes to build and destroy.
    /// </summary>
    public static class LodOctree
    {
        static readonly Vector3[] ChildSigns =
        {
            new Vector3(-1, -1, -1), new Vector3(+1, -1, -1),
            new Vector3(-1, +1, -1), new Vector3(+1, +1, -1),
            new Vector3(-1, -1, +1), new Vector3(+1, -1, +1),
            new Vector3(-1, +1, +1), new Vector3(+1, +1, +1),
        };

        /// <summary>
        /// Collects the leaves visible for this viewer position.
        /// A node splits when the viewer is closer than splitFactor * node size
        /// (measured to the nearest point of the node's bounds) and depth allows.
        /// </summary>
        public static void CollectLeaves(
            Vector3 rootCenter, float rootSize, int maxDepth,
            Vector3 viewerPos, float splitFactor, List<OctreeNode> results)
        {
            Collect(rootCenter, rootSize, 0, maxDepth, viewerPos, splitFactor, results);
        }

        static void Collect(
            Vector3 center, float size, int depth, int maxDepth,
            Vector3 viewerPos, float splitFactor, List<OctreeNode> results)
        {
            bool split = depth < maxDepth && ShouldSplit(center, size, viewerPos, splitFactor);
            if (!split)
            {
                results.Add(new OctreeNode { Center = center, Size = size, Depth = depth });
                return;
            }

            float childSize = size * 0.5f;
            float offset = size * 0.25f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 childCenter = center + Vector3.Scale(ChildSigns[i], Vector3.one * offset);
                Collect(childCenter, childSize, depth + 1, maxDepth, viewerPos, splitFactor, results);
            }
        }

        /// <summary>
        /// Depth of the leaf containing a point, computed by replaying the split
        /// rule from the root — no leaf list needed. Because splitting is a pure
        /// function of viewer position, every chunk agrees on every node's depth,
        /// which is what makes cross-chunk seam masks consistent.
        /// </summary>
        public static int LeafDepthAt(
            Vector3 rootCenter, float rootSize, int maxDepth,
            Vector3 viewerPos, float splitFactor, Vector3 query)
        {
            Vector3 center = rootCenter;
            float size = rootSize;
            int depth = 0;
            while (depth < maxDepth && ShouldSplit(center, size, viewerPos, splitFactor))
            {
                float offset = size * 0.25f;
                center += new Vector3(
                    query.x >= center.x ? offset : -offset,
                    query.y >= center.y ? offset : -offset,
                    query.z >= center.z ? offset : -offset);
                size *= 0.5f;
                depth++;
            }
            return depth;
        }

        public static bool ShouldSplit(Vector3 center, float size, Vector3 viewerPos, float splitFactor)
        {
            var bounds = new Bounds(center, Vector3.one * size);
            float dist = Mathf.Sqrt(bounds.SqrDistance(viewerPos));
            return dist < size * splitFactor;
        }
    }
}
