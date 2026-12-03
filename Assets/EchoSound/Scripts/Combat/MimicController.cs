using System;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>A blind wanderer that investigates acoustic trails, lures and seizes nearby prey.</summary>
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    public sealed class MimicController : MonoBehaviour, ISoundListener
    {
        [Serializable]
        private struct Phrase
        {
            public AudioClip english;
            public AudioClip russian;
            public AudioClip Clip => english != null ? english : russian;
        }

        [SerializeField] private AudioSource mouth;
        [SerializeField] private Transform jaw;
        [SerializeField] private Phrase steps;
        [SerializeField] private Phrase mechanism;
        [SerializeField] private Phrase impact;
        [SerializeField] private Phrase voice;
        [SerializeField] private SoundCue movementCue;
        [SerializeField, Min(.1f)] private float approachSpeed = 2.45f;
        [SerializeField, Min(.1f)] private float patrolSpeed = 1.65f;
        [SerializeField, Min(2f)] private float patrolRadius = 9f;

        public enum AttackPhase { None, Windup, Lunge, Grip, Recover }
        public AttackPhase Phase { get; private set; }
        public float PoseProgress => Mathf.Clamp01((Time.time - phaseStarted) / phaseDuration);
        public float StrikeSide { get; private set; } = 1f;
        public Vector3 StrikePoint { get; private set; }

        private MonsterStats stats;
        private CreatureLocomotion legs;
        private IDamageable prey;
        private Transform preyTransform;
        private Vector3 home, lastSound, patrolPoint;
        private float patrolAfter, investigateUntil, nextStrikeAt, movementSoundAt;
        private Transform strikeTarget;
        private IDamageable strikeVictim;
        private ICreatureGrabTarget held;
        private Vector3 strikeDirection;
        private float phaseStarted, phaseDuration = 1f;
        private Quaternion restJaw;
        private MimicVoiceMemory heardVoice, lastVoiceSource;
        private AudioClip replay;
        private int capture, priority;
        private float voiceHeardAt;
        private SoundType pendingSound;
        private float answerAt, repeatAfter;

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
            legs = new CreatureLocomotion(GetComponent<CharacterController>());
            movementCue ??= Resources.Load<SoundCue>("Audio/Monsters/Stalker_Footstep");
            home = transform.position;
            patrolPoint = home;
            patrolAfter = Time.time + .6f;
            if (jaw != null) restJaw = jaw.localRotation;
        }

        private void OnEnable() => SoundBus.RegisterListener(this);

        private void OnDisable()
        {
            SoundBus.UnregisterListener(this);
            Release();
            Phase = AttackPhase.None;
            if (mouth != null)
            {
                mouth.Stop();
                mouth.clip = null;
            }
            if (replay != null) Destroy(replay);
            replay = null;
            heardVoice = null;
            lastVoiceSource = null;
            prey = null;
            preyTransform = null;
            priority = 0;
            investigateUntil = 0f;
            voiceHeardAt = float.NegativeInfinity;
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

            lastSound = sound.Position;
            investigateUntil = Time.time + 7f;
            if (sound.Source != null && sound.Source.TryGetComponent(out IDamageable target) && target.IsAlive)
            {
                prey = target;
                preyTransform = sound.Source.transform;
            }
            else
            {
                prey = null;
                preyTransform = null;
            }

            if (sound.Type == SoundType.Voice && sound.Tag is int id && sound.Source != null &&
                sound.Source.TryGetComponent(out MimicVoiceMemory memory))
            {
                if (sound.Timestamp < voiceHeardAt || (lastVoiceSource == memory && capture == id)) return;
                voiceHeardAt = sound.Timestamp;
                lastVoiceSource = memory;
                heardVoice = memory;
                capture = id;
                priority = rank;
                pendingSound = sound.Type;
                answerAt = Time.time + .32f;
                return;
            }

            if (Time.time < repeatAfter || rank <= priority || replay != null) return;
            priority = rank;
            pendingSound = sound.Type;
            answerAt = Time.time + .68f;
        }

        private void Update()
        {
            if (!stats.IsAlive)
            {
                Release();
                Phase = AttackPhase.None;
                return;
            }
            if (replay != null && !mouth.isPlaying)
            {
                mouth.clip = null;
                Destroy(replay);
                replay = null;
            }
            if (priority > 0 && Time.time >= answerAt && replay == null) Reply();
            if (Phase != AttackPhase.None) UpdateAttack();
            else if (!PrepareAttack()) Roam();

            if (jaw != null)
            {
                float movement = mouth.isPlaying ? 19f + Mathf.Sin(Time.time * 17f) * 11f : 0f;
                if (Phase == AttackPhase.Lunge) movement = 42f;
                if (Phase == AttackPhase.Grip) movement = Mathf.Lerp(47f, 4f, PoseProgress);
                jaw.localRotation = restJaw * Quaternion.Euler(movement, 0, 0);
            }
        }

        private void Reply()
        {
            if (heardVoice != null && heardVoice.IsRecording(capture)) return;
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
            mouth.pitch = replay != null ? .95f : .89f;
            mouth.clip = answer;
            float length = answer != null ? answer.length / mouth.pitch : 0f;
            if (answer != null) mouth.Play();
            // Its voice reveals the speaker, but does not feed any Stalker's hearing or its own memory.
            SoundBus.Emit(ListenerPosition, 26f, .8f, SoundType.Enemy, gameObject);
            repeatAfter = Time.time + Mathf.Max(7f, length + 4f);
        }

        private bool PrepareAttack()
        {
            if (Time.time < nextStrikeAt || Time.time >= investigateUntil ||
                preyTransform == null || prey == null || !prey.IsAlive) return false;
            Vector3 target = preyTransform.position;
            if ((target - lastSound).sqrMagnitude > 7.3f || (target - transform.position).sqrMagnitude > 7.3f ||
                !HasReach(preyTransform)) return false;

            strikeTarget = preyTransform;
            strikeVictim = prey;
            StrikePoint = target + Vector3.up * 1.15f;
            strikeDirection = Vector3.ProjectOnPlane(target - transform.position, Vector3.up).normalized;
            StrikeSide = -StrikeSide;
            StartAttack(AttackPhase.Windup, .46f);
            stats.PlayAlertSound();
            SoundBus.Emit(ListenerPosition, 9f, .65f, SoundType.Enemy, gameObject);
            return true;
        }

        private void UpdateAttack()
        {
            switch (Phase)
            {
                case AttackPhase.Windup:
                    legs.Ground();
                    legs.Face(strikeDirection, 13f);
                    if (PoseProgress >= 1f) StartAttack(AttackPhase.Lunge, .25f);
                    break;
                case AttackPhase.Lunge:
                    if (legs.CanAdvance(strikeDirection)) legs.Move(strikeDirection, 5.9f);
                    if (PoseProgress >= .24f && TrySecure()) return;
                    if (PoseProgress >= 1f) Recover();
                    break;
                case AttackPhase.Grip:
                    legs.Ground();
                    if (strikeTarget == null || strikeVictim == null || !strikeVictim.IsAlive ||
                        !held.PullToward(this, transform.position + transform.forward * .86f, 4.5f, Time.deltaTime))
                    {
                        Recover();
                        break;
                    }
                    StrikePoint = strikeTarget.position + Vector3.up * 1.17f;
                    if (PoseProgress < 1f) break;
                    stats.TryAttack(strikeVictim);
                    Recover();
                    break;
                case AttackPhase.Recover:
                    legs.Ground();
                    if (PoseProgress >= 1f) Phase = AttackPhase.None;
                    break;
            }
        }

        private bool TrySecure()
        {
            if (strikeTarget == null || strikeVictim == null || !strikeVictim.IsAlive ||
                !stats.CanAttack(strikeTarget.position) || !HasReach(strikeTarget)) return false;
            Vector3 towardsPrey = Vector3.ProjectOnPlane(strikeTarget.position - transform.position, Vector3.up).normalized;
            if (Vector3.Dot(strikeDirection, towardsPrey) < .57f) return false;
            if (!strikeTarget.TryGetComponent(out ICreatureGrabTarget grabTarget))
            {
                stats.TryAttack(strikeVictim);
                Recover();
                return true;
            }
            Vector3 sideways = Vector3.Cross(Vector3.up, strikeDirection);
            Vector3 lift = Vector3.up * 2.85f - strikeDirection * .92f + sideways * (StrikeSide * 1.35f);
            if (!grabTarget.TryGrab(this, lift, ListenerPosition, StrikeSide)) return false;
            held = grabTarget;
            SoundBus.Emit(ListenerPosition, 15f, 1.05f, SoundType.Enemy, gameObject);
            StartAttack(AttackPhase.Grip, .77f);
            return true;
        }

        private bool HasReach(Transform target) =>
            !Physics.Linecast(transform.position + Vector3.up, target.position + Vector3.up * .94f,
                out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
            hit.transform.IsChildOf(target);

        private void Recover()
        {
            Release();
            nextStrikeAt = Time.time + 2.3f;
            legs.ResetPath();
            StartAttack(AttackPhase.Recover, .62f);
        }

        private void Release()
        {
            if (held is MonoBehaviour behaviour && behaviour != null) held.ReleaseGrab(this);
            held = null;
            strikeTarget = null;
            strikeVictim = null;
        }

        private void StartAttack(AttackPhase phase, float duration)
        {
            Phase = phase;
            phaseStarted = Time.time;
            phaseDuration = duration;
        }

        private void Roam()
        {
            if (Time.time < investigateUntil)
            {
                if (legs.Travel(lastSound, .66f, approachSpeed, 7f)) GiveFootstep(.46f);
                return;
            }
            if (legs.Travel(patrolPoint, .58f, patrolSpeed, 6f))
            {
                GiveFootstep(.74f);
                return;
            }
            if (Time.time < patrolAfter) return;
            patrolPoint = legs.PickPatrolPoint(home, patrolRadius);
            patrolAfter = Time.time + UnityEngine.Random.Range(.65f, 1.6f);
            legs.ResetPath();
        }

        private void GiveFootstep(float interval)
        {
            if (Time.time < movementSoundAt) return;
            movementSoundAt = Time.time + interval;
            if (movementCue != null)
            {
                AudioSource source = AudioManager.Instance.Play(movementCue, transform.position);
                if (source != null) source.volume *= .43f;
            }
            if (movementCue == null || !movementCue.emitToSoundBus)
                SoundBus.Emit(transform.position, 6.4f, .29f, SoundType.Enemy, gameObject);
        }

        private static void Filter(float[] phrase, int rate)
        {
            float smooth = 0f, slow = 0f;
            float peak = .04f;
            float fastGain = 1f - Mathf.Exp(-22000f / rate);
            float slowGain = 1f - Mathf.Exp(-570f / rate);
            for (int i = 0; i < phrase.Length; i++)
            {
                smooth += (phrase[i] - smooth) * fastGain;
                slow += (smooth - slow) * slowGain;
                float flutter = .96f + .04f * Mathf.Sin(i * (24f * Mathf.PI / rate));
                float fade = Mathf.Clamp01(Mathf.Min(i, phrase.Length - 1 - i) / (rate * .022f));
                phrase[i] = (smooth - slow * .7f) * flutter * fade;
                peak = Mathf.Max(peak, Mathf.Abs(phrase[i]));
            }
            for (int i = 0; i < phrase.Length; i++) phrase[i] *= .83f / peak;
        }
    }
}
