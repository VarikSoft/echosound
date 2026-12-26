using EchoSound.Combat;
using UnityEngine;

namespace EchoSound
{
    public interface ITrapTarget : ICreatureGrabTarget
    {
        Transform transform { get; }
        bool isActiveAndEnabled { get; }
        HealthComponent Health { get; }
        bool IsCaptured { get; }
        bool IsCrouching { get; }
        float PlanarSpeed { get; }
        Vector3 EyePosition { get; }
        bool StartSwallow(TentacleTrap trap);
        bool PushIntoDrain(TentacleTrap trap, Vector3 position, Vector3 lookAt, float progress);
    }
}
