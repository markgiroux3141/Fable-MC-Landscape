using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Orchestrates the infinite world: spawns/despawns root chunks around the
    /// viewer, triggers per-chunk LOD updates when the viewer moves, and drains
    /// a near-first build queue under a per-frame time budget.
    /// </summary>
    public class TerrainChunkManager : MonoBehaviour
    {
        [Tooltip("Drives streaming and LOD. Falls back to Camera.main.")]
        public Transform viewer;
        public Material terrainMaterial;
        public TerrainWorldSettings settings = new TerrainWorldSettings();

        [Header("Stats (read-only)")]
        public int activeChunks;
        public int builtNodes;
        public int queueLength;
        public float lastBuildMs;

        readonly Dictionary<int3, TerrainChunk> _chunks = new Dictionary<int3, TerrainChunk>();
        readonly List<BuildRequest> _buildQueue = new List<BuildRequest>(1024);
        readonly List<int3> _coordScratch = new List<int3>(256);

        NodeMeshBuilder _builder;
        TerrainDensityData _fieldData;
        Vector3 _lastUpdatePos;
        bool _initialized;

        void OnEnable()
        {
            _fieldData = TerrainDensityData.From(settings.density);
            _builder = new NodeMeshBuilder();
            _initialized = false;
        }

        void OnDisable()
        {
            foreach (var chunk in _chunks.Values)
                chunk.Destroy();
            _chunks.Clear();
            _buildQueue.Clear();
            _builder?.Dispose();
            _builder = null;
        }

        void Update()
        {
            Transform v = viewer != null ? viewer : (Camera.main != null ? Camera.main.transform : null);
            if (v == null)
                return;

            Vector3 viewerPos = v.position;
            if (!_initialized || (viewerPos - _lastUpdatePos).magnitude > settings.lodMoveThreshold)
            {
                _initialized = true;
                _lastUpdatePos = viewerPos;
                UpdateChunkSet(viewerPos);
                UpdateLods(viewerPos);
            }

            ProcessBuildQueue(viewerPos);
            UpdateStats();
        }

        void UpdateChunkSet(Vector3 viewerPos)
        {
            ChunkGrid.CollectChunksInRange(
                viewerPos, settings.viewDistance, settings.chunkSize,
                settings.minChunkY, settings.maxChunkY, _coordScratch);

            foreach (var coord in _coordScratch)
            {
                if (!_chunks.ContainsKey(coord))
                    _chunks.Add(coord, new TerrainChunk(coord, settings.chunkSize, transform));
            }

            // Despawn with a margin so chunks don't thrash at the view boundary.
            float despawnDist = settings.viewDistance * settings.despawnMargin;
            List<int3> toRemove = null;
            foreach (var pair in _chunks)
            {
                int cy = pair.Key.y;
                bool outOfBand = cy < settings.minChunkY || cy > settings.maxChunkY;
                if (outOfBand || ChunkGrid.HorizontalDistance(viewerPos, pair.Key, settings.chunkSize) > despawnDist)
                {
                    toRemove ??= new List<int3>();
                    toRemove.Add(pair.Key);
                }
            }

            if (toRemove != null)
            {
                foreach (var coord in toRemove)
                {
                    _chunks[coord].Destroy();
                    _chunks.Remove(coord);
                }
            }
        }

        void UpdateLods(Vector3 viewerPos)
        {
            foreach (var chunk in _chunks.Values)
                chunk.UpdateLod(viewerPos, settings, _buildQueue);
        }

        void OnValidate()
        {
            // Seam stitching needs even resolution (odd/even sample alignment).
            settings.voxelsPerNode = Mathf.Max(8, settings.voxelsPerNode & ~1);
        }

        /// <summary>Tear down and regenerate everything — handy after editing settings in play mode.</summary>
        [ContextMenu("Rebuild All Chunks")]
        public void RebuildAllChunks()
        {
            foreach (var chunk in _chunks.Values)
                chunk.Destroy();
            _chunks.Clear();
            _buildQueue.Clear();
            _fieldData = TerrainDensityData.From(settings.density);
            _initialized = false;
        }

        void ProcessBuildQueue(Vector3 viewerPos)
        {
            if (_buildQueue.Count == 0)
                return;

            // Farthest last, so we can pop near-first from the end cheaply.
            _buildQueue.Sort((a, b) =>
            {
                float da = (a.Node.Center - viewerPos).sqrMagnitude;
                float db = (b.Node.Center - viewerPos).sqrMagnitude;
                return db.CompareTo(da);
            });

            var sw = Stopwatch.StartNew();
            bool builtAny = false;

            while (_buildQueue.Count > 0)
            {
                // Always make progress, but stop once the frame budget is spent.
                if (builtAny && sw.Elapsed.TotalMilliseconds >= settings.buildBudgetMs)
                    break;

                var request = _buildQueue[_buildQueue.Count - 1];
                _buildQueue.RemoveAt(_buildQueue.Count - 1);

                if (!request.Chunk.StillWanted(request.Node, request.SeamMask))
                {
                    request.Chunk.OnBuildSkipped(request.Node, request.SeamMask);
                    continue;
                }

                var go = BuildNodeObject(request);
                request.Chunk.OnBuildCompleted(request.Node, request.SeamMask, go);
                lastBuildMs = _builder.LastBuildMs;
                builtAny = true;
            }
        }

        GameObject BuildNodeObject(BuildRequest request)
        {
            Mesh mesh = _builder.Build(_fieldData, request.Node, settings.voxelsPerNode, settings.isoLevel, request.SeamMask);
            if (mesh == null)
                return null;

            var go = new GameObject($"Node d{request.Node.Depth}");
            go.transform.SetParent(request.Chunk.Root.transform, false);
            go.transform.position = request.Node.Center;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = terrainMaterial != null ? terrainMaterial : GetFallbackMaterial();

            if (settings.colliders == ColliderMode.FinestLodOnly && request.Node.Depth == settings.maxDepth)
                go.AddComponent<MeshCollider>().sharedMesh = mesh;

            return go;
        }

        Material _fallbackMaterial;

        Material GetFallbackMaterial()
        {
            if (_fallbackMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                _fallbackMaterial = new Material(shader) { name = "Terrain Fallback (auto)" };
            }
            return _fallbackMaterial;
        }

        void UpdateStats()
        {
            activeChunks = _chunks.Count;
            queueLength = _buildQueue.Count;
            builtNodes = 0;
            foreach (var chunk in _chunks.Values)
                builtNodes += chunk.BuiltNodeCount;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.5f);
            foreach (var chunk in _chunks.Values)
                Gizmos.DrawWireCube(chunk.Center, Vector3.one * chunk.Size);

            Vector3 center = viewer != null ? viewer.position : transform.position;
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(center, settings.viewDistance);
        }
    }
}
