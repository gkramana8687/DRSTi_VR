using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace DRSTi
{
    /// <summary>
    /// Sea with a beach shoreline, incoming surf and tides, made for Quest 3S.
    ///
    /// * The sea sits at THIS GameObject's Y position (set it in the Inspector). This script never moves
    ///   its own transform or any other object; the tide moves a hidden child "Water Surface".
    /// * At start it samples the terrain's height (raycasts) and builds a "distance to shore" texture,
    ///   so foam and incoming wave lines follow the real coastline. It is rebuilt as the tide rises/falls.
    /// * A flat collider at the water surface makes the trajectory line and missiles stop at the sea surface.
    ///
    /// Create it with the menu  DRSTi > Create Water System.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class WaterSystem : MonoBehaviour
    {
        public static WaterSystem Instance { get; private set; }

        [Header("Terrain")]
        [Tooltip("The terrain the sea surrounds.")]
        public Transform terrain;
        [Tooltip("Layer(s) of the terrain collider. Used to measure the ground height under the water.")]
        public LayerMask terrainLayers = 1 << 15;

        [Header("Tide (Play mode)")]
        public bool enableTide = true;
        [Tooltip("How far the sea rises above / falls below this object's Y position, metres.")]
        public float tideAmplitude = 0.2f;
        [Tooltip("Time for one full tide cycle (high - low - high), seconds. Real tides are ~12.4 h; use 30-120 s for training.")]
        public float tidePeriodSeconds = 60f;
        [Range(0f, 1f)] public float tidePhase = 0f;

        [Header("Surface")]
        [Tooltip("Material using the 'DRSTi/Water' shader. Colours, foam and waves are edited on the material.")]
        public Material waterMaterial;
        [Tooltip("Grid size of the water mesh (vertices per side). 160 is a good Quest value.")]
        [Range(16, 250)] public int meshResolution = 160;

        [Header("Water area (adjust manually)")]
        [Tooltip("Remove water in low inland areas that are not connected to the open sea at the terrain edge.")]
        public bool removeInlandWater = true;
        [Tooltip("Move the WEST edge (-X) of the water, metres. 0 = terrain edge, negative = trim water away, positive = extend past the terrain.")]
        public float edgeWest = 0f;
        [Tooltip("Move the EAST edge (+X) of the water, metres. 0 = terrain edge, negative = trim, positive = extend.")]
        public float edgeEast = 0f;
        [Tooltip("Move the SOUTH edge (-Z) of the water, metres. 0 = terrain edge, negative = trim, positive = extend.")]
        public float edgeSouth = 0f;
        [Tooltip("Move the NORTH edge (+Z) of the water, metres. 0 = terrain edge, negative = trim, positive = extend.")]
        public float edgeNorth = 0f;
        [Tooltip("Hide water closer than this to the land (metres). Use it to pull the waterline back off the beach.")]
        public float shorelineOffset = 0f;
        [Tooltip("Resolution of the shoreline texture. 256 is a good Quest value.")]
        [Range(64, 1024)] public int shoreResolution = 256;
        [Tooltip("Rebuild the shoreline when the sea level has changed by more than this (m).")]
        public float shoreRebuildStep = 0.01f;

        [Header("Wave sound")]
        [Tooltip("Play the sound of waves breaking on the beach (Play mode).")]
        public bool waveSound = true;
        [Tooltip("Optional: your own looping wave recording. If empty, a surf sound is generated in code.")]
        public AudioClip waveSoundClip;
        [Range(0f, 1f)] public float waveVolume = 0.6f;
        [Tooltip("Seconds between breaking waves in the generated sound.")]
        [Range(3f, 20f)] public float waveSoundPeriod = 8f;
        [Tooltip("Waves sound a little louder at high tide.")]
        public bool louderAtHighTide = true;

        [Header("Missile impacts")]
        [Tooltip("Add a collider at the water surface so trajectories and missiles stop at the sea surface.")]
        public bool waterStopsMissiles = true;
        [Tooltip("Particle material for splashes (created by the menu).")]
        public Material splashMaterial;
        public Color splashColor = new Color(0.92f, 0.96f, 1f, 0.9f);
        [Tooltip("Size multiplier for impact splashes.")]
        public float splashScale = 1f;

        public float CurrentSeaLevel => transform.position.y + TideOffset;
        public float TideOffset { get; private set; }

        // ---------------- internals ----------------
        private const int WaterLayer = 4; // Unity's built-in "Water" layer
        private Transform surface;
        private AudioSource waveSource;
        private AudioClip generatedWaveClip;
        private float generatedPeriod;
        private MeshFilter meshFilter;
        private MeshRenderer meshRenderer;
        private BoxCollider waterCollider;
        private Mesh mesh;
        private Texture2D shoreTex;
        private MaterialPropertyBlock mpb;

        private float[] heights;          // terrain height per shore texel (world Y)
        private bool[] waterMask;         // final water cells (after inland removal)
        private Rect rect;                // terrain rectangle in world XZ
        private int res;
        private float lastBakedLevel = float.NaN;
        private float lastRebuildTime = -999f;
        private Vector3 lastPos;

        private static readonly int ShoreTexId = Shader.PropertyToID("_ShoreTex");
        private static readonly int TerrainRectId = Shader.PropertyToID("_TerrainRect");

        // ============================================================
        private bool started;

        void OnEnable()
        {
            Instance = this;
            // In Play mode wait for Start, so the terrain collider is surely loaded before we sample it.
            if (!Application.isPlaying || started) Build();
        }

        void Start()
        {
            started = true;
            if (Application.isPlaying && surface == null) Build();
            if (Application.isPlaying) SetupWaveSound();
        }

        void OnDisable()
        {
            if (Instance == this) Instance = null;
            Cleanup();
        }

        void OnValidate()
        {
            // Rebuild in the editor when settings change (deferred: OnValidate can't create objects).
#if UNITY_EDITOR
            // Works in Edit and Play mode, so you can tune the water area live.
            UnityEditor.EditorApplication.delayCall += () => { if (this != null && isActiveAndEnabled && (!Application.isPlaying || started)) { Cleanup(); Build(); } };
#endif
        }

        void Update()
        {
            if (surface == null) return;

            // Tide: only in Play mode, applied to the hidden child (never to this transform).
            TideOffset = (Application.isPlaying && enableTide && tidePeriodSeconds > 0.01f)
                ? tideAmplitude * Mathf.Sin(2f * Mathf.PI * (Time.time / tidePeriodSeconds + tidePhase))
                : 0f;
            surface.localPosition = new Vector3(0f, TideOffset / Mathf.Max(1e-4f, transform.lossyScale.y), 0f);

            // Editor: re-sample the terrain if you moved the water object.
            if (!Application.isPlaying && transform.position != lastPos)
            {
                lastPos = transform.position;
                SampleTerrain();
                lastBakedLevel = float.NaN;
            }

            float level = CurrentSeaLevel;
            if (float.IsNaN(lastBakedLevel) ||
                (Mathf.Abs(level - lastBakedLevel) > shoreRebuildStep && Time.realtimeSinceStartup - lastRebuildTime > 0.5f))
                RebuildShore(level);

            ApplyProperties();
            UpdateWaveSound();
        }

        // ============================================================
        // Public helpers (used by targets and missiles)
        // ============================================================

        /// <summary>True if the ground at this XZ position is below the current sea level.</summary>
        public bool IsOverWater(Vector3 p)
        {
            if (heights == null) return false;
            if (!WaterArea().Contains(new Vector2(p.x, p.z))) return false;   // outside the water area
            if (!rect.Contains(new Vector2(p.x, p.z))) return true;           // open sea beyond the terrain
            if (waterMask != null)
            {
                int x = Mathf.Clamp((int)((p.x - rect.xMin) / rect.width * res), 0, res - 1);
                int z = Mathf.Clamp((int)((p.z - rect.yMin) / rect.height * res), 0, res - 1);
                return waterMask[z * res + x];
            }
            return TerrainHeight(p) < CurrentSeaLevel;
        }

        /// <summary>The water rectangle in world X/Z: the terrain area moved edge by edge with the Inspector values.</summary>
        public Rect WaterArea()
        {
            float xMin = rect.xMin - edgeWest, xMax = rect.xMax + edgeEast;
            float zMin = rect.yMin - edgeSouth, zMax = rect.yMax + edgeNorth;
            return Rect.MinMaxRect(Mathf.Min(xMin, xMax - 1f), Mathf.Min(zMin, zMax - 1f), xMax, zMax);
        }

        /// <summary>Flood-fills from water cells on the terrain border; any water not reached is inland and removed.</summary>
        private static void KeepOnlySeaConnected(bool[] water, int n)
        {
            var reached = new bool[water.Length];
            var queue = new System.Collections.Generic.Queue<int>();
            for (int k = 0; k < n; k++)
            {
                int[] edge = { k, (n - 1) * n + k, k * n, k * n + n - 1 };
                foreach (int i in edge)
                    if (water[i] && !reached[i]) { reached[i] = true; queue.Enqueue(i); }
            }
            if (queue.Count == 0) return; // sea doesn't touch the edge: keep everything

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % n, z = i / n;
                if (x > 0) Visit(i - 1);
                if (x < n - 1) Visit(i + 1);
                if (z > 0) Visit(i - n);
                if (z < n - 1) Visit(i + n);
            }
            for (int i = 0; i < water.Length; i++) water[i] = reached[i];

            void Visit(int j)
            {
                if (water[j] && !reached[j]) { reached[j] = true; queue.Enqueue(j); }
            }
        }

        public bool IsWaterCollider(Collider c)
        {
            return c != null && waterCollider != null && c == waterCollider;
        }

        /// <summary>White water plume where a missile hits the sea.</summary>
        public void SpawnSplash(Vector3 pos, float size)
        {
            float s = Mathf.Max(0.1f, size * 0.1f * splashScale); // size 10 (default explosion scale) -> 1
            var go = new GameObject("WaterSplash");
            go.transform.position = new Vector3(pos.x, CurrentSeaLevel, pos.z);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 0.6f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(14f * Mathf.Sqrt(s), 34f * Mathf.Sqrt(s));
            main.startSize = new ParticleSystem.MinMaxCurve(1.5f * s, 4.5f * s);
            main.startColor = splashColor;
            main.gravityModifier = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 300;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 160), new ParticleSystem.Burst(0.12f, 80) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = 2f * s;
            shape.rotation = new Vector3(-90f, 0f, 0f); // spray upwards

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.8f));

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            if (splashMaterial != null) r.sharedMaterial = splashMaterial;

            ps.Play();
            Destroy(go, 4f);
        }

        // ============================================================
        // Build
        // ============================================================
        private void Build()
        {
            if (terrain == null)
            {
                var t = GameObject.Find("terrain");
                if (t != null) terrain = t.transform;
            }
            if (terrain == null)
            {
                Debug.LogWarning("[WaterSystem] Assign the terrain in the Inspector.", this);
                return;
            }
            if (!TryGetTerrainRect(out rect, out _)) return;

            mpb ??= new MaterialPropertyBlock();
            CreateSurface();
            if (Application.isPlaying && started) SetupWaveSound();
            SampleTerrain();
            lastPos = transform.position;
            lastBakedLevel = float.NaN;
        }

        // ============================================================
        // Wave sound
        // ============================================================
        private void SetupWaveSound()
        {
            if (waveSource != null) return;
            var go = new GameObject("Wave Sound (generated)") { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
            go.transform.SetParent(transform, false);
            waveSource = go.AddComponent<AudioSource>();
            waveSource.loop = true;
            waveSource.playOnAwake = false;
            waveSource.spatialBlend = 0f;   // ambient: heard the same everywhere (works from the far overview)
            waveSource.dopplerLevel = 0f;
            waveSource.priority = 64;
            UpdateWaveSound();
        }

        private void UpdateWaveSound()
        {
            if (waveSource == null) return;

            AudioClip clip = waveSoundClip;
            if (clip == null)
            {
                if (generatedWaveClip == null || !Mathf.Approximately(generatedPeriod, waveSoundPeriod))
                {
                    if (generatedWaveClip != null) Destroy(generatedWaveClip);
                    generatedWaveClip = SurfAudio.Generate(waveSoundPeriod);
                    generatedPeriod = waveSoundPeriod;
                }
                clip = generatedWaveClip;
            }
            if (waveSource.clip != clip) { waveSource.clip = clip; if (waveSound) waveSource.Play(); }

            float tide = (louderAtHighTide && tideAmplitude > 1e-4f) ? Mathf.Clamp(TideOffset / tideAmplitude, -1f, 1f) : 0f;
            waveSource.volume = waveVolume * (0.85f + 0.15f * tide);

            if (waveSound && !waveSource.isPlaying) waveSource.Play();
            else if (!waveSound && waveSource.isPlaying) waveSource.Stop();
        }

        private void Cleanup()
        {
            if (surface != null) DestroyNow(surface.gameObject);
            if (mesh != null) DestroyNow(mesh);
            if (shoreTex != null) DestroyNow(shoreTex);
            if (waveSource != null) DestroyNow(waveSource.gameObject);
            waveSource = null;
            surface = null; mesh = null; shoreTex = null;
            heights = null;
        }

        private static void DestroyNow(Object o)
        {
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        private bool TryGetTerrainRect(out Rect r, out Bounds b)
        {
            r = default; b = default;
            bool has = false;
            foreach (var rend in terrain.GetComponentsInChildren<Renderer>())
            {
                if (!has) { b = rend.bounds; has = true; } else b.Encapsulate(rend.bounds);
            }
            if (!has) { Debug.LogWarning("[WaterSystem] Terrain has no renderer.", this); return false; }
            r = new Rect(b.min.x, b.min.z, b.size.x, b.size.z);
            return true;
        }

        private void CreateSurface()
        {
            var go = new GameObject("Water Surface (generated)");
            go.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
            go.layer = WaterLayer;
            surface = go.transform;
            surface.SetParent(transform, false);
            surface.localRotation = Quaternion.identity;
            surface.localScale = Vector3.one;

            meshFilter = go.AddComponent<MeshFilter>();
            meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            meshRenderer.sharedMaterial = waterMaterial;

            // Grid covering the terrain plus a margin of open sea, built in this object's local space.
            Rect area = WaterArea();
            float sx = Mathf.Max(1f, area.width);
            float sz = Mathf.Max(1f, area.height);
            Vector3 centreWS = new Vector3(area.center.x, transform.position.y, area.center.y);
            Vector3 centreLS = transform.InverseTransformPoint(centreWS);
            Vector3 ls = transform.lossyScale;
            float lx = sx / Mathf.Max(1e-4f, Mathf.Abs(ls.x));
            float lz = sz / Mathf.Max(1e-4f, Mathf.Abs(ls.z));

            int n = Mathf.Clamp(meshResolution, 16, 250);
            var verts = new Vector3[n * n];
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    verts[z * n + x] = new Vector3(centreLS.x + (x / (n - 1f) - 0.5f) * lx, 0f, centreLS.z + (z / (n - 1f) - 0.5f) * lz);

            var tris = new int[(n - 1) * (n - 1) * 6];
            int k = 0;
            for (int z = 0; z < n - 1; z++)
                for (int x = 0; x < n - 1; x++)
                {
                    int i = z * n + x;
                    tris[k++] = i; tris[k++] = i + n; tris[k++] = i + 1;
                    tris[k++] = i + 1; tris[k++] = i + n; tris[k++] = i + n + 1;
                }

            mesh = new Mesh { name = "DRSTi Water Grid", hideFlags = HideFlags.DontSave };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            // Generous bounds so the vertex waves never get culled.
            var bnd = mesh.bounds; bnd.Expand(new Vector3(0f, 50f, 0f)); mesh.bounds = bnd;
            meshFilter.sharedMesh = mesh;

            if (waterStopsMissiles)
            {
                waterCollider = go.AddComponent<BoxCollider>();
                float thick = 2f;
                waterCollider.center = new Vector3(centreLS.x, -thick * 0.5f / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), centreLS.z);
                waterCollider.size = new Vector3(lx, thick / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), lz);
            }
        }

        /// <summary>Measures the terrain height on a grid (batched raycasts, fast).</summary>
        private void SampleTerrain()
        {
            if (terrain == null || !TryGetTerrainRect(out rect, out Bounds b)) return;

            res = Mathf.Clamp(shoreResolution, 64, 1024);
            int count = res * res;
            heights = new float[count];

            Physics.SyncTransforms();
            var cmds = new NativeArray<RaycastCommand>(count, Allocator.TempJob);
            var hits = new NativeArray<RaycastHit>(count, Allocator.TempJob);
            var qp = new QueryParameters(terrainLayers, false, QueryTriggerInteraction.Ignore, false);
            float top = b.max.y + 10f;
            float len = b.size.y + 20f;
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    float wx = rect.xMin + (x + 0.5f) / res * rect.width;
                    float wz = rect.yMin + (z + 0.5f) / res * rect.height;
                    cmds[z * res + x] = new RaycastCommand(new Vector3(wx, top, wz), Vector3.down, qp, len);
                }
            RaycastCommand.ScheduleBatch(cmds, hits, 256, 1).Complete();

            float deep = b.min.y - 1000f;
            for (int i = 0; i < count; i++)
                heights[i] = hits[i].collider != null ? hits[i].point.y : deep;

            cmds.Dispose();
            hits.Dispose();

            if (shoreTex == null || shoreTex.width != res)
            {
                if (shoreTex != null) DestroyNow(shoreTex);
                var fmt = SystemInfo.SupportsTextureFormat(TextureFormat.RGHalf) ? TextureFormat.RGHalf : TextureFormat.RGBAHalf;
                shoreTex = new Texture2D(res, res, fmt, false, true)
                {
                    name = "DRSTi Shore Distance",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontSave
                };
            }
        }

        /// <summary>Builds the signed distance to the shoreline (metres, + water / - land) for the current sea level.</summary>
        private void RebuildShore(float level)
        {
            if (heights == null || shoreTex == null) return;
            lastBakedLevel = level;
            lastRebuildTime = Time.realtimeSinceStartup;

            int n = res;
            int count = n * n;
            float cx = rect.width / n, cz = rect.height / n;
            float diag = Mathf.Sqrt(cx * cx + cz * cz);
            const float INF = 1e9f;

            var water = new bool[count];
            for (int i = 0; i < count; i++) water[i] = heights[i] < level;
            if (removeInlandWater) KeepOnlySeaConnected(water, n);
            waterMask = water;

            // dToLand for water cells, dToWater for land cells (two-pass chamfer distance).
            var dist = new float[count];
            for (int i = 0; i < count; i++) dist[i] = INF;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    bool w = water[i];
                    if ((x > 0 && water[i - 1] != w) || (x < n - 1 && water[i + 1] != w) ||
                        (z > 0 && water[i - n] != w) || (z < n - 1 && water[i + n] != w))
                        dist[i] = 0.5f * Mathf.Min(cx, cz); // cell touching the shoreline
                }

            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    float d = dist[i];
                    if (x > 0) d = Mathf.Min(d, dist[i - 1] + cx);
                    if (z > 0)
                    {
                        d = Mathf.Min(d, dist[i - n] + cz);
                        if (x > 0) d = Mathf.Min(d, dist[i - n - 1] + diag);
                        if (x < n - 1) d = Mathf.Min(d, dist[i - n + 1] + diag);
                    }
                    dist[i] = d;
                }
            for (int z = n - 1; z >= 0; z--)
                for (int x = n - 1; x >= 0; x--)
                {
                    int i = z * n + x;
                    float d = dist[i];
                    if (x < n - 1) d = Mathf.Min(d, dist[i + 1] + cx);
                    if (z < n - 1)
                    {
                        d = Mathf.Min(d, dist[i + n] + cz);
                        if (x < n - 1) d = Mathf.Min(d, dist[i + n + 1] + diag);
                        if (x > 0) d = Mathf.Min(d, dist[i + n - 1] + diag);
                    }
                    dist[i] = d;
                }

            float maxD = Mathf.Max(rect.width, rect.height) * 4f; // no shoreline at all -> treat as open sea / dry land
            var px = new Color[count];
            for (int i = 0; i < count; i++)
            {
                float d = Mathf.Min(dist[i], maxD);
                float signed = (water[i] ? d : -d) - shorelineOffset;
                px[i] = new Color(heights[i], signed, 0f, 1f);
            }
            shoreTex.SetPixels(px);
            shoreTex.Apply(false, false);
        }

        private void ApplyProperties()
        {
            if (meshRenderer == null || shoreTex == null) return;
            if (meshRenderer.sharedMaterial != waterMaterial) meshRenderer.sharedMaterial = waterMaterial;
            mpb ??= new MaterialPropertyBlock();
            meshRenderer.GetPropertyBlock(mpb);
            mpb.SetTexture(ShoreTexId, shoreTex);
            mpb.SetVector(TerrainRectId, new Vector4(rect.xMin, rect.yMin, rect.width, rect.height));
            meshRenderer.SetPropertyBlock(mpb);
        }

        private float TerrainHeight(Vector3 p)
        {
            float u = (p.x - rect.xMin) / rect.width * res - 0.5f;
            float v = (p.z - rect.yMin) / rect.height * res - 0.5f;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, res - 1), z0 = Mathf.Clamp(Mathf.FloorToInt(v), 0, res - 1);
            int x1 = Mathf.Min(x0 + 1, res - 1), z1 = Mathf.Min(z0 + 1, res - 1);
            float fx = Mathf.Clamp01(u - x0), fz = Mathf.Clamp01(v - z0);
            float a = Mathf.Lerp(heights[z0 * res + x0], heights[z0 * res + x1], fx);
            float c = Mathf.Lerp(heights[z1 * res + x0], heights[z1 * res + x1], fx);
            return Mathf.Lerp(a, c, fz);
        }
    }

    /// <summary>Generates a seamless looping "waves breaking on a beach" sound (no audio file needed).</summary>
    public static class SurfAudio
    {
        public static AudioClip Generate(float period)
        {
            const int rate = 22050;
            const int wavesPerLoop = 3;
            period = Mathf.Clamp(period, 3f, 20f);
            float loopLen = period * wavesPerLoop;
            int n = Mathf.RoundToInt(loopLen * rate);
            int fade = rate;                          // 1 s crossfade for a seamless loop
            int total = n + fade;
            var raw = new float[total];
            var rng = new System.Random(4242);

            // Two noise colours: a deep rumble (brown-ish) and a bright hiss (the foam washing up).
            float lp1 = 0f, lp2 = 0f, hpPrev = 0f, hpOut = 0f, brown = 0f;
            float[] amp = { 1f, 0.8f, 0.92f };
            for (int i = 0; i < total; i++)
            {
                float t = (float)i / rate;
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);

                brown = Mathf.Clamp(brown + w * 0.02f, -1f, 1f) * 0.999f;
                lp1 += 0.08f * (w - lp1);
                lp2 += 0.08f * (lp1 - lp2);
                hpOut = 0.97f * (hpOut + w - hpPrev);
                hpPrev = w;

                // Position inside the current wave (0..1) and which wave it is.
                float tl = t % loopLen;
                int wi = Mathf.Min(wavesPerLoop - 1, (int)(tl / period));
                float ph = (tl - wi * period) / period;
                float a = amp[wi];

                // Swell builds, breaks at ~45 %, then the wash runs up and fades.
                float swell = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.45f, ph)) * (1f - Mathf.InverseLerp(0.45f, 0.6f, ph) * 0.6f);
                float crash = ph < 0.45f ? 0f : Mathf.Exp(-(ph - 0.45f) * 9f);
                float wash = ph < 0.45f ? 0f : Mathf.Exp(-(ph - 0.45f) * 3.2f) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.55f, ph));

                float low = (lp2 * 2.2f + brown * 0.6f) * (0.25f + 0.55f * swell + 0.6f * crash);
                float high = hpOut * (0.05f + 0.55f * crash + 0.35f * wash);
                raw[i] = (low + high) * a * 0.6f + brown * 0.08f; // constant distant surf bed
            }

            // Crossfade the tail into the head so the loop has no click.
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = raw[i];
            for (int i = 0; i < fade; i++)
            {
                float k = (float)i / fade;
                data[i] = raw[i] * k + raw[n + i] * (1f - k);
            }

            float peak = 0f;
            for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float norm = peak > 0f ? 0.9f / peak : 1f;
            for (int i = 0; i < n; i++) data[i] *= norm;

            var clip = AudioClip.Create("SyntheticSurf", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
