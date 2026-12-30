using EchoSound.Sound;
using UnityEngine;
using UnityEngine.AI;

namespace EchoSound.Combat
{
    [RequireComponent(typeof(MonsterStats), typeof(CharacterController))]
    public sealed class MimicController : MonoBehaviour, ISoundListener, IRescuableGrabber
    {
        [SerializeField] private AudioSource mouth;
        [SerializeField] private SoundCue lungeCue, coilCue, dropCue;
        [SerializeField, Min(.1f)] private float approachSpeed = 4.9f;
        [SerializeField, Min(.1f)] private float patrolSpeed = 1.65f;
        [SerializeField, Min(.1f)] private float windupTime = .32f;
        [SerializeField, Min(2f)] private float gripDuration = 3.2f;

        [Header("Ambush")]
        [Tooltip("Rolled once on contact. The bunker sector overrides this on generated floors.")]
        [Range(0f, 1f)] public float ambushChance = .65f;
        [SerializeField, Min(2f)] private float minimumLureTime = 4.5f;
        [SerializeField, Min(3f)] private float patience = 9f;
        [SerializeField, Min(.4f)] private float revealTime = .72f;
        [SerializeField, Min(1f)] private float chaseDuration = 5f;
        [SerializeField, Min(1f)] private float encounterCooldown = 20f;
        [SerializeField] private MimicLure lure = new();

        public enum AttackPhase { None, Windup, Lunge, Grip, Recover, Swallow, Reveal }
        public AttackPhase Phase { get; private set; }
        public bool IsWindingUp => Phase == AttackPhase.Windup;
        public bool IsDisguised => IsReplica ? replica.disguised : player && player.isActiveAndEnabled && player.IsAlive &&
            !exposed && motor.Attached && motor.Normal.y > .9f;
        public bool IsCalling => IsReplica ? replica.calling : lure.Speaking;
        public Transform ImitatedPlayer => IsReplica ? replicaImitation : player ? player.transform : null;
        public bool Withdrawing { get; private set; }
        public Vector3 GazeTarget => IsReplica ? replica.gaze : contactTime > 0f && !Withdrawing
            ? (strikeTarget ? strikeTarget.position : lastSeen) + Vector3.up * 1.35f
            : ListenerPosition + transform.forward * 3f;
        public float PoseProgress => IsReplica ? replica.progress : Mathf.Clamp01((Time.time - phaseStarted) / phaseDuration);
        public float StrikeSide { get; private set; } = 1f;
        public Vector3 StrikePoint { get; private set; }
        public Vector3 CrawlVelocity => IsReplica ? replica.velocity : motor != null ? motor.Velocity : Vector3.zero;
        public bool Dropping { get; private set; }
        public bool SurfaceGrab { get; private set; }
        public bool CrewRecoil { get; private set; }
        public CreatureGrabStyle GripStyle { get; private set; }
        public Vector3 ListenerPosition => motor != null ? motor.Center : transform.position;
        public int GetContactPlanes(Plane[] planes, float range) => IsReplica ? 0 : motor.ContactPlanes(planes, range);
        public float HearingSensitivity => stats != null ? stats.hearingSensitivity : 1f;

        [System.Serializable]
        public struct DisplayPose
        {
            public Vector3 gaze, strike, velocity;
            public float progress, strikeSide;
            public bool disguised, calling, withdrawing, dropping, surfaceGrab, crewRecoil;
            public AttackPhase phase;
            public CreatureGrabStyle grip;
            public SoundType prompt;
        }

        public System.Func<HealthComponent[]> CrewTargets { get; set; }
        public bool IsReplica { get; private set; }
        private DisplayPose replica;
        private Transform replicaImitation;

        public DisplayPose ReadPose() => new()
        {
            gaze = GazeTarget, strike = StrikePoint, velocity = CrawlVelocity, progress = PoseProgress, strikeSide = StrikeSide,
            disguised = IsDisguised, calling = IsCalling, withdrawing = Withdrawing, dropping = Dropping,
            surfaceGrab = SurfaceGrab, phase = Phase, grip = GripStyle, prompt = lure.Prompt, crewRecoil = CrewRecoil
        };

