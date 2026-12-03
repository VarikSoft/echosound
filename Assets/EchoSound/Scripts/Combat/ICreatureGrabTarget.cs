using UnityEngine;

namespace EchoSound.Combat
{
    public interface ICreatureGrabTarget
    {
        bool TryGrab(MonoBehaviour owner, Vector3 launchVelocity, Vector3 lookAt, float roll);
        bool PullToward(MonoBehaviour owner, Vector3 destination, float speed, float deltaTime);
        void ReleaseGrab(MonoBehaviour owner);
    }
}
