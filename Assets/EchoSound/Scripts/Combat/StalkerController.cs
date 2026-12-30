using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Combat
{
    /// <summary>
    /// Blind, acoustic-driven monster controller.
    /// Patrols randomly while emitting red SoundType.Enemy echolocation waves.
    /// Locks onto nearby or loud sounds immediately, then listens before rushing the last bearing.
    /// Faint sounds give only a rough bearing that later sounds refine. A lost sound is searched
    /// for probe by probe, and the creature stays wary near it for a while before roaming again.
    /// Cannot detect or kill a completely silent player.
    /// </summary>
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    [AddComponentMenu("EchoSound/Combat/Stalker Controller")]
    public class StalkerController : MonoBehaviour, ISoundListener, IRescuableGrabber
    {
        public enum State
        {
            Patrol,
            Investigate,
            Hunt,
            Search
        }

        [Header("Acoustic Hunting")]
        [Tooltip("Number of quieter, distant sounds required before the monster starts hunting.")]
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

        [Header("Searching")]
        [Tooltip("Spots the monster feels its way through around a sound it lost.")]
        [Range(1, 8)] public int searchProbes = 4;
        [Min(.3f)] public float searchSpeed = 1.5f;
        [Tooltip("Seconds it keeps patrolling close to a lost sound, slower and listening more often.")]
        [Min(0f)] public float warinessTime = 24f;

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
        public bool AllowGrabs { get; set; } = true;
        public bool IsNetworkReplica { get; private set; }
        public float NetworkSpeed { get; private set; }
        private bool remoteListening, remoteStriking;
        private float remoteListeningProgress, remoteAttackProgress;
        public int SoundHitCount => soundHitCount;
        public bool IsListening => IsNetworkReplica ? remoteListening : Time.time < listenUntil;
        public float ListeningProgress => IsNetworkReplica ? remoteListeningProgress : Mathf.Clamp01(1f - (listenUntil - Time.time) / listenLength);
        public float AttackProgress => IsNetworkReplica ? remoteAttackProgress : Mathf.Clamp01((Time.time - attackStarted) / AttackDuration);
        public bool IsStriking => IsNetworkReplica ? remoteStriking : Time.time < attackStarted + AttackDuration;
        public bool IsGrabbing => IsNetworkReplica ? remoteGrabbing : held != null && !IsFinishing;
        public bool IsFinishing => IsNetworkReplica ? remoteFinishing : held != null && finisherStarted >= 0f;
        public CreatureFinisher Finisher => (CreatureFinisher)finisherIndex;
        public float FinisherProgress => IsNetworkReplica ? remoteFinisherProgress : Mathf.Clamp01((Time.time - finisherStarted) / finisherDuration);
        public float GrabProgress => IsNetworkReplica ? remoteGrabProgress : Mathf.Clamp01((Time.time - grabStarted) / grabDuration);
        private bool remoteGrabbing, remoteFinishing;
        private float remoteGrabProgress, remoteFinisherProgress;
        private float rescueUntil, remoteRecoil;
        private const float RescueRecovery = .82f;
        public float RescueRecoil => IsNetworkReplica ? remoteRecoil :
            Mathf.Clamp01((rescueUntil - Time.time) / RescueRecovery);
        public CreatureGrabStyle GrabStyle { get; private set; }
        public bool HasAnimatedMouth => animationBody != null && animationBody.HasAnimatedMouth;
        public Vector3 MouthPosition => GrabMouth;
        public Vector3 ThroatPosition => HasAnimatedMouth ? animationBody.ThroatPosition : GrabMouth;
        public Vector3 GrabPalmPosition => animationBody != null ? animationBody.GrabPalmPosition : GrabMouth;
        public float FirstSnapTime => GrabStyle == CreatureGrabStyle.StalkerSlam ? .29f : .40f;
        public float SecondSnapTime => GrabStyle == CreatureGrabStyle.StalkerSlam ? .65f : .75f;
        public Vector3 LastHeardPosition => heardPosition;
        /// <summary>Where it is heading: the sound itself when it is sure, its rough guess otherwise.</summary>
        public Vector3 Destination => currentState == State.Search && probeIndex < probes.Count ? probes[probeIndex] : targetPosition;
        public bool IsWary => currentState == State.Patrol && Time.time < waryUntil;
        public Vector3 ListenerPosition => transform.position;
        public float HearingSensitivity => stats != null ? stats.hearingSensitivity : 1f;

        private MonsterStats stats;
        private StaminaComponent stamina;
        private CreatureLocomotion legs;
        private StalkerBody animationBody;

        private Vector3 spawnOrigin;
        private Vector3 targetPosition;
        private Vector3 heardPosition, previousHeard;
        private bool hasPreviousHeard, lureOnly, searchAfterHunt, clicked;
        private float listenLength = 1f, nextCheckAt;
        private readonly System.Collections.Generic.List<Vector3> probes = new System.Collections.Generic.List<Vector3>();
        private int probeIndex;
        private Vector3 searchCenter, sweepHeading, waryCenter;
        private float sweepStart, waryUntil = float.NegativeInfinity;
        private IDamageable targetDamageable;
        private Transform targetTransform;
        private float lastSoundHeardTime = -999f;
        private float lastSoundTimestamp = float.NegativeInfinity;
        private float stateExpireTime;
        private float nextStepWaveTime;
        private float nextPatrolPickTime;
        private float nextClickAt;
        private float listenUntil = float.NegativeInfinity;
        private bool poised, searched;
        private float attackStarted = float.NegativeInfinity;
        private bool attackResolved;
        private IDamageable strikeTarget;
        private Transform strikeTransform;
        private Vector3 strikeDirection;
        private float nextStrikeAt;
        private ICreatureGrabTarget held;
        private float grabStarted;
        private bool slamNext;
        private int grabSnaps;
        private float travelSpeed;
        private int finisherIndex = -1;
        private float finisherStarted = -1f, finisherDuration = 1f;
        private bool closingBitePlayed;
        private const float AttackDuration = .72f;
        public bool WaitingAtDoor { get; private set; }
        private Vector3 doorway, entryAxis;
        private float lungeAt = float.PositiveInfinity;

        public void PatrolLocally()
        {
            roamFullMap = false;
            // Awake may already have picked a destination on the other side of the floor.
            PickNewPatrolPoint();
        }

        public void SetNetworkReplica()
        {
            IsNetworkReplica = true;
            enabled = false;
        }

        public void SetReplicaPose(State state, float speed, bool listening, float listenProgress, bool striking, float strikeProgress)
        {
            if (!IsNetworkReplica) return;
            currentState = state;
            NetworkSpeed = Mathf.Max(0, speed);
            remoteListening = listening;
            remoteListeningProgress = Mathf.Clamp01(listenProgress);
            remoteStriking = striking;
            remoteAttackProgress = Mathf.Clamp01(strikeProgress);
        }

        public void PlayReplicaPulse(Vector3 position, float radius, float intensity, bool click)
        {
            if (!IsNetworkReplica) return;
            var cue = click && clickCue ? clickCue : stepCue;
            if (cue) AudioManager.Instance.Play(cue, position);
            SoundBus.Emit(position, radius, intensity, SoundType.Enemy, gameObject);
        }

        public void SetReplicaGrip(bool grabbing, bool finishing, CreatureGrabStyle style,
            CreatureFinisher finish, float grabProgress, float finishProgress)
        {
            if (!IsNetworkReplica) return;
            remoteGrabbing = grabbing;
            remoteFinishing = finishing;
            GrabStyle = style;
            finisherIndex = (int)finish;
            remoteGrabProgress = grabProgress;
            remoteFinisherProgress = finishProgress;
        }

        public void SetReplicaRecoil(float remaining) => remoteRecoil = Mathf.Clamp01(remaining);

        public bool ReleaseForRescue(ICreatureGrabTarget victim)
        {
            if (held == null || !ReferenceEquals(held, victim) || IsFinishing || IsNetworkReplica) return false;
            ReleaseGrab();
            rescueUntil = Time.time + RescueRecovery;
            legs.ResetPath();
            if (grabCue) AudioManager.Instance.Play(grabCue, GrabMouth);
            SoundBus.Emit(GrabMouth, 13f, .9f, SoundType.Enemy, gameObject);
            return true;
        }

        /// <summary>Hold a blind corner until a nearby footstep or a lure gives it away.</summary>
        public void GuardDoor(Vector3 opening, Vector3 inward)
        {
            spawnOrigin = transform.position;
            doorway = opening;
            entryAxis = inward;
            WaitingAtDoor = true;
            lungeAt = float.PositiveInfinity;
            slamNext = Vector3.Dot(transform.position - opening, Vector3.Cross(Vector3.up, inward)) < 0;
        }

        private void Awake()
        {
            stats = GetComponent<MonsterStats>();
            stamina = GetComponent<StaminaComponent>();
            legs = new CreatureLocomotion(GetComponent<CharacterController>());
            animationBody = GetComponent<StalkerBody>();
            // Unlit, the body is black in the echo view: skip drawing it until a pulse arrives.
            if (!GetComponent<EchoSound.VFX.EchoRevealed>()) gameObject.AddComponent<EchoSound.VFX.EchoRevealed>();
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
            poised = searched = false;
            listenUntil = float.NegativeInfinity;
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
            if (soundEvent.Timestamp < lastSoundTimestamp) return;
            if (WaitingAtDoor)
            {
                if (soundEvent.Tag is "Crouch" || distance > 6f) return;
                Vector3 delta = soundEvent.Position - doorway;
                float depth = Vector3.Dot(delta, entryAxis);
                if (depth < -3.1f || depth > 2.4f || Mathf.Abs(Vector3.Dot(delta, Vector3.Cross(Vector3.up, entryAxis))) > 2.6f)
                    return;
                if (soundEvent.Source != null && (soundEvent.Source.TryGetComponent<ICreatureGrabTarget>(out _) ||
                    !AllowGrabs && soundEvent.Source.TryGetComponent<IDamageable>(out _)))
                {
                    if (float.IsPositiveInfinity(lungeAt))
                    {
                        lungeAt = Time.time + .16f;
                        listenUntil = lungeAt;
                        if (clickCue != null) AudioManager.Instance.Play(clickCue, GrabMouth);
                        SoundBus.Emit(GrabMouth, 9f, .95f, SoundType.Enemy, gameObject);
                    }
                    targetPosition = heardPosition = soundEvent.Position;
                    targetTransform = soundEvent.Source.transform;
                    targetDamageable = soundEvent.Source.GetComponent<IDamageable>();
                    lastSoundTimestamp = soundEvent.Timestamp;
                    return;
                }
                // A thrown decoy spends the ambush and draws the creature out of hiding.
                if (soundEvent.Type != SoundType.Impact) return;
                WaitingAtDoor = false;
                lungeAt = float.PositiveInfinity;
            }

            float sinceLast = Time.time - lastSoundHeardTime;
            if (sinceLast > soundMemoryDecay) soundHitCount = 0;

            // A sound close enough to arrive during the listening pause sharpens the bearing,
            // and a creature that is already searching reacts to the first answer.
            bool alert = currentState == State.Search || IsWary;
            soundHitCount += alert || IsListening && clicked && distance <= clickRadius ? 2 : 1;
            lastSoundHeardTime = Time.time;
            lastSoundTimestamp = soundEvent.Timestamp;

            // Two sounds a few seconds apart tell which way the source is moving.
            hasPreviousHeard = currentState != State.Patrol && sinceLast < 5f;
            previousHeard = heardPosition;
            // Record exact position at the moment of this wave (never tracks live position)
            heardPosition = soundEvent.Position;
            legs.ResetPath();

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
            lureOnly = targetDamageable == null;

            bool clearPlayerSound = targetDamageable != null &&
                (distance <= 7.5f || soundEvent.Type is SoundType.FootstepRun or SoundType.Land or SoundType.Voice);
            // A second footfall can change the bearing, but cannot keep restarting
            // the pause. A thrown lure can still divert the rush during this beat.
            if (!poised) listenUntil = float.NegativeInfinity;
            searched = false;
            probes.Clear();
            nextClickAt = Time.time + clickInterval;
            State before = currentState;
            if (clearPlayerSound || soundHitCount >= hitsToLocatePlayer)
            {
                if (currentState != State.Hunt)
                {
                    if (targetDamageable != null && !IsStriking && held == null)
                    {
                        poised = true;
                        Listen(listeningTime * Random.Range(.55f, .95f));
                    }
                    else stats.PlayAlertSound();
                }
                currentState = State.Hunt;
                targetPosition = heardPosition;
                stateExpireTime = Time.time + huntTimeout + Flat(heardPosition - transform.position).magnitude / huntSpeed;
            }
            else if (currentState != State.Hunt)
            {
                // A faint sound is only a rough bearing. Each new one pulls the guess
                // toward the source instead of snapping to it.
                Vector3 rough = heardPosition + Scatter(distance, soundEvent.Intensity);
                bool refining = before == State.Investigate && sinceLast < soundMemoryDecay;
                targetPosition = refining ? Vector3.Lerp(targetPosition, rough, .55f) : rough;
                currentState = State.Investigate;
                nextCheckAt = Time.time + Random.Range(2.6f, 4.4f);
                stateExpireTime = Time.time + huntTimeout + Flat(targetPosition - transform.position).magnitude / investigateSpeed * 1.4f;
                // A startled freeze while it turns its head toward the sound.
                if (before != State.Investigate) Hold(before == State.Search ? Random.Range(.25f, .45f) : Random.Range(.4f, .8f));
            }
            else targetPosition = heardPosition;
        }

        private static Vector3 Scatter(float distance, float intensity)
        {
            float spread = Mathf.Clamp((distance - 3f) * .17f, 0f, 4.5f) * Mathf.Lerp(1.4f, .55f, Mathf.Clamp01(intensity));
            Vector2 offset = Random.insideUnitCircle * spread;
            return new Vector3(offset.x, 0f, offset.y);
        }

        private static Vector3 Flat(Vector3 vector) => Vector3.ProjectOnPlane(vector, Vector3.up);

        private void Update()
        {
            if (stats == null || !stats.IsAlive)
            {
                if (held != null) ReleaseGrab();
                return;
            }
            if (Time.time < rescueUntil)
            {
                travelSpeed = 0f;
                if (RescueRecoil > .52f && legs.CanAdvance(-transform.forward)) legs.Move(-transform.forward, 2.4f);
                else legs.Ground();
                return;
            }
            if (held != null)
            {
                travelSpeed = 0f;
                UpdateGrab();
                return;
            }
            if (WaitingAtDoor)
            {
                if (Time.time < lungeAt) return;
                WaitingAtDoor = false;
                currentState = State.Hunt;
                stateExpireTime = Time.time + huntTimeout;
                lastSoundHeardTime = Time.time;
                strikeTarget = targetDamageable;
                strikeTransform = targetTransform;
                strikeDirection = doorway - transform.position;
                attackStarted = Time.time;
                attackResolved = false;
                nextStrikeAt = Time.time + AttackDuration + .35f;
                if (strikeTransform) strikeTransform.GetComponent<ICreatureGrabTarget>()?.AlertToStrike(this);
                stats.PlayAlertSound();
            }

            // Decay sound hit counter after prolonged silence
            if (soundHitCount > 0 && Time.time - lastSoundHeardTime > soundMemoryDecay)
            {
                soundHitCount = 0;
            }

            if (currentState != State.Patrol && Time.time > stateExpireTime && !IsStriking)
            {
                if (currentState == State.Search) ReturnToPatrol(wary: true);
                else StartSearch();
            }

            if (IsListening && !IsStriking)
            {
                travelSpeed = 0f;
                legs.Ground();
                // A creature without a sonar cue keeps clicking while it stands and listens.
                if (emitWavesWhileIdle) EmitWalkWave();
                if (currentState == State.Search)
                {
                    // Head and shoulders sweep slowly left and right while it listens.
                    float sweep = Mathf.Sin((Time.time - sweepStart) * 2.3f) * 65f;
                    legs.Face(Quaternion.Euler(0f, sweep, 0f) * sweepHeading, turnSpeed * .35f);
                }
                else if (currentState != State.Patrol) legs.Face(targetPosition - transform.position, turnSpeed);
                return;
            }
            if (poised)
            {
                poised = false;
                if (targetDamageable != null) stats.PlayAlertSound();
            }

            if (clickCue != null)
            {
                if (UpdateStrike()) return;
                if (currentState == State.Patrol && Time.time >= nextClickAt)
                {
                    Listen(listeningTime);
                    return;
                }
            }
            else if (currentState == State.Hunt && CanReach(targetDamageable, targetTransform))
            {
                stats.TryAttack(targetDamageable);
            }

            UpdateMovement();
        }

        /// <summary>Stand still in the listening pose without clicking.</summary>
        private void Hold(float duration)
        {
            travelSpeed = 0f;
            clicked = false;
            listenLength = Mathf.Max(.1f, duration);
            listenUntil = Time.time + duration;
        }

        private void Listen(float duration)
        {
            bool alreadyListening = IsListening;
            clicked = clickCue != null;
            travelSpeed = 0f;
            listenLength = Mathf.Max(.1f, duration);
            listenUntil = Time.time + duration;
            nextClickAt = Time.time + (IsWary ? clickInterval * .75f : clickInterval);
            if (!clickCue || alreadyListening) return;
            Vector3 origin = GrabMouth;
            AudioManager.Instance.Play(clickCue, origin);
            SoundBus.Emit(origin, clickRadius, .92f, SoundType.Enemy, gameObject);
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
                if (strikeTransform) strikeTransform.GetComponent<ICreatureGrabTarget>()?.AlertToStrike(this);
            }
            // A lateral leap across the jamb commits to the opening, even if the
            // listener backed away. The capsule and reach test still respect walls.
            if (!attackResolved && !float.IsPositiveInfinity(lungeAt))
            {
                Vector3 across = Vector3.ProjectOnPlane(doorway - transform.position, Vector3.up);
                float travel = Mathf.Min(8.5f, (across.magnitude - .84f) / Mathf.Max(.001f, Time.deltaTime));
                if (travel > 0 && legs.CanAdvance(across.normalized)) legs.Move(across, travel);
                else legs.Ground();
            }
            else legs.Ground();
            travelSpeed = 0f;
            if (!attackResolved) legs.Face(strikeDirection, turnSpeed);
            if (!attackResolved && AttackProgress >= .46f)
            {
                attackResolved = true;
                lungeAt = float.PositiveInfinity;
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
            if (!AllowGrabs || !strikeTransform.TryGetComponent(out ICreatureGrabTarget grabTarget))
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
            grabSnaps = 0;
            slamNext = !slamNext;
            // Keep the strike clock running underneath the grab's crossfade.
            if (grabCue != null) AudioManager.Instance.Play(grabCue, GrabMouth);
            else stats.PlayAlertSound();
            SoundBus.Emit(GrabMouth, 13f, 1.02f, SoundType.Enemy, gameObject);
        }

        private void UpdateGrab()
        {
            legs.Ground();
            Vector3 offset = CaptureOffset;
            if (IsFinishing)
                offset = new Vector3(Finisher == CreatureFinisher.SideTear ? .28f * Mathf.Sin(FinisherProgress * Mathf.PI) : 0f,
                    0f, Mathf.Lerp(offset.z, .90f, Mathf.SmoothStep(0f, 1f, FinisherProgress * 4f)));
            Vector3 pull = transform.TransformPoint(offset);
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
            float progress = GrabProgress;
            if ((grabSnaps == 0 && progress >= FirstSnapTime) ||
                (grabSnaps == 1 && progress >= SecondSnapTime))
            {
                grabSnaps++;
                PlayBite(.42f);
            }
            if (progress >= 1f)
            {
                if (HasGrabReach()) StartFinisher();
                else ReleaseGrab();
            }
        }

        private Vector3 CaptureOffset
        {
            get
            {
                float t = GrabProgress;
                bool slam = GrabStyle == CreatureGrabStyle.StalkerSlam;
                float gather = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.05f, .26f, t));
                float returnToCenter = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.78f, 1f, t));
                float side = slam ? Mathf.Lerp(.30f, -.34f, gather) : Mathf.Lerp(.38f, .18f, gather);
                return new Vector3(side * (1f - returnToCenter), 0f, Mathf.Lerp(1.37f, .82f, gather));
            }
        }

        internal Vector3 CaptureHandTarget => transform.TransformPoint(CaptureOffset) + Vector3.up *
            (GrabStyle == CreatureGrabStyle.StalkerSlam
                ? Mathf.Lerp(1.15f, .64f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.08f, .31f, GrabProgress)))
                : Mathf.Lerp(1.02f, 1.32f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.03f, .24f, GrabProgress))));

        private void StartFinisher()
        {
            finisherIndex = (finisherIndex + 1) % 3;
            finisherDuration = Finisher switch
            {
                CreatureFinisher.SideTear => 2.12f,
                CreatureFinisher.GroundFeed => 2.38f,
                _ => 1.83f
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
            // The final clamp is synchronized with the jaw keys in the three finisher clips.
            if (progress >= .83f && !closingBitePlayed)
            {
                closingBitePlayed = true;
                PlayBite(.80f);
            }
            if (progress < 1f) return;
            if (HasGrabReach()) stats.TryAttack(strikeTarget, finishing: true);
            ReleaseGrab();
        }

        private void PlayBite(float intensity)
        {
            if (biteCue != null) AudioManager.Instance.Play(biteCue, GrabMouth);
            SoundBus.Emit(GrabMouth, 8f, intensity, SoundType.Enemy, gameObject);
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
                (target.position - heardPosition).sqrMagnitude <= Mathf.Pow(stats.attackRange + 1f, 2f) &&
                stats.CanAttack(target.position) &&
                (!Physics.Linecast(transform.position + Vector3.up, target.position + Vector3.up,
                    out RaycastHit obstruction, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                 obstruction.transform.IsChildOf(target));
        }

        private void UpdateMovement()
        {
            if (currentState == State.Search)
            {
                UpdateSearch();
                return;
            }
            float stopDist = currentState == State.Patrol ? 0.7f : Mathf.Max(0.5f, stats.attackRange * 0.7f);
            bool sprinting = currentState == State.Hunt && (stamina == null || stamina.CanSprint);
            float speed = patrolSpeed;
            if (currentState != State.Patrol) speed = sprinting ? huntSpeed : investigateSpeed;
            // Wariness wears off: it starts close to its investigating pace and slows back down.
            else if (IsWary) speed = Mathf.Lerp(patrolSpeed, investigateSpeed * .85f,
                Mathf.Clamp01((waryUntil - Time.time) / Mathf.Max(1f, warinessTime)));
            travelSpeed = Mathf.MoveTowards(travelSpeed, speed, Time.deltaTime * 13f);
            if (legs.Travel(targetPosition, stopDist, travelSpeed, turnSpeed))
            {
                if (sprinting && stamina != null) stamina.ConsumeSprint(Time.deltaTime);
                if (animationBody == null || !animationBody.HasGaitBank) EmitWalkWave();
                // A rough bearing is checked on the way: stop, listen, then carry on.
                if (currentState == State.Investigate && Time.time >= nextCheckAt)
                {
                    nextCheckAt = Time.time + Random.Range(3.2f, 5.2f);
                    if (Flat(targetPosition - transform.position).sqrMagnitude > 25f)
                    {
                        if (Random.value < .55f) Listen(listeningTime * Random.Range(.9f, 1.4f));
                        else Hold(Random.Range(.5f, .9f));
                    }
                }
            }
            else
            {
                travelSpeed = 0f;
                if (currentState != State.Patrol && !CanReach(targetDamageable, targetTransform))
                {
                    // One sonar check at the bearing, then it feels its way around it.
                    if (!searched)
                    {
                        searched = true;
                        Listen(listeningTime);
                        return;
                    }
                    StartSearch();
                    return;
                }
                if (emitWavesWhileIdle) EmitWalkWave();
                if (currentState == State.Patrol && Time.time >= nextPatrolPickTime) PickNewPatrolPoint();
            }
        }

        private void StartSearch()
        {
            searchAfterHunt = currentState == State.Hunt;
            currentState = State.Search;
            poised = searched = false;
            // A sure bearing is searched around the sound, a rough one around the guess.
            searchCenter = searchAfterHunt ? heardPosition : targetPosition;
            Vector3 heading = hasPreviousHeard && Flat(heardPosition - previousHeard).sqrMagnitude > 1f
                ? Flat(heardPosition - previousHeard).normalized
                : Flat(searchCenter - transform.position).sqrMagnitude > 1f
                    ? Flat(searchCenter - transform.position).normalized : Flat(transform.forward).normalized;

            // Probes start where the sound was going and sweep around it in one
            // direction, a little wider each time, so each spot is a short walk from the last.
            probes.Clear();
            probeIndex = 0;
            int count = lureOnly ? 2 : searchProbes + (searchAfterHunt ? 1 : 0);
            float turn = Random.value < .5f ? -1f : 1f;
            float angle = Random.Range(-20f, 20f);
            for (int i = 0; i < count; i++)
            {
                float radius = (lureOnly ? 1.4f : 2.4f) + i * (searchAfterHunt ? 1.4f : 1.1f);
                Vector3 offset = Quaternion.Euler(0f, angle, 0f) * heading * radius;
                angle += turn * Random.Range(55f, 85f);
                // In a corner the outward spot is behind a wall: try the mirrored one, then closer in.
                if ((legs.TryReach(searchCenter + offset, out Vector3 reached) ||
                     legs.TryReach(searchCenter - offset, out reached) ||
                     legs.TryReach(searchCenter - offset * .5f, out reached)) &&
                    (probes.Count == 0 || Flat(reached - probes[probes.Count - 1]).sqrMagnitude > 1.5f))
                    probes.Add(reached);
            }
            stateExpireTime = Time.time + 4f + probes.Count * 6f;
            if (probes.Count == 0) ReturnToPatrol(wary: true);
        }

        private void UpdateSearch()
        {
            if (probeIndex >= probes.Count)
            {
                ReturnToPatrol(wary: true);
                return;
            }
            float speed = searchAfterHunt ? investigateSpeed : searchSpeed;
            travelSpeed = Mathf.MoveTowards(travelSpeed, speed, Time.deltaTime * 6f);
            if (legs.Travel(probes[probeIndex], .6f, travelSpeed, turnSpeed * .6f))
            {
                if (animationBody == null || !animationBody.HasGaitBank) EmitWalkWave();
                return;
            }
            // At each spot: stop, sweep the head and listen, sometimes with a click.
            probeIndex++;
            sweepHeading = transform.forward;
            sweepStart = Time.time;
            float pause = Random.Range(.9f, 1.8f);
            if (clickCue != null && Random.value < .45f) Listen(pause);
            else Hold(pause);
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
            if (IsNetworkReplica) return;
            if (stats.IsAlive && !IsStriking && held == null && !IsListening)
                PlayFootstep(position);
        }

        public void OnHandPlanted(Vector3 position)
        {
            if (IsNetworkReplica) return;
            if (!stats.IsAlive || IsStriking || held != null || IsListening) return;
            if (stepCue != null) AudioManager.Instance.Play(stepCue, position);
            if (StepWaveDue()) SoundBus.Emit(position, stepWaveRadius * .72f, .69f, SoundType.Enemy, gameObject);
        }

        public void SetNextCapture(CreatureFinisher finisher, bool slamGrab)
        {
            if (held != null || finisher > CreatureFinisher.GroundFeed) return;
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
            if (StepWaveDue()) SoundBus.Emit(position, stepWaveRadius, 1.0f, SoundType.Enemy, gameObject);
        }

        // Every planted foot and hand is audible, but only one contact per wave interval
        // becomes a sound pulse: four limbs planting would otherwise send about four a second.
        private float nextPlantWaveTime;
        private bool StepWaveDue()
        {
            if (Time.time < nextPlantWaveTime) return false;
            nextPlantWaveTime = Time.time + (currentState == State.Hunt ? huntWaveInterval : patrolWaveInterval);
            return true;
        }

        private void PickNewPatrolPoint()
        {
            targetPosition = IsWary ? legs.PickPatrolPoint(waryCenter, 6f)
                : roamFullMap ? legs.PickRoamPoint(roamRadius) : legs.PickPatrolPoint(spawnOrigin, patrolRadius);
            nextPatrolPickTime = Time.time + Random.Range(.9f, 2.4f);
            legs.ResetPath();
        }

        private void ReturnToPatrol(bool wary = false)
        {
            poised = searched = false;
            probes.Clear();
            if (wary)
            {
                waryCenter = searchCenter;
                waryUntil = Time.time + (lureOnly ? warinessTime * .35f : warinessTime);
            }
            currentState = State.Patrol;
            soundHitCount = 0;
            targetDamageable = null;
            targetTransform = null;
            PickNewPatrolPoint();
        }
    }
}
