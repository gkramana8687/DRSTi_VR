using TMPro;
using UnityEngine;

namespace DRSTi
{
    /// <summary>
    /// Keeps this object fixed in the headset view (moves with your head).
    /// * On a Canvas: the canvas is switched to World Space and placed in front of your eyes,
    ///   so everything on it (e.g. currenttime and desiredtime) follows your view.
    /// * On any other object (e.g. a 3D TextMeshPro): the object itself is placed in front of your eyes
    ///   and sized to a readable height.
    /// </summary>
    [DisallowMultipleComponent]
    public class FollowHMD : MonoBehaviour
    {
        [Tooltip("Position relative to your eyes (x = right, y = up, z = forward), metres.")]
        public Vector3 offset = new Vector3(0f, 0.20f, 1.0f);
        [Tooltip("Canvas only: width of the canvas in your view, metres at the distance above (1 m wide at 1 m ~ 53 degrees).")]
        public float canvasWidth = 0.9f;
        [Tooltip("Non-canvas text only: height of the text in your view, metres at the distance above.")]
        public float textHeight = 0.045f;

        private Camera hmd;
        private bool attached;

        void LateUpdate()
        {
            if (!attached) TryAttach();
            if (attached)
            {
                transform.localPosition = offset;      // live-tunable in Play mode
            }
        }

        private void TryAttach()
        {
            hmd = HmdCamera.Get();
            if (hmd == null) return;

            var canvas = GetComponent<Canvas>();
            if (canvas != null)
            {
                var rt = (RectTransform)transform;
                if (canvas.renderMode != RenderMode.WorldSpace)
                {
                    // Screen-space canvases are not drawn in the headset: make it a world-space panel.
                    Vector2 size = rt.rect.size;
                    canvas.renderMode = RenderMode.WorldSpace;
                    rt.sizeDelta = size.sqrMagnitude > 1f ? size : new Vector2(1920f, 1080f);
                }
                canvas.worldCamera = hmd;
                transform.SetParent(hmd.transform, false);
                transform.localRotation = Facing();
                float w = Mathf.Max(1f, rt.rect.width);
                transform.localScale = Vector3.one * (canvasWidth / w);
            }
            else
            {
                transform.SetParent(hmd.transform, false);
                transform.localRotation = Facing();
                FitText();
            }

            transform.localPosition = offset;
            attached = true;
            Debug.Log($"[DRSTi] '{name}' now follows the headset view.");
        }

        private Quaternion Facing()
        {
            return Quaternion.LookRotation(offset.sqrMagnitude > 1e-6f ? offset.normalized : Vector3.forward, Vector3.up);
        }

        /// <summary>Scales a 3D text so its letters are 'textHeight' tall in view.</summary>
        private void FitText()
        {
            var tmp = GetComponent<TMP_Text>();
            float h = 0f;
            if (tmp != null)
            {
                tmp.ForceMeshUpdate();
                h = tmp.bounds.size.y;            // local units
            }
            else
            {
                var r = GetComponent<Renderer>();
                if (r != null)
                {
                    var mf = GetComponent<MeshFilter>();
                    h = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size.y : 0f;
                }
            }
            if (h < 1e-4f) h = 1f;
            transform.localScale = Vector3.one * (textHeight / h);
        }
    }
}
