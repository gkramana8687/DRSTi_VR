using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DRSTi
{
    /// <summary>
    /// Tide firing signal, shown at the top-right of the headset view:
    ///   RED    (flashing) = HIGH TIDE - HOLD FIRE
    ///   AMBER             = tide approaching the hold-fire level - prepare to hold
    ///   GREEN             = LOW TIDE - CLEAR TO FIRE
    /// The state comes from the Water System's tide. Each shot records the signal it was fired under,
    /// and optionally the launcher refuses to fire while the signal is red.
    ///
    /// Added automatically to the Water System when Play starts; add it yourself (to the Water System
    /// object) to change its settings in the Inspector. If the scene has an object named "tidesignal",
    /// its Image is coloured and its text (if any) shows the message; otherwise a panel is created.
    /// </summary>
    [DisallowMultipleComponent]
    public class TideAlarm : MonoBehaviour
    {
        public enum Signal { Green, Amber, Red }
        public static TideAlarm Instance { get; private set; }

        [Header("When to hold fire")]
        public WaterSystem water;
        [Tooltip("Tide level (as a fraction of Tide Amplitude, -1 = low water, +1 = high water) at and above which it is HIGH TIDE - HOLD FIRE. 0 = whenever the sea is above its mean level.")]
        [Range(-1f, 1f)] public float holdFireAbove = 0.3f;
        [Tooltip("AMBER warning band just below the hold-fire level (same units).")]
        [Range(0f, 1f)] public float warningBand = 0.2f;
        [Tooltip("Stop the launcher from firing while the signal is RED. Off = the signal is advisory and violations are only logged.")]
        public bool blockFiringAtHighTide = false;

        [Header("Signal display")]
        [Tooltip("Canvas to put the signal on (top-right corner). Set automatically to your 'currenttime' canvas.")]
        public Canvas targetCanvas;
        [Tooltip("Used only when there is no canvas: position relative to your eyes (x right, y up, z forward), metres.")]
        public Vector3 headOffset = new Vector3(0.40f, 0.28f, 1.0f);
        public bool flashWhenRed = true;
        public Color greenColor = new Color(0.15f, 0.95f, 0.3f);
        public Color amberColor = new Color(1f, 0.75f, 0.1f);
        public Color redColor = new Color(1f, 0.12f, 0.1f);

        [Header("Alarm sound")]
        [Tooltip("Beep when the signal turns RED.")]
        public bool alarmSound = true;
        [Range(0f, 1f)] public float alarmVolume = 0.7f;
        [Tooltip("Repeat the alarm every N seconds while RED (0 = only once).")]
        public float repeatAlarmEvery = 0f;

        public Signal Current { get; private set; } = Signal.Green;
        public bool HoldFire => Current == Signal.Red;
        public bool BlocksFiring => blockFiringAtHighTide && HoldFire;
        /// <summary>-1 (low water) .. +1 (high water).</summary>
        public float TideLevel { get; private set; }
        public bool Rising { get; private set; }

        private Graphic lamp;
        private TMP_Text label;
        private UnityEngine.UI.Text legacyLabel;
        private Transform builtPanel;
        private AudioSource audioSrc;
        private float lastLevel, lastAlarm = -999f;
        private bool initialised;

        void OnEnable() { Instance = this; }
        void OnDisable() { if (Instance == this) Instance = null; }
        void OnDestroy() { if (builtPanel != null) Destroy(builtPanel.gameObject); }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (!initialised) Init();

            // ---- state ----
            if (water == null) water = WaterSystem.Instance;
            Signal s = Signal.Green;
            if (water != null && water.enableTide && water.tideAmplitude > 1e-5f)
            {
                TideLevel = Mathf.Clamp(water.TideOffset / water.tideAmplitude, -1f, 1f);
                Rising = TideLevel > lastLevel;
                lastLevel = TideLevel;
                if (TideLevel >= holdFireAbove) s = Signal.Red;
                else if (TideLevel >= holdFireAbove - warningBand) s = Signal.Amber;
            }
            else TideLevel = 0f;

            if (s == Signal.Red && (Current != Signal.Red ||
                (repeatAlarmEvery > 0f && Time.time - lastAlarm > repeatAlarmEvery)))
                PlayAlarm();
            Current = s;

            // ---- display ----
            Color c = s == Signal.Red ? redColor : s == Signal.Amber ? amberColor : greenColor;
            if (s == Signal.Red && flashWhenRed)
                c = Color.Lerp(c * 0.35f, c, 0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.PI * 4f)); // 2 flashes / s
            c.a = 1f;
            if (lamp != null) lamp.color = c;

            string msg = Message(s);
            if (label != null && label.text != msg) label.text = msg;
            if (legacyLabel != null && legacyLabel.text != msg) legacyLabel.text = msg;
        }

        private string Message(Signal s)
        {
            string arrow = Rising ? "rising" : "falling";
            string lvl = water != null && water.enableTide
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "Tide {0:+0.00;-0.00} m ({1})", water.TideOffset, arrow)
                : "Tide: off";
            switch (s)
            {
                case Signal.Red:   return "<b><color=#FF4040>HIGH TIDE</color></b>\n<b>HOLD FIRE</b>\n<size=70%>" + lvl + "</size>";
                case Signal.Amber: return "<b><color=#FFC020>TIDE RISING</color></b>\n<b>PREPARE TO HOLD</b>\n<size=70%>" + lvl + "</size>";
                default:           return "<b><color=#40FF60>LOW TIDE</color></b>\n<b>CLEAR TO FIRE</b>\n<size=70%>" + lvl + "</size>";
            }
        }

        // ============================================================
        private void Init()
        {
            initialised = true;
            if (water == null) water = GetComponent<WaterSystem>();
            if (water == null) water = WaterSystem.Instance;

            // 1) Your own object named "tidesignal" / "tidealarm" / "tidelight".
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string n = t.name.Replace(" ", "").Replace("_", "").ToLowerInvariant();
                if (n != "tidesignal" && n != "tidealarm" && n != "tidelight") continue;
                lamp = t.GetComponent<Graphic>() is TMP_Text ? null : t.GetComponent<Graphic>();
                label = t.GetComponentInChildren<TMP_Text>(true);
                if (label == null) legacyLabel = t.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (lamp == null && label == null && legacyLabel == null) continue;
                Debug.Log($"[DRSTi] Tide signal shown on '{t.name}'.");
                break;
            }

            // 2) Otherwise build a signal panel (top-right of the given canvas, or fixed to the headset).
            if (lamp == null && label == null && legacyLabel == null) BuildPanel();

            if (alarmSound)
            {
                audioSrc = gameObject.AddComponent<AudioSource>();
                audioSrc.playOnAwake = false;
                audioSrc.spatialBlend = 0f;
                audioSrc.clip = MakeBeep();
            }
        }

        private void BuildPanel()
        {
            var root = new GameObject("Tide Signal (generated)", typeof(RectTransform));
            builtPanel = root.transform;
            var rt = (RectTransform)root.transform;

            if (targetCanvas != null)
            {
                var crt = (RectTransform)targetCanvas.transform;
                Vector2 cs = crt.rect.size.sqrMagnitude > 1f ? crt.rect.size : new Vector2(1920f, 1080f);
                rt.SetParent(targetCanvas.transform, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);           // top-right corner
                rt.anchoredPosition = new Vector2(-cs.x * 0.02f, -cs.y * 0.03f);
                rt.sizeDelta = new Vector2(cs.x * 0.22f, cs.y * 0.13f);
            }
            else
            {
                var canvas = root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                rt.sizeDelta = new Vector2(420f, 150f);
                var cam = HmdCamera.Get();
                if (cam != null)
                {
                    rt.SetParent(cam.transform, false);
                    rt.localPosition = headOffset;
                    rt.localRotation = Quaternion.LookRotation(headOffset.normalized, Vector3.up);
                    rt.localScale = Vector3.one * 0.0007f;
                }
            }

            var bg = NewUI<Image>("Background", rt);
            Fill(bg.rectTransform, 0f, 0f, 1f, 1f);
            bg.color = new Color(0f, 0f, 0f, 0.65f);

            var lampImg = NewUI<Image>("Lamp", rt);
            var lr = lampImg.rectTransform;
            lr.anchorMin = new Vector2(0.03f, 0.1f);
            lr.anchorMax = new Vector2(0.03f, 0.9f);
            lr.pivot = new Vector2(0f, 0.5f);
            lr.sizeDelta = Vector2.zero;
            var fitter = lampImg.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.HeightControlsWidth;
            fitter.aspectRatio = 1f;
            lampImg.sprite = CircleSprite();
            lampImg.preserveAspect = true;
            lamp = lampImg;

            var text = NewUI<TextMeshProUGUI>("Label", rt);
            Fill(text.rectTransform, 0.32f, 0.05f, 0.98f, 0.95f);
            text.enableAutoSizing = true;
            text.fontSizeMin = 6f;
            text.fontSizeMax = 72f;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.color = Color.white;
            text.richText = true;
            label = text;
        }

        private void PlayAlarm()
        {
            lastAlarm = Time.time;
            if (alarmSound && audioSrc != null && audioSrc.clip != null) audioSrc.PlayOneShot(audioSrc.clip, alarmVolume);
        }

        private static T NewUI<T>(string name, Transform parent) where T : Component
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent<T>();
        }

        private static void Fill(RectTransform r, float x0, float y0, float x1, float y1)
        {
            r.anchorMin = new Vector2(x0, y0);
            r.anchorMax = new Vector2(x1, y1);
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        private static Sprite circle;
        private static Sprite CircleSprite()
        {
            if (circle != null) return circle;
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "TideLamp", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((1f - d) * 20f);                   // crisp disc
                    float shine = Mathf.Clamp01(1f - d * 1.2f) * 0.35f;          // brighter centre
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a) * (0.65f + shine) + new Color(0, 0, 0, a * (0.35f - shine)));
                }
            tex.Apply();
            circle = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f);
            return circle;
        }

        /// <summary>Three short two-tone alarm beeps (generated, no audio file).</summary>
        private static AudioClip MakeBeep()
        {
            const int rate = 22050;
            float len = 1.1f;
            int n = (int)(rate * len);
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                int k = (int)(t / 0.36f);
                float u = t - k * 0.36f;
                if (k > 2 || u > 0.22f) continue;
                float f = u < 0.11f ? 1046f : 784f;
                float env = Mathf.Clamp01(u / 0.005f) * Mathf.Clamp01((0.22f - u) / 0.01f);
                d[i] = Mathf.Sin(2f * Mathf.PI * f * t) * 0.6f * env;
            }
            var c = AudioClip.Create("TideAlarm", n, 1, rate, false);
            c.SetData(d, 0);
            return c;
        }
    }
}
