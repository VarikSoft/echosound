using EchoSound.Combat;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Poses the gel mantle and coordinates the crawling and feeding tentacles.</summary>
    [DefaultExecutionOrder(-1)]
    [RequireComponent(typeof(CharacterController), typeof(MimicController), typeof(MonsterStats))]
    public sealed class MimicBody : MonoBehaviour
    {
        [SerializeField] private Transform mantle;
        [SerializeField] private TentacleVisual[] limbs;
        [SerializeField] private AudioSource mouth;
        [SerializeField] private Transform jaw;
        [SerializeField] private Mesh toothMesh;
        [SerializeField] private Material toothMaterial;

        private MimicController brain;
        private MonsterStats stats;
        private Vector3 restPosition, restScale;
        private float stride, gait, listen, dissolve;

        private void Awake()
        {
            brain = GetComponent<MimicController>();
            stats = GetComponent<MonsterStats>();
            restPosition = mantle.localPosition;
            restScale = mantle.localScale;
            if (toothMesh != null && toothMaterial != null && jaw != null) AddTeeth();
        }

        private void AddTeeth()
        {
            for (int i = 0; i < 10; i++)
            {
                float angle = (i + .5f) * Mathf.PI / 10f;
                float x = Mathf.Cos(angle) * .35f;
                float bulge = Mathf.Sin(angle);
                float length = .10f + .035f * Mathf.Cos(i * 3f) + .038f * bulge;
                Tooth(mantle, new Vector3(x, .41f + .25f * bulge, .72f - .11f * Mathf.Abs(x)), length, -x * 85f);
                Tooth(jaw, new Vector3(x, -.065f - .075f * bulge, .26f - .09f * Mathf.Abs(x)), length * .82f, x * 85f);
            }
        }

        private void Tooth(Transform parent, Vector3 position, float length, float tilt)
        {
            var tooth = new GameObject("Mouth tooth");
            tooth.transform.SetParent(parent, false);
            tooth.transform.localPosition = position;
            tooth.transform.localScale = new Vector3(.076f, length, .071f);
            tooth.transform.localRotation = Quaternion.Euler(12f, 0f, tilt);
            tooth.AddComponent<MeshFilter>().sharedMesh = toothMesh;
            tooth.AddComponent<MeshRenderer>().sharedMaterial = toothMaterial;
        }

        private void LateUpdate()
        {
            Vector3 velocity = transform.InverseTransformDirection(Vector3.ProjectOnPlane(brain.CrawlVelocity, transform.up));
            float speed = velocity.magnitude;
            gait = Mathf.MoveTowards(gait, Mathf.Clamp01(speed / 1.65f), Time.deltaTime * 5f);
            stride += speed * 5.3f * Time.deltaTime;
            listen = Mathf.MoveTowards(listen, brain.IsListening ? 1f : 0f, Time.deltaTime * 4f);
            dissolve = Mathf.MoveTowards(dissolve, stats.IsAlive ? 0f : 1f, Time.deltaTime * 1.5f);
            float breath = Mathf.Sin(Time.time * 2.4f) * (1f - dissolve);
            float surge = Mathf.Sin(stride * 2f) * gait;
            float speaking = mouth.isPlaying ? .5f + .5f * Mathf.Sin(Time.time * 17f) : 0f;
            var phase = brain.Phase;
            float progress = brain.PoseProgress;
            float windup = phase == MimicController.AttackPhase.Windup ? Mathf.SmoothStep(0f, 1f, progress) : 0f;
            float thrust = phase == MimicController.AttackPhase.Lunge ? Mathf.SmoothStep(0f, 1f, progress * 2.8f) : 0f;
            float grip = phase == MimicController.AttackPhase.Grip ? 1f : 0f;
            bool drop = brain.GripStyle == CreatureGrabStyle.MimicDrop;
            float squeeze = grip * Mathf.Sin(progress * Mathf.PI * (drop ? 6f : 4f));
            float recoil = phase == MimicController.AttackPhase.Recover ? 1f - Mathf.SmoothStep(0f, 1f, progress) : 0f;
            float roll = Mathf.Sin(stride) * gait * 9f + brain.StrikeSide * (14f * windup - 9f * thrust + squeeze * 11f);
            float rise = .038f * breath + .08f * surge - .18f * windup + .22f * thrust - .48f * dissolve;
            mantle.localPosition = restPosition + new Vector3(.074f * Mathf.Sin(stride) * gait, rise,
                .11f * surge + .30f * thrust + .10f * grip + .13f * squeeze - .24f * recoil);
            mantle.localRotation = Quaternion.Euler(8f * gait + 25f * thrust + 17f * grip - 16f * windup - 8f * listen,
                Mathf.Sin(Time.time * 3f) * (9f * listen + 3f * speaking), roll);
            mantle.localScale = Vector3.Scale(restScale, new Vector3(1f + .08f * breath + .20f * windup + .27f * dissolve,
                1f - .055f * breath + .12f * surge + .22f * listen - .66f * dissolve,
                1f - .17f * surge + .16f * speaking + .36f * thrust));

            for (int index = 0; index < limbs.Length; index++)
            {
                TentacleVisual limb = limbs[index];
                float step = stride + Mathf.PI * (index * .72f);
                bool feeder = index < 2;
                bool grabs = index < 4;
                Vector3 outward = limb.transform.localPosition;
                outward.y = 0f;
                outward.Normalize();
                float idleRipple = Mathf.Sin(Time.time * 3.2f + index * 1.72f);
                float lift = Mathf.Max(0f, Mathf.Sin(step)) * gait;
                Vector3 target = limb.transform.localPosition + outward * (feeder ? .34f + .19f * speaking : .71f);
                target += velocity.normalized * (Mathf.Cos(step) * gait * .66f);
                target.z += feeder ? .70f : 0f;
                target.y = feeder ? .44f + .15f * idleRipple + .36f * speaking : .08f + lift * .62f;
                float curl = feeder ? .50f + .27f * speaking + .17f * listen : .18f + lift * .36f;
                float side = index % 2 == 0 ? 1f : -1f;
                if (grabs)
                {
                    target += outward * (.63f * windup + .19f * recoil);
                    target.y += (.27f + .24f * Mathf.Abs(idleRipple)) * listen + .3f * windup;
                    Vector3 victim = transform.InverseTransformPoint(brain.StrikePoint);
                    victim.x -= (feeder ? .22f : .33f) * side;
                    victim.y += feeder ? .20f + (drop ? .23f * grip : 0f) : -.22f;
                    victim.x += grip * squeeze * side * .15f;
                    float reach = Mathf.Max(grip, thrust * (feeder ? 1f : .84f));
                    target = Vector3.Lerp(target, victim, reach);
                    curl = Mathf.Lerp(curl, .09f, thrust * (1f - grip));
                    curl = Mathf.Lerp(curl, .98f, grip);
                }
                else target += outward * (.23f * windup + .37f * grip);
                target.y = Mathf.Lerp(target.y, .05f, dissolve);
                target.z -= .26f * recoil;
                limb.Reach(transform.TransformPoint(target), Mathf.Lerp(feeder ? .96f : .73f, .29f, dissolve), curl, side);
            }
        }
    }
}
