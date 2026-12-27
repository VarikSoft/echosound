using EchoSound.Combat;
using EchoSound.Interaction;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Local Z runs through the doorway. Only moving parts within reach can hit the player.</summary>
    public sealed class ThresholdTrap : MonoBehaviour, ISoundListener, IRescuableGrabber
    {
        public enum Kind { CeilingMaw, IronBloom, Pendulum, TwinCoils, Resonator }
        public enum Phase { Armed, Warning, Active, Retreat, Spent }
        public Kind kind;
        public Transform[] movingParts = System.Array.Empty<Transform>();
        public TentacleVisual[] arms = System.Array.Empty<TentacleVisual>();
        public SoundCue warning, strike, strain;
        [Min(.05f)] public float warningTime = .42f;
        [Min(.1f)] public float holdTime = 3.1f;
        [Min(0)] public float damage = 35f;
        [Min(1)] public float cooldown = 9f;

        public Phase State { get; private set; }
        public void ApplyReplicaPhase(Phase phase) => State = phase;
        public SoundCue[] ReplicaCues => new[] { warning, strike, strain };
        public Transform CrewReleaseHandle { get; private set; }
        public string CrewReleaseName { get; private set; }
        private Transform releaseLever;
        private bool gearedRelease;
        public Vector3 ListenerPosition => transform.position + Vector3.up * 1.3f;
        public float HearingSensitivity => 1;
        private ITrapTarget victim;
        private float started, nextBeat, side, swingAngle;
        private bool hit;
        private Vector3 aim, release;
        private const float SwingPeriod = 1.46f;
        private const float RestAngle = 72f;
        private bool IsMaw => kind == Kind.CeilingMaw;
        private bool IsBloom => kind == Kind.IronBloom;
        private bool IsSwing => kind == Kind.Pendulum;
        private bool IsSiren => kind == Kind.Resonator;
        private Vector3 Local(Vector3 p) => transform.InverseTransformPoint(p);
        private Vector3 Point(float x, float y, float z = 0) => transform.TransformPoint(x, y, z);

        public void AddCrewRelease()
        {
            if (kind is not (Kind.IronBloom or Kind.TwinCoils) || CrewReleaseHandle) return;
            gearedRelease = IsBloom;
            CrewReleaseName = gearedRelease ? "Counterweight snare" : "Cross-coil lock";
            holdTime = Mathf.Max(holdTime, gearedRelease ? 4.5f : 4.2f);
            name = CrewReleaseName;

            var support = new GameObject("Crew release").transform;
            support.SetParent(transform, false);
            support.localPosition = gearedRelease ? new Vector3(1.38f, .9f, -1.02f) : new Vector3(-1.43f, 1.05f, .94f);
            var source = GetComponentInChildren<MeshRenderer>();
            Material material = source ? source.sharedMaterial : null;
            Part("Mount", support, Vector3.zero, new Vector3(.26f, .28f, .14f), material);
            releaseLever = new GameObject("Release lever pivot").transform;
            releaseLever.SetParent(support, false);
            Part("Linkage", releaseLever, Vector3.up * .15f, new Vector3(.06f, .32f, .075f), material);
            CrewReleaseHandle = Part("Grip", releaseLever, Vector3.up * .31f, new Vector3(.26f, .075f, .105f), material);
            PoseCrewRelease(0);
        }

        private static Transform Part(string label, Transform parent, Vector3 position, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = label;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = size;
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            if (material) part.GetComponent<Renderer>().sharedMaterial = material;
            return part.transform;
        }

        public void PoseCrewRelease(float amount)
        {
            if (!releaseLever) return;
            float angle = Mathf.Lerp(-16, 73, Mathf.SmoothStep(0, 1, amount));
            releaseLever.localRotation = gearedRelease ? Quaternion.Euler(angle, 0, 0) : Quaternion.Euler(0, 0, -angle);
        }

        public bool ReleaseForRescue(ICreatureGrabTarget caught)
        {
            if (State != Phase.Active || victim == null || !ReferenceEquals(victim, caught) || !victim.IsCaptured) return false;
            Emit(strain, CrewReleaseHandle ? CrewReleaseHandle.position : Focus, 1.1f, SoundType.Impact);
            Retreat();
            return true;
        }

        private void OnEnable()
        {
            if (IsSiren) SoundBus.RegisterListener(this);
            side = 1;
            Pose(0);
            Begin(Phase.Armed);
        }

        private void OnDisable()
        {
            if (IsSiren) SoundBus.UnregisterListener(this);
            if (victim is MonoBehaviour behaviour && behaviour) victim.ReleaseGrab(this);
            victim = null;
            foreach (var arm in arms)
                if (arm != null) arm.Reach(arm.transform.position, 0, 0, 1);
        }

        private void Begin(Phase phase)
        {
            State = phase;
            started = Time.time;
        }

        private bool InLane(Vector3 p, float depth)
        {
            float width = IsBloom ? 1.08f : IsMaw ? 1.43f : 2.14f;
            return Mathf.Abs(p.x) < width && Mathf.Abs(p.z) < depth && p.y > -.38f && p.y < 2.6f;
        }

        private bool Blocked(ITrapTarget player)
        {
            Vector3 from = Point(0, IsMaw ? 2.8f : .89f);
            return Physics.Linecast(from, player.transform.position + Vector3.up * .86f, out var obstruction,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !obstruction.transform.IsChildOf(player.transform);
        }

        private static bool Available(ITrapTarget player) =>
            player is MonoBehaviour behaviour && behaviour && player.isActiveAndEnabled && player.Health != null && player.Health.IsAlive && !player.IsCaptured;

        private ITrapTarget InRange(float depth, bool warningOnly = false)
        {
            foreach (var interactor in Interactor.Active)
            {
                var p = Local(interactor.transform.position);
                if (!InLane(p, depth) || !interactor.TryGetComponent(out ITrapTarget player) || !Available(player)) continue;
                if (warningOnly && !IsSiren && !IsBloom && player.IsCrouching) continue;
                if (IsBloom && p.y > .38f || Blocked(player)) continue;
                return player;
            }
            return null;
        }

        public void OnSoundHeard(in SoundEvent sound, float distance)
        {
            if (!IsSiren || !isActiveAndEnabled || State != Phase.Armed || sound.IsReflection || distance > 4.7f ||
                sound.Type is not (SoundType.FootstepRun or SoundType.Land or SoundType.Voice or SoundType.Impact)) return;
            if (sound.Source != null && sound.Source.TryGetComponent<ThresholdTrap>(out _)) return;
            if (InLane(Local(sound.Position), 4.5f)) Warn(null);
        }

        private void FixedUpdate()
        {
            float elapsed = Time.time - started;
            switch (State)
            {
                case Phase.Armed:
                    if (IsSiren) break;
                    var target = InRange(IsBloom ? 1.16f : IsSwing ? 2.82f : 2.35f, true);
                    if (target != null) Warn(target);
                    break;
                case Phase.Warning:
                    WindUp(elapsed / warningTime);
                    break;
                case Phase.Active:
                    if (IsSwing) Swing(elapsed);
                    else if (IsSiren) Resonate(elapsed);
                    else Hold(elapsed);
                    break;
                case Phase.Retreat:
                    float t = Mathf.SmoothStep(1, 0, elapsed / .66f);
                    Pose(t);
                    Reach(release, t);
                    if (t <= 0) Begin(Phase.Spent);
                    break;
                case Phase.Spent:
                    if (elapsed > cooldown && InRange(3f) == null) Begin(Phase.Armed);
                    break;
            }
        }

        private void Warn(ITrapTarget player)
        {
            victim = player;
            hit = false;
            if (player != null && !IsSwing)
            {
                side = Local(player.transform.position).x < 0 ? -1 : 1;
                aim = Point(0, IsMaw ? 1.31f : 1.19f);
            }
            Begin(Phase.Warning);
            if (player is MonoBehaviour target && target) player.AlertToStrike(this);
            Emit(warning, IsMaw ? Point(0, 3) : IsBloom ? Point(0, .14f) : ListenerPosition, .86f);
        }

        private void WindUp(float progress)
        {
            float t = Mathf.Clamp01(progress);
            float snap = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.58f, 1, t));
            Pose(.16f * t + .84f * snap);
            if (!IsSwing && !IsSiren)
            {
                // Commit to the last reachable point if the player backs out or respawns.
                if (Available(victim) && InLane(Local(victim.transform.position), 2.4f))
                    aim = victim.transform.position + Vector3.up * (IsMaw ? 1.31f : 1.19f);
                Reach(aim, .26f * t + .74f * snap);
            }
            if (t < 1) return;
            Begin(Phase.Active);
            nextBeat = Time.time + .49f;
            if (IsSiren)
            {
                side = -1;
                Emit(strike, Speaker, 1.22f, SoundType.Impact);
                return;
            }
            Emit(strike, IsBloom ? Point(0, .28f) : ListenerPosition, 1.22f);
            if (IsSwing) return;
            if (!Available(victim) || !InLane(Local(victim.transform.position), IsBloom ? 1.02f : 1.68f) ||
                (IsBloom ? Local(victim.transform.position).y > .38f : victim.IsCrouching) || Blocked(victim))
            {
                Retreat();
                return;
            }
            var style = IsMaw ? CreatureGrabStyle.Hoist : IsBloom ? CreatureGrabStyle.Snare : CreatureGrabStyle.CrossPull;
            Vector3 jerk = IsMaw ? Vector3.up * 2.45f : IsBloom ? Vector3.down : transform.right * (side * 2.7f);
            if (!victim.TryGrab(this, jerk, Focus, side, style, holdTime)) Retreat();
        }

        private Vector3 Focus => IsMaw ? Point(0, 3.31f) : IsBloom ? Point(0, .13f) : Point(side * 2.14f, 1.39f);

        private void Hold(float elapsed)
        {
            float beat = Mathf.Sin(elapsed * 8f);
            Vector3 tether = IsMaw ? Point(.095f * beat, .82f + .09f * beat, .12f)
                : IsBloom ? Point(0, 0) : Point(side * (1.13f + .36f * beat), 0);
            if (victim == null || !victim.PullToward(this, tether, IsMaw ? 2.85f : 3.55f, Time.fixedDeltaTime))
            {
                Retreat();
                return;
            }
            victim.AimGrab(this, Focus);
            aim = victim.transform.position + Vector3.up * (IsMaw ? 1.15f : .97f);
            Reach(aim, 1);
            Pose(.94f + .06f * beat);
            if (Time.time >= nextBeat)
            {
                Emit(strain, Focus, .76f);
                nextBeat = Time.time + .64f;
            }
            if (elapsed < holdTime) return;
            Harm(victim);
            Retreat();
        }

        private void Retreat()
        {
            release = aim;
            if (victim is MonoBehaviour behaviour && behaviour) victim.ReleaseGrab(this);
            victim = null;
            Begin(Phase.Retreat);
        }

        private void Swing(float elapsed)
        {
            float t = Mathf.Clamp01(elapsed / SwingPeriod);
            float previous = swingAngle;
            swingAngle = RestAngle * Mathf.Cos(t * Mathf.PI * 2);
            movingParts[0].localRotation = Quaternion.Euler(0, 0, swingAngle);
            if (previous * swingAngle <= 0) Emit(strain, Point(0, 1.6f), .89f);
            if (!hit)
            {
                var player = InRange(.69f);
                if (player != null && !player.IsCrouching)
                {
                    Vector3 p = Local(player.transform.position);
                    // Sweep the bell's centre over this physics step, including both return passes.
                    float closest = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(p.x / 1.48f, -1, 1)) * Mathf.Rad2Deg,
                        Mathf.Min(previous, swingAngle), Mathf.Max(previous, swingAngle)) * Mathf.Deg2Rad;
                    Vector3 centre = new Vector3(1.48f * Mathf.Sin(closest), 3.15f - 1.48f * Mathf.Cos(closest), 0);
                    p.y = Mathf.Clamp(centre.y, p.y + .28f, p.y + 1.5f);
                    if ((centre - p).sqrMagnitude < .69f * .69f) Harm(player);
                }
            }
            if (t >= 1) Begin(Phase.Spent);
        }

        private Vector3 Speaker => Point(side * 2.05f, 1.39f);

        private void Resonate(float elapsed)
        {
            Pose(.5f + .5f * Mathf.Cos(elapsed * 36f));
            // Three hard echoes advertise the location to roaming listeners.
            if (Time.time >= nextBeat)
            {
                side = -side;
                Emit(strain, Speaker, 1, SoundType.Impact);
                nextBeat += .44f;
            }
            if (!hit)
            {
                var player = InRange(2.62f);
                if (player != null) Harm(player);
            }
            if (elapsed >= 1.05f) Retreat();
        }

        private void Harm(ITrapTarget player)
        {
            hit = true;
            player.Health.TakeDamage(new DamageInfo(damage, DamageType.Environmental, gameObject, player.transform.position));
            // The speakers and the swinging weight already play a timed strike.
            if (!IsSiren) Emit(IsSwing ? null : strike, player.transform.position + Vector3.up, 1.08f, SoundType.Impact);
        }

        private void Emit(SoundCue cue, Vector3 position, float strength, SoundType type = SoundType.Enemy)
        {
            if (cue != null) AudioManager.Instance.Play(cue, position);
            SoundBus.Emit(position, type == SoundType.Impact ? 18 : 10, strength, type, gameObject, cue);
        }

        private void Pose(float amount)
        {
            if (IsSwing)
            {
                swingAngle = RestAngle + amount * 3f;
                movingParts[0].localRotation = Quaternion.Euler(0, 0, swingAngle);
                return;
            }
            for (int i = 0; i < movingParts.Length; i++)
            {
                Transform part = movingParts[i];
                if (IsSiren)
                    part.localPosition = Vector3.up * (.072f * amount);
                else
                {
                    float angle = IsBloom ? 68 * amount : Mathf.Lerp(-28, -3, amount);
                    part.localRotation = Quaternion.Euler(angle, 360f * i / movingParts.Length, 0);
                }
            }
        }

        private void Reach(Vector3 target, float t)
        {
            for (int i = 0; i < arms.Length; i++)
            {
                var arm = arms[i];
                float sign = i == 0 ? -1 : 1;
                Vector3 grip = target + Vector3.up * (.155f * sign) + transform.forward * (.09f * sign);
                if (IsMaw) grip += transform.right * (.31f * sign);
                arm.Reach(Vector3.Lerp(arm.transform.position, grip, t), t, Mathf.SmoothStep(.35f, .98f, t), sign);
            }
        }
    }
}
