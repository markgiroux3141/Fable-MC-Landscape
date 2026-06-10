using UnityEditor;
using UnityEngine;

namespace FableTerrain.EditorTools
{
    public static class FableTerrainMenu
    {
        [MenuItem("Tools/Fable Terrain/Create Density Mesh Preview")]
        public static void CreateDensityPreview()
        {
            var go = new GameObject("Density Mesh Preview");
            go.AddComponent<DensityMeshPreview>();
            Undo.RegisterCreatedObjectUndo(go, "Create Density Mesh Preview");
            Selection.activeGameObject = go;
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        [MenuItem("Tools/Fable Terrain/Create Terrain World")]
        public static void CreateTerrainWorld()
        {
            var go = new GameObject("Terrain World");
            var manager = go.AddComponent<TerrainChunkManager>();
            Undo.RegisterCreatedObjectUndo(go, "Create Terrain World");

            // Wire up the GPU mesher so switching meshBackend just works.
            manager.settings.nodeBuildShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/FableTerrain/Shaders/TerrainNodeBuild.compute");

            // Reuse the scene camera as the viewer and make it flyable.
            var cam = Camera.main;
            if (cam != null)
            {
                if (cam.GetComponent<FlyCamera>() == null)
                    Undo.AddComponent<FlyCamera>(cam.gameObject);
                cam.farClipPlane = Mathf.Max(cam.farClipPlane, manager.settings.viewDistance * 2f);
                Undo.RecordObject(cam.transform, "Position viewer");
                cam.transform.position = new Vector3(0f, 40f, 0f);
                manager.viewer = cam.transform;
            }

            Selection.activeGameObject = go;
            Debug.Log("Terrain World created. Enter play mode and fly: WASD + E/Q, Shift = fast, hold RMB to look.");
        }

        [MenuItem("Tools/Fable Terrain/Create First Person Player")]
        public static void CreateFirstPersonPlayer()
        {
            var manager = Object.FindFirstObjectByType<TerrainChunkManager>();
            if (manager == null)
            {
                Debug.LogError("No Terrain Chunk Manager in the scene. Run 'Create Terrain World' first.");
                return;
            }

            // Colliders are required for walking; finest LOD only keeps bake cost low.
            Undo.RecordObject(manager, "Enable terrain colliders");
            manager.settings.colliders = ColliderMode.FinestLodOnly;

            var player = new GameObject("Player");
            Undo.RegisterCreatedObjectUndo(player, "Create First Person Player");

            // Spawn just above the real terrain surface (sampled from the density
            // field) so finest-LOD nodes - the ones with colliders - build below us.
            float groundY = FindGroundHeight(manager, 0f, 0f);
            player.transform.position = new Vector3(0f, groundY + 20f, 0f);

            var controller = player.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.4f;
            controller.slopeLimit = 50f;
            player.AddComponent<FirstPersonController>();

            var cam = Camera.main;
            if (cam != null)
            {
                var fly = cam.GetComponent<FlyCamera>();
                if (fly != null)
                    Undo.DestroyObjectImmediate(fly);
                Undo.SetTransformParent(cam.transform, player.transform, "Parent camera to player");
                cam.transform.localPosition = new Vector3(0f, 0.7f, 0f);
                cam.transform.localRotation = Quaternion.identity;
            }

            manager.viewer = player.transform;
            EditorUtility.SetDirty(manager);
            Selection.activeGameObject = player;
            Debug.Log("Player created. Play, click to capture the mouse, WASD to walk, Space to jump, Shift to sprint, Escape to free the cursor.");
        }

        /// <summary>Scans the density field downward to find the surface height at (x, z).</summary>
        static float FindGroundHeight(TerrainChunkManager manager, float x, float z)
        {
            var density = manager.settings.density;
            var field = TerrainDensityData.From(density);
            float heightAmp = Mathf.Abs(density.heightNoise.amplitude);
            float top = density.ceilingHeight + heightAmp + 5f;
            float bottom = density.floorHeight - heightAmp - 5f;

            for (float y = top; y >= bottom; y -= 1f)
            {
                if (field.Sample(new Unity.Mathematics.float3(x, y, z)) > 0f)
                    return y;
            }
            return (density.floorHeight + density.ceilingHeight) * 0.5f;
        }

        [MenuItem("Tools/Fable Terrain/Create Octree LOD Preview")]
        public static void CreateOctreePreview()
        {
            var go = new GameObject("Octree LOD Preview");
            var preview = go.AddComponent<OctreeLodPreview>();

            var viewerGo = GameObject.Find("LOD Viewer");
            if (viewerGo == null)
            {
                viewerGo = new GameObject("LOD Viewer");
                Undo.RegisterCreatedObjectUndo(viewerGo, "Create LOD Viewer");
            }
            preview.viewer = viewerGo.transform;

            Undo.RegisterCreatedObjectUndo(go, "Create Octree LOD Preview");
            Selection.activeGameObject = viewerGo;
            SceneView.lastActiveSceneView?.FrameSelected();
        }
    }
}
