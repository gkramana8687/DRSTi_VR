#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DRSTi.EditorTools
{
    /// <summary>
    /// Menu: DRSTi > Create Water System.
    /// Adds a "Water System" object to the open scene with a starting sea level and shoreline
    /// settings worked out from your terrain, and creates the water + splash materials.
    /// Everything it sets is ordinary Inspector values you can change afterwards.
    /// </summary>
    public static class DRSTiWaterMenu
    {
        private const string MatFolder = "Assets/DRSTi/Materials";
        private const string WaterMatPath = MatFolder + "/DRSTi Water.mat";
        private const string SplashMatPath = MatFolder + "/DRSTi Water Splash.mat";

        [MenuItem("DRSTi/Create Water System")]
        public static void CreateWaterSystem()
        {
            var existing = Object.FindFirstObjectByType<WaterSystem>();
            if (existing != null)
            {
                Selection.activeObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                Debug.Log("[DRSTi] A Water System already exists in this scene - selected it.");
                return;
            }

            var terrainGo = GameObject.Find("terrain");
            if (terrainGo == null)
            {
                EditorUtility.DisplayDialog("DRSTi Water",
                    "No GameObject named 'terrain' was found in the open scene.\n\nCreate the Water System anyway and assign the terrain in its Inspector.", "OK");
            }

            // Terrain bounds.
            Bounds b = new Bounds(Vector3.zero, new Vector3(1000f, 10f, 1000f));
            bool hasBounds = false;
            if (terrainGo != null)
                foreach (var r in terrainGo.GetComponentsInChildren<Renderer>())
                {
                    if (!hasBounds) { b = r.bounds; hasBounds = true; } else b.Encapsulate(r.bounds);
                }

            int layer = terrainGo != null ? terrainGo.layer : 15;
            LayerMask mask = 1 << layer;
            float size = Mathf.Max(b.size.x, b.size.z);
            float relief = Mathf.Max(0.01f, b.size.y);

            // Starting sea level: just above the lowest 5% of the terrain (the flat sea floor in the DEM).
            float seaLevel = GuessSeaLevel(b, mask, relief);

            // Materials (saved as assets so they are included in the Quest build).
            Material waterMat = GetOrCreateWaterMaterial(size, relief);
            Material splashMat = GetOrCreateSplashMaterial();

            var go = new GameObject("Water System");
            go.transform.position = new Vector3(b.center.x, seaLevel, b.center.z);
            Undo.RegisterCreatedObjectUndo(go, "Create Water System");

            var ws = go.AddComponent<WaterSystem>();
            ws.terrain = terrainGo != null ? terrainGo.transform : null;
            ws.terrainLayers = mask;
            ws.waterMaterial = waterMat;
            ws.splashMaterial = splashMat;
            ws.tideAmplitude = Round(relief * 0.01f);
            ws.shoreRebuildStep = Round(relief * 0.0015f);
            ws.tidePeriodSeconds = 60f;

            Selection.activeObject = go;
            EditorSceneManager.MarkSceneDirty(go.scene);
            Debug.Log($"[DRSTi] Water System created. Sea level Y = {seaLevel:0.###} (move the object up/down to change it), " +
                      $"tide +/- {ws.tideAmplitude:0.###} m every {ws.tidePeriodSeconds:0} s. Save the scene to keep it.");
        }

        private static float GuessSeaLevel(Bounds b, LayerMask mask, float relief)
        {
            const int n = 96;
            var hs = new List<float>(n * n);
            Physics.SyncTransforms();
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    var o = new Vector3(Mathf.Lerp(b.min.x, b.max.x, (x + 0.5f) / n), b.max.y + 10f,
                                        Mathf.Lerp(b.min.z, b.max.z, (z + 0.5f) / n));
                    if (Physics.Raycast(o, Vector3.down, out RaycastHit h, b.size.y + 20f, mask, QueryTriggerInteraction.Ignore))
                        hs.Add(h.point.y);
                }
            if (hs.Count == 0) return b.min.y + relief * 0.02f;
            hs.Sort();
            float p5 = hs[Mathf.Clamp(hs.Count / 20, 0, hs.Count - 1)];
            return Round(p5 + relief * 0.01f);
        }

        private static Material GetOrCreateWaterMaterial(float size, float relief)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(WaterMatPath);
            if (m != null) return m;

            var shader = Shader.Find("DRSTi/Water");
            if (shader == null)
            {
                Debug.LogError("[DRSTi] Shader 'DRSTi/Water' not found. Is DRSTiWater.shader in the project?");
                return null;
            }
            EnsureFolder();
            m = new Material(shader) { name = "DRSTi Water" };
            // Shoreline sizes scaled to your terrain (all editable on the material afterwards).
            m.SetFloat("_DeepDistance", Round(size * 0.05f));
            m.SetFloat("_EdgeFade", Round(size * 0.0015f));
            m.SetFloat("_FoamWidth", Round(size * 0.005f));
            m.SetFloat("_SurfZone", Round(size * 0.03f));
            m.SetFloat("_BandSpacing", Round(size * 0.009f));
            m.SetFloat("_WaveLength", Round(size * 0.02f));
            m.SetFloat("_WaveHeight", Round(relief * 0.02f));
            AssetDatabase.CreateAsset(m, WaterMatPath);
            AssetDatabase.SaveAssets();
            return m;
        }

        private static Material GetOrCreateSplashMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(SplashMatPath);
            if (m != null) return m;

            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) return null;
            EnsureFolder();

            m = new Material(shader) { name = "DRSTi Water Splash" };
            // Transparent, alpha-blended, soft round particle.
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetColor("_BaseColor", Color.white);

            var tex = CreateSoftDotTexture();
            AssetDatabase.CreateAsset(m, SplashMatPath);
            AssetDatabase.AddObjectToAsset(tex, m);
            m.SetTexture("_BaseMap", tex);
            AssetDatabase.SaveAssets();
            return m;
        }

        private static Texture2D CreateSoftDotTexture()
        {
            const int s = 64;
            var t = new Texture2D(s, s, TextureFormat.RGBA32, true) { name = "Soft Dot", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            t.Apply(true);
            return t;
        }

        private static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/DRSTi")) AssetDatabase.CreateFolder("Assets", "DRSTi");
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/DRSTi", "Materials");
        }

        private static float Round(float v)
        {
            if (v == 0f) return 0f;
            float mag = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Abs(v))) - 2);
            return Mathf.Round(v / mag) * mag;
        }
    }
}
#endif
