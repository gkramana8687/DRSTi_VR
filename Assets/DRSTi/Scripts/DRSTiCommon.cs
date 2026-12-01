using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;

namespace DRSTi
{
    /// <summary>Everything known about one shot, from firing to scoring. Logged to CSV.</summary>
    public class ShotRecord
    {
        public int id;
        public float fireTime;
        public float timeSincePrevShot;
        public float yaw;
        public float elevation;
        public float rangeSet;
        public float apexSet;
        public float launchSpeed;
        public float predictedTof;
        public Vector3 launchPos;
        public Vector3 predictedImpact;
        public bool hasPrediction;

        public bool impacted;
        public Vector3 impactPos;
        public float impactTime;
        public float actualTof = -1f;

        public int targetId = -1;
        public Vector3 targetPos;
        public float targetRange = -1f;
        public float missDistance = -1f;
        public string result = "";
        public int points;
        public int totalScore;
        public string tideSignal = "";   // Green / Amber / Red when the missile was fired
        public float tideOffset;          // sea level above/below mean at launch (m)
    }

    public static class MatUtil
    {
        public static Material Make(Color c, bool unlit)
        {
            Shader s = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find(unlit ? "Sprites/Default" : "Standard");
            if (s == null) s = Shader.Find("Unlit/Color");
            var m = new Material(s) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            return m;
        }
    }

    public static class Geo
    {
        /// <summary>Compass bearing (0 = +Z, clockwise) from a to b, in degrees.</summary>
        public static float Bearing(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
        }

        public static float Horizontal(Vector3 a, Vector3 b)
        {
            a.y = 0f; b.y = 0f;
            return Vector3.Distance(a, b);
        }
    }

    /// <summary>Camera framings shared by the VR impact monitor and the instructor screen.</summary>
    public static class Framing
    {
        public static Pose Missile(Rigidbody rb)
        {
            Vector3 v = rb.linearVelocity;
            Vector3 dir = v.sqrMagnitude > 1f ? v.normalized : rb.transform.forward;
            Vector3 pos = rb.position - dir * 45f + Vector3.up * 12f;
            return new Pose(pos, Quaternion.LookRotation(rb.position + dir * 25f - pos));
        }

        public static Pose Area(Vector3 launcher, Vector3 focus, float distance = 380f, float height = 170f)
        {
            Vector3 toFocus = focus - launcher; toFocus.y = 0f;
            Vector3 back = toFocus.sqrMagnitude > 1f ? -toFocus.normalized : Vector3.back;
            Vector3 side = Vector3.Cross(Vector3.up, back);
            Vector3 pos = focus + back * distance + side * distance * 0.35f + Vector3.up * height;
            return new Pose(pos, Quaternion.LookRotation(focus - pos));
        }

        public static Pose Battery(VRMissileLauncher l)
        {
            Quaternion yaw = Quaternion.Euler(0f, l.Yaw, 0f);
            Vector3 p = l.transform.position;
            Vector3 pos = p + yaw * new Vector3(-10f, 14f, -38f);
            return new Pose(pos, Quaternion.LookRotation(p + yaw * Vector3.forward * 60f + Vector3.up * 8f - pos));
        }

        public static Pose Map(VRMissileLauncher l, Vector3 focus)
        {
            Vector3 a = l.transform.position;
            Vector3 c = (a + focus) * 0.5f;
            float span = Geo.Horizontal(a, focus);
            float h = Mathf.Max(600f, span * 1.25f);
            Quaternion yaw = Quaternion.Euler(0f, l.Yaw, 0f);
            return new Pose(c + Vector3.up * h, Quaternion.LookRotation(Vector3.down, yaw * Vector3.forward));
        }

        /// <summary>Automatic: chase the missile, then show the impact, otherwise watch the target area.</summary>
        public static Pose Auto(VRMissileLauncher l, out string label)
        {
            if (l.ActiveMissileBody != null)
            {
                label = "MISSILE CHASE";
                return Missile(l.ActiveMissileBody);
            }
            var last = l.LastShot;
            if (last != null && last.impacted && Time.time - last.impactTime < 6f)
            {
                label = "IMPACT";
                return Area(l.LaunchPosition, last.impactPos, 300f, 140f);
            }
            label = "TARGET AREA";
            return Area(l.LaunchPosition, FocusPoint(l));
        }

        public static Vector3 FocusPoint(VRMissileLauncher l)
        {
            var t = l.Range != null ? l.Range.SelectedTarget : null;
            if (t != null) return t.position;
            return l.PredictedImpact;
        }
    }