        public void SetNetworkReplica()
        {
            enabled = false;
            IsReplica = true;
        }

        public void ApplyPose(DisplayPose pose, Transform imitation)
        {
            if (!IsReplica) return;
            if (pose.calling && !replica.calling) lure.PlayReplicaLine(mouth, pose.prompt);
            if (!pose.calling && replica.calling) lure.Stop(mouth);
            replica = pose;
            replicaImitation = imitation;
            Phase = pose.phase;
            StrikePoint = pose.strike;
            StrikeSide = pose.strikeSide;
            SurfaceGrab = pose.surfaceGrab;
            CrewRecoil = pose.crewRecoil;
            Dropping = pose.dropping;
            GripStyle = pose.grip;
            Withdrawing = pose.withdrawing;
        }

        public void PlayReplicaPulse(Vector3 position, float radius, float intensity, SoundType type)
        {
            if (!IsReplica) return;
            if (type == SoundType.Enemy)
            {
                var cue = Phase switch
                {
                    AttackPhase.Lunge => lungeCue,
                    AttackPhase.Grip or AttackPhase.Swallow => coilCue,
                    _ => stats.attackCue
                };
                if (cue) AudioManager.Instance.Play(cue, position);
            }
            SoundBus.Emit(position, radius, intensity, type, gameObject);
        }

        private MonsterStats stats;
        private SurfaceCrawl motor;
        private HealthComponent player, strikeVictim;
        private Transform strikeTarget;
        private Vector3 strikeOrigin, strikeDirection;
        private Vector3 hookStart;
        private float chestHeight;
        private const float TendrilRange = 5.6f;
        private float turnAt, findPlayerAt;
        private Vector3 home, patrolPoint, lastSeen;
        private float chaseUntil, rearmAt;
        private bool committed;
        private NavMeshPath route;
        private readonly Vector3[] corners = new Vector3[32];
        private int corner, cornerCount;
        private float repathAt;
        private Vector3 climbDirection;
        private float climbUntil, nextClimbAt;
        private bool coilNext = true;
        private bool swallowed;
        private ICreatureGrabTarget held;
        private float phaseStarted, phaseDuration = 1f;
        private Transform eyes;
        private Vector3 mouthRest;
        private bool exposed, jawPulse;
        private float contactTime, lastContact, awayTime, turnBackUntil, giveUpAt;
        private float stepDistance;
        private PlayerSoundEmitter footsteps;

        /// <summary>Patrolling alone with nobody in sight: free to wander off, for example into a vent.</summary>
        public bool Idle => !IsReplica && stats != null && stats.IsAlive && Phase == AttackPhase.None && !Withdrawing &&
            !exposed && contactTime <= 0f && held == null && motor != null && motor.Attached && motor.Normal.y > .9f;

        /// <summary>Puts the body down somewhere else, such as the far end of a vent, and patrols there.</summary>
        public void Relocate(Vector3 feet, Vector3 forward)
        {
            motor.Teleport(feet, forward);
            home = patrolPoint = feet;
            turnAt = Time.time + 2f;
            cornerCount = 0;
            repathAt = 0f;
        }

        private void Awake()
        {
            stats = GetComponent<MonsterStats>();
            route = new NavMeshPath();
            motor = new SurfaceCrawl(GetComponent<CharacterController>());
            if (mouth) mouthRest = mouth.transform.localPosition;
            home = patrolPoint = transform.position;
            turnAt = Time.time + 5.5f;
        }

        private void OnEnable()
        {
            SoundBus.RegisterListener(this);
            // Lab resets can spawn us after Update. Resolve the suit before the first render.
            FindPlayer();
        }

        private void OnDisable()
        {
            SoundBus.UnregisterListener(this);
            Release();
            ResetAmbush();
            Phase = AttackPhase.None;
            SurfaceGrab = Dropping = CrewRecoil = false;
            player = null;
            findPlayerAt = repathAt = 0f;
            climbUntil = nextClimbAt = 0f;
            cornerCount = 0;
        }

        public void OnSoundHeard(in SoundEvent sound, float distance)
        {
            if (stats == null || !stats.IsAlive || Withdrawing || sound.IsReflection || sound.Type == SoundType.Enemy ||
                sound.Source != null && sound.Source.TryGetComponent<MonsterStats>(out _)) return;
            lure.Hear(sound, CrewTargets == null);
        }

