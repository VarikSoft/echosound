using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    public sealed class DockCurrent : MonoBehaviour
    {
        [SerializeField] private AudioClip call, ping;
        [SerializeField] private Shader lens;
        [SerializeField] private Transform watcher, drifter;

        internal bool PanelOpen { get; set; }
        internal bool WatchingSea { get; private set; }
        private DockLens optics;
        private Transform observer;
        private AudioSource voice;
        private float time, attention, elapsed, dwell, swimTime;
        private Vector2 pupil;
        private int window = -1;
        private bool encountered, leftRail;
        private Vector3 target;
        private Quaternion bearing;

        private const float ImpactTime = .15f;
        private const float Withdrawn = 3.58f;
        private const float PingDuration = 2.8f;
        private float sincePing = PingDuration;
        private static readonly Vector3 Hydrophone = new(3.28f, 1.53f, -10.12f);
        private static readonly int PingRadius = Shader.PropertyToID("_DockPing");
        internal bool FacingSonar => Vector3.Dot(observer.forward,
            (transform.TransformPoint(Hydrophone) - observer.position).normalized) > .71f;

        internal string SonarPrompt => sincePing < PingDuration ? "Scanning   /   64 m" : "Ping sonar   /   64 m";

        internal void Ping()
        {
            if (sincePing < PingDuration) return;
            sincePing = 0;
            AudioManager.Instance.PlayClip(ping, transform.TransformPoint(Hydrophone), .19f,
                minDistance: 2f, maxDistance: 12f);
        }

        // The console blocks the line of sight even when the centre window is behind it.
        private static readonly Bounds ConsoleHousing = new(new Vector3(3.28f, 1.025f, -10.37f),
            new Vector3(2.64f, 2.05f, 1.381f));

        private const float RearmTime = 68f;

        private static readonly int Gaze = Shader.PropertyToID("_DockGaze");
        private static readonly int Strike = Shader.PropertyToID("_DockStrike");
        private static readonly int Contact = Shader.PropertyToID("_DockContact");
        private static readonly int Shadow = Shader.PropertyToID("_DockShadow");
        private static readonly int Veil = Shader.PropertyToID("_DockVeil");
        private static readonly int Emergence = Shader.PropertyToID("_Emergence");
        private static readonly int Impact = Shader.PropertyToID("_DockImpact");

        // Glass centre, outward direction and clear radius in observation hall space.
        private static readonly (Vector3 centre, Vector3 normal, float radius)[] Ports =
        {
            (new Vector3(0, 3.91f, -13.47f), Vector3.back, 4.32f),
            (new Vector3(8.10f, 3.47f, -11.40f), new Vector3(.609f, 0, -.793f), 2.66f),
            (new Vector3(-8.10f, 3.47f, -11.40f), new Vector3(-.609f, 0, -.793f), 2.66f)
        };

        internal void Observe(Camera eye, Transform deck)
        {
            observer = eye.transform;
            optics = eye.gameObject.AddComponent<DockLens>();
            optics.Setup(lens, deck);
        }

        private void Start()
        {
            voice = watcher.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.clip = call;
            voice.outputAudioMixerGroup = AudioManager.Instance.sfxGroup;
            voice.rolloffMode = AudioRolloffMode.Linear;
            voice.minDistance = 11;
            voice.maxDistance = 48;
            voice.spatialBlend = .33f;
            voice.dopplerLevel = 0;
            voice.volume = .78f;
            Shader.SetGlobalFloat(PingRadius, 2f);
            ClearWater();
        }

        private int LookAtPort(out Vector3 focus)
        {
            focus = default;
            if (PanelOpen) return -1;
            Vector3 p = transform.InverseTransformPoint(observer.position);
            Vector3 direction = transform.InverseTransformDirection(observer.forward);
            for (int i = 0; i < Ports.Length; i++)
            {
                var (centre, normal, radius) = Ports[i];
                float distance = Vector3.Dot(centre - p, normal);
                float forward = Vector3.Dot(direction, normal);
                if (distance < 0 || distance > 4.65f || forward < .55f) continue;
                float toGlass = distance / forward;
                if (ConsoleHousing.IntersectRay(new Ray(p, direction), out float toPanel) && toPanel < toGlass)
                    continue;
                Vector3 point = p + direction * toGlass;
                if ((point - centre).sqrMagnitude > radius * radius) continue;
                focus = centre + Vector3.ClampMagnitude(point - centre, radius * .62f);
                focus.y = Mathf.Clamp(focus.y, 2.35f, 3.93f);
                return i;
            }
            return -1;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (!observer || dt <= 0) return;
            time += dt;
            Swim(dt);
            int port = LookAtPort(out Vector3 focus);
            WatchingSea = port >= 0;
            sincePing = Mathf.Min(sincePing + dt, PingDuration * 2f);
            Shader.SetGlobalFloat(PingRadius, sincePing / PingDuration);
            if (!encountered)
            {
                if (port != window || port < 0) attention = 0;
                window = port;
                if (port < 0 || time < 3.4f) return;
                if (attention == 0) dwell = 2.26f + 1.38f * Mathf.PerlinNoise(time * .57f, port + 1.37f);
                attention += dt;
                if (attention < dwell) return;
                Vector3 ray = transform.InverseTransformDirection(observer.forward);
                target = focus + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(ray, Ports[port].normal) * 2.7f, 1.61f);
                bearing = Quaternion.LookRotation(-Ports[port].normal);
                encountered = true;
                leftRail = false;
                elapsed = 0;
                watcher.gameObject.SetActive(true);
                Approach();
                voice.Play();
                return;
            }

            // Keep the strike in time with the audio even at low frame rates.
            elapsed += dt;
            if (elapsed < Withdrawn)
            {
                Approach();
                return;
            }
            if (watcher.gameObject.activeSelf)
            {
                watcher.gameObject.SetActive(false);
                ClearWater();
            }
            if (transform.InverseTransformPoint(observer.position).z > -2f) leftRail = true;
            if (elapsed >= RearmTime && leftRail)
            {
                encountered = false;
                attention = 0;
            }
        }

        private float Ease(float from, float to) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, elapsed));

        // The distant animal swims on its own clock, independent of the window trigger.
        // Leave the entire tail beyond the trench before wrapping the pass.
        private void Swim(float dt)
        {
            swimTime += dt;
            float phase = Mathf.Repeat(swimTime + 10f, 47f) - 18f;
            float outer = phase - Mathf.Clamp(phase, -5f, 5f);
            float x = phase * 1.73f + outer * (Mathf.Sqrt(outer * outer + 25f) - 5f) * .46f;
            float heave = Mathf.Sin(swimTime * .54f);
            drifter.localPosition = new Vector3(x, 32.44f + 1.59f * heave,
                -64f - 3.2f * Mathf.Cos(swimTime * .36f) - .005f * x * x);
            drifter.localRotation = Quaternion.Euler(21 + 3 * heave, 0, 3.5f * Mathf.Cos(swimTime * .49f));

            Vector3 direction = drifter.InverseTransformPoint(observer.position).normalized;
            Vector2 fixation = Vector2.ClampMagnitude(new Vector2(direction.x * 17, direction.y * 12), 2.84f);
            pupil = Vector2.Lerp(pupil, fixation, 1 - Mathf.Exp(-8f * dt));
            float blink = Mathf.Abs(Mathf.Repeat(swimTime + .49f, 9.7f) - 4.85f);
            float opening = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.038f, .34f, blink));
            // Both ends of the route disappear into the murk beyond the side windows.
            float clarity = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-18, -13, phase))
                * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(29, 22, phase));
            Shader.SetGlobalVector(Gaze, new Vector4(pupil.x, pupil.y, opening, clarity));
        }

        private void Approach()
        {
            // Strike from below the sill. The only cue before contact is the water
            // displaced in the last few frames, never a silhouette parked offshore.
            float rush = Ease(0, ImpactTime);
            float beat = Mathf.Max(0, elapsed - ImpactTime);
            float impact = elapsed < ImpactTime ? 0 : Mathf.Exp(-beat * 8.6f);
            float bite = Ease(.41f, .53f) * (1 - Ease(.57f, .91f));
            float release = Ease(.94f, 2.12f);
            float escape = Ease(1.48f, Withdrawn);
            float distance = 14.8f - 9.68f * rush + .83f * Mathf.Sin(beat * 21) * impact
                             + .65f * Ease(.2f, .4f) - .57f * bite + 6.15f * release + 30 * escape;
            float drift = 5.2f * (1 - rush) - .52f + .78f * Mathf.Sin(beat * 4.12f) - 14 * escape;
            float height = -17 * (1 - rush) + .916f + .48f * Mathf.Sin(beat * 5.1f) - 2.12f * release - 19 * escape;
            watcher.localPosition = target + bearing * new Vector3(drift, height, -distance);
            watcher.localRotation = bearing * Quaternion.Euler(-22 + 22 * rush - 13 * release,
                -23 + 31 * rush - 13 * Mathf.Sin(beat * 5.89f) + 39 * escape,
                -33 + 16 * rush + 20 * Mathf.Sin(beat * 5.23f) + 28 * release);
            SetContact(watcher.localPosition);
            Shader.SetGlobalVector(Strike, new Vector4(target.x, target.y, target.z, beat));
            Shader.SetGlobalFloat(Veil, Ease(.028f, .105f) * (1 - Ease(1.91f, 3.12f)));
            Shader.SetGlobalFloat(Shadow, rush * (.39f + .32f * impact) * (1 - release));
            Shader.SetGlobalFloat(Emergence, rush * (1 - escape));
            Shader.SetGlobalFloat(Impact, impact + .26f * bite);
        }

        private static void SetContact(Vector3 p) =>
            Shader.SetGlobalVector(Contact, new Vector4(-p.x / 64f, -(p.z + 10.37f) / 64f, 0, 0));

        private static void ClearWater()
        {
            Shader.SetGlobalFloat(Veil, 0);
            Shader.SetGlobalFloat(Shadow, 0);
            Shader.SetGlobalFloat(Emergence, 0);
            Shader.SetGlobalFloat(Impact, 0);
            Shader.SetGlobalVector(Strike, Vector4.zero);
            SetContact(new Vector3(100, 0, -100));
        }

        private void OnDisable()
        {
            ClearWater();
            Shader.SetGlobalVector(Gaze, Vector4.zero);
            Shader.SetGlobalFloat(PingRadius, 2f);
            if (!optics) return;
            optics.enabled = false;
            Destroy(optics);
        }
    }
}
