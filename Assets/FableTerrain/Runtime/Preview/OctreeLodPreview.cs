using System.Collections.Generic;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Gizmo-only visualization of the octree LOD selection rule. Drop a viewer
    /// transform in and drag it around the scene: nodes near the viewer split
    /// into smaller (higher-LOD) leaves. No meshes involved — this validates the
    /// subdivision behavior in isolation.
    /// </summary>
    public class OctreeLodPreview : MonoBehaviour
    {
        [Tooltip("Whose position drives LOD. Falls back to the scene camera pivot if empty.")]
        public Transform viewer;

        public float rootSize = 256f;
        [Range(0, 8)] public int maxDepth = 5;
        [Tooltip("A node splits when the viewer is closer than splitFactor * nodeSize.")]
        [Range(0.5f, 4f)] public float splitFactor = 1.2f;

        [Header("Stats (read-only)")]
        public int leafCount;

        static readonly List<OctreeNode> s_leaves = new List<OctreeNode>(1024);

        void OnDrawGizmos()
        {
            Vector3 viewerPos = viewer != null ? viewer.position : transform.position;
#if UNITY_EDITOR
            if (viewer == null && UnityEditor.SceneView.lastActiveSceneView != null)
                viewerPos = UnityEditor.SceneView.lastActiveSceneView.pivot;
#endif

            s_leaves.Clear();
            LodOctree.CollectLeaves(transform.position, rootSize, maxDepth, viewerPos, splitFactor, s_leaves);
            leafCount = s_leaves.Count;

            foreach (var leaf in s_leaves)
            {
                float t = maxDepth > 0 ? (float)leaf.Depth / maxDepth : 0f;
                Gizmos.color = Color.HSVToRGB(0.66f - 0.66f * t, 0.9f, 1f);
                Gizmos.DrawWireCube(leaf.Center, Vector3.one * leaf.Size);
            }

            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(viewerPos, rootSize * 0.01f);
        }
    }
}
