using System.Collections.Generic;
using EchoSound.Interaction;
using EchoSound.Puzzles;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound
{
    /// <summary>A concealed creature may take a swipe when a player enters its reach.</summary>
    public sealed class TentacleTrap : MonoBehaviour
    {
        [SerializeField] private PressurePlate plate;
        [SerializeField] private BoxCollider ambushArea;
        [SerializeField] private Signal cutoff;
        [SerializeField] private Transform drain;
        [SerializeField] private TentacleVisual tentacle;
        [SerializeField] private TentacleVisual innerTendril;
        [SerializeField] private SoundCue warningCue;
        [SerializeField] private SoundCue grabCue;
        [SerializeField] private SoundCue throatCue;
        [SerializeField, Min(0.1f)] private float windup = 0.32f;
        [SerializeField, Min(0.15f)] private float pullDuration = 1.05f;
        [SerializeField, Min(0.1f)] private float pullSpeed = 6f;
        [SerializeField, Min(.15f)] private float swallowDuration = 1.36f;
        [SerializeField, Range(0, 1)] private float baseChance = .39f;
        [SerializeField, Min(1f)] private float reach = 4.65f;

        public bool DemonstrationMode { get; set; }

        private enum Phase { Waiting, Warning, Pulling, Swallowing, Retracting }
        private enum Attack { LowHook, Overhead, SideSweep }

        private Phase phase;
        private FirstPersonPlayer victim;
        private float phaseStarted;
        private readonly HashSet<FirstPersonPlayer> inside = new HashSet<FirstPersonPlayer>();
        private float retryAt;
        private Vector3 releaseFocus;
        private float releaseExtension;
        private float releaseCurl;
        private Vector3 strikeOffset;
        private Attack attack;
        private int nextAttack;
        private Vector3 swallowFrom;
        private int throatBeat;
        private float Bend => attack == Attack.LowHook ? -1f : 1f;

        private void FixedUpdate()
        {
            inside.RemoveWhere(player => !CanCatch(player) || !InAmbushArea(player.transform.position));
            if (cutoff != null && cutoff.IsOn)
            {
                if (phase is Phase.Warning or Phase.Pulling or Phase.Swallowing) Retract();
                if (phase == Phase.Retracting) UpdateRetraction();
                return;
            }

            switch (phase)
            {
                case Phase.Waiting: ListenForFootsteps(); break;
                case Phase.Warning: Warn(); break;
                case Phase.Pulling: Pull(); break;
                case Phase.Swallowing: Swallow(); break;
                case Phase.Retracting: UpdateRetraction(); break;
            }
        }

        private void ListenForFootsteps()
        {
            foreach (Interactor interactor in Interactor.Active)
            {
                if (!interactor.TryGetComponent(out FirstPersonPlayer player) || !CanCatch(player)) continue;
                if (!InAmbushArea(player.transform.position) || !inside.Add(player)) continue;
                if (!DemonstrationMode && (Time.time < retryAt || !RollFor(player) || !CanReach(player))) continue;
                victim = player;
                attack = (Attack)nextAttack;
                nextAttack = (nextAttack + 1) % 3;
                Begin(Phase.Warning);
                EmitAt(drain.position, warningCue, 7f, DemonstrationMode ? .85f : .52f);
                return;
            }
        }

        private bool RollFor(FirstPersonPlayer player)
        {
            float chance = player.IsCrouching ? baseChance * .31f : baseChance;
            if (!player.IsCrouching && player.PlanarSpeed > 5.3f) chance *= 1.48f;
            return Random.value < Mathf.Clamp01(chance);
        }

        private bool InAmbushArea(Vector3 position)
        {
            if (ambushArea == null) return plate != null && plate.ContainsFootPosition(position);
            Vector3 local = ambushArea.transform.InverseTransformPoint(position) - ambushArea.center;
            Vector3 half = ambushArea.size * .5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        private bool CanReach(FirstPersonPlayer player)
        {
            Vector3 start = drain.position - drain.right * .47f;
            Vector3 target = player.transform.position + Vector3.up * .86f;
            if ((target - start).sqrMagnitude > reach * reach) return false;
            return !Physics.Linecast(start, target, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                hit.transform.IsChildOf(player.transform);
        }

        private void Warn()
        {
            float anticipation = DemonstrationMode ? windup : windup * (attack == Attack.Overhead ? .87f : .70f);
            float progress = Mathf.Clamp01((Time.time - phaseStarted) / anticipation);
            if (!CanCatch(victim) || !(DemonstrationMode ? InAmbushArea(victim.transform.position) : CanReach(victim)))
            {
                Retract();
                return;
            }
            Vector3 eye = victim.view.transform.position;
            Vector3 strikePoint = eye + victim.transform.forward * .95f - Vector3.up * .14f;
            Vector3 towardsVictim = Vector3.ProjectOnPlane(strikePoint - drain.position, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, towardsVictim);
            Vector3 swing = attack switch
            {
                Attack.LowHook => Vector3.down * .31f - side * .17f,
                Attack.Overhead => Vector3.up * .97f,
                _ => side * .84f + Vector3.up * .17f
            };
            Vector3 coilPoint = drain.position + towardsVictim * .69f + swing;
            float strike = Mathf.InverseLerp(.56f, 1f, progress);
            float thrust = strike * strike;
            Vector3 path = Vector3.Lerp(coilPoint, strikePoint, thrust) + swing * (.75f * Mathf.Sin(thrust * Mathf.PI));
            tentacle.Reach(path,
                Mathf.Lerp(Mathf.SmoothStep(0f, .43f, progress * 2f), 1f, thrust),
                Mathf.Lerp(.96f, .15f, thrust), Bend);
            if (progress < 1f) return;

            Vector3 launch = -towardsVictim * 1.05f + Vector3.up * (attack == Attack.Overhead ? 3.75f : 2.95f);
            if (attack == Attack.SideSweep) launch += side * 1.9f;
            if (!victim.TryGrab(this, launch, drain.position, Bend))
            {
                Retract();
                return;
            }
            strikeOffset = strikePoint - victim.transform.position;
            Begin(Phase.Pulling);
            EmitAt(strikePoint, grabCue, 12f, 1.25f);
        }

        private void Pull()
        {
            if (victim == null)
            {
                Retract();
                return;
            }
            Vector3 destination = drain.position - drain.right * .43f - Vector3.up * .55f;
            if (!victim.PullToward(this, destination, pullSpeed, Time.fixedDeltaTime))
            {
                Retract();
                return;
            }

            float elapsed = Time.time - phaseStarted;
            float grip = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.05f, .24f, elapsed));
            Vector3 gripOffset = Vector3.Lerp(strikeOffset, Vector3.up * 1.10f, grip);
            tentacle.Reach(victim.transform.position + gripOffset, 1f, Mathf.Lerp(.15f, 1f, grip), Bend);
            Vector3 remaining = Vector3.ProjectOnPlane(destination - victim.transform.position, Vector3.up);
            if (elapsed < pullDuration && (elapsed < .46f || remaining.sqrMagnitude > .32f)) return;
            if (!victim.StartSwallow(this))
            {
                Retract();
                return;
            }
            swallowFrom = victim.transform.position;
            Begin(Phase.Swallowing);
            throatBeat = 0;
            SoundInside(.55f, 1.1f);
        }

        private void Swallow()
        {
            if (victim == null)
            {
                Retract();
                return;
            }
            float progress = Mathf.Clamp01((Time.time - phaseStarted) / swallowDuration);
            Vector3 lip = drain.position - drain.right * .28f - Vector3.up * .42f;
            Vector3 inside = drain.position + drain.right * 1.68f - Vector3.up * .39f;
            float squeeze = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.34f, .68f, progress));
            float finish = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.69f, 1f, progress));
            Vector3 atLip = Vector3.Lerp(swallowFrom, lip, Mathf.SmoothStep(0f, 1f, progress / .34f));
            Vector3 position = Vector3.Lerp(atLip, inside, .62f * squeeze + .38f * finish);
            Vector3 side = Vector3.Cross(Vector3.up, drain.right);
            position += side * Bend * (.11f * Mathf.Sin(progress * Mathf.PI * 4f) * Mathf.Sin(progress * Mathf.PI));
            if (!victim.PushIntoDrain(this, position, drain.position + drain.right * 2.65f, progress))
            {
                Retract();
                return;
            }

            Vector3 grip = victim.transform.position + Vector3.up * Mathf.Lerp(1.10f, .32f, progress);
            tentacle.Reach(grip, Mathf.Lerp(1f, .48f, progress), .88f + .12f * finish, Bend);
            if (innerTendril != null)
                innerTendril.Reach(position + Vector3.up * .17f + side * .24f,
                    Mathf.Sin(progress * Mathf.PI) * .85f, .65f + .35f * squeeze, -Bend);
            if (throatBeat == 0 && progress >= .34f)
            {
                throatBeat++;
                SoundInside(1.82f, 1.25f);
            }
            if (throatBeat == 1 && progress >= .67f)
            {
                throatBeat++;
                SoundInside(2.42f, 1.4f);
            }
            if (progress < 1f) return;

            // A capture finishes through the usual death event, even during damage invulnerability.
            victim.Health.SetHealth(0f);
            Retract();
        }

        private static bool CanCatch(FirstPersonPlayer player) =>
            player != null && player.isActiveAndEnabled && player.Health != null && player.Health.IsAlive;

        private void Retract()
        {
            releaseFocus = tentacle.Focus;
            releaseExtension = tentacle.Extension;
            releaseCurl = tentacle.Curl;
            retryAt = Time.time + 4f;
            HideInnerTendril();
            ReleaseVictim();
            Begin(Phase.Retracting);
        }

        private void UpdateRetraction()
        {
            float progress = Mathf.Clamp01((Time.time - phaseStarted) / 0.55f);
            float retract = Mathf.SmoothStep(0f, 1f, progress);
            tentacle.Reach(Vector3.Lerp(releaseFocus, drain.position, retract),
                releaseExtension * (1f - retract), Mathf.Lerp(releaseCurl, .88f, retract), Bend);
            if (progress >= 1f) Begin(Phase.Waiting);
        }

        private void ReleaseVictim()
        {
            if (victim != null) victim.ReleaseGrab(this);
            victim = null;
        }

        private void OnDisable() => ResetTrap();

        public void ResetTrap()
        {
            ReleaseVictim();
            phase = Phase.Waiting;
            retryAt = 0f;
            inside.Clear();
            if (tentacle != null) tentacle.Reach(tentacle.transform.position, 0f, 0f, Bend);
            HideInnerTendril();
        }

        private void HideInnerTendril()
        {
            if (innerTendril != null) innerTendril.Reach(innerTendril.transform.position, 0f, 0f, -Bend);
        }

        private void SoundInside(float depth, float intensity)
        {
            Vector3 origin = drain.position + drain.right * depth;
            EmitAt(origin, throatCue != null ? throatCue : warningCue, 7f, intensity);
        }

        private void Begin(Phase next)
        {
            phase = next;
            phaseStarted = Time.time;
        }

        private void EmitAt(Vector3 position, SoundCue cue, float radius, float intensity)
        {
            SoundBus.Emit(position, radius, intensity, SoundType.Enemy, gameObject);
            if (cue != null)
            {
                AudioSource source = AudioManager.Instance.Play(cue, position);
                if (source != null) source.volume *= Mathf.Min(1f, intensity);
            }
        }
    }
}
