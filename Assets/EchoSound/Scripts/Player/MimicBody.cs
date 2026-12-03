using EchoSound.Combat;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Animates the mimic's mantle, feeding limbs and fins around its voice source.</summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class MimicBody : MonoBehaviour
    {
        [SerializeField] private Transform mantle;
        [SerializeField] private TentacleVisual[] limbs;
        [SerializeField] private AudioSource mouth;

        private CharacterController controller;
        private MimicController brain;
        private Vector3 restPosition, restScale;
        private float stride, gait;

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            brain = GetComponent<MimicController>();
            restPosition = mantle.localPosition;
            restScale = mantle.localScale;
        }

        private void LateUpdate()
        {
            float speed = Vector3.ProjectOnPlane(controller.velocity, Vector3.up).magnitude;
            gait = Mathf.MoveTowards(gait, Mathf.Clamp01(speed / 2f), Time.deltaTime * 4f);
            stride += Time.deltaTime * Mathf.Lerp(1.7f, 9.5f, gait);
            float breath = Mathf.Sin(Time.time * 2.4f);
            float speaking = mouth.isPlaying ? .5f + .5f * Mathf.Sin(Time.time * 17f) : 0f;
            var phase = brain.Phase;
            float progress = brain.PoseProgress;
            float windup = phase == MimicController.AttackPhase.Windup ? Mathf.SmoothStep(0f, 1f, progress) : 0f;
            float thrust = phase == MimicController.AttackPhase.Lunge ? Mathf.Sin(progress * Mathf.PI * .83f) : 0f;
            float grip = phase == MimicController.AttackPhase.Grip ? 1f : 0f;
            float recoil = phase == MimicController.AttackPhase.Recover ? Mathf.Sin(progress * Mathf.PI) : 0f;
            float roll = Mathf.Sin(stride) * gait * 6f + brain.StrikeSide * (18f * windup - 12f * thrust);
            float rise = .033f * breath + .07f * gait * Mathf.Abs(Mathf.Sin(stride)) - .27f * windup + .12f * thrust;
            mantle.localPosition = restPosition + Vector3.up * rise + Vector3.forward * (.31f * thrust + .15f * grip - .16f * recoil);
            mantle.localRotation = Quaternion.Euler(9f * gait + 28f * thrust + 15f * grip - 17f * windup, 0f, roll);
            mantle.localScale = Vector3.Scale(restScale, new Vector3(1f + .05f * breath + .15f * windup,
                1f - .04f * breath - .12f * windup, 1f + .09f * speaking + .15f * thrust));

            for (int index = 0; index < limbs.Length; index++)
            {
                TentacleVisual limb = limbs[index];
                float step = stride + Mathf.PI * index * .72f;
                bool feeder = index < 2;
                Vector3 outward = limb.transform.localPosition;
                outward.y = 0f;
                outward.Normalize();
                float lift = Mathf.Max(0f, Mathf.Sin(step));
                Vector3 target = limb.transform.localPosition + outward * (feeder ? .42f + .21f * speaking : .46f);
                target.z += feeder ? .57f + gait * .26f : Mathf.Cos(step) * gait * .53f;
                target.y = feeder ? .82f + .16f * Mathf.Sin(step) + .28f * speaking : .15f + lift * (.07f + gait * .42f);
                float curl = feeder ? .58f + .36f * speaking : .28f + lift * .39f;
                float side = index % 2 == 0 ? 1f : -1f;
                if (feeder)
                {
                    target += outward * (.85f * windup + .22f * recoil);
                    target.y += windup * (side == brain.StrikeSide ? .65f : .32f);
                    Vector3 victim = transform.InverseTransformPoint(brain.StrikePoint);
                    victim.x -= .20f * side;
                    victim.y += .14f * side;
                    float reach = Mathf.Max(grip, Mathf.SmoothStep(0f, 1f, thrust));
                    target = Vector3.Lerp(target, victim, reach);
                    curl = Mathf.Lerp(curl, .09f, thrust * (1f - grip));
                    curl = Mathf.Lerp(curl, .98f, grip);
                }
                else target += outward * (.28f * windup + .44f * grip);
                limb.Reach(transform.TransformPoint(target), .92f, curl, side);
            }
        }
    }
}
