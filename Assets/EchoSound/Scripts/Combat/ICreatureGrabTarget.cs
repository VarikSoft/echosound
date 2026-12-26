using UnityEngine;

namespace EchoSound.Combat
{
    public enum CreatureGrabStyle { Trap, StalkerClaw, StalkerSlam, MimicCoil, MimicDrop, MimicSuspended, Hoist, Snare, CrossPull }
    public enum CreatureFinisher { FaceBite, SideTear, GroundFeed, Engulf, Undertow }

    public interface ICreatureGrabTarget
    {
        void AlertToStrike(MonoBehaviour attacker);
        bool TryGrab(MonoBehaviour owner, Vector3 launchVelocity, Vector3 lookAt, float roll,
            CreatureGrabStyle style = CreatureGrabStyle.Trap, float duration = 0f);
        bool PullToward(MonoBehaviour owner, Vector3 destination, float speed, float deltaTime);
        void AimGrab(MonoBehaviour owner, Vector3 lookAt);
        bool PoseFinisher(MonoBehaviour owner, CreatureFinisher style, float progress, Vector3 mouth);
        void ReleaseGrab(MonoBehaviour owner);
    }
    public interface IRescuableGrabber
    {
        bool ReleaseForRescue(ICreatureGrabTarget victim);
    }
}
