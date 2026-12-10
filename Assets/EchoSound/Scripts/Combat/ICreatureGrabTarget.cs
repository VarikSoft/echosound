using UnityEngine;

namespace EchoSound.Combat
{
    public enum CreatureGrabStyle { Trap, StalkerClaw, StalkerSlam, MimicCoil, MimicDrop }
    public enum CreatureFinisher { FaceBite, SideTear, GroundFeed }

    public interface ICreatureGrabTarget
    {
        bool TryGrab(MonoBehaviour owner, Vector3 launchVelocity, Vector3 lookAt, float roll,
            CreatureGrabStyle style = CreatureGrabStyle.Trap, float duration = 0f);
        bool PullToward(MonoBehaviour owner, Vector3 destination, float speed, float deltaTime);
        void AimGrab(MonoBehaviour owner, Vector3 lookAt);
        bool PoseFinisher(MonoBehaviour owner, CreatureFinisher style, float progress, Vector3 mouth);
        void ReleaseGrab(MonoBehaviour owner);
    }
}
