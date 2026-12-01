using TMPro;
using UnityEngine;

namespace DRSTi
{
    /// <summary>
    /// Writes the missile-firing controller instructions into this object's text
    /// (TextMeshPro UI/3D or legacy UI Text). The text always matches the launcher's current controls.
    /// </summary>
    [DisallowMultipleComponent]
    public class DRSTiControlsText : MonoBehaviour
    {
        public VRMissileLauncher launcher;
        [Tooltip("Heading shown above the instructions.")]
        public string title = "CONTROLLER INSTRUCTIONS";

        private TMP_Text tmp;
        private UnityEngine.UI.Text uiText;
        private string last;

        void Awake()
        {
            tmp = GetComponent<TMP_Text>();
            if (tmp == null) uiText = GetComponent<UnityEngine.UI.Text>();
            if (tmp == null && uiText == null)
            {
                tmp = GetComponentInParent<Canvas>() != null
                    ? gameObject.AddComponent<TextMeshProUGUI>()
                    : (TMP_Text)gameObject.AddComponent<TextMeshPro>();
            }
            if (tmp != null) tmp.richText = true;
            if (uiText != null) uiText.supportRichText = true;
        }

        void Update()
        {
            if (launcher == null) launcher = FindFirstObjectByType<VRMissileLauncher>();
            if (launcher == null) return;

            string s = "<b><color=#FFE080>" + title + "</color></b>\n" + launcher.ControlsHelp() +
                       "\n<color=#A0A0A0>Yellow line = predicted path.  Missile data: left controller.</color>";
            if (s == last) return;
            last = s;
            if (tmp != null) tmp.text = s;
            else if (uiText != null) uiText.text = s;
        }
    }
}
