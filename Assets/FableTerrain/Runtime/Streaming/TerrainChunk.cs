using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// One root chunk of the infinite world: an octree whose leaves carry meshes.
    ///
    /// A node's build identity is (node, seamMask), where the mask says which faces
    /// border a coarser neighbor and therefore get density-space seam blending.
    /// LOD updates diff desired (node, mask) pairs against what is built: missing or
    /// mask-changed nodes are queued; obsolete nodes are destroyed only once no
    /// builds are in flight, so LOD transitions briefly overlap instead of leaving holes.
    /// </summary>
    public sealed class TerrainChunk
    {
        public readonly int3 Coord;
        public readonly Vector3 Center;
        public readonly float Size;
        public GameObject Root { get; private set; }

        public bool IsAlive => Root != null;
        public int BuiltNodeCount => _built.Count;
        public int InFlightCount => _inFlight.Count;

        struct BuiltNode
        {
            public GameObject Go; // null = node generated but empty (all air or all solid)
            public byte SeamMask;
        }

        readonly Dictionary<OctreeNode, BuiltNode> _built = new Dictionary<OctreeNode, BuiltNode>();
        readonly Dictionary<OctreeNode, byte> _desired = new Dictionary<OctreeNode, byte>();
        readonly Dictionary<OctreeNode, byte> _inFlight = new Dictionary<OctreeNode, byte>();

        static readonly List<OctreeNode> s_leafScratch = new List<OctreeNode>(512);
        static readonly List<OctreeNode> s_removeScratch = new List<OctreeNode>(128);

        static readonly Vector3[] FaceDirections =
        {
            Vector3.left, Vector3.right,
            Vector3.down, Vector3.up,
            Vector3.back, Vector3.forward,
        };

        public TerrainChunk(int3 coord, float size, Transform parent)
        {
            Coord = coord;
            Size = size;
            Center = ChunkGrid.ChunkCenter(coord, size);

            Root = new GameObject($"Chunk ({coord.x}, {coord.y}, {coord.z})");
            Root.transform.SetParent(parent, false);
            Root.transform.position = Center;
        }

        /// <summary>
        /// Recomputes desired (leaf, seamMask) pairs for this viewer position and
        /// appends build requests for anything not built or built with a stale mask.
        /// </summary>
        public void UpdateLod(Vector3 viewerPos, TerrainWorldSettings settings, List<BuildRequest> outRequests)
        {
            if (!IsAlive)
                return;

            s_leafScratch.Clear();
            LodOctree.CollectLeaves(Center, Size, settings.maxDepth, viewerPos, settings.splitFactor, s_leafScratch);

            _desired.Clear();
            foreach (var leaf in s_leafScratch)
            {
                byte mask = ComputeSeamMask(leaf, viewerPos, settings);
                _desired[leaf] = mask;

                bool upToDate = _built.TryGetValue(leaf, out var built) && built.SeamMask == mask;
                bool queued = _inFlight.TryGetValue(leaf, out byte queuedMask) && queuedMask == mask;
                if (!upToDate && !queued)
                {
                    _inFlight[leaf] = mask;
                    outRequests.Add(new BuildRequest(this, leaf, mask));
                }
            }

            TryFlushRemovals();
        }

        /// <summary>
        /// Which faces of this leaf border a coarser neighbor. Neighbor depth is
        /// recomputed from the split rule (possibly in an adjacent chunk), so all
        /// chunks agree without sharing state.
        /// </summary>
        byte ComputeSeamMask(OctreeNode leaf, Vector3 viewerPos, TerrainWorldSettings settings)
        {
            if (!settings.stitchLodSeams || leaf.Depth == 0)
                return 0;

            byte mask = 0;
            for (int face = 0; face < 6; face++)
            {
                Vector3 query = leaf.Center + FaceDirections[face] * (leaf.Size * 0.51f);
                int3 chunkCoord = ChunkGrid.WorldToChunk(query, Size);
                if (chunkCoord.y < settings.minChunkY || chunkCoord.y > settings.maxChunkY)
                    continue; // outside the world's vertical band: no neighbor

                Vector3 rootCenter = ChunkGrid.ChunkCenter(chunkCoord, Size);
                int neighborDepth = LodOctree.LeafDepthAt(
                    rootCenter, Size, settings.maxDepth, viewerPos, settings.splitFactor, query);
                if (neighborDepth < leaf.Depth)
                    mask |= (byte)(1 << face);
            }
            return mask;
        }

        public bool StillWanted(OctreeNode node, byte seamMask) =>
            IsAlive && _desired.TryGetValue(node, out byte mask) && mask == seamMask;

        public void OnBuildCompleted(OctreeNode node, byte seamMask, GameObject nodeObject)
        {
            _inFlight.Remove(node);
            if (!IsAlive)
            {
                DestroyNodeObject(nodeObject);
                return;
            }

            if (_built.TryGetValue(node, out var previous))
                DestroyNodeObject(previous.Go); // mask changed: replace in place

            _built[node] = new BuiltNode { Go = nodeObject, SeamMask = seamMask };
            TryFlushRemovals();
        }

        public void OnBuildSkipped(OctreeNode node, byte seamMask)
        {
            if (_inFlight.TryGetValue(node, out byte mask) && mask == seamMask)
                _inFlight.Remove(node);
            TryFlushRemovals();
        }

        /// <summary>Destroys obsolete leaves once every desired leaf is in place.</summary>
        void TryFlushRemovals()
        {
            if (!IsAlive || _inFlight.Count > 0)
                return;

            s_removeScratch.Clear();
            foreach (var pair in _built)
            {
                if (!_desired.ContainsKey(pair.Key))
                    s_removeScratch.Add(pair.Key);
            }

            foreach (var node in s_removeScratch)
            {
                DestroyNodeObject(_built[node].Go);
                _built.Remove(node);
            }
        }

        public void Destroy()
        {
            if (Root != null)
            {
                foreach (var pair in _built)
                    DestroyNodeObject(pair.Value.Go);
                Object.Destroy(Root);
                Root = null;
            }
            _built.Clear();
            _desired.Clear();
            _inFlight.Clear();
        }

        static void DestroyNodeObject(GameObject go)
        {
            if (go == null)
                return;
            var filter = go.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
                Object.Destroy(filter.sharedMesh);
            Object.Destroy(go);
        }
    }

    public struct BuildRequest
    {
        public TerrainChunk Chunk;
        public OctreeNode Node;
        public byte SeamMask;

        public BuildRequest(TerrainChunk chunk, OctreeNode node, byte seamMask)
        {
            Chunk = chunk;
            Node = node;
            SeamMask = seamMask;
        }
    }
}
