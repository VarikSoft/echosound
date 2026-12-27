using EchoSound.Combat;
using UnityEngine;
using Phase = EchoSound.Combat.MimicController.AttackPhase;

namespace EchoSound
{
    /// <summary>Drives the borrowed diver silhouette and the gel that breaks through it.</summary>
    [DefaultExecutionOrder(-10), ExecuteAlways, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [RequireComponent(typeof(MimicController), typeof(MonsterStats))]
    public sealed class MimicBody : MonoBehaviour
    {
        [SerializeField] private ExplorerAvatar disguisePrefab;
        private readonly Plane[] walls = new Plane[24];
        private MimicController brain;
        private MonsterStats stats;
        private MeshFilter filter;
        private MeshRenderer skin;
        private ExplorerAvatar disguise;
        private Transform imitated;
        private bool waved;
        private MimicGel gel;
        private float stride, gait, listen, dissolve, windup, attack, grip, recoil, reach, feed, hoist;
        private Vector3 flow, prey;
        public Vector3 Mouth => transform.TransformPoint(gel.Mouth);
        public Vector3 Throat => transform.TransformPoint(gel.ThroatCenter);

        private void OnEnable()
        {
            brain = GetComponent<MimicController>();
            stats = GetComponent<MonsterStats>();
            filter = GetComponent<MeshFilter>();
            skin = GetComponent<MeshRenderer>();
            if (Application.IsPlaying(gameObject)) skin.enabled = false;
            gel = new MimicGel();
            filter.sharedMesh = gel.Mesh;
            RenderPose(0f, 0);
        }

        private void OnDisable()
        {
            if (disguise) disguise.gameObject.SetActive(false);
            if (skin && Application.IsPlaying(gameObject)) skin.enabled = true;
            if (gel == null) return;
            if (filter != null && filter.sharedMesh == gel.Mesh) filter.sharedMesh = null;
            if (Application.isPlaying) Destroy(gel.Mesh);
            else DestroyImmediate(gel.Mesh);
            gel = null;
        }

        private void PoseDisguise()
        {
            // Only the standalone visual rig is borrowed. All physics, hearing
            // and sound sources still belong to the monster.
            if (brain.IsDisguised && disguisePrefab && brain.ImitatedPlayer)
            {
                if (!disguise || !disguise.gameObject.activeSelf)
                {
                    if (!disguise) disguise = Instantiate(disguisePrefab, transform, false);
                    disguise.transform.localScale = Vector3.one;
                    disguise.gameObject.SetActive(true);
                    waved = false;
                }
                if (imitated != brain.ImitatedPlayer)
                {
                    imitated = brain.ImitatedPlayer;
                    var diver = imitated.GetComponentInChildren<ExplorerAvatar>();
                    if (diver) disguise.CopyUniformFrom(diver);
                }
                if (brain.Withdrawing) waved = false;
                if (brain.IsCalling && !waved)
                {
                    disguise.Emotes.Play(ExplorerEmote.Wave);
                    waved = true;
                }
                skin.enabled = false;
                return;
            }

            skin.enabled = true;
            imitated = null;
            if (!disguise || !disguise.gameObject.activeSelf) return;
            if (brain.Phase != Phase.Reveal || brain.PoseProgress >= .83f)
            {
                disguise.gameObject.SetActive(false);
                return;
            }

            // The helmet snaps sideways first. Fold the chest over the rising
            // mouth and pull the remaining silhouette under the mantle.
            float t = brain.PoseProgress;
            float snap = Ease(.02f, .24f, t);
            float fold = Ease(.2f, .72f, t);
            disguise.head.localRotation *= Quaternion.Euler(-22f * snap, 0, 68f * snap);
            disguise.head.parent.localRotation *= Quaternion.Euler(64f * fold, -24f * fold, 0f);
            disguise.transform.localScale = Vector3.one * (1f - .94f * Ease(.31f, .83f, t));
        }

        private void LateUpdate()
        {
            if (!Application.IsPlaying(gameObject) || Time.deltaTime <= 0f) return;
            PoseDisguise();
            if (!skin.enabled) return;
            Vector3 local = transform.InverseTransformDirection(brain.CrawlVelocity);
            local.y = 0f;
            float dt = Time.deltaTime;
            float speed = Mathf.Min(6f, local.magnitude);
            stride += speed * 3.65f * dt;
            gait = Mathf.MoveTowards(gait, Mathf.Clamp01(speed / 1.65f), dt * 4f);
            flow = Vector3.Lerp(flow, local.normalized, 1f - Mathf.Exp(-dt * 7f));
            listen = Mathf.MoveTowards(listen, brain.IsWindingUp || brain.IsCalling ? 1f : 0f, dt * 3f);
            dissolve = Mathf.MoveTowards(dissolve, stats.IsAlive ? 0f : 1f, dt * 1.25f);
            Phase phase = brain.Phase;
            float progress = brain.PoseProgress;
            bool held = phase is Phase.Grip or Phase.Swallow;
            bool lunging = phase == Phase.Lunge;
            bool anchored = brain.SurfaceGrab && (phase == Phase.Windup || lunging || held);
            hoist = Follow(hoist, anchored ? 1f : 0f, anchored ? 9f : 6f, dt);
            windup = Follow(windup, phase == Phase.Windup ? Mathf.SmoothStep(0f, 1f, progress) : 0f, 11f, dt);
            attack = Follow(attack, lunging ? 1f : 0f, lunging ? 14f : 7f, dt);
            grip = Follow(grip, held ? 1f : 0f, held ? 8f : 6f, dt);
            recoil = Follow(recoil, phase == Phase.Recover ? 1f - progress : 0f, 9f, dt);
            // Grip often starts before the lunge is over. Keep tension in the same
            // four arms across the handoff, even on a short point-blank pounce.
            if (lunging || held)
            {
                Vector3 goal = transform.InverseTransformPoint(brain.StrikePoint);
                prey = reach < .01f ? goal : Vector3.Lerp(prey, goal, 1f - Mathf.Exp(-dt * 16f));
            }
            float extend = 1f;
            if (lunging && brain.Dropping) extend = Mathf.SmoothStep(0f, 1f, progress * 1.65f);
            if (lunging && anchored) extend = Ease(0f, .52f, progress);
            reach = Follow(reach, lunging || held ? extend : 0f, held || lunging ? 14f : brain.CrewRecoil ? 15f : 5f, dt);
            if (phase == Phase.Swallow) feed = progress;
            else if (phase != Phase.Recover) feed = 0f;
            gel.Morph(dt, phase == Phase.Reveal ? 1f : Mathf.Max(windup, reach));
            // The gel is only a visual: off screen, skip the wall queries and the mesh rebuild.
            // A strike or hold keeps it updating, because the diver reads Mouth and Throat.
            if (!skin.isVisible && !lunging && !held && phase != Phase.Windup) return;
            int contacts = brain.GetContactPlanes(walls, reach > .01f ? (anchored ? 6.6f : 3.6f) : 2.65f);
            RenderPose(Time.time, contacts);
        }

        private static float Follow(float current, float target, float rate, float dt) =>
            Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));

