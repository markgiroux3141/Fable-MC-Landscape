using System.IO;
using UnityEditor;
using UnityEngine;

namespace FableTerrain.EditorTools
{
    /// <summary>
    /// Generates tileable grass/rock textures procedurally and a material using
    /// the triplanar terrain shader, so the project needs no external assets.
    /// </summary>
    public static class TerrainTextureGenerator
    {
        const string TextureFolder = "Assets/FableTerrain/Textures";
        const string MaterialFolder = "Assets/FableTerrain/Materials";
        public const string MaterialPath = MaterialFolder + "/TerrainTriplanar.mat";

        [MenuItem("Tools/Fable Terrain/Create Terrain Material (grass + rock)")]
        public static void CreateTerrainMaterial()
        {
            Directory.CreateDirectory(TextureFolder);
            Directory.CreateDirectory(MaterialFolder);

            string grassPath = TextureFolder + "/Grass.png";
            string rockPath = TextureFolder + "/Rock.png";

            if (!File.Exists(grassPath))
                WriteTexture(grassPath, GenerateGrass(512));
            if (!File.Exists(rockPath))
                WriteTexture(rockPath, GenerateRock(512));
            AssetDatabase.Refresh();

            var shader = Shader.Find("FableTerrain/Triplanar");
            if (shader == null)
            {
                Debug.LogError("FableTerrain/Triplanar shader not found - check the shader compiled without errors.");
                return;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.shader = shader;
            material.SetTexture("_GrassTex", AssetDatabase.LoadAssetAtPath<Texture2D>(grassPath));
            material.SetTexture("_RockTex", AssetDatabase.LoadAssetAtPath<Texture2D>(rockPath));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();

            // Wire it into any manager already in the scene.
            var manager = Object.FindFirstObjectByType<TerrainChunkManager>();
            if (manager != null && manager.terrainMaterial != material)
            {
                Undo.RecordObject(manager, "Assign Terrain Material");
                manager.terrainMaterial = material;
                EditorUtility.SetDirty(manager);
            }

            Debug.Log($"Terrain material ready at {MaterialPath}" +
                      (manager != null ? " and assigned to the Terrain Chunk Manager." : "."));
            Selection.activeObject = material;
        }

        static void WriteTexture(string path, Texture2D texture)
        {
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }

        // ---------- procedural texture synthesis ----------

        /// <summary>Tileable fractal noise: bilinear blend of 4 shifted Perlin reads.</summary>
        static float TileableFbm(float x, float y, float size, float scale, int octaves, int seed)
        {
            float fx = x / size;
            float fy = y / size;

            float Fbm(float px, float py)
            {
                float sum = 0f, amp = 1f, freq = scale, total = 0f;
                for (int o = 0; o < octaves; o++)
                {
                    sum += Mathf.PerlinNoise(px * freq + seed * 37.7f, py * freq + seed * 17.3f) * amp;
                    total += amp;
                    amp *= 0.5f;
                    freq *= 2f;
                }
                return sum / total;
            }

            float n00 = Fbm(fx, fy);
            float n10 = Fbm(fx - 1f, fy);
            float n01 = Fbm(fx, fy - 1f);
            float n11 = Fbm(fx - 1f, fy - 1f);

            return Mathf.Lerp(
                Mathf.Lerp(n00, n10, fx),
                Mathf.Lerp(n01, n11, fx),
                fy);
        }

        static Texture2D GenerateGrass(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGB24, true);
            var dark = new Color(0.13f, 0.27f, 0.08f);
            var mid = new Color(0.24f, 0.42f, 0.13f);
            var light = new Color(0.42f, 0.58f, 0.22f);

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float patches = TileableFbm(x, y, size, 4f, 4, 11);
                    float blades = TileableFbm(x, y, size, 48f, 2, 23);
                    Color c = Color.Lerp(dark, mid, patches);
                    c = Color.Lerp(c, light, blades * blades * 0.7f);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        static Texture2D GenerateRock(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGB24, true);
            var dark = new Color(0.25f, 0.23f, 0.21f);
            var mid = new Color(0.45f, 0.42f, 0.38f);
            var light = new Color(0.6f, 0.57f, 0.52f);

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float large = TileableFbm(x, y, size, 5f, 4, 41);
                    float cracks = TileableFbm(x, y, size, 24f, 3, 53);
                    // Horizontal strata bands, broken up by noise.
                    float strata = Mathf.PerlinNoise(0.5f, (y / (float)size) * 14f + large * 2f);

                    Color c = Color.Lerp(dark, mid, large);
                    c = Color.Lerp(c, light, strata * 0.45f);
                    c = Color.Lerp(c, dark, Mathf.SmoothStep(0f, 1f, cracks) * 0.35f);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }
    }
}
