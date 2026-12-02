using System;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>A blind ambusher that lures the player with a reply to the sound it actually heard.</summary>
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    public sealed class MimicController : MonoBehaviour, ISoundListener
    {
        [Serializable]
        private struct Phrase
        {
            public AudioClip english;
            public AudioClip russian;
            public AudioClip Clip => Application.systemLanguage == SystemLanguage.Russian && russian != null ? russian : english;
        }

        [SerializeField] private AudioSource mouth;
        [SerializeField] private Transform jaw;
        [SerializeField] private Phrase steps;
        [SerializeField] private Phrase mechanism;
        [SerializeField] private Phrase impact;
        [SerializeField] private Phrase voice;
        [SerializeField, Min(.1f)] private float approachSpeed = 2.45f;

        private MonsterStats stats;
        private CharacterController controller;
        private IDamageable prey;
        private Transform preyTransform;
        private Vector3 home, lastSound;
        private Quaternion restJaw;
        private MimicVoiceMemory heardVoice;
        private AudioClip replay;
        private int capture, priority;
        private SoundType pendingSound;
        private float answerAt, repeatAfter, followAfter, followUntil;

        public Vector3 ListenerPosition => mouth != null ? mouth.transform.position : transform.position;
        public float HearingSensitivity => stats != null ? stats.hearingSensitivity : 1f;

        private void Awake()
        {
            if (mouth == null)
            {
                enabled = false;
                return;
            }
            stats = GetComponent<MonsterStats>();
            controller = GetComponent<CharacterController>();
            home = transform.position;
            if (jaw != null) restJaw = jaw.localRotation;
        }

        private void OnEnable() => SoundBus.RegisterListener(this);

        private void OnDisable()
        {
            SoundBus.UnregisterListener(this);
            if (mouth != null)
            {
                mouth.Stop();
                mouth.clip = null;
            }
            if (replay != null) Destroy(replay);
            replay = null;
            heardVoice = null;
            prey = null;
            preyTransform = null;
            priority = 0;
            followUntil = 0f;
        }

        public void OnSoundHeard(in SoundEvent sound, float distance)
        {
            if (!stats.IsAlive || sound.IsReflection || sound.Type == SoundType.Enemy) return;
            if (sound.Source != null && sound.Source.TryGetComponent(out MonsterStats _)) return;
            int rank = sound.Type switch
            {
                SoundType.Voice => 3,
                SoundType.Interaction or SoundType.Impact => 2,
                SoundType.FootstepWalk or SoundType.FootstepRun or SoundType.Land => 1,
                _ => 0
            };
            if (rank == 0) return;

            if (priority == 0 || rank >= priority) lastSound = sound.Position;
            if (sound.Source != null && sound.Source.TryGetComponent(out IDamageable target) && target.IsAlive)
            {
                prey = target;
                preyTransform = sound.Source.transform;
            }

            bool newPhrase = sound.Type == SoundType.Voice && sound.Tag is int incomingId &&
                (heardVoice == null || capture != incomingId);
            if (Time.time < repeatAfter || rank < priority || rank == priority && !newPhrase) return;
            priority = rank;
            pendingSound = sound.Type;
            answerAt = Time.time + .68f;
            heardVoice = null;
            if (sound.Type == SoundType.Voice && sound.Tag is int id && sound.Source != null &&
                sound.Source.TryGetComponent(out MimicVoiceMemory memory))
            {
                heardVoice = memory;
                capture = id;
            }
        }

        private void Update()
        {
            if (!stats.IsAlive) return;
            if (replay != null && !mouth.isPlaying)
            {
                mouth.clip = null;
                Destroy(replay);
                replay = null;
            }
            if (priority > 0 && Time.time >= answerAt) Reply();
            if (jaw != null)
            {
                float movement = mouth.isPlaying ? 19f + Mathf.Sin(Time.time * 17f) * 11f : 0f;
                jaw.localRotation = restJaw * Quaternion.Euler(movement, 0, 0);
            }
            if (Time.time >= followAfter && Time.time < followUntil && !TryAttack()) Approach();
        }

        private void Reply()
        {
            if (heardVoice != null && heardVoice.IsRecording(capture) && Time.time < answerAt + 3.2f) return;
            if (replay != null) Destroy(replay);
            replay = null;
            if (heardVoice != null && heardVoice.TryCopy(capture, out float[] phrase, out int sampleRate))
            {
                Filter(phrase, sampleRate);
                replay = AudioClip.Create("Mimicked phrase", phrase.Length, 1, sampleRate, false);
                replay.SetData(phrase, 0);
            }
            heardVoice = null;
            AudioClip answer = replay != null ? replay : pendingSound switch
            {
                SoundType.Voice => voice.Clip,
                SoundType.Impact => impact.Clip,
                SoundType.Interaction => mechanism.Clip,
                _ => steps.Clip
            };

            priority = 0;
            mouth.pitch = .89f;
            mouth.clip = answer;
            float length = answer != null ? answer.length / mouth.pitch : 0f;
            if (answer != null) mouth.Play();
            // Its voice reveals the speaker, but does not feed any Stalker's hearing or its own memory.
            SoundBus.Emit(ListenerPosition, 26f, .8f, SoundType.Enemy, gameObject);
            followAfter = Time.time + Mathf.Min(length * .75f, 1.8f);
            followUntil = followAfter + 5.2f;
            repeatAfter = Time.time + Mathf.Max(7f, length + 4f);
        }

        private bool TryAttack()
        {
            if (preyTransform == null || prey == null || !prey.IsAlive) return false;
            if (!stats.CanAttack(preyTransform.position) || (preyTransform.position - lastSound).sqrMagnitude > 9f) return false;
            Vector3 end = preyTransform.position + Vector3.up * .9f;
            Vector3 start = transform.position + Vector3.up;
            if (Physics.Linecast(start, end, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore) &&
                !hit.transform.IsChildOf(preyTransform)) return false;
            return stats.TryAttack(prey);
        }

        private void Approach()
        {
            Vector3 goal = home + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(lastSound - home, Vector3.up), 13f);
            Vector3 delta = Vector3.ProjectOnPlane(goal - transform.position, Vector3.up);
            if (delta.sqrMagnitude < .35f) return;
            Vector3 direction = delta.normalized;
            Vector3 ahead = transform.position + direction * .7f + Vector3.up * .4f;
            if (!Physics.Raycast(ahead, Vector3.down, .95f, ~0, QueryTriggerInteraction.Ignore)) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), Time.deltaTime * 6f);
            controller.Move((direction * approachSpeed + Vector3.down * 4f) * Time.deltaTime);
        }

        private static void Filter(float[] phrase, int rate)
        {
            float smooth = 0f, slow = 0f;
            float peak = .04f;
            float fastGain = 1f - Mathf.Exp(-12000f / rate);
            float slowGain = 1f - Mathf.Exp(-1050f / rate);
            for (int i = 0; i < phrase.Length; i++)
            {
                smooth += (phrase[i] - smooth) * fastGain;
                slow += (smooth - slow) * slowGain;
                float flutter = .88f + .12f * Mathf.Sin(i * (24f * Mathf.PI / rate));
                float fade = Mathf.Clamp01(Mathf.Min(i, phrase.Length - 1 - i) / (rate * .022f));
                phrase[i] = (smooth - slow * .88f) * flutter * fade;
                peak = Mathf.Max(peak, Mathf.Abs(phrase[i]));
            }
            for (int i = 0; i < phrase.Length; i++) phrase[i] *= .83f / peak;
        }
    }
}