        private void Update()
        {
            if (!stats.IsAlive)
            {
                if (player != null || Phase != AttackPhase.None) ResetAmbush();
                player = null;
                Release();
                SurfaceGrab = Dropping = false;
                Phase = AttackPhase.None;
                motor.Step(Vector3.zero, 0f);
                return;
            }

            if (Time.deltaTime <= 0f) return;
            if (Phase != AttackPhase.None) UpdateAttack();
            else if (!FindPlayer())
            {
                if (contactTime > 0f || exposed) ResetAmbush();
                Roam();
            }
            else UpdateHunt();
        }

        private bool FindPlayer()
        {
            if (CrewTargets != null)
            {
                if (contactTime > 0f && player && player.isActiveAndEnabled && player.IsAlive) return true;
                if (Time.time < findPlayerAt) return player && player.isActiveAndEnabled && player.IsAlive;
                findPlayerAt = Time.time + .35f;
                HealthComponent best = null;
                float range = 13f * 13f;
                foreach (var target in CrewTargets())
                {
                    if (!target || !target.isActiveAndEnabled || !target.IsAlive) continue;
                    float distance = (target.transform.position - transform.position).sqrMagnitude;
                    if (distance >= range || !HasReach(target.transform.position + Vector3.up * .86f, target.transform)) continue;
                    range = distance;
                    best = target;
                }
                if (!best) { player = null; return false; }
                SelectPlayer(best);
                return true;
            }
            if (player != null && player.isActiveAndEnabled) return player.IsAlive;
            if (Time.time < findPlayerAt) return false;
            findPlayerAt = Time.time + .35f;
            // Player depends on Combat. The grab interface identifies the player
            // without looking up a scene name or adding the reverse dependency.
            foreach (var health in FindObjectsByType<HealthComponent>())
            {
                if (!health.isActiveAndEnabled || !health.TryGetComponent<ICreatureGrabTarget>(out _)) continue;
                SelectPlayer(health);
                return player.IsAlive;
            }
            return false;
        }

        private void SelectPlayer(HealthComponent health)
        {
            player = health;
            var camera = player.GetComponentInChildren<Camera>();
            eyes = camera ? camera.transform : player.transform;
            footsteps = player.GetComponent<PlayerSoundEmitter>();
        }

        private void ResetAmbush()
        {
            lure.Reset(mouth);
            if (mouth) mouth.transform.localPosition = mouthRest;
            Withdrawing = exposed = committed = false;
            contactTime = awayTime = turnBackUntil = stepDistance = 0f;
            climbUntil = repathAt = 0f;
            cornerCount = 0;
        }

        private void Withdraw()
        {
            // Leave along a fixed bearing. A passing diver cannot steer the retreat.
            Withdrawing = true;
            rearmAt = Time.time + encounterCooldown;
            turnAt = Time.time + 3f;
            Vector3 away = Vector3.ProjectOnPlane(transform.position - lastSeen, Vector3.up);
            patrolPoint = transform.position + (away.sqrMagnitude > .01f ? away.normalized : -motor.Heading) * 4f;
            lure.Reset(mouth);
            climbUntil = repathAt = 0f;
            cornerCount = 0;
        }

