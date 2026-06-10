using UnityEditor;
using UnityEngine;

namespace FableTerrain.EditorTools
{
    [CustomEditor(typeof(DensityMeshPreview))]
    public class DensityMeshPreviewEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var preview = (DensityMeshPreview)target;

            EditorGUILayout.Space();
            if (GUILayout.Button("Regenerate", GUILayout.Height(28)))
                preview.Regenerate();

            EditorGUILayout.HelpBox(
                $"{preview.vertexCount:N0} verts, {preview.triangleCount:N0} tris in {preview.lastGenerateMs:F1} ms",
                MessageType.Info);
        }
    }
}
