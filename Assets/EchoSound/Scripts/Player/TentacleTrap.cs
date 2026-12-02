using EchoSound.Interaction;
using EchoSound.Puzzles;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Standing over a floor trigger alerts a creature in a nearby drain.</summary>
    public sealed class TentacleTrap : MonoBehaviour
    {
        [SerializeField] private PressurePlate plate;
        [SerializeField] private Signal cutoff;
        [SerializeField] private Transform drain;
        [SerializeField] private TentacleVisual tentacle;
        [SerializeField] private SoundCue warningCue;
        [SerializeField] private SoundCue grabCue;
        [SerializeField, Min(0.1f)] private float windup = 0.32f;
        [SerializeField, Min(0.15f)] private float pullDuration = 1.05f;
        [SerializeField, Min(0.1f)] private float pullSpeed = 6f;
        [SerializeField, Min(.15f)] private float swallowDuration = .44f;

        private enum Phase { Waiting, Warning, Pulling, Swallowing, Retracting }
        private enum Attack { LowHook, Overhead, SideSweep }

        private Phase phase;
        private FirstPersonPlayer victim;
        private float phaseStarted;
        private float nextDrainNoise;
        private Vector3 releaseFocus;
        private float releaseExtension;
        private float releaseCurl;
        private Vector3 strikeOffset;
        private Attack attack;
        private int nextAttack;
        private Vector3 swallowFrom;
        private float Bend => attack == Attack.LowHook ? -1f : 1f;

        private void FixedUpdate()
        {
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
            bool playerNearby = false;
            foreach (Interactor interactor in Interactor.Active)
            {
                if (!interactor.TryGetComponent(out FirstPersonPlayer player) || !CanCatch(player)) continue;
                Vector3 position = player.transform.position;
                if (plate.ContainsFootPosition(position))
                {
                    victim = player;
                    attack = (Attack)nextAttack;
                    nextAttack = (nextAttack + 1) % 3;
                    Begin(Phase.Warning);
                    Emit(warningCue, 8f, 0.9f);
                    return;
                }
                playerNearby |= (position - drain.position).sqrMagnitude <= 49f;
            }

            if (playerNearby && Time.time >= nextDrainNoise)
            {
                nextDrainNoise = Time.time + 8f;
                Emit(warningCue, 6f, 0.45f);
            }
        }

        private void Warn()
        {
            float progress = Mathf.Clamp01((Time.time - phaseStarted) / windup);
            if (!CanCatch(victim) || !plate.ContainsFootPosition(victim.transform.position))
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
            if (!victim.PullToward(this, destination, pullSpeed))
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
            Emit(warningCue, 7f, .65f);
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
            Vector3 inside = drain.position + drain.right * 1.24f - Vector3.up * .40f;
            float advance = Mathf.SmoothStep(0f, 1f, progress);
            Vector3 position = Vector3.Lerp(Vector3.Lerp(swallowFrom, lip, advance), Vector3.Lerp(lip, inside, advance), advance);
            if (!victim.PushIntoDrain(this, position, drain.position + drain.right * 2.1f, progress))
            {
                Retract();
                return;
            }

            Vector3 grip = victim.transform.position + Vector3.up * Mathf.Lerp(1.10f, .32f, progress);
            tentacle.Reach(grip, Mathf.Lerp(1f, .3f, progress), 1f, Bend);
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
            nextDrainNoise = 0f;
            if (tentacle != null) tentacle.Reach(tentacle.transform.position, 0f, 0f, Bend);
        }

        private void Begin(Phase next)
        {
            phase = next;
            phaseStarted = Time.time;
        }

        private void Emit(SoundCue cue, float radius, float intensity) => EmitAt(drain.position, cue, radius, intensity);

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