        private void UpdateHunt()
        {
            Vector3 delta = player.transform.position - transform.position;
            bool contact = motor.Attached && delta.sqrMagnitude < 13f * 13f &&
                HasReach(player.transform.position + Vector3.up * .86f, player.transform);
            if (contact) lastContact = Time.time;
            if (Withdrawing)
            {
                // Both conditions are required. Standing beside a harmless double
                // for the whole cooldown does not start a fresh encounter.
                if (Time.time >= rearmAt && Time.time - lastContact >= 3.5f) ResetAmbush();
                Roam();
                return;
            }
            if (!contact)
            {
                if (contactTime <= 0f) Roam();
                else
                {
                    // A brief obstruction is worth waiting for, never tracking through.
                    awayTime = turnBackUntil = 0f;
                    motor.Step(lastSeen - transform.position, 0f);
                    if (Time.time - lastContact >= 1.25f) Withdraw();
                }
                return;
            }
            lastSeen = player.transform.position;

            if (exposed)
            {
                if (Time.time >= chaseUntil) Withdraw();
                else if (!PrepareAttack()) Pursue(approachSpeed, 1.35f);
                return;
            }

            if (mouth) mouth.transform.localPosition = IsDisguised ? new Vector3(0, 1.53f, .14f) : mouthRest;
            if (contactTime == 0f)
            {
                committed = ambushChance >= 1f || UnityEngine.Random.value < ambushChance;
                giveUpAt = Time.time + Mathf.Max(minimumLureTime + 1f, patience * UnityEngine.Random.Range(.87f, 1.13f));
            }
            contactTime += Time.deltaTime;
            Vector3 face = IsDisguised ? transform.position + Vector3.up * 1.4f : motor.Center;
            float gaze = eyes ? Vector3.Dot(eyes.forward, (face - eyes.position).normalized) : 1f;
            bool watching = gaze > .65f;
            if (gaze < .25f) awayTime += Time.deltaTime;
            else if (watching)
            {
                if (awayTime >= .4f) turnBackUntil = Time.time + .6f;
                awayTime = 0;
            }

            lure.Tick(mouth, gameObject, contactTime, watching);
            if (!committed)
            {
                motor.Step(delta, 0f);
                if (contactTime >= minimumLureTime && lure.ReadyToReveal) Withdraw();
                return;
            }
            bool opening = awayTime >= .55f || Time.time < turnBackUntil || lure.Distracted(player.transform.position) ||
                delta.sqrMagnitude < 1.85f * 1.85f;
            bool timedOut = Time.time >= giveUpAt;
            if ((opening || timedOut) && contactTime >= minimumLureTime && lure.ReadyToReveal &&
                CanPounce(player.transform))
            {
                Reveal();
                return;
            }
            if (timedOut)
            {
                Withdraw();
                return;
            }

            // Hold the pose overhead. On the floor only close the last few
            // steps while the diver is looking elsewhere.
            if (!IsDisguised && CanPounce(player.transform))
            {
                motor.Step(delta, 0f);
                return;
            }
            bool creepCloser = awayTime > .18f;
            Pursue(creepCloser ? approachSpeed : patrolSpeed, creepCloser ? 1.55f : 2.95f);
            if (IsDisguised) ImitateSteps();
        }

        private void ImitateSteps()
        {
            stepDistance += motor.Velocity.magnitude * Time.deltaTime;
            if (stepDistance < 1.55f) return;
            stepDistance %= 1.55f;
            var surface = AcousticSurface.FindGround(transform.position, transform);
            float gain = AcousticSurface.ContactGain(surface);
            SoundBus.Emit(transform.position, 14f, .6f * gain, SoundType.FootstepWalk, gameObject);
            if (footsteps == null || footsteps.surfaceAudio == null || gain <= 0f) return;
            var kind = surface ? surface.profile.kind : AcousticMaterialKind.Unmarked;
            AudioManager.Instance.Play(footsteps.surfaceAudio.GetFootstepCue(kind, false),
                transform.position, transform, Mathf.Sqrt(gain));
        }

        private void Reveal()
        {
            exposed = true;
            chaseUntil = Time.time + revealTime + chaseDuration;
            jawPulse = false;
            lure.Stop(mouth);
            if (mouth) mouth.transform.localPosition = mouthRest;
            strikeVictim = player;
            strikeTarget = player.transform;
            StartAttack(AttackPhase.Reveal, revealTime);
            motor.Step(strikeTarget.position - transform.position, 0f);
            if (stats.attackCue) AudioManager.Instance.Play(stats.attackCue, ListenerPosition);
            SoundBus.Emit(ListenerPosition, 12f, 1f, SoundType.Enemy, gameObject);
        }