        private static float Ease(float a, float b, float t) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        private void RenderPose(float time, int contacts)
        {
            bool drop = brain.GripStyle == CreatureGrabStyle.MimicDrop;
            float struggle = brain.Phase == Phase.Grip ? brain.PoseProgress : 1f;
            float clamp = Mathf.Sin(struggle * Mathf.PI * (drop ? 6f : 4f));
            float bloom = Ease(.02f, .43f, feed) * (1f - Ease(.65f, .9f, feed)) * grip;
            float gulp = Ease(.52f, .86f, feed) * grip;
            float push = Mathf.Sin(stride) * gait;
            gel.Time = time;
            gel.Phase = stride;
            gel.Flow = flow * gait;
            Vector3 gaze = transform.InverseTransformDirection(brain.GazeTarget - brain.ListenerPosition).normalized;
            gel.Gaze = Vector3.Lerp(gel.Gaze, gaze, time == 0f ? 1f : 1f - Mathf.Exp(-Time.deltaTime * 6f));
            gel.Gravity = transform.InverseTransformDirection(Vector3.down);
            gel.Windup = windup;
            gel.Grab = grip;
            gel.Reach = reach;
            gel.Bloom = bloom;
            gel.Gulp = gulp;
            gel.Twist = (drop ? -1f : 1f) * bloom;
            gel.Hoist = hoist;
            gel.Prey = Vector3.ClampMagnitude(prey, brain.SurfaceGrab ? 6.2f : 2.4f);
            gel.Melt = dissolve;
            float gape = .11f + .065f * Mathf.Sin(time * 2.4f) + .35f * listen +
                .42f * windup + .74f * attack + grip * (.55f + .25f * clamp) - .18f * recoil;
            gel.Open = Mathf.Clamp01(gape + .53f * bloom - .8f * gulp);
            gel.Height = (.99f + .052f * Mathf.Sin(time * 2.2f) + .08f * push + .15f * listen
                - .25f * windup + .19f * attack + (.12f + .07f * clamp) * grip + .08f * recoil
                + (drop ? .04f : .22f) * bloom - .18f * gulp) * (1f - .92f * dissolve);
            gel.Spread = 1f - .07f * push + .15f * windup - .12f * attack + .29f * dissolve;
            gel.Lean = .065f * push - .14f * windup + .28f * attack + (.13f + .085f * clamp) * grip
                - .16f * recoil + .23f * bloom - .14f * gulp;
            if (brain.CrewRecoil)
            {
                float wrench = Mathf.Sin(Mathf.PI * brain.PoseProgress);
                gel.Spread += .38f * wrench;
                gel.Height -= .24f * wrench;
                gel.Twist += brain.StrikeSide * .78f * wrench;
                gel.Lean -= .31f * wrench;
            }
            if (brain.Phase == Phase.Reveal)
            {
                float t = brain.PoseProgress;
                float surge = Ease(.12f, .55f, t) * (1f - Ease(.62f, 1f, t));
                if (disguise && disguise.gameObject.activeSelf) gel.Height *= .09f + .91f * Ease(.1f, .49f, t);
                gel.Height += .56f * surge;
                gel.Open = Mathf.Lerp(gel.Open, 1f, surge);
                gel.Spread += .24f * surge;
                gel.Lean += .18f * surge;
            }
            gel.Update(walls, contacts);
        }
    }
}
