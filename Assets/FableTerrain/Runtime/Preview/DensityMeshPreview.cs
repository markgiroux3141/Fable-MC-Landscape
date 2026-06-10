using System.Diagnostics;
using UnityEngine;

namespace FableTerrain
{
    /// <summary>
    /// Edit-mode test harness: meshes a single node of a density field so each
    /// layer can be eyeballed before octree/streaming exist.
    /// Sphere = mesher correctness, NoiseBlob = raw 3D FBM, Terrain = the real field.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class DensityMeshPreview : MonoBehaviour
    {
        public enum FieldType
        {
            Sphere,
            NoiseBlob,
            Terrain,
        }

        [Header("Field")]
        public FieldType fieldType = FieldType.Sphere;
        public TerrainDensitySettings terrain = new TerrainDensitySettings();
        public FractalNoiseSettings blobNoise = FractalNoiseSettings.Default;

        [Header("Node")]
        [Tooltip("World-space size of the sampled cube, centered on this transform.")]
        public float nodeSize = 32f;
        [Range(8, 96)]
        [Tooltip("Voxels per axis. Voxel size = nodeSize / resolution.")]
        public int resolution = 32;

        [Header("Stats (read-only)")]
        public int vertexCount;
        public int triangleCount;
        public float lastGenerateMs;

        Mesh _mesh;
        DensityGrid _grid;
        MeshBuffers _buffers;

        void OnEnable()
        {
            Regenerate();
        }

        void OnValidate()
        {
            nodeSize = Mathf.Max(1f, nodeSize);
#if UNITY_EDITOR
            // Mesh assignment inside OnValidate triggers warnings; defer one tick.
            UnityEditor.EditorApplication.delayCall += DeferredRegenerate;
#endif
        }

#if UNITY_EDITOR
        void DeferredRegenerate()
        {
            UnityEditor.EditorApplication.delayCall -= DeferredRegenerate;
            if (this != null && isActiveAndEnabled)
                Regenerate();
        }
#endif

        public IDensityField CreateField()
        {
            switch (fieldType)
            {
                case FieldType.Sphere:
                    return new SphereDensityField(transform.position, nodeSize * 0.4f);
                case FieldType.NoiseBlob:
                    return new FbmBlobField { Settings = blobNoise };
                default:
                    return new TerrainDensityField(terrain);
            }
        }

        [ContextMenu("Regenerate")]
        public void Regenerate()
        {
            _grid ??= new DensityGrid();
            _buffers ??= new MeshBuffers();
            if (_mesh == null)
            {
                _mesh = new Mesh { name = "DensityPreview" };
                _mesh.hideFlags = HideFlags.HideAndDontSave;
            }

            var sw = Stopwatch.StartNew();

            float voxelSize = nodeSize / resolution;
            Vector3 origin = transform.position - Vector3.one * (nodeSize * 0.5f);

            _grid.Sample(CreateField(), origin, voxelSize, resolution);
            _buffers.Clear();
            // Vertices are grid-local; shift by -half so the mesh is centered on the transform.
            MarchingCubesMesher.Generate(_grid, 0f, Vector3.one * (-nodeSize * 0.5f), _buffers);
            _buffers.Apply(_mesh);

            sw.Stop();
            lastGenerateMs = (float)sw.Elapsed.TotalMilliseconds;
            vertexCount = _buffers.Vertices.Count;
            triangleCount = _buffers.TriangleCount;

            GetComponent<MeshFilter>().sharedMesh = _mesh;
            EnsureMaterial();
        }

        void EnsureMaterial()
        {
            var renderer = GetComponent<MeshRenderer>();
            if (renderer.sharedMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader != null)
                {
                    var mat = new Material(shader) { name = "DensityPreviewMat (auto)" };
                    mat.hideFlags = HideFlags.HideAndDontSave;
                    renderer.sharedMaterial = mat;
                }
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.8f);
            Gizmos.DrawWireCube(transform.position, Vector3.one * nodeSize);
        }

        void OnDestroy()
        {
            if (_mesh != null)
            {
                if (Application.isPlaying) Destroy(_mesh);
                else DestroyImmediate(_mesh);
            }
        }
    }

    /// <summary>Raw fractal noise as a density field — blobby 3D structures, good for cave-style visual checks.</summary>
    public sealed class FbmBlobField : IDensityField
    {
        public FractalNoiseSettings Settings;

        public float Sample(Unity.Mathematics.float3 p) => FractalNoise.Sample(Settings, p);
    }
}