        private bool PrepareAttack()
        {
            if (Time.time < climbUntil && motor.Normal.y > -.5f &&
                transform.position.y - player.transform.position.y < 2.2f) return false;
            if (!motor.Attached || !CanPounce(player.transform)) return false;
            climbUntil = 0f;
            strikeTarget = player.transform;
            strikeVictim = player;
            chestHeight = player.TryGetComponent(out CharacterController capsule)
                ? capsule.center.y + capsule.height * .16f : 1.15f;
            // Low ledges and targets beyond the reach of the tendrils still get a drop.
            float clearance = transform.position.y - strikeTarget.position.y;
            SurfaceGrab = motor.Normal.y < .5f && clearance >= (motor.Normal.y < -.5f ? 2.5f : 1.25f)
                && (Chest - motor.Center).sqrMagnitude <= TendrilRange * TendrilRange;
            Dropping = motor.Normal.y < .5f && !SurfaceGrab;
            AimStrike();
            StrikeSide = -StrikeSide;
            StartAttack(AttackPhase.Windup, windupTime);
            return true;
        }

        private void AimStrike()
        {
            strikeOrigin = strikeTarget.position;
            StrikePoint = SurfaceGrab ? Chest : strikeOrigin + Vector3.up * .86f;
            Vector3 direction = Vector3.ProjectOnPlane(strikeOrigin - transform.position, Vector3.up);
            strikeDirection = direction.sqrMagnitude > .001f ? direction.normalized : motor.Heading;
        }

        private void UpdateAttack()
        {
            if (Phase != AttackPhase.Recover && (strikeVictim == null || !strikeVictim.isActiveAndEnabled ||
                !strikeVictim.IsAlive || strikeTarget == null))
            {
                Recover();
                return;
            }
            switch (Phase)
            {
                case AttackPhase.Reveal:
                    motor.Step(strikeTarget.position - transform.position, 0f);
                    // The initial return has faded by the time the mouth opens.
                    // Trace the second half of the wet snap across the rising jaw.
                    if (!jawPulse && PoseProgress >= .46f)
                    {
                        jawPulse = true;
                        SoundBus.Emit(MouthFocus, 8f, .86f, SoundType.Enemy, gameObject);
                    }
                    if (PoseProgress >= 1f)
                    {
                        Phase = AttackPhase.None;
                        if (!PrepareAttack()) Release();
                    }
                    break;
                case AttackPhase.Windup:
                    AimStrike();
                    float runUp = Dropping || SurfaceGrab ? 0f : Mathf.Clamp((strikeOrigin - transform.position).magnitude - 1.4f, 0f, 1f);
                    motor.Step(SurfaceGrab ? StrikePoint - motor.Center : strikeOrigin - transform.position, runUp * 2.7f, stayOnFloor: true);
                    if (PoseProgress < 1f) break;
                    if (motor.Attached && CanPounce(strikeTarget)) Lunge();
                    else Recover();
                    break;
                case AttackPhase.Lunge:
                    AimStrike();
                    if (SurfaceGrab)
                    {
                        motor.Step(StrikePoint - motor.Center, 0f);
                        if (!CanHoldSurface()) Recover();
                        else if (PoseProgress >= .68f && TrySecure()) return;
                        else if (PoseProgress >= 1f) Recover();
                        break;
                    }
                    float gap = Vector3.Dot(strikeOrigin - transform.position, strikeDirection);
                    float speed = Mathf.Clamp((gap - 1.31f) / Mathf.Max(.001f, Time.deltaTime), 0f, 9.5f);
                    motor.Step(strikeDirection, speed, stayOnFloor: true);
                    if (PoseProgress >= .15f && TrySecure()) return;
                    if (PoseProgress >= 1f) Recover();
                    break;
                case AttackPhase.Grip:
                case AttackPhase.Swallow:
                    motor.Step(Vector3.zero, 0f);
                    bool clear = SurfaceGrab ? CanHoldSurface() : HasReach(strikeTarget.position + Vector3.up * .7f, strikeTarget);
                    if (!clear || !held.PullToward(this, PullPoint(), 4f, Time.deltaTime))
                    {
                        Recover();
                        break;
                    }
                    StrikePoint = SurfaceGrab ? Chest : strikeTarget.position + Vector3.up * .88f;
                    if (Phase == AttackPhase.Grip)
                    {
                        held.AimGrab(this, MouthFocus);
                        if (PoseProgress < 1f) break;
                        // A railing can block the capsule even if the tendrils cleared it.
                        if (SurfaceGrab && (!stats.CanAttack(Chest) || !CanHoldSurface()))
                        {
                            Recover();
                            break;
                        }
                        swallowed = false;
                        StartAttack(AttackPhase.Swallow, GripStyle == CreatureGrabStyle.MimicDrop ? 2.45f : 2.15f);
                        if (coilCue != null) AudioManager.Instance.Play(coilCue, MouthFocus);
                        SoundBus.Emit(MouthFocus, 10f, .87f, SoundType.Enemy, gameObject);
                    }
                    Swallow();
                    break;
                case AttackPhase.Recover:
                    if (CrewRecoil && PoseProgress < .35f && motor.Normal.y > .75f)
                        motor.Step(-strikeDirection, 1.65f, stayOnFloor: true);
                    else motor.Step(Vector3.zero, 0f);
                    if (PoseProgress >= 1f)
                    {
                        SurfaceGrab = Dropping = CrewRecoil = false;
                        Phase = AttackPhase.None;
                        Withdraw();
                    }
                    break;
            }
        }

