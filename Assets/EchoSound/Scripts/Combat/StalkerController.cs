using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Combat
{
    /// <summary>
    /// Blind, acoustic-driven monster controller.
    /// Patrols randomly while emitting red SoundType.Enemy echolocation waves.
    /// Accumulates sound wave hits (4-5 hits) to pinpoint the player's last wave position and hunt there.
    /// Cannot detect or kill a completely silent player.
    /// </summary>
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    [AddComponentMenu("EchoSound/Combat/Stalker Controller")]
    public class StalkerController : MonoBehaviour, ISoundListener
    {
        public enum State
        {
            Patrol,
            Investigate,
            Hunt
        }

        [Header("Acoustic Hunting")]
        [Tooltip("Number of sound wave hits required before the monster locks onto the sound origin and hunts.")]
        [Range(1, 10)] public int hitsToLocatePlayer = 4;

        [Tooltip("Seconds without hearing a sound before accumulated sound hits reset.")]
        [Min(1f)] public float soundMemoryDecay = 8f;

        [Tooltip("How long the monster searches at the last heard position before returning to patrol.")]
        [Min(0.5f)] public float huntTimeout = 6f;

        [Header("Movement & Patrol")]
        [Min(0.1f)] public float patrolSpeed = 2.0f;
        [Min(0.1f)] public float investigateSpeed = 2.6f;
        [Min(0.1f)] public float huntSpeed = 4.8f;
        [Min(0.1f)] public float turnSpeed = 7f;
        [Min(2f)] public float patrolRadius = 10f;
        [Tooltip("If true, roams across the entire map instead of staying near its spawn room.")]
        public bool roamFullMap = false;
        [Min(10f)] public float roamRadius = 80f;

        [Header("Red Echolocation Waves (Enemy Footsteps)")]
        [Tooltip("Radius of red SoundType.Enemy waves emitted as the monster walks.")]
        [Min(1f)] public float stepWaveRadius = 12f;
        [Min(0.15f)] public float patrolWaveInterval = 0.7f;
        [Min(0.15f)] public float huntWaveInterval = 0.4f;
        [Tooltip("3D footstep or click SoundCue played in sync with each red walk wave.")]
        public SoundCue stepCue;
        [Tooltip("If true (e.g. Clicker), keeps emitting clicking waves even while standing still.")]
        public bool emitWavesWhileIdle = false;

        [Header("Listening Pulse")]
        [SerializeField] private SoundCue clickCue;
        [SerializeField, Min(1f)] private float clickInterval = 4.1f;
        [SerializeField, Min(.15f)] private float listeningTime = .8f;
        [SerializeField, Min(1f)] private float clickRadius = 16f;

        [Header("Grab")]
        [SerializeField, Min(2f)] private float grabDuration = 3.2f;
        [SerializeField] private SoundCue grabCue;
        [SerializeField] private SoundCue[] finisherCues;
        [SerializeField] private SoundCue biteCue;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private State currentState = State.Patrol;
        [SerializeField] private int soundHitCount;

        public State CurrentState => currentState;
        public int SoundHitCount => soundHitCount;
        public bool IsListening => Time.time < listenUntil;
        public float ListeningProgress => Mathf.Clamp01(1f - (listenUntil - Time.time) / listeningTime);
        public float AttackProgress => Mathf.Clamp01((Time.time - attackStarted) / AttackDuration);
        public bool IsStriking => Time.time < attackStarted + AttackDuration;
        public bool IsGrabbing => held != null && !IsFinishing;
        public bool IsFinishing => held != null && finisherStarted >= 0f;
        public CreatureFinisher Finisher => (CreatureFinisher)finisherIndex;
        public float FinisherProgress => Mathf.Clamp01((Time.time - finisherStarted) / finisherDuration);
        public float GrabProgress => Mathf.Clamp01((Time.time - grabStarted) / grabDuration);
        public CreatureGrabStyle GrabStyle { get; private set; }
        public Vector3 LastHeardPosition => targetPosition;
        public Vector3 ListenerPosition => transform.position;
        public float HearingSensitivity => stats != null ? stats.hearingSensitivity : 1f;

        private MonsterStats stats;
        private StaminaComponent stamina;
        private CreatureLocomotion legs;
        private StalkerBody animationBody;

        private Vector3 spawnOrigin;
        private Vector3 targetPosition;
        private IDamageable targetDamageable;
        private Transform targetTransform;
        private float lastSoundHeardTime = -999f;
        private float stateExpireTime;
        private float nextStepWaveTime;
        private float nextPatrolPickTime;
        private float nextClickAt;
        private float listenUntil = float.NegativeInfinity;
        private float attackStarted = float.NegativeInfinity;
        private bool attackResolved;
        private IDamageable strikeTarget;
        private Transform strikeTransform;
        private Vector3 strikeDirection;
        private float nextStrikeAt;
        private ICreatureGrabTarget held;
        private float grabStarted;
        private bool slamNext;
        private int finisherIndex = -1;
        private float finisherStarted = -1f, finisherDuration = 1f;
        private bool closingBitePlayed;
        private const float AttackDuration = .72f;

        private void Awake()
        {
            stats = GetComponent<MonsterStats>();
            stamina = GetComponent<StaminaComponent>();
            legs = new CreatureLocomotion(GetComponent<CharacterController>());
            animationBody = GetComponent<StalkerBody>();
            if (stepCue == null) stepCue = Resources.Load<SoundCue>("Audio/Monsters/Stalker_Footstep");
            spawnOrigin = transform.position;
            nextClickAt = Time.time + Random.Range(1.1f, 2.7f);
            PickNewPatrolPoint();
        }

        private void OnEnable()
        {
            SoundBus.RegisterListener(this);
        }

        private void OnDisable()
        {
            SoundBus.UnregisterListener(this);
            ReleaseGrab();
        }

        public void OnSoundHeard(in SoundEvent soundEvent, float distance)
        {
            if (stats == null || !stats.IsAlive) return;
            if (soundEvent.Source == gameObject) return;
            if (soundEvent.Type == SoundType.Enemy) return;
            if (soundEvent.IsReflection) return;

            // Ignore sounds from other monsters
            if (soundEvent.Source != null && soundEvent.Source.GetComponent<MonsterStats>() != null)
                return;

            // Decay old hits if too much silence passed
            if (Time.time - lastSoundHeardTime > soundMemoryDecay)
            {
                soundHitCount = 0;
            }

            // A sound close enough to arrive during the listening pause sharpens the bearing.
            soundHitCount += IsListening && distance <= clickRadius ? 2 : 1;
            lastSoundHeardTime = Time.time;

            // Record exact position at the moment of this wave (never tracks live position)
            targetPosition = soundEvent.Position;

            var damageable = soundEvent.Source != null ? soundEvent.Source.GetComponent<IDamageable>() : null;
            if (damageable != null && damageable.IsAlive)
            {
                targetDamageable = damageable;
                targetTransform = soundEvent.Source.transform;
            }
            else
            {
                // Lured by a non-living sound source (e.g. thrown decoy keys)
                targetDamageable = null;
                targetTransform = null;
            }

            if (soundHitCount >= hitsToLocatePlayer)
            {
                if (currentState != State.Hunt)
                {
                    stats.PlayAlertSound();
                }
                currentState = State.Hunt;
                listenUntil = float.NegativeInfinity;
                stateExpireTime = Time.time + huntTimeout;
            }
            else if (currentState != State.Hunt)
            {
                currentState = State.Investigate;
                stateExpireTime = Time.time + huntTimeout;
            }
        }

        private void Update()
        {
            if (stats == null || !stats.IsAlive)
            {
                if (held != null) ReleaseGrab();
                return;
            }
            if (held != null)
            {
                UpdateGrab();
                return;
            }

            // Decay sound hit counter after prolonged silence
            if (soundHitCount > 0 && Time.time - lastSoundHeardTime > soundMemoryDecay)
            {
                soundHitCount = 0;
            }

            if (currentState != State.Patrol && Time.time > stateExpireTime)
            {
                ReturnToPatrol();
            }

            if (clickCue != null)
            {
                if (UpdateStrike()) return;
                if (currentState != State.Hunt && Time.time >= nextClickAt && !IsListening)
                {
                    Vector3 clickOrigin = transform.position + Vector3.up * 1.65f;
                    AudioManager.Instance.Play(clickCue, clickOrigin);
                    SoundBus.Emit(clickOrigin, clickRadius, .92f, SoundType.Enemy, gameObject);
                    listenUntil = Time.time + listeningTime;
                    nextClickAt = Time.time + clickInterval;
                }
                if (IsListening && currentState != State.Hunt)
                {
                    if (currentState == State.Investigate) legs.Face(targetPosition - transform.position, turnSpeed);
                    legs.Ground();
                    return;
                }
            }
            else if (currentState == State.Hunt && CanReach(targetDamageable, targetTransform))
            {
                stats.TryAttack(targetDamageable);
            }

            UpdateMovement();
        }

        private bool UpdateStrike()
        {
            if (!IsStriking)
            {
                if (Time.time < nextStrikeAt || currentState != State.Hunt ||
                    !CanReach(targetDamageable, targetTransform)) return false;
                listenUntil = float.NegativeInfinity;
                strikeTarget = targetDamageable;
                strikeTransform = targetTransform;
                attackStarted = Time.time;
                attackResolved = false;
                strikeDirection = targetPosition - transform.position;
                nextStrikeAt = Time.time + AttackDuration + .25f;
            }
            legs.Ground();
            if (!attackResolved) legs.Face(strikeDirection, turnSpeed);
            if (!attackResolved && AttackProgress >= .46f)
            {
                attackResolved = true;
                if (currentState == State.Hunt && targetDamageable == strikeTarget &&
                    CanReach(strikeTarget, strikeTransform))
                {
                    Vector3 direction = Vector3.ProjectOnPlane(strikeTransform.position - transform.position, Vector3.up);
                    if (Vector3.Dot(transform.forward, direction.normalized) > .3f) HitOrGrab();
                }
            }
            return true;
        }

        private Vector3 GrabMouth => animationBody != null ? animationBody.MouthPosition
            : transform.position + Vector3.up * 1.58f + transform.forward * .45f;

        private void HitOrGrab()
        {
            if (!strikeTransform.TryGetComponent(out ICreatureGrabTarget grabTarget))
            {
                stats.TryAttack(strikeTarget);
                return;
            }

            var style = slamNext ? CreatureGrabStyle.StalkerSlam : CreatureGrabStyle.StalkerClaw;
            float side = slamNext ? -1f : 1f;
            Vector3 impulse = slamNext ? Vector3.down * 1.2f - transform.forward * 1.1f
                : Vector3.up * 1.35f + transform.right * .9f;
            if (!grabTarget.TryGrab(this, impulse, GrabMouth, side, style, grabDuration)) return;
            held = grabTarget;
            GrabStyle = style;
            grabStarted = Time.time;
            slamNext = !slamNext;
            attackStarted = float.NegativeInfinity;
            if (grabCue != null) AudioManager.Instance.Play(grabCue, GrabMouth);
            else stats.PlayAlertSound();
            SoundBus.Emit(GrabMouth, 13f, 1.02f, SoundType.Enemy, gameObject);
        }

        private void UpdateGrab()
        {
            legs.Ground();
            float sway = GrabStyle == CreatureGrabStyle.StalkerSlam ? -.15f : .22f * Mathf.Sin(GrabProgress * 15f);
            if (IsFinishing)
                sway = Finisher == CreatureFinisher.SideTear ? .35f * Mathf.Sin(FinisherProgress * Mathf.PI) : 0f;
            Vector3 pull = transform.position + transform.forward * .88f + transform.right * sway;
            if (strikeTransform == null || strikeTarget == null || !strikeTarget.IsAlive ||
                !held.PullToward(this, pull, 3.4f, Time.deltaTime))
            {
                ReleaseGrab();
                return;
            }
            if (IsFinishing)
            {
                UpdateFinisher();
                return;
            }
            held.AimGrab(this, GrabMouth);
            if (GrabProgress >= 1f)
            {
                if (HasGrabReach()) StartFinisher();
                else ReleaseGrab();
            }
        }

        private void StartFinisher()
        {
            finisherIndex = (finisherIndex + 1) % 3;
            finisherDuration = Finisher switch
            {
                CreatureFinisher.SideTear => 1.66f,
                CreatureFinisher.GroundFeed => 1.94f,
                _ => 1.26f
            };
            finisherStarted = Time.time;
            closingBitePlayed = false;
            if (finisherCues != null && finisherIndex < finisherCues.Length)
                AudioManager.Instance.Play(finisherCues[finisherIndex], GrabMouth);
            SoundBus.Emit(GrabMouth, 12f, .9f, SoundType.Enemy, gameObject);
            UpdateFinisher();
        }

        private void UpdateFinisher()
        {
            float progress = FinisherProgress;
            if (!held.PoseFinisher(this, Finisher, progress, GrabMouth))
            {
                ReleaseGrab();
                return;
            }
            if (progress >= .75f && !closingBitePlayed)
            {
                closingBitePlayed = true;
                if (biteCue != null) AudioManager.Instance.Play(biteCue, GrabMouth);
                SoundBus.Emit(GrabMouth, 8f, .62f, SoundType.Enemy, gameObject);
            }
            if (progress < 1f) return;
            if (HasGrabReach()) stats.TryAttack(strikeTarget, finishing: true);
            ReleaseGrab();
        }

        private bool HasGrabReach() =>
            !Physics.Linecast(GrabMouth, strikeTransform.position + Vector3.up * .86f, out RaycastHit hit,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
            hit.transform == transform || hit.transform.IsChildOf(strikeTransform);

        private void ReleaseGrab()
        {
            if (held is MonoBehaviour behaviour && behaviour != null) held.ReleaseGrab(this);
            held = null;
            strikeTransform = null;
            strikeTarget = null;
            finisherStarted = -1f;
            attackStarted = float.NegativeInfinity;
            nextStrikeAt = Time.time + 1.35f;
        }

        private bool CanReach(IDamageable victim, Transform target)
        {
            return target != null && victim != null && victim.IsAlive &&
                (target.position - targetPosition).sqrMagnitude <= Mathf.Pow(stats.attackRange + 1f, 2f) &&
                stats.CanAttack(target.position) &&
                (!Physics.Linecast(transform.position + Vector3.up, target.position + Vector3.up,
                    out RaycastHit obstruction, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                 obstruction.transform.IsChildOf(target));
        }

        private void UpdateMovement()
        {
            float stopDist = currentState == State.Patrol ? 0.7f : Mathf.Max(0.5f, stats.attackRange * 0.7f);
            bool sprinting = currentState == State.Hunt && (stamina == null || stamina.CanSprint);
            float speed = patrolSpeed;
            if (currentState != State.Patrol) speed = sprinting ? huntSpeed : investigateSpeed;
            if (legs.Travel(targetPosition, stopDist, speed, turnSpeed))
            {
                if (sprinting && stamina != null) stamina.ConsumeSprint(Time.deltaTime);
                if (animationBody == null || !animationBody.HasGaitBank) EmitWalkWave();
            }
            else
            {
                if (emitWavesWhileIdle) EmitWalkWave();
                if (currentState == State.Patrol && Time.time >= nextPatrolPickTime) PickNewPatrolPoint();
                else if (currentState != State.Patrol && Time.time > stateExpireTime - huntTimeout * .5f) ReturnToPatrol();
            }
        }

        private void EmitWalkWave()
        {
            float interval = currentState == State.Hunt ? huntWaveInterval : patrolWaveInterval;
            if (Time.time < nextStepWaveTime) return;

            nextStepWaveTime = Time.time + interval;
            PlayFootstep(transform.position);
        }

        public void OnFootPlanted(Vector3 position)
        {
            if (stats.IsAlive && !IsStriking && held == null && !IsListening)
                PlayFootstep(position);
        }

        public void SetNextCapture(CreatureFinisher finisher, bool slamGrab)
        {
            if (held != null) return;
            finisherIndex = (int)finisher - 1;
            slamNext = slamGrab;
        }

        private void PlayFootstep(Vector3 position)
        {
            if (stepCue == null) stepCue = Resources.Load<SoundCue>("Audio/Monsters/Stalker_Footstep");
            if (stepCue != null)
            {
                AudioManager.Instance.Play(stepCue, position);
            }
            SoundBus.Emit(position, stepWaveRadius, 1.0f, SoundType.Enemy, gameObject);
        }

        private void PickNewPatrolPoint()
        {
            targetPosition = roamFullMap ? legs.PickRoamPoint(roamRadius) : legs.PickPatrolPoint(spawnOrigin, patrolRadius);
            nextPatrolPickTime = Time.time + Random.Range(.9f, 2.4f);
            legs.ResetPath();
        }

        private void ReturnToPatrol()
        {
            currentState = State.Patrol;
            soundHitCount = 0;
            targetDamageable = null;
            targetTransform = null;
            PickNewPatrolPoint();
        }
    }
}
