using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace DRSTi
{
    public class TrainingTarget
    {
        public int id;
        public GameObject root;
        public Vector3 position;
        public bool alive = true;
    }

    /// <summary>
    /// Places targets on the terrain down-range of the battery and scores each impact
    /// by its horizontal miss distance to the nearest target.
    /// </summary>
    public class TargetRange : MonoBehaviour
    {
        public VRMissileLauncher launcher;

        [Header("Targets")]
        public int targetCount = 3;
        public float minTargetRange = 600f;
        public float maxTargetRange = 3000f;
        [Tooltip("Targets are placed within +/- this angle of the battery's initial heading.")]
        public float sectorHalfAngle = 35f;
        public float minSeparation = 250f;
        public float respawnDelay = 4f;
        public float beaconHeight = 60f;

        [Header("Scoring")]
        public float directHitRadius = 15f;
        public float nearMissRadius = 50f;
        public int directHitPoints = 100;
        public int nearMissMaxPoints = 50;

        public readonly List<TrainingTarget> Targets = new List<TrainingTarget>();
        public int TotalScore { get; private set; }
        public int Shots { get; private set; }
        public int DirectHits { get; private set; }
        public int NearMisses { get; private set; }
        public float MeanMissDistance => missCount > 0 ? sumMiss / missCount : 0f;

        private float sumMiss;
        private int missCount;
        private int nextId = 1;
        private float baseYaw;
        private Vector3 origin;
        private Material bodyMat, beaconMat, hitRingMat, nearRingMat, deadMat;

        void Start()
        {
            if (launcher == null) launcher = GetComponent<VRMissileLauncher>();
            origin = launcher.transform.position;
            baseYaw = launcher.Yaw;
            minTargetRange = Mathf.Max(minTargetRange, launcher.minRange);
            maxTargetRange = Mathf.Min(maxTargetRange, launcher.maxRange * 0.95f);

            bodyMat = MatUtil.Make(new Color(0.28f, 0.32f, 0.18f), false);
            deadMat = MatUtil.Make(new Color(0.08f, 0.08f, 0.08f), false);
            beaconMat = MatUtil.Make(new Color(1f, 0.15f, 0.1f), true);
            hitRingMat = MatUtil.Make(new Color(1f, 0.2f, 0.2f), true);
            nearRingMat = MatUtil.Make(new Color(1f, 0.85f, 0.2f), true);

            for (int i = 0; i < targetCount; i++) SpawnTarget();
        }

        /// <summary>The live target closest to where the launcher is currently pointing.</summary>
        public TrainingTarget SelectedTarget
        {
            get
            {
                TrainingTarget best = null;
                float bd = float.MaxValue;
                Vector3 lp = launcher.LaunchPosition;
                foreach (var t in Targets)
                {
                    if (!t.alive) continue;
                    float d = Mathf.Abs(Mathf.DeltaAngle(launcher.Yaw, Geo.Bearing(lp, t.position)));
                    if (d < bd) { bd = d; best = t; }
                }
                return best;
            }
        }

        public void Score(ShotRecord s)
        {
            Shots++;
            TrainingTarget best = null;
            float bd = float.MaxValue;
            foreach (var t in Targets)
            {
                if (!t.alive) continue;
                float d = Geo.Horizontal(s.impactPos, t.position);
                if (d < bd) { bd = d; best = t; }
            }

            if (best == null)
            {
                s.result = "NO TARGET";
                s.points = 0;
            }
            else
            {
                s.targetId = best.id;
                s.targetPos = best.position;
                s.targetRange = Geo.Horizontal(s.launchPos, best.position);
                s.missDistance = bd;
                sumMiss += bd;
                missCount++;

                if (bd <= directHitRadius)
                {
                    s.result = "DIRECT HIT";
                    s.points = directHitPoints;
                    DirectHits++;
                    Kill(best);
                }
                else if (bd <= nearMissRadius)
                {
                    float k = 1f - (bd - directHitRadius) / Mathf.Max(0.01f, nearMissRadius - directHitRadius);
                    s.result = "NEAR MISS";
                    s.points = Mathf.RoundToInt(10 + (nearMissMaxPoints - 10) * k);
                    NearMisses++;
                }
                else
                {
                    s.result = "MISS";
                    s.points = 0;
                }
            }

            TotalScore += s.points;
            s.totalScore = TotalScore;
        }

        /// <summary>Removes all targets and places a fresh set.</summary>
        public void RespawnAll()
        {
            foreach (var t in Targets) if (t.root != null) Destroy(t.root);
            Targets.Clear();
            for (int i = 0; i < targetCount; i++) SpawnTarget();
        }

        public void ResetScore()
        {
            TotalScore = Shots = DirectHits = NearMisses = 0;
            sumMiss = 0f;
            missCount = 0;
        }

        private void Kill(TrainingTarget t)
        {
            t.alive = false;
            if (t.root != null)
            {
                foreach (Transform c in t.root.transform)
                {
                    if (c.name == "Body")
                    {
                        c.GetComponent<Renderer>().sharedMaterial = deadMat;
                        c.rotation *= Quaternion.Euler(0f, 0f, 18f);
                    }
                    else c.gameObject.SetActive(false);
                }
            }
            StartCoroutine(RespawnLater(t));
        }

        private IEnumerator RespawnLater(TrainingTarget t)
        {
            yield return new WaitForSeconds(respawnDelay);
            if (t.root != null) Destroy(t.root);
            Targets.Remove(t);
            SpawnTarget();
        }

        private void SpawnTarget()
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                float az = baseYaw + Random.Range(-sectorHalfAngle, sectorHalfAngle);
                float r = Random.Range(minTargetRange, maxTargetRange);
                Vector3 p = origin + Quaternion.Euler(0f, az, 0f) * Vector3.forward * r;
                if (!launcher.GroundHeightAt(p, out float y)) continue;
                if (WaterSystem.Instance != null && WaterSystem.Instance.IsOverWater(p)) continue; // targets stay on land
                p.y = y;

                bool tooClose = false;
                foreach (var t in Targets)
                    if (t.alive && Geo.Horizontal(t.position, p) < minSeparation) { tooClose = true; break; }
                if (tooClose) continue;

                Targets.Add(Build(p));
                return;
            }
            Debug.LogWarning("[TargetRange] Could not find a place on the terrain for a new target.");
        }

        private TrainingTarget Build(Vector3 p)
        {
            int id = nextId++;
            var root = new GameObject("Target T" + id);
            root.transform.position = p;

            // Vehicle-sized body (8 x 2.5 x 4 m).
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 1.25f, 0f);
            body.transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            body.transform.localScale = new Vector3(4f, 2.5f, 8f);
            body.GetComponent<Renderer>().sharedMaterial = bodyMat;

            // Tall beacon so the target can be found at km range.
            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "Beacon";
            Destroy(beacon.GetComponent<Collider>());
            beacon.transform.SetParent(root.transform, false);
            beacon.transform.localPosition = new Vector3(0f, beaconHeight * 0.5f, 0f);
            beacon.transform.localScale = new Vector3(1.5f, beaconHeight * 0.5f, 1.5f);
            var br = beacon.GetComponent<Renderer>();
            br.sharedMaterial = beaconMat;
            br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Scoring rings on the ground.
            Ring(root.transform, "HitRing", directHitRadius, 1.0f, hitRingMat);
            Ring(root.transform, "NearRing", nearMissRadius, 1.5f, nearRingMat);

            // Label above the beacon.
            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(root.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, beaconHeight + 12f, 0f);
            var tmp = labelGo.AddComponent<TextMeshPro>();
            tmp.text = "T" + id;
            tmp.fontSize = 120f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(1f, 0.4f, 0.3f);
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(60f, 20f);
            labelGo.AddComponent<Billboard>();

            // Overview pin + label that stay readable from far away.
            if (launcher.scaleMarkersWithDistance)
            {
                var pin = MapSymbol.CreatePin(root.transform, new Color(1f, 0.15f, 0.1f), launcher.pinSizePerMeter, "TargetPin");
                var pinLabel = new GameObject("PinLabel") { layer = MapSymbol.Layer };
                pinLabel.transform.SetParent(pin.transform, false);
                pinLabel.transform.localPosition = new Vector3(0f, 1.35f, 0f);
                pinLabel.transform.localScale = Vector3.one * 0.06f;
                var pt = pinLabel.AddComponent<TextMeshPro>();
                pt.text = "T" + id;
                pt.fontSize = 120f;
                pt.alignment = TextAlignmentOptions.Center;
                pt.color = new Color(1f, 0.45f, 0.35f);
                pt.textWrappingMode = TextWrappingModes.NoWrap;
                pt.rectTransform.sizeDelta = new Vector2(60f, 20f);
                pinLabel.AddComponent<Billboard>();
            }

            return new TrainingTarget { id = id, root = root, position = p, alive = true };
        }

        private void Ring(Transform parent, string name, float radius, float width, Material mat)
        {
            const int seg = 64;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.positionCount = seg;
            lr.widthMultiplier = width;
            lr.sharedMaterial = mat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Vector3 c = parent.position;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                Vector3 q = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                q.y = launcher.GroundHeightAt(q, out float gy) ? gy + 0.6f : c.y + 0.6f; // follow the ground
                lr.SetPosition(i, q);
            }
        }
    }
}
