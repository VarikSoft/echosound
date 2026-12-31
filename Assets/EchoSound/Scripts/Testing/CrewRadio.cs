using EchoSound.UI;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>
    /// Bought crew radio. Switched on it hisses with static, and crew speech between two switched-on
    /// radios arrives at any range, band-limited and crackling as if through a handset.
    /// Switched off it is silent and speech is heard only in the room, as before.
    /// It is worn, not held: it takes no hand or pack slot and works with the camera tablet raised.
    /// </summary>
    public sealed class CrewRadio : MonoBehaviour
    {
        public KeyCode toggleKey = KeyCode.K;
        [Range(0, 1)] public float hiss = .05f;

        private const int Rate = 22050;
        private static AudioClip staticLoop, click;
        private AudioSource noise, blip;
        private VisorHUD visor;
        private float receiving;

        public bool On { get; private set; }

        /// <summary>Whether this diver carries a radio that is switched on.</summary>
        public static bool Live(Component diver) => diver && diver.TryGetComponent<CrewRadio>(out var radio) && radio.On;

        private void Awake()
        {
            if (!staticLoop) staticLoop = Static();
            if (!click) click = Click();
            var group = Sound.AudioManager.Instance ? Sound.AudioManager.Instance.sfxGroup : null;
            noise = gameObject.AddComponent<AudioSource>();
            noise.clip = staticLoop;
            noise.loop = true;
            noise.playOnAwake = false;
            noise.spatialBlend = 0;
            noise.outputAudioMixerGroup = group;
            blip = gameObject.AddComponent<AudioSource>();
            blip.playOnAwake = false;
            blip.spatialBlend = 0;
            blip.outputAudioMixerGroup = group;
        }

        private void Start() => Hint();

        private void Update()
        {
            if (!visor) { visor = TryGetComponent<PlayerStatsHUD>(out var stats) ? stats.Visor : null; Hint(); }
            if (Input.GetKeyDown(toggleKey) && (Cursor.lockState == CursorLockMode.Locked || Sound.PushToTalkVoice.ScreenUp) && Time.timeScale > 0f) Set(!On);
            if (!On) return;
            // The hiss swells a little while someone is talking through it, like an open squelch.
            float target = Time.unscaledTime - receiving < .3f ? hiss * 1.8f : hiss;
            noise.volume = Mathf.MoveTowards(noise.volume, target, Time.unscaledDeltaTime * .4f);
        }

        private void OnDisable() => Set(false);

        public void Set(bool on)
        {
            if (on == On) return;
            On = on;
            if (blip && isActiveAndEnabled) blip.PlayOneShot(click, .35f);
            if (noise)
            {
                if (on) { noise.volume = hiss; noise.time = Random.Range(0, staticLoop.length * .9f); noise.Play(); }
                else noise.Stop();
            }
            Hint();
        }

        /// <summary>Marks speech arriving over the radio.</summary>
        internal void Heard() => receiving = Time.unscaledTime;

        private void Hint()
        {
            if (visor) visor.SetRadio(toggleKey, On);
        }

        /// <summary>Handset speech: louder, clipped, with hiss and the odd crackle mixed in.</summary>
        internal static void Degrade(float[] samples, ref uint seed)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i] * 2.2f;
                s = s / (1 + Mathf.Abs(s));
                float n = Noise(ref seed);
                if ((Next(ref seed) & 1023) < 2) n *= 9;
                samples[i] = s * .85f + n * .035f;
            }
        }

        private static uint Next(ref uint x) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        private static float Noise(ref uint x) => (Next(ref x) & 0xFFFF) / 32767.5f - 1f;

        // Two seconds of band-limited hiss with a slow flutter and sparse crackles, seamless at the loop.
        private static AudioClip Static()
        {
            int length = Rate * 2;
            var data = new float[length];
            uint seed = 0x9E3779B9;
            float low = 0, high = 0;
            for (int i = 0; i < length; i++)
            {
                float white = Noise(ref seed);
                low += (white - low) * .45f;
                high = low - high * .2f;
                float t = (float)i / length;
                float flutter = .75f + .25f * Mathf.Sin(t * Mathf.PI * 2 * 3) * Mathf.Sin(t * Mathf.PI * 2 * 7);
                float crackle = (Next(ref seed) & 4095) < 3 ? Noise(ref seed) * 3 : 0;
                data[i] = Mathf.Clamp(high * flutter + crackle, -1, 1) * .6f;
            }
            var clip = AudioClip.Create("Radio static", length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // A short key click with a burst of static.
        private static AudioClip Click()
        {
            int length = Rate / 12;
            var data = new float[length];
            uint seed = 12345;
            for (int i = 0; i < length; i++)
            {
                float fade = 1 - (float)i / length;
                data[i] = (i < 60 ? (i % 20 < 10 ? .8f : -.8f) : 0) + Noise(ref seed) * .5f * fade * fade;
            }
            var clip = AudioClip.Create("Radio click", length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
