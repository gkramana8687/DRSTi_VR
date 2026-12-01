using TMPro;
using UnityEngine;

namespace DRSTi
{
    /// <summary>
    /// Shows the current date and time (device clock) on this object.
    /// Works with whatever text the object already has: TextMeshPro (UI or 3D), legacy UI Text or TextMesh.
    /// If it has none, a TextMeshPro text is added. Put it on your "currenttime" object
    /// (the launcher's HUD also adds it automatically to an object named "currenttime").
    /// </summary>
    [DisallowMultipleComponent]
    public class DRSTiClock : MonoBehaviour
    {
        [Tooltip(".NET date/time format. Examples: \"dd MMM yyyy  HH:mm:ss\", \"dd/MM/yyyy HH:mm\", \"HH:mm:ss\".")]
        public string format = "ddd dd MMM yyyy   HH:mm:ss";
        [Tooltip("Text placed before the time, e.g. \"Current time: \".")]
        public string prefix = "";
        [Tooltip("Add the time zone, e.g. (UTC+05:30).")]
        public bool showUtcOffset = false;

        private TMP_Text tmp;
        private UnityEngine.UI.Text uiText;
        private TextMesh textMesh;
        private string last;

        void Awake()
        {
            tmp = GetComponent<TMP_Text>();
            if (tmp == null) uiText = GetComponent<UnityEngine.UI.Text>();
            if (tmp == null && uiText == null) textMesh = GetComponent<TextMesh>();

            if (tmp == null && uiText == null && textMesh == null)
            {
                // No text component yet: add one that matches the object (UI under a Canvas, else 3D).
                if (GetComponentInParent<Canvas>() != null)
                {
                    var t = gameObject.AddComponent<TextMeshProUGUI>();
                    t.fontSize = 36f;
                    tmp = t;
                }
                else
                {
                    var t = gameObject.AddComponent<TextMeshPro>();
                    t.fontSize = 8f;
                    t.rectTransform.sizeDelta = new Vector2(20f, 3f);
                    tmp = t;
                }
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.color = new Color(1f, 0.88f, 0.5f);
            }
        }

        void Update()
        {
            string s = prefix + Now();
            if (s == last) return;      // only update the text when the second changes
            last = s;
            if (tmp != null) tmp.text = s;
            else if (uiText != null) uiText.text = s;
            else if (textMesh != null) textMesh.text = s;
        }

        private string Now()
        {
            var now = System.DateTime.Now;
            string text;
            try { text = now.ToString(format, System.Globalization.CultureInfo.InvariantCulture); }
            catch (System.FormatException) { text = now.ToString("dd MMM yyyy   HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture); }
            if (!showUtcOffset) return text;
            var off = System.TimeZoneInfo.Local.GetUtcOffset(now);
            return text + "   (UTC" + (off < System.TimeSpan.Zero ? "-" : "+") + off.Duration().ToString(@"hh\:mm") + ")";
        }
    }
}