        private void Swallow()
        {
            var style = GripStyle == CreatureGrabStyle.MimicDrop ? CreatureFinisher.Undertow : CreatureFinisher.Engulf;
            if (!held.PoseFinisher(this, style, PoseProgress, MouthFocus))
            {
                Recover();
                return;
            }
            if (!swallowed && PoseProgress >= .71f)
            {
                swallowed = true;
                if (stats.attackCue != null) AudioManager.Instance.Play(stats.attackCue, MouthFocus);
                SoundBus.Emit(MouthFocus, 8f, .74f, SoundType.Enemy, gameObject);
            }
            // PullToward and HasReach are rechecked every frame, including the last one.
            if (PoseProgress < 1f) return;
            if (SurfaceGrab)
            {
                if (CanHoldSurface()) stats.TryAttackAt(strikeVictim, Chest, finishing: true);
            }
            else stats.TryAttack(strikeVictim, finishing: true);
            Recover();
        }

        private void Lunge()
        {
            strikeTarget.GetComponent<ICreatureGrabTarget>()?.AlertToStrike(this);
            if (Dropping)
            {
                Vector3 delta = strikeOrigin - transform.position;
                float dropTime = Mathf.Sqrt(Mathf.Max(.35f, -.19f * delta.y));
                float travel = Vector3.ProjectOnPlane(delta, Vector3.up).magnitude - 1.25f;
                // When directly above the listener, peel away backwards to leave
                // space for the capsule. The motor still sweeps the entire descent.
                motor.Drop(delta, Mathf.Clamp(travel / dropTime, -1.6f, 5.5f));
                StartAttack(AttackPhase.Lunge, dropTime + .45f);
            }
            else StartAttack(AttackPhase.Lunge, SurfaceGrab ? .65f : .53f);
            if (lungeCue != null) AudioManager.Instance.Play(lungeCue, ListenerPosition);
            SoundBus.Emit(ListenerPosition, 11f, .8f, SoundType.Enemy, gameObject);
        }

        private bool TrySecure()
        {
            if (!motor.Attached || strikeTarget == null || strikeVictim == null || !strikeVictim.IsAlive) return false;
            if (!SurfaceGrab)
            {
                if (!stats.CanAttack(strikeTarget.position) || !HasReach(strikeTarget.position + Vector3.up * .7f, strikeTarget)) return false;
                Vector3 offset = Vector3.ProjectOnPlane(strikeTarget.position - transform.position, Vector3.up);
                if (offset.sqrMagnitude > .16f && Vector3.Dot(transform.forward, offset.normalized) < .24f) return false;
            }
            if (!strikeTarget.TryGetComponent(out ICreatureGrabTarget grabTarget))
            {
                stats.TryAttack(strikeVictim);
                Recover();
                return true;
            }
            CreatureGrabStyle style = SurfaceGrab ? CreatureGrabStyle.MimicSuspended :
                Dropping || !coilNext ? CreatureGrabStyle.MimicDrop : CreatureGrabStyle.MimicCoil;
            Vector3 side = Vector3.Cross(Vector3.up, strikeDirection) * StrikeSide;
            Vector3 yank = style switch
            {
                CreatureGrabStyle.MimicSuspended => (motor.Center - Chest).normalized * 1.9f,
                CreatureGrabStyle.MimicDrop => Vector3.up * .9f - strikeDirection * .8f,
                _ => Vector3.up * 1.5f + side * 1.55f
            };
            if (!grabTarget.TryGrab(this, yank, MouthFocus, StrikeSide, style, gripDuration)) return false;
            held = grabTarget;
            hookStart = strikeTarget.position;
            GripStyle = style;
            if (!SurfaceGrab) coilNext = style == CreatureGrabStyle.MimicDrop;
            PlayGripSound();
            SoundBus.Emit(ListenerPosition, 16f, 1.04f, SoundType.Enemy, gameObject);
            StartAttack(AttackPhase.Grip, gripDuration);
            return true;
        }

