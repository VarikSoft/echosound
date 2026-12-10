using System;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Combat
{
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    public sealed class MimicController : MonoBehaviour, ISoundListener
    {
        [SerializeField] private AudioSource mouth;
        [SerializeField] private Transform jaw;
        [SerializeField] private SoundCue lungeCue, coilCue, dropCue;
        [SerializeField, Min(.1f)] private float approachSpeed = 2.45f;
        [SerializeField, Min(.1f)] private float patrolSpeed = 1.65f;
        [SerializeField, Min(.1f)] private float confirmationTime = .85f;
        [SerializeField, Min(2f)] private float gripDuration = 3.2f;

        public enum AttackPhase { None, Windup, Lunge, Grip, Recover }
        public AttackPhase Phase { get; private set; }
        public bool IsListening => waitingAtSound || Phase == AttackPhase.Windup;
        public float PoseProgress => Mathf.Clamp01((Time.time - phaseStarted) / phaseDuration);
        public float StrikeSide { get; private set; } = 1f;
        public Vector3 StrikePoint { get; private set; }
        public Vector3 CrawlVelocity => motor != null ? motor.Velocity : Vector3.zero;
        public bool Dropping { get; private set; }
        public CreatureGrabStyle GripStyle { get; private set; }
        public Vector3 ListenerPosition => mouth != null ? mouth.transform.position : transform.position;
        public float HearingSensitivity => stats != null ? stats.hearingSensitivity : 1f;

        private MonsterStats stats;
        private SurfaceCrawl motor;
        private IDamageable prey, strikeVictim;
        private Transform preyTransform, strikeTarget;
        private Vector3 lastSound, strikeOrigin, strikeDirection;
        private float turnAt, investigateUntil, nextStrikeAt, preyHeardAt, strikeConfirmedAt;
        private bool waitingAtSound;
        private bool coilNext = true;
        private ICreatureGrabTarget held;
        private float phaseStarted, phaseDuration = 1f;
        private Quaternion restJaw;
        private MimicVoiceMemory heardVoice;
        private AudioClip replay;
        private int capture;
        private float voiceHeardAt = float.NegativeInfinity;

        private void Awake()
        {
            stats = GetComponent<MonsterStats>();
            motor = new SurfaceCrawl(GetComponent<CharacterController>());
            turnAt = Time.time + 5.5f;
            if (jaw != null) restJaw = jaw.localRotation;
        }

        private void OnEnable() => SoundBus.RegisterListener(this);

        private void OnDisable()
        {
            SoundBus.UnregisterListener(this);
            Release();
            StopVoice();
            Phase = AttackPhase.None;
            heardVoice = null;
            prey = null;
            preyTransform = null;
            investigateUntil = 0f;
            waitingAtSound = false;
        }

        public void OnSoundHeard(in SoundEvent sound, float distance)
        {
            if (stats == null || !stats.IsAlive || sound.IsReflection || sound.Type == SoundType.Enemy ||
                sound.Source != null && sound.Source.TryGetComponent(out MonsterStats _)) return;
            if (sound.Type is not (SoundType.Voice or SoundType.Interaction or SoundType.Impact or SoundType.FootstepWalk
                or SoundType.FootstepRun or SoundType.Land)) return;

            lastSound = sound.Position;
            investigateUntil = Time.time + 7f;
            waitingAtSound = false;
            if (sound.Source == null || !sound.Source.TryGetComponent(out IDamageable target) || !target.IsAlive)
            {
                prey = null;
                preyTransform = null;
                return;
            }

            prey = target;
            preyTransform = sound.Source.transform;
            preyHeardAt = sound.Timestamp;
            if (sound.Type == SoundType.Voice && sound.Tag is int id && sound.Timestamp >= voiceHeardAt &&
                sound.Source.TryGetComponent(out MimicVoiceMemory memory))
            {
                heardVoice = memory;
                voiceHeardAt = sound.Timestamp;
                capture = id;
            }
            if (Phase == AttackPhase.Windup && preyTransform == strikeTarget && sound.Timestamp >= phaseStarted &&
                CanPounce(sound.Position, preyTransform))
            {
                strikeConfirmedAt = sound.Timestamp;
                AimStrike(sound.Position);
            }
        }

        private void Update()
        {
            if (!stats.IsAlive)
            {
                if (Phase != AttackPhase.None) StopVoice();
                Release();
                Phase = AttackPhase.None;
                motor.Step(Vector3.zero, 0f);
                return;
            }

            if (Phase != AttackPhase.None) UpdateAttack();
            else if (!PrepareAttack()) Roam();

            if (jaw == null) return;
            float opening = Phase switch
            {
                AttackPhase.Windup => Mathf.Lerp(4f, 18f, PoseProgress),
                AttackPhase.Lunge => 46f,
                AttackPhase.Grip => GripStyle == CreatureGrabStyle.MimicDrop
                    ? 35f + Mathf.Sin(PoseProgress * 27f) * 13f
                    : 25f + Mathf.Sin(PoseProgress * 17f) * 18f,
                AttackPhase.Recover => Mathf.Lerp(23f, 0f, PoseProgress),
                _ => 0f
            };
            jaw.localRotation = restJaw * Quaternion.Euler(opening, 0f, 0f);
        }

        private bool PrepareAttack()
        {
            if (!motor.Attached || Time.time < nextStrikeAt || Time.time - preyHeardAt > confirmationTime ||
                preyTransform == null || prey == null || !prey.IsAlive || !CanPounce(lastSound, preyTransform)) return false;

            strikeTarget = preyTransform;
            strikeVictim = prey;
            strikeConfirmedAt = float.NegativeInfinity;
            AimStrike(lastSound);
            StrikeSide = -StrikeSide;
            Dropping = motor.Normal.y < .5f;
            StartAttack(AttackPhase.Windup, confirmationTime);
            return true;
        }

        private void AimStrike(Vector3 soundOrigin)
        {
            strikeOrigin = soundOrigin;
            StrikePoint = soundOrigin + Vector3.up * .86f;
            Vector3 direction = Vector3.ProjectOnPlane(soundOrigin - transform.position, Vector3.up);
            strikeDirection = direction.sqrMagnitude > .001f ? direction.normalized : motor.Heading;
        }

        private void UpdateAttack()
        {
            switch (Phase)
            {
                case AttackPhase.Windup:
                    motor.Step(strikeOrigin - transform.position, 0f);
                    if (PoseProgress < 1f) break;
                    if (strikeConfirmedAt >= phaseStarted) Lunge();
                    else Recover();
                    break;
                case AttackPhase.Lunge:
                    motor.Step(strikeDirection, Dropping ? 0f : 5.9f);
                    if (PoseProgress >= .15f && TrySecure()) return;
                    if (PoseProgress >= 1f) Recover();
                    break;
                case AttackPhase.Grip:
                    motor.Step(Vector3.zero, 0f);
                    if (strikeTarget == null || strikeVictim == null || !strikeVictim.IsAlive ||
                        !held.PullToward(this, PullPoint(), 4f, Time.deltaTime))
                    {
                        Recover();
                        break;
                    }
                    held.AimGrab(this, ListenerPosition);
                    StrikePoint = strikeTarget.position + Vector3.up * .88f;
                    if (PoseProgress < 1f) break;
                    if (HasReach(strikeTarget.position + Vector3.up * .7f, strikeTarget))
                        stats.TryAttack(strikeVictim);
                    Recover();
                    break;
                case AttackPhase.Recover:
                    motor.Step(Vector3.zero, 0f);
                    if (PoseProgress >= 1f) Phase = AttackPhase.None;
                    break;
            }
        }

        private void Lunge()
        {
            if (Dropping)
            {
                Vector3 delta = strikeOrigin - transform.position;
                float dropTime = Mathf.Sqrt(Mathf.Max(.35f, -.19f * delta.y));
                motor.Drop(delta, Mathf.Min(5.5f, Vector3.ProjectOnPlane(delta, Vector3.up).magnitude / dropTime));
                StartAttack(AttackPhase.Lunge, dropTime + .45f);
            }
            else StartAttack(AttackPhase.Lunge, .34f);
            if (lungeCue != null) AudioManager.Instance.Play(lungeCue, ListenerPosition);
            SoundBus.Emit(ListenerPosition, 11f, .8f, SoundType.Enemy, gameObject);
        }

        private bool TrySecure()
        {
            if (strikeTarget == null || strikeVictim == null || !strikeVictim.IsAlive ||
                !stats.CanAttack(strikeTarget.position) || !HasReach(strikeTarget.position + Vector3.up * .7f, strikeTarget)) return false;
            Vector3 offset = Vector3.ProjectOnPlane(strikeTarget.position - transform.position, Vector3.up);
            if (offset.sqrMagnitude > .16f && Vector3.Dot(strikeDirection, offset.normalized) < .48f) return false;
            if (!strikeTarget.TryGetComponent(out ICreatureGrabTarget grabTarget))
            {
                stats.TryAttack(strikeVictim);
                Recover();
                return true;
            }
            CreatureGrabStyle style = Dropping || !coilNext ? CreatureGrabStyle.MimicDrop : CreatureGrabStyle.MimicCoil;
            Vector3 side = Vector3.Cross(Vector3.up, strikeDirection) * StrikeSide;
            Vector3 yank = style == CreatureGrabStyle.MimicDrop
                ? Vector3.up * .9f - strikeDirection * .8f
                : Vector3.up * 1.5f + side * 1.55f;
            if (!grabTarget.TryGrab(this, yank, ListenerPosition, StrikeSide, style, gripDuration)) return false;
            held = grabTarget;
            GripStyle = style;
            coilNext = style == CreatureGrabStyle.MimicDrop;
            PlayGripSound();
            SoundBus.Emit(ListenerPosition, 16f, 1.04f, SoundType.Enemy, gameObject);
            StartAttack(AttackPhase.Grip, gripDuration);
            return true;
        }

        private Vector3 PullPoint()
        {
            Vector3 forward = Vector3.ProjectOnPlane(motor.Heading, Vector3.up).normalized;
            if (forward.sqrMagnitude < .001f) forward = strikeDirection;
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            float sway = GripStyle == CreatureGrabStyle.MimicCoil ? Mathf.Sin(PoseProgress * 13f) * .32f : 0f;
            return transform.position + forward * .9f + side * sway;
        }

        private bool CanPounce(Vector3 soundPosition, Transform target)
        {
            Vector3 delta = soundPosition - transform.position;
            bool near = motor.Normal.y > .5f ? delta.sqrMagnitude <= 2.75f * 2.75f
                : delta.y <= .85f && delta.y >= -6.2f && Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude <= 2.7f * 2.7f;
            return near && HasReach(soundPosition + Vector3.up * .66f, target);
        }

        private bool HasReach(Vector3 position, Transform target) =>
            !Physics.Linecast(ListenerPosition, position, out RaycastHit hit, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) || hit.transform.IsChildOf(target);

        private void Recover()
        {
            Release();
            StopVoice();
            nextStrikeAt = Time.time + 2.5f;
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
                Vector3 delta = lastSound - transform.position;
                bool reached = Vector3.ProjectOnPlane(delta, motor.Normal).sqrMagnitude < .62f;
                motor.Step(reached ? Vector3.zero : delta, reached ? 0f : approachSpeed);
                if (reached && !waitingAtSound)
                {
                    waitingAtSound = true;
                    investigateUntil = Mathf.Min(investigateUntil, Time.time + 1.15f);
                }
                return;
            }
            waitingAtSound = false;
            Vector3 heading = motor.Heading;
            if (Time.time >= turnAt)
            {
                heading = Quaternion.AngleAxis(UnityEngine.Random.Range(-70f, 70f), motor.Normal) * heading;
                turnAt = Time.time + UnityEngine.Random.Range(3.2f, 8.5f);
                // Give a new crawl heading time to take effect instead of resetting it after one frame.
                patrolTurn = heading;
                turnUntil = Time.time + .6f;
            }
            motor.Step(Time.time < turnUntil ? patrolTurn : heading, patrolSpeed);
        }

        private Vector3 patrolTurn;
        private float turnUntil;

        private void PlayGripSound()
        {
            if (mouth == null) return;
            mouth.outputAudioMixerGroup = AudioManager.Instance.sfxGroup;
            mouth.pitch = 1f;
            SoundCue cue = GripStyle == CreatureGrabStyle.MimicDrop ? dropCue : coilCue;
            if (cue != null)
            {
                var (clip, volume, _) = cue.EvaluatePlayback();
                if (clip != null) mouth.PlayOneShot(clip, volume);
            }
            if (heardVoice != null && Time.time - voiceHeardAt < 12f &&
                heardVoice.TryCopy(capture, out float[] phrase, out int rate))
            {
                int length = Mathf.Min(phrase.Length, rate * 2);
                if (length == 0) return;
                if (phrase.Length > length) Array.Resize(ref phrase, length);
                replay = AudioClip.Create("Mimic attack phrase", length, 1, rate, false);
                replay.SetData(phrase, 0);
                mouth.PlayOneShot(replay, .24f);
            }
        }

        private void StopVoice()
        {
            if (mouth != null)
            {
                mouth.Stop();
                mouth.clip = null;
            }
            if (replay != null) Destroy(replay);
            replay = null;
        }
    }
}
