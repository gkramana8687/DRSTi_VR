using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DRSTi
{
    /// <summary>
    /// VR fire-control console: a world-space panel in front of the operator with the
    /// firing solution, target data, missile telemetry, score, and a live impact monitor.
    /// </summary>
    public class LaunchHUD : MonoBehaviour
    {
        public VRMissileLauncher launcher;

        [Tooltip("Console position relative to your eyes (x right, y up, z forward), metres. " +
                 "Front-left and a little low so the view onto the battery stays clear.")]
        public Vector3 consoleOffset = new Vector3(-0.75f, -0.45f, 0.9f);
        public Vector2Int monitorResolution = new Vector2Int(640, 360);
        public bool showPredictedError = true;

        [Tooltip("Show the missile parameters panel on the left controller (like a wrist display).")]
        public bool showWristPanel = true;
        [Tooltip("Show the current date and time (headset/PC clock) above the console and on the wrist panel.")]
        public bool showClock = true;
        [Tooltip("If the scene has an object named 'currenttime', show the date & time there (adds a DRSTiClock to it) " +
                 "and hide the built-in clock displays.")]
        public bool useSceneTimeObjects = true;
        [Tooltip("Make the 'currenttime' object (or the Canvas it is on) follow the headset view.")]
        public bool attachTimeObjectsToHeadset = true;
        [Tooltip("Date/time format (.NET). Example: ddd dd MMM yyyy  HH:mm:ss")]
        public string clockFormat = "ddd dd MMM yyyy   HH:mm:ss";

        [Header("Head-up display (follows your view)")]
        [Tooltip("Date & time position relative to your eyes (x right, y up, z forward), metres.")]
        public Vector3 headClockOffset = new Vector3(0f, 0.20f, 1.0f);

        [Header("Controls help (bottom-left of your view)")]
        [Tooltip("Show a small panel at the bottom-left of your view explaining the firing controls.")]
        public bool showControlsPanel = true;
        [Tooltip("Panel position relative to your eyes (x = right, y = up, z = forward), metres.")]
        public Vector3 controlsPanelOffset = new Vector3(-0.42f, -0.30f, 1.0f);
        [Tooltip("Panel size multiplier.")]
        public float controlsPanelScale = 1f;

        private Transform controlsPanel;
        private Transform headClockPanel;
        private TextMeshProUGUI headClockText;
        private Camera hmd;
        private bool warnedNoCamera;
        private bool sceneClockFound;
        private bool sceneControlsFound;
        private bool ClockOnHud => showClock && !sceneClockFound;
        private TextMeshProUGUI controlsText;
        private TextMeshProUGUI consoleHelp;

        private string ConsoleHelpText()
        {
            string body = launcher.ControlsHelp().Replace("\n  ", "   |   ").Replace("\n", "   |   ");
            return "<b>CONTROLS</b>   " + body + "\n" +
                   "Missile parameters: look at your <b>left controller</b>   |   Scoring: red ring (15 m) = DIRECT HIT 100 pts, yellow ring (50 m) = NEAR MISS 10-50 pts";
        }

        private string ControlsPanelText()
        {
            string time = ClockOnHud
                ? "<color=#FFE080>" + System.DateTime.Now.ToString("ddd dd MMM yyyy   HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "</color>\n"
                : "";
            return time + "<b><color=#FFE080>MISSILE FIRING CONTROLS</color></b>\n" + launcher.ControlsHelp() +
                   "\n<color=#A0A0A0>Yellow line = predicted path.  Missile data: left controller.</color>";
        }

        private TextMeshProUGUI readout;
        private TextMeshProUGUI wristText;
        private TextMeshProUGUI clockText;
        private Transform wristPanel;
        private TextMeshProUGUI monitorLabel;
        private Camera monitorCam;
        private RenderTexture monitorRT;
        private Transform console;

        void Start()
        {
            if (launcher == null) launcher = GetComponent<VRMissileLauncher>();
            BindSceneTimeObjects();
            BuildConsole();
            BuildMonitorCamera();
            Reposition();
            if (showWristPanel) BuildWristPanel();
            TryBuildHeadHud();
        }

        /// <summary>Builds the panels that follow the headset (clock + controls). Retries until the XR camera exists.</summary>
        private void TryBuildHeadHud()
        {
            if (hmd != null) return;
            hmd = HmdCamera.Get();
            if (hmd == null) return;
            if (showControlsPanel) BuildControlsPanel();
            BuildHeadClock();
            Reposition();
            Debug.Log($"[DRSTi HUD] Head-up clock and controls attached to camera '{hmd.name}' " +
                      $"(camera scale {hmd.transform.lossyScale.y:0.##}). Clock at {headClockPanel.position}.");
        }

        private void BuildHeadClock()
        {
            var go = new GameObject("DRSTi Clock (HMD)");
            headClockPanel = go.transform;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 50;
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(700f, 70f);

            var bg = MakeUI<Image>("Background", headClockPanel);
            Stretch(bg.rectTransform, 0f, 0f, 1f, 1f);
            bg.color = new Color(0f, 0f, 0f, 0.55f);

            headClockText = MakeUI<TextMeshProUGUI>("Text", headClockPanel);
            Stretch(headClockText.rectTransform, 0.02f, 0f, 0.98f, 1f);
            headClockText.fontSize = 34f;
            headClockText.color = new Color(1f, 0.88f, 0.5f);
            headClockText.alignment = TextAlignmentOptions.Center;
            headClockText.textWrappingMode = TextWrappingModes.NoWrap;
            headClockText.text = ClockString();

            AttachToHead(headClockPanel, headClockOffset, 1f);
        }

        /// <summary>Fixes a panel to the headset camera so it stays in the same place in your view.</summary>
        private void AttachToHead(Transform panel, Vector3 offset, float scale)
        {
            panel.SetParent(hmd.transform, false);
            panel.localPosition = offset;
            panel.localRotation = Quaternion.LookRotation(offset.sqrMagnitude > 1e-6f ? offset.normalized : Vector3.forward, Vector3.up);
            panel.localScale = Vector3.one * 0.0007f * Mathf.Max(0.1f, scale);
        }

        /// <summary>Missile parameters on a small panel attached above the left controller.</summary>
        /// <summary>Firing-controls help, fixed to the bottom-left of the headset view.</summary>
        private void BuildControlsPanel()
        {
            if (hmd == null) return;

            var go = new GameObject("DRSTi Controls Help");
            controlsPanel = go.transform;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 50;
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(560f, 420f);

            var bg = MakeUI<Image>("Background", controlsPanel);
            Stretch(bg.rectTransform, 0f, 0f, 1f, 1f);
            bg.color = new Color(0f, 0f, 0f, 0.6f);

            var t = MakeUI<TextMeshProUGUI>("Text", controlsPanel);
            Stretch(t.rectTransform, 0.04f, 0.03f, 0.97f, 0.97f);
            t.fontSize = 24f;
            t.color = new Color(0.9f, 0.95f, 1f);
            t.richText = true;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            controlsText = t;
            t.text = ControlsPanelText();

            // Fixed to the headset so it always stays at the bottom-left of your view.
            AttachToHead(controlsPanel, controlsPanelOffset, controlsPanelScale);
        }

        private void BuildWristPanel()
        {
            Transform hand = FindLeftController();

            var go = new GameObject("DRSTi Missile Parameters");
            wristPanel = go.transform;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(440f, 420f);

            var bg = MakeUI<Image>("Background", wristPanel);
            Stretch(bg.rectTransform, 0f, 0f, 1f, 1f);
            bg.color = new Color(0.02f, 0.03f, 0.06f, 0.88f);

            wristText = MakeUI<TextMeshProUGUI>("Text", wristPanel);
            Stretch(wristText.rectTransform, 0.04f, 0.03f, 0.97f, 0.97f);
            wristText.fontSize = 22f;
            wristText.color = new Color(0.85f, 0.95f, 1f);
            wristText.richText = true;
            wristText.alignment = TextAlignmentOptions.TopLeft;
            wristText.textWrappingMode = TextWrappingModes.NoWrap;

            if (hand != null)
            {
                wristPanel.SetParent(hand, false);
                wristPanel.localPosition = new Vector3(0f, 0.09f, 0.03f);
                wristPanel.localRotation = Quaternion.Euler(35f, 0f, 0f); // tilted towards your eyes
                wristPanel.localScale = Vector3.one * 0.0005f;              // 22 x 21 cm
            }
            else
            {
                // No controller object found: put the panel next to the console instead.
                wristPanel.SetParent(console, false);
                wristPanel.localPosition = new Vector3(-900f, 0f, 0f);
                wristPanel.localRotation = Quaternion.identity;
                wristPanel.localScale = Vector3.one * 1.4f;
            }
        }

        private static Transform FindLeftController()
        {
            var origin = FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (origin == null) return null;
            Transform best = null;
            foreach (var t in origin.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("left")) continue;
                if (n == "left controller") return t;
                if (best == null && (n.Contains("controller") || n.Contains("hand"))) best = t;
            }
            return best;
        }

        /// <summary>Places the console in front-left of the headset and attaches it to the XR rig.</summary>
        public void Reposition()
        {
            if (console == null) return;
            var cam = HmdCamera.Get();
            float rigScale = cam != null ? Mathf.Max(0.01f, cam.transform.lossyScale.y) : 1f; // XR Origin may be scaled
            Vector3 eye;
            Quaternion yaw;
            if (cam != null)
            {
                eye = cam.transform.position;
                Vector3 f = cam.transform.forward; f.y = 0f;
                yaw = Quaternion.LookRotation(f.sqrMagnitude > 1e-4f ? f : Vector3.forward);
            }
            else
            {
                eye = launcher.transform.position + Vector3.up * 2f;
                yaw = launcher.transform.rotation;
            }
            console.SetParent(null, true);
            console.localScale = Vector3.one * 0.001f * rigScale;
            console.position = eye + yaw * (consoleOffset * rigScale);
            console.rotation = Quaternion.LookRotation(console.position - eye, Vector3.up); // face the operator

            var origin = FindFirstObjectByType<Unity.XR.CoreUtils.XROrigin>();
            if (origin != null) console.SetParent(origin.transform, true); // move with the rig
        }

        void OnEnable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnBeginCam;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += OnEndCam;
        }

        void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnBeginCam;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= OnEndCam;
        }

        // The trajectory line is widened for the far headset view; hide it in the close-up impact monitor.
        private void OnBeginCam(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
        {
            if (c == monitorCam && launcher != null && launcher.trajectoryLine != null) launcher.trajectoryLine.forceRenderingOff = true;
        }

        private void OnEndCam(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera c)
        {
            if (c == monitorCam && launcher != null && launcher.trajectoryLine != null) launcher.trajectoryLine.forceRenderingOff = false;
        }

        void OnDestroy()
        {
            if (monitorRT != null) monitorRT.Release();
            if (console != null) Destroy(console.gameObject);
            if (wristPanel != null) Destroy(wristPanel.gameObject);
            if (controlsPanel != null) Destroy(controlsPanel.gameObject);
            if (headClockPanel != null) Destroy(headClockPanel.gameObject);
            if (monitorCam != null) Destroy(monitorCam.gameObject);
        }

        void LateUpdate()
        {
            if (hmd == null)
            {
                TryBuildHeadHud();
                if (hmd == null && !warnedNoCamera && Time.time > 5f)
                {
                    warnedNoCamera = true;
                    Debug.LogWarning("[DRSTi HUD] No headset camera found - the clock and controls panels can't be shown. " +
                                     "Make sure the XR Origin has a Camera, or tag the headset camera 'MainCamera'.");
                }
            }
            if (headClockPanel != null)
            {
                headClockPanel.gameObject.SetActive(ClockOnHud);
                if (ClockOnHud) headClockText.text = ClockString();
                headClockPanel.localPosition = headClockOffset;
            }
            if (controlsPanel != null)
            {
                controlsPanel.gameObject.SetActive(showControlsPanel && !sceneControlsFound);
                controlsPanel.localPosition = controlsPanelOffset;
                controlsPanel.localScale = Vector3.one * 0.0007f * Mathf.Max(0.1f, controlsPanelScale);
            }
            if (readout != null) readout.text = HudText.Build(launcher, showPredictedError);
            string clock = ClockOnHud ? ClockString() : null;
            if (clockText != null)
            {
                clockText.gameObject.SetActive(ClockOnHud);
                if (ClockOnHud) clockText.text = clock;
            }
            if (controlsText != null) { string ct = ControlsPanelText(); if (controlsText.text != ct) controlsText.text = ct; }
            if (consoleHelp != null) { string ch = ConsoleHelpText(); if (consoleHelp.text != ch) consoleHelp.text = ch; }
            if (wristText != null)
                wristText.text = (ClockOnHud ? "<color=#FFE080>" + System.DateTime.Now.ToString("dd MMM yyyy  HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "</color>\n" : "") + MissileParams.Panel(launcher);

            if (monitorCam != null)
            {
                Pose p = Framing.Auto(launcher, out string label);
                float k = 1f - Mathf.Exp(-6f * Time.deltaTime);
                monitorCam.transform.SetPositionAndRotation(
                    Vector3.Lerp(monitorCam.transform.position, p.position, k),
                    Quaternion.Slerp(monitorCam.transform.rotation, p.rotation, k));
                if (monitorLabel != null) monitorLabel.text = "IMPACT MONITOR  -  " + label;
            }
        }

        private void BuildConsole()
        {
            var go = new GameObject("DRSTi Fire-Control Console");
            console = go.transform;

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(1300f, 700f);
            console.localScale = Vector3.one * 0.001f; // 1.3 m x 0.7 m

            var bg = MakeUI<Image>("Background", console);
            Stretch(bg.rectTransform, 0f, 0f, 1f, 1f);
            bg.color = new Color(0.02f, 0.04f, 0.03f, 0.85f);

            // Controller instructions (bottom strip).
            var help = MakeUI<TextMeshProUGUI>("Controls", console);
            Stretch(help.rectTransform, 0.02f, 0.02f, 0.98f, 0.19f);
            help.fontSize = 21f;
            help.enableAutoSizing = true;
            help.fontSizeMin = 12f;
            help.fontSizeMax = 21f;
            help.color = new Color(0.8f, 0.85f, 1f);
            help.richText = true;
            help.alignment = TextAlignmentOptions.TopLeft;
            help.textWrappingMode = TextWrappingModes.Normal;
            consoleHelp = help;
            help.text = ConsoleHelpText();

            readout = MakeUI<TextMeshProUGUI>("Readout", console);
            Stretch(readout.rectTransform, 0.02f, 0.21f, 0.55f, 0.98f);
            readout.fontSize = 24f;
            readout.color = new Color(0.7f, 1f, 0.7f);
            readout.richText = true;
            readout.alignment = TextAlignmentOptions.TopLeft;
            readout.textWrappingMode = TextWrappingModes.NoWrap;

            monitorRT = new RenderTexture(monitorResolution.x, monitorResolution.y, 24) { name = "ImpactMonitorRT" };
            var img = MakeUI<RawImage>("Monitor", console);
            Stretch(img.rectTransform, 0.57f, 0.22f, 0.98f, 0.90f);
            img.texture = monitorRT;

            // Date & time bar along the top edge of the console.
            var clockBg = MakeUI<Image>("ClockBar", console);
            var cr = clockBg.rectTransform;
            cr.anchorMin = new Vector2(0f, 1f);
            cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(0.5f, 0f);
            cr.anchoredPosition = new Vector2(0f, 8f);
            cr.sizeDelta = new Vector2(0f, 64f);
            clockBg.color = new Color(0.02f, 0.04f, 0.03f, 0.85f);
            clockText = MakeUI<TextMeshProUGUI>("Clock", clockBg.transform);
            Stretch(clockText.rectTransform, 0.02f, 0f, 0.98f, 1f);
            clockText.fontSize = 34f;
            clockText.color = new Color(1f, 0.88f, 0.5f);
            clockText.alignment = TextAlignmentOptions.Center;
            clockText.textWrappingMode = TextWrappingModes.NoWrap;
            clockText.text = ClockString();

            monitorLabel = MakeUI<TextMeshProUGUI>("MonitorLabel", console);
            Stretch(monitorLabel.rectTransform, 0.57f, 0.91f, 0.98f, 0.98f);
            monitorLabel.fontSize = 22f;
            monitorLabel.color = new Color(1f, 0.85f, 0.4f);
            monitorLabel.alignment = TextAlignmentOptions.Left;
        }

        private void BuildMonitorCamera()
        {
            var camGo = new GameObject("Impact Monitor Camera");
            monitorCam = camGo.AddComponent<Camera>();
            monitorCam.targetTexture = monitorRT;
            monitorCam.stereoTargetEye = StereoTargetEyeMask.None;
            monitorCam.fieldOfView = 35f;
            monitorCam.nearClipPlane = 1f;
            monitorCam.farClipPlane = 40000f;
            monitorCam.depth = -10f;
            monitorCam.cullingMask &= ~(1 << MapSymbol.Layer); // hide the giant overview markers in the close-up monitor
            Pose p = Framing.Auto(launcher, out _);
            camGo.transform.SetPositionAndRotation(p.position, p.rotation);
        }

        /// <summary>Finds the 'currenttime' object (any letter case, also inactive) and puts the live date & time on it.</summary>
        private void BindSceneTimeObjects()
        {
            if (!useSceneTimeObjects) { EnsureTideAlarm(null); return; }
            Canvas timeCanvas = null;
            Transform instructions = null;

            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string n = t.name.Replace(" ", "").Replace("_", "").ToLowerInvariant();
                if (n == "currenttime")
                {
                    if (t.GetComponent<DRSTiClock>() == null) t.gameObject.AddComponent<DRSTiClock>();
                    sceneClockFound = true;
                    var c = t.GetComponentInParent<Canvas>(true);
                    if (c != null) timeCanvas = c.rootCanvas;

                    if (attachTimeObjectsToHeadset)
                    {
                        // On a Canvas: move the whole canvas (so desiredtime and the instructions follow too); otherwise the object itself.
                        GameObject target = c != null ? c.rootCanvas.gameObject : t.gameObject;
                        if (target.GetComponent<FollowHMD>() == null) target.AddComponent<FollowHMD>();
                    }
                    Debug.Log($"[DRSTi HUD] Showing the date & time on '{t.name}'.");
                }
                else if (n == "instructions" || n == "controls" || n == "controllerinstructions" || n == "controlsinstructions")
                {
                    instructions = t;
                }
                // 'desiredtime' is intentionally left untouched for now.
            }

            // Controller instructions: use your own object if you made one, otherwise add a panel at the
            // bottom-left of the same canvas as currenttime.
            if (instructions == null && timeCanvas != null && showControlsPanel)
                instructions = CreateInstructionsPanel(timeCanvas);

            // Tide firing signal (red / amber / green) at the top-right of the same canvas.
            EnsureTideAlarm(timeCanvas);

            if (instructions != null)
            {
                var ct = instructions.GetComponent<DRSTiControlsText>();
                if (ct == null) ct = instructions.gameObject.AddComponent<DRSTiControlsText>();
                ct.launcher = launcher;
                sceneControlsFound = true;   // hide the built-in floating instructions panel
                Debug.Log($"[DRSTi HUD] Controller instructions shown on '{instructions.name}'.");
            }
        }

        /// <summary>Adds the tide firing signal to the Water System (if there is one in the scene).</summary>
        private void EnsureTideAlarm(Canvas canvas)
        {
            var w = WaterSystem.Instance;
            if (w == null) return;
            var alarm = w.GetComponent<TideAlarm>();
            if (alarm == null) alarm = w.gameObject.AddComponent<TideAlarm>();
            if (alarm.targetCanvas == null) alarm.targetCanvas = canvas;
            if (alarm.water == null) alarm.water = w;
        }

        /// <summary>Bottom-left panel with background + text on the given canvas (removed again when Play stops).</summary>
        private Transform CreateInstructionsPanel(Canvas canvas)
        {
            var crt = (RectTransform)canvas.transform;
            Vector2 cs = crt.rect.size;
            if (cs.sqrMagnitude < 1f) cs = new Vector2(1920f, 1080f);

            var panel = new GameObject("ControllerInstructions (generated)", typeof(RectTransform));
            panel.transform.SetParent(canvas.transform, false);
            var prt = (RectTransform)panel.transform;
            prt.anchorMin = prt.anchorMax = prt.pivot = Vector2.zero;           // bottom-left corner
            prt.anchoredPosition = new Vector2(cs.x * 0.02f, cs.y * 0.03f);
            prt.sizeDelta = new Vector2(cs.x * 0.42f, cs.y * 0.40f);

            var bg = panel.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.6f);

            var text = MakeUI<TextMeshProUGUI>("Text", panel.transform);
            Stretch(text.rectTransform, 0.03f, 0.03f, 0.97f, 0.97f);
            text.enableAutoSizing = true;
            text.fontSizeMin = 8f;
            text.fontSizeMax = Mathf.Max(14f, cs.y * 0.03f);
            text.color = new Color(0.9f, 0.95f, 1f);
            text.alignment = TextAlignmentOptions.TopLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text.transform;
        }

        private string ClockString()
        {
            var now = System.DateTime.Now;
            var off = System.TimeZoneInfo.Local.GetUtcOffset(now);
            string sign = off < System.TimeSpan.Zero ? "-" : "+";
            string text;
            try { text = now.ToString(clockFormat, System.Globalization.CultureInfo.InvariantCulture); }
            catch (System.FormatException) { text = now.ToString("ddd dd MMM yyyy   HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture); }
            return string.Format("{0}   (UTC{1}{2:hh\\:mm})", text, sign, off.Duration());
        }

        internal static T MakeUI<T>(string name, Transform parent) where T : Component
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.AddComponent<T>();
        }

        internal static void Stretch(RectTransform r, float xMin, float yMin, float xMax, float yMax)
        {
            r.anchorMin = new Vector2(xMin, yMin);
            r.anchorMax = new Vector2(xMax, yMax);
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
        }
    }
}
