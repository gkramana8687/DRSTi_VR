using UnityEngine;

namespace DRSTi
{
    /// <summary>
    /// Generates a deep explosion sound in code (no audio file needed) and plays it
    /// at a world position, optionally delayed by the speed of sound.
    /// </summary>
    public static class ExplosionAudio
    {
        public const float SpeedOfSound = 343f;
        private static AudioClip clip;

        public static AudioClip Clip
        {
            get
            {
                if (clip == null) clip = Generate();
                return clip;
            }
        }

        private static AudioClip Generate()
        {
            const int rate = 44100;
            const float length = 4.5f;
            int n = (int)(rate * length);
            var data = new float[n];
            var rng = new System.Random(1234);

            float lp1 = 0f, lp2 = 0f, peak = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Crack: very short bright burst.
                float crack = white * Mathf.Exp(-t / 0.025f) * 0.9f;

                // Body: noise through a low-pass filter that closes over time.
                float cutoff = Mathf.Lerp(0.35f, 0.02f, Mathf.Clamp01(t / 1.5f));
                lp1 += cutoff * (white - lp1);
                lp2 += cutoff * (lp1 - lp2);
                float body = lp2 * 3.0f * (Mathf.Exp(-t / 0.55f) + 0.35f * Mathf.Exp(-t / 2.0f));

                // Sub-bass thump sweeping down from 70 Hz to 28 Hz.
                float f = Mathf.Lerp(70f, 28f, Mathf.Clamp01(t / 1.2f));
                float thump = Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t / 0.8f) * 0.8f;

                float attack = Mathf.Clamp01(t / 0.004f);
                float s = (crack + body + thump) * attack;
                s = (float)System.Math.Tanh(s * 1.4f); // soft clip for punch
                data[i] = s;
                peak = Mathf.Max(peak, Mathf.Abs(s));
            }

            float norm = peak > 0f ? 0.95f / peak : 1f;
            for (int i = 0; i < n; i++) data[i] *= norm;

            var c = AudioClip.Create("SyntheticExplosion", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        /// <summary>
        /// Plays a clip. volume above 1 amplifies (PlayOneShot volume scale is not clamped).
        /// positional = false: heard at full loudness wherever the listener is.
        /// </summary>
        public static void PlayAt(Vector3 pos, AudioClip c, bool delayBySpeedOfSound, float volume = 1f, bool positional = true)
        {
            if (c == null) return;

            var listener = Object.FindFirstObjectByType<AudioListener>();
            float delay = 0f;
            if (delayBySpeedOfSound && listener != null)
                delay = Vector3.Distance(listener.transform.position, pos) / SpeedOfSound;

            var go = new GameObject("SFX_" + c.name);
            go.transform.position = positional || listener == null ? pos : listener.transform.position;
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = positional ? 1f : 0f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 300f;
            src.maxDistance = 20000f;
            src.dopplerLevel = 0f;
            src.priority = 0;
            src.volume = 1f;

            var player = go.AddComponent<DelayedOneShot>();
            player.Play(src, c, Mathf.Max(0f, volume), delay);
            Object.Destroy(go, delay + c.length + 0.5f);
        }
    }

    /// <summary>Plays a one-shot after a delay (PlayOneShot allows volume above 1).</summary>
    public class DelayedOneShot : MonoBehaviour
    {
        public void Play(AudioSource src, AudioClip clip, float volume, float delay)
        {
            StartCoroutine(Run(src, clip, volume, delay));
        }

        private System.Collections.IEnumerator Run(AudioSource src, AudioClip clip, float volume, float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            src.PlayOneShot(clip, volume);
        }
    }
}
