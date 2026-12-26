using System;
using EchoSound.Combat;
using UnityEngine;

namespace EchoSound.Testing
{
    [Serializable]
    internal sealed class CrewGrip
    {
        public int owner, serial, style, presses, finisher;
        public float duration, roll, progress;
        public bool held, swallowed, finishing;
        public Vector3 position, look;
    }

    /// <summary>The host's collision-checked body for a remote diver during a grab.</summary>
    internal sealed class CrewGrabTarget : MonoBehaviour, ITrapTarget
    {
        private readonly CrewGrip grip = new();
        private CharacterController capsule;
        private MonoBehaviour owner;
        private Vector3 velocity, safePosition;
        private float immuneUntil, releasedUntil, lastPress;
        private int requiredPresses;
        private bool injured;
        private float standingHeight;
        private Vector3 standingCenter;

        public HealthComponent Health { get; private set; }
        public bool IsCaptured => owner;
        public bool IsCrouching { get; private set; }
        public float PlanarSpeed { get; private set; }
        public Vector3 EyePosition => transform.position + Vector3.up * (IsCrouching ? 1.17f : 1.62f);
        internal Vector3? LockedPosition => injured || IsCaptured || Time.time < releasedUntil ? transform.position : null;
        internal void ProtectAfterRescue() => immuneUntil = Time.time + 1.4f;

        internal void Initialize(HealthComponent health, FirstPersonPlayer player)
        {
            Health = health;
            requiredPresses = player.GrabEscapePresses;
            var original = player.GetComponent<CharacterController>();
            capsule = gameObject.AddComponent<CharacterController>();
            capsule.enabled = false;
            capsule.radius = original.radius;
            capsule.height = original.height;
            capsule.center = original.center;
            capsule.skinWidth = original.skinWidth;
            standingHeight = capsule.height;
            standingCenter = capsule.center;
        }

        internal void SetDowned(bool down)
        {
            if (injured == down) return;
            if (down && owner) ReleaseGrab(owner);
            injured = down;
            capsule.height = down ? Mathf.Max(.65f, capsule.radius * 2f) : standingHeight;
            capsule.center = down ? Vector3.up * (capsule.height * .5f) : standingCenter;
            capsule.enabled = down;
            if (!down) releasedUntil = Time.time + .32f;
        }

        internal void MoveDowned(Vector3 motion)
        {
            if (injured && capsule.enabled) capsule.Move(motion);
        }

        internal void ObservePose(Vector3 position, bool crouched, float deltaTime)
        {
            IsCrouching = crouched;
            if (LockedPosition.HasValue) return;
            PlanarSpeed = Vector3.ProjectOnPlane(position - transform.position, Vector3.up).magnitude /
                Mathf.Max(.075f, deltaTime);
            transform.position = position;
        }

        internal CrewGrip Capture(MonoBehaviour[] sources)
        {
            grip.owner = owner ? Array.IndexOf(sources, owner) : -1;
            grip.position = transform.position;
            return grip;
        }

        internal void Struggle(int serial)
        {
            if (!IsCaptured || grip.serial != serial || grip.finishing || Time.time - lastPress < .055f) return;
            lastPress = Time.time;
            if (++grip.presses >= requiredPresses)
            {
                immuneUntil = Time.time + 1.4f;
                ReleaseGrab(owner);
            }
        }

        public void AlertToStrike(MonoBehaviour attacker) { }

        public bool TryGrab(MonoBehaviour attacker, Vector3 launchVelocity, Vector3 lookAt, float roll,
            CreatureGrabStyle style = CreatureGrabStyle.Trap, float duration = 0f)
        {
            if (!attacker || IsCaptured || !isActiveAndEnabled || !Health.IsAlive || Time.time < immuneUntil) return false;
            owner = attacker;
            grip.serial++;
            grip.held = true;
            grip.swallowed = grip.finishing = false;
            grip.presses = 0;
            grip.progress = 0;
            grip.style = (int)style;
            grip.duration = duration;
            grip.roll = roll;
            grip.look = lookAt;
            lastPress = float.NegativeInfinity;
            velocity = launchVelocity;
            capsule.enabled = true;
            return true;
        }

        private bool HeldBy(MonoBehaviour attacker) => attacker && owner == attacker && isActiveAndEnabled && Health.IsAlive;

        public bool PullToward(MonoBehaviour attacker, Vector3 destination, float speed, float dt)
        {
            if (!HeldBy(attacker) || !capsule.enabled) return false;
            Vector3 offset = destination - transform.position;
            if ((CreatureGrabStyle)grip.style is CreatureGrabStyle.MimicSuspended or CreatureGrabStyle.Hoist)
                velocity = Vector3.MoveTowards(velocity, Vector3.ClampMagnitude(offset * 9f, speed), dt * 22f);
            else
            {
                Vector3 planar = Vector3.ProjectOnPlane(velocity, Vector3.up);
                Vector3 wanted = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(offset, Vector3.up) * 7f, speed);
                velocity = Vector3.MoveTowards(planar, wanted, dt * 19f) + Vector3.up * (velocity.y + Physics.gravity.y * dt);
            }
            CollisionFlags hit = capsule.Move(velocity * dt);
            if ((hit & CollisionFlags.Above) != 0 && velocity.y > 0) velocity.y = 0;
            if ((hit & CollisionFlags.Below) != 0 && velocity.y < 0) velocity.y = -1f;
            return true;
        }

        public void AimGrab(MonoBehaviour attacker, Vector3 lookAt)
        {
            if (HeldBy(attacker)) grip.look = lookAt;
        }

        public bool PoseFinisher(MonoBehaviour attacker, CreatureFinisher style, float progress, Vector3 mouth)
        {
            if (!HeldBy(attacker)) return false;
            grip.finishing = true;
            grip.finisher = (int)style;
            grip.progress = progress;
            grip.look = mouth;
            return true;
        }

        public bool StartSwallow(TentacleTrap trap)
        {
            if (!HeldBy(trap)) return false;
            safePosition = transform.position;
            grip.swallowed = true;
            capsule.enabled = false;
            return true;
        }

        public bool PushIntoDrain(TentacleTrap trap, Vector3 position, Vector3 lookAt, float progress)
        {
            if (!HeldBy(trap) || !grip.swallowed) return false;
            transform.position = position;
            grip.look = lookAt;
            grip.progress = progress;
            return true;
        }

        public void ReleaseGrab(MonoBehaviour attacker)
        {
            if (owner != attacker || !grip.held) return;
            capsule.enabled = false;
            if (grip.swallowed) transform.position = safePosition;
            owner = null;
            releasedUntil = Time.time + .3f;
            grip.held = grip.swallowed = grip.finishing = false;
        }

        private void OnDisable() => ReleaseGrab(owner);
    }
}