        private Vector3 Chest => strikeTarget.position + Vector3.up * chestHeight;
        private bool CanHoldSurface() => motor.Attached && motor.Normal.y < .5f &&
            (Chest - motor.Center).sqrMagnitude <= TendrilRange * TendrilRange && HasReach(Chest, strikeTarget);

        private Vector3 MouthFocus => SurfaceGrab ? transform.TransformPoint(0f, 1.12f, .42f)
            : transform.TransformPoint(0f, .65f, .64f);

        private Vector3 ReelIn()
        {
            // The body stays on its support. Wind in the line in two contractions,
            // swing under the anchor, then pull the chest up to the open mouth.
            bool feeding = Phase == AttackPhase.Swallow;
            float t = feeding ? 1f : PoseProgress;
            float pull = .61f * Mathf.SmoothStep(0f, 1f, t / .29f)
                + .39f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.32f, .74f, t));
            float gulp = feeding ? Mathf.SmoothStep(0f, 1f, PoseProgress / .62f) : 0f;
            float swing = Mathf.Sin(t * Mathf.PI * 3f) * (1f - t) * StrikeSide;
            float distance = (motor.Normal.y < -.5f ? 1.93f : 1.73f) - .52f * gulp;
            Vector3 goal = transform.position + motor.Normal * distance + motor.Heading * (.61f - .19f * gulp)
                - Vector3.up * chestHeight;
            return Vector3.Lerp(hookStart, goal, pull) + transform.right * (.29f * swing)
                + motor.Normal * (.12f * Mathf.Sin(t * Mathf.PI * 5f) * pull);
        }

        private Vector3 PullPoint()
        {
            if (SurfaceGrab) return ReelIn();
            Vector3 forward = Vector3.ProjectOnPlane(motor.Heading, Vector3.up).normalized;
            if (forward.sqrMagnitude < .001f) forward = strikeDirection;
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            bool feeding = Phase == AttackPhase.Swallow;
            float t = feeding ? 1f : PoseProgress;
            float pull = feeding ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.16f, .76f, PoseProgress)) : 0f;
            float sway = GripStyle == CreatureGrabStyle.MimicCoil ? Mathf.Sin(t * 13f) * .32f : 0f;
            return transform.position + forward * Mathf.Lerp(1.38f, 1.03f, pull) + side * (sway * (1f - pull));
        }

        private bool CanPounce(Transform target)
        {
            Vector3 delta = target.position - transform.position;
            bool near = motor.Normal.y > .5f ? delta.sqrMagnitude <= 3.4f * 3.4f
                : delta.y <= .85f && delta.y >= -6.2f && Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude <= 3.15f * 3.15f;
            return near && HasReach(target.position + Vector3.up * .66f, target);
        }

        private bool HasReach(Vector3 position, Transform target) => motor.ClearTo(position, target);

        private void Recover()
        {
            Release();
            lure.Stop(mouth);
            StartAttack(AttackPhase.Recover, .62f);
        }

        public bool ReleaseForRescue(ICreatureGrabTarget victim)
        {
            if (IsReplica || Phase != AttackPhase.Grip || held == null || !ReferenceEquals(held, victim)) return false;
            Recover();
            CrewRecoil = true;
            StartAttack(AttackPhase.Recover, .95f);
            if (dropCue) AudioManager.Instance.Play(dropCue, ListenerPosition);
            SoundBus.Emit(ListenerPosition, 13f, 1f, SoundType.Enemy, gameObject);
            return true;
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

        private void Pursue(float speed, float stoppingDistance)
        {
            Vector3 goal = player.transform.position;
            Vector3 delta = goal - motor.Center;
            // Use the room navigation only for steering around obstacles. The
            // swept crawler owns every actual move, including walls and ceilings.
            bool onFloor = motor.Attached && motor.Normal.y > .7f;
            bool clear = onFloor && motor.ClearOnFloor(delta) && HasReach(goal + Vector3.up * .72f, player.transform);
            // Jambs and the underside of a lintel are short, disconnected faces.
            // Cross on the floor, even if a chase started on the ceiling.
            if (motor.NearDoorway())
            {
                climbUntil = 0f;
                if (motor.Attached && !onFloor && motor.FloorBelow()) motor.Drop(delta, 0f);
            }
            else if (exposed && ClimbForAmbush(delta, clear)) return;
            if (!clear && onFloor)
            {
                if (Time.time >= repathAt)
                {
                    repathAt = Time.time + .32f;
                    cornerCount = 0;
                    if (NavMesh.SamplePosition(transform.position, out var from, .92f, NavMesh.AllAreas) &&
                        NavMesh.SamplePosition(goal, out var to, 1.8f, NavMesh.AllAreas) &&
                        NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, route))
                        cornerCount = route.GetCornersNonAlloc(corners);
                    corner = 1;
                }
                while (corner < cornerCount && Vector3.ProjectOnPlane(corners[corner] - motor.Center, Vector3.up).sqrMagnitude < .16f)
                    corner++;
                if (corner < cornerCount) delta = corners[corner] - motor.Center;
            }
            else repathAt = 0f;
            float distance = Vector3.ProjectOnPlane(delta, motor.Normal).magnitude;
            float stop = clear ? stoppingDistance : .04f;
            motor.Step(delta, Mathf.Clamp((distance - stop) * 5f, 0f, speed), stayOnFloor: true);
        }

        private bool ClimbForAmbush(Vector3 delta, bool clear)
        {
            // Generated rooms start the mimic on the floor. Use a nearby wall
            // for the final approach if there is a clear route to the player.
            if (!motor.Attached || motor.Normal.y < -.5f)
            {
                climbUntil = 0f;
                return false;
            }
            if (clear && Time.time >= nextClimbAt && motor.Normal.y > .95f && delta.sqrMagnitude is > 20f and < 100f)
            {
                nextClimbAt = Time.time + .22f;
                Vector3 side = Vector3.Cross(Vector3.up, delta).normalized;
                if (motor.CanClimb(side)) climbDirection = side;
                else if (motor.CanClimb(-side)) climbDirection = -side;
                else return false;
                climbUntil = Time.time + 2.1f;
                nextClimbAt = Time.time + 9f;
            }
            if (Time.time >= climbUntil) return false;
            Vector3 direction = motor.Normal.y > .5f ? climbDirection : Vector3.up;
            motor.Step(direction, Vector3.Dot(motor.Heading, direction) > .93f ? approachSpeed : 0f);
            return true;
        }

        private void Roam()
        {
            // A wall or ceiling is an ambush perch. Floor patrols stay near
            // the room where they spawned, independent of the player's position.
            if (!motor.Attached || motor.Normal.y < .9f)
            {
                motor.Step(Vector3.zero, 0f);
                return;
            }
            if (Time.time >= turnAt)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * 4f;
                patrolPoint = home + new Vector3(offset.x, 0, offset.y);
                turnAt = Time.time + UnityEngine.Random.Range(4f, 8f);
            }
            Vector3 direction = Vector3.ProjectOnPlane(patrolPoint - transform.position, Vector3.up);
            float speed = Mathf.Min(patrolSpeed, direction.magnitude * 3f);
            motor.Step(direction, speed, stayOnFloor: true);
            if (Withdrawing && IsDisguised) ImitateSteps();
        }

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
            var replay = lure.CopyPhrase();
            if (replay) mouth.PlayOneShot(replay, .24f);
        }
    }
}