    /// <summary>Builds the fire-control read-out text (TextMeshPro rich text).</summary>
    public static class HudText
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static string Build(VRMissileLauncher l, bool showPredictedError)
        {
            var sb = new StringBuilder(512);
            var r = l.Range;

            string status;
            if (l.ActiveMissileBody != null) status = "<color=#FFB040>MISSILE IN FLIGHT</color>";
            else if (l.ReloadRemaining > 0f) status = string.Format(C, "<color=#FF6060>RELOADING {0:0.0} s</color>", l.ReloadRemaining);
            else if (l.IsAiming) status = "<color=#80FF80>AIMING  -  " + l.FireHint + "</color>";
            else status = "<color=#A0A0A0>READY  -  " + l.AimHint + "</color>";

            sb.Append("<b>DRSTi FIRE CONTROL</b>   ").Append(status).Append('\n');
            var tide = TideAlarm.Instance;
            if (tide != null && tide.HoldFire)
                sb.Append("<color=#FF4040><b>HIGH TIDE - HOLD FIRE</b></color>").Append(tide.blockFiringAtHighTide ? "  (firing locked)" : "").Append('\n');
            sb.AppendFormat(C, "AZ {0:000.0} deg    EL {1:0.0} deg\n", l.Yaw, l.ElevationDeg);
            sb.AppendFormat(C, "RANGE SET {0:0} m    APEX {1:0} m\n", l.RangeSet, l.ApexSet);
            sb.AppendFormat(C, "V0 {0:0} m/s    TOF {1:0.0} s\n", l.LaunchSpeed, l.PredictedTOF);

            Vector3 lp = l.LaunchPosition;
            if (l.HasPredictedImpact)
                sb.AppendFormat(C, "PRED. IMPACT  RNG {0:0} m  AZ {1:000.0}\n",
                    Geo.Horizontal(lp, l.PredictedImpact), Geo.Bearing(lp, l.PredictedImpact));
            else
                sb.Append("PRED. IMPACT  --\n");

            var t = r != null ? r.SelectedTarget : null;
            if (t != null)
            {
                sb.AppendFormat(C, "<color=#FF8080>TARGET T{0}  AZ {1:000.0}  RNG {2:0} m  dH {3:+0;-0;0} m</color>\n",
                    t.id, Geo.Bearing(lp, t.position), Geo.Horizontal(lp, t.position), t.position.y - lp.y);
                if (showPredictedError && l.HasPredictedImpact)
                {
                    float err = Geo.Horizontal(l.PredictedImpact, t.position);
                    string col = err <= r.directHitRadius ? "#60FF60" : err <= r.nearMissRadius ? "#FFE060" : "#FF8080";
                    sb.AppendFormat(C, "PRED. ERROR <color={0}>{1:0} m</color>\n", col, err);
                }
            }

            var rb = l.ActiveMissileBody;
            if (rb != null && l.ActiveShot != null)
            {
                sb.AppendFormat(C, "MISSILE T+{0:0.0} s  ALT {1:0} m  SPD {2:0} m/s  DR {3:0} m\n",
                    Time.time - l.ActiveShot.fireTime, rb.position.y - l.ActiveShot.launchPos.y,
                    rb.linearVelocity.magnitude, Geo.Horizontal(l.ActiveShot.launchPos, rb.position));
            }

            var last = l.LastShot;
            if (last != null)
            {
                string col = last.result == "DIRECT HIT" ? "#60FF60" : last.result == "NEAR MISS" ? "#FFE060" : "#FF8080";
                if (last.missDistance >= 0f)
                    sb.AppendFormat(C, "LAST: <color={0}>{1}</color>  {2:0} m  (+{3})\n", col, last.result, last.missDistance, last.points);
                else
                    sb.AppendFormat(C, "LAST: <color={0}>{1}</color>\n", col, last.result);
            }

            if (r != null)
                sb.AppendFormat(C, "<b>SCORE {0}</b>   SHOTS {1}  HITS {2}  NEAR {3}  MEAN MISS {4:0} m",
                    r.TotalScore, r.Shots, r.DirectHits, r.NearMisses, r.MeanMissDistance);

            return sb.ToString();
        }
    }

    /// <summary>Missile parameter read-outs (wrist panel and flight tag).</summary>
    public static class MissileParams
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        public const float SpeedOfSound = 343f;

        public static string Panel(VRMissileLauncher l)
        {
            var sb = new StringBuilder(512);
            sb.Append("<b>MISSILE PARAMETERS</b>\n");
            sb.Append("<color=#A0C8FF>-- Firing solution --</color>\n");
            sb.AppendFormat(C, "Elevation      {0,6:0.0} deg\n", l.ElevationDeg);
            sb.AppendFormat(C, "Azimuth        {0,6:000.0} deg\n", l.Yaw);
            sb.AppendFormat(C, "Range          {0,6:0} m\n", l.RangeSet);
            sb.AppendFormat(C, "Apex height    {0,6:0} m\n", l.ApexSet);
            sb.AppendFormat(C, "Launch speed   {0,6:0} m/s  (M {1:0.00})\n", l.LaunchSpeed, l.LaunchSpeed / SpeedOfSound);
            sb.AppendFormat(C, "Time of flight {0,6:0.0} s\n", l.PredictedTOF);

            var rb = l.ActiveMissileBody;
            var shot = l.ActiveShot;
            if (rb != null && shot != null)
            {
                Vector3 v = rb.linearVelocity;
                float spd = v.magnitude;
                float fpa = Mathf.Atan2(v.y, new Vector2(v.x, v.z).magnitude) * Mathf.Rad2Deg;
                float toGo = shot.hasPrediction ? Geo.Horizontal(rb.position, shot.predictedImpact) : -1f;
                sb.Append("<color=#FFB040>-- In flight --</color>\n");
                sb.AppendFormat(C, "T+             {0,6:0.0} s\n", Time.time - shot.fireTime);
                sb.AppendFormat(C, "Altitude       {0,6:0} m\n", rb.position.y - shot.launchPos.y);
                sb.AppendFormat(C, "Speed          {0,6:0} m/s  (M {1:0.00})\n", spd, spd / SpeedOfSound);
                sb.AppendFormat(C, "Flight angle   {0,6:+0.0;-0.0} deg\n", fpa);
                sb.AppendFormat(C, "Downrange      {0,6:0} m\n", Geo.Horizontal(shot.launchPos, rb.position));
                if (toGo >= 0f) sb.AppendFormat(C, "To impact      {0,6:0} m\n", toGo);
            }
            else if (l.LastShot != null)
            {
                var s = l.LastShot;
                sb.Append("<color=#C0C0C0>-- Last shot --</color>\n");
                sb.AppendFormat(C, "Result  {0}\n", s.result);
                if (s.missDistance >= 0f) sb.AppendFormat(C, "Miss    {0:0} m   +{1} pts\n", s.missDistance, s.points);
                sb.AppendFormat(C, "Flight  {0:0.0} s\n", s.actualTof);
            }
            else
            {
                sb.Append("<color=#C0C0C0>No missile in flight</color>\n");
            }
            return sb.ToString();
        }

        public static string Tag(Rigidbody rb, ShotRecord shot)
        {
            Vector3 v = rb.linearVelocity;
            return string.Format(C, "T+{0:0.0}s\nALT {1:0} m\nSPD {2:0} m/s",
                Time.time - shot.fireTime, rb.position.y - shot.launchPos.y, v.magnitude);
        }
    }

    /// <summary>Floating label next to a missile in flight (T+, altitude, speed); stays readable at distance.</summary>
    public class MissileTag : MonoBehaviour
    {
        private Rigidbody rb;
        private ShotRecord shot;
        private TextMeshPro tmp;

        public static void Create(Transform missile, Rigidbody rb, ShotRecord shot, VRMissileLauncher l)
        {
            var root = new GameObject("MissileTag") { layer = MapSymbol.Layer };
            root.transform.SetParent(missile, false);
            var ms = root.AddComponent<MapSymbol>();
            ms.sizePerMeter = l.pinSizePerMeter * 0.8f;
            ms.hideCloserThan = 150f;

            var label = new GameObject("Text") { layer = MapSymbol.Layer };
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            label.transform.localScale = Vector3.one * 0.05f;
            var t = label.AddComponent<TextMeshPro>();
            t.fontSize = 100f;
            t.alignment = TextAlignmentOptions.Bottom;
            t.color = new Color(1f, 0.75f, 0.3f);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.rectTransform.sizeDelta = new Vector2(80f, 40f);
            label.AddComponent<Billboard>();

            var tag = root.AddComponent<MissileTag>();
            tag.rb = rb;
            tag.shot = shot;
            tag.tmp = t;
        }

        void Update()
        {
            if (rb == null || tmp == null) return;
            tmp.text = MissileParams.Tag(rb, shot);
        }
    }

    /// <summary>
    /// Finds the headset camera reliably: the XR Origin's camera first, then the "MainCamera"-tagged
    /// camera, then any enabled camera that renders to the display.
    /// </summary>
    public static class HmdCamera
    {
        private static Camera cached;

        public static Camera Get()
        {
            if (cached != null && cached.isActiveAndEnabled) return cached;
            cached = null;

            var origin = Object.FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (origin != null && origin.Camera != null && origin.Camera.isActiveAndEnabled) return cached = origin.Camera;
            if (Camera.main != null) return cached = Camera.main;
            foreach (var c in Camera.allCameras)
                if (c.targetTexture == null && c.stereoTargetEye != StereoTargetEyeMask.None) return cached = c;
            return null;
        }
    }

    /// <summary>Keeps a world-space label turned towards the main (XR) camera.</summary>
    public class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var cam = HmdCamera.Get();
            if (cam == null) return;
            Vector3 d = transform.position - cam.transform.position;
            if (d.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(d);
        }
    }

    /// <summary>
    /// A marker that keeps a constant apparent size: its world size grows with the distance to the
    /// headset camera, so the battery, targets and missile stay visible from the terrain overview.
    /// Lives on its own layer so close-up cameras (impact monitor) can hide it.
    /// </summary>
    public class MapSymbol : MonoBehaviour
    {
        public const int Layer = 31;
        public float sizePerMeter = 0.025f;
        public float minWorldSize = 0f;
        [Tooltip("Hide when the camera is closer than this (m), so close views stay clean.")]
        public float hideCloserThan = 300f;

        private Renderer[] rends;

        public static float ViewDistance(Vector3 p)
        {
            var cam = HmdCamera.Get();
            return cam != null ? Vector3.Distance(cam.transform.position, p) : 0f;
        }

        void Start() { rends = GetComponentsInChildren<Renderer>(true); }

        void LateUpdate()
        {
            float d = ViewDistance(transform.position);
            bool show = d >= hideCloserThan;
            if (rends != null) foreach (var r in rends) if (r != null) r.enabled = show;
            if (!show) return;

            float s = Mathf.Max(minWorldSize, d * sizePerMeter);
            Vector3 ps = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            transform.localScale = new Vector3(s / Mathf.Max(1e-4f, Mathf.Abs(ps.x)),
                                               s / Mathf.Max(1e-4f, Mathf.Abs(ps.y)),
                                               s / Mathf.Max(1e-4f, Mathf.Abs(ps.z)));
            transform.rotation = Quaternion.identity; // stay upright even on a tilting parent
        }

        private static GameObject Part(PrimitiveType type, Transform parent, Material m, Vector3 pos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(go.GetComponent<Collider>()); // no colliders on markers
            go.layer = Layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        private static MapSymbol Root(Transform parent, string name, float sizePerMeter)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            var ms = go.AddComponent<MapSymbol>();
            ms.sizePerMeter = sizePerMeter;
            return ms;
        }

        /// <summary>A map pin (stem + ball) standing on the parent's position. Height = 1 symbol unit.</summary>
        public static MapSymbol CreatePin(Transform parent, Color c, float sizePerMeter, string name)
        {
            var ms = Root(parent, name, sizePerMeter);
            var m = MatUtil.Make(c, true);
            Part(PrimitiveType.Cylinder, ms.transform, m, new Vector3(0f, 0.5f, 0f), new Vector3(0.05f, 0.5f, 0.05f));
            Part(PrimitiveType.Sphere, ms.transform, m, new Vector3(0f, 1f, 0f), Vector3.one * 0.3f);
            return ms;
        }

        /// <summary>A ball centred on the parent (e.g. the missile in flight).</summary>
        public static MapSymbol CreateBall(Transform parent, Color c, float sizePerMeter, string name)
        {
            var ms = Root(parent, name, sizePerMeter);
            Part(PrimitiveType.Sphere, ms.transform, MatUtil.Make(c, true), Vector3.zero, Vector3.one);
            return ms;
        }

        /// <summary>A short expanding flash at an impact point, visible from the overview.</summary>
        public static void CreateFlash(Vector3 pos, float sizePerMeter)
        {
            var ms = Root(null, "ImpactFlash", sizePerMeter);
            ms.transform.position = pos;
            Part(PrimitiveType.Sphere, ms.transform, MatUtil.Make(new Color(1f, 0.75f, 0.2f), true), Vector3.zero, Vector3.one);
            ms.gameObject.AddComponent<FlashPulse>();
        }
    }

    /// <summary>Grows then shrinks a flash marker, then removes it.</summary>
    public class FlashPulse : MonoBehaviour
    {
        public float duration = 1.6f;
        private float t0;
        private Transform ball;

        void Start() { t0 = Time.time; ball = transform.childCount > 0 ? transform.GetChild(0) : null; }

        void LateUpdate()
        {
            float u = (Time.time - t0) / duration;
            if (u >= 1f) { Destroy(gameObject); return; }
            float k = u < 0.15f ? u / 0.15f : 1f - (u - 0.15f) / 0.85f;
            if (ball != null) ball.localScale = Vector3.one * Mathf.Max(0.001f, k);
        }
    }
}
