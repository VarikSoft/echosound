using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace EchoSound.Combat
{
    [DefaultExecutionOrder(-20)]
    [RequireComponent(typeof(StalkerController), typeof(MonsterStats), typeof(CharacterController))]
    public sealed class StalkerBody : MonoBehaviour
    {
        [SerializeField] private Animator skeleton;
        [SerializeField] private Transform head;
        [SerializeField] private Transform leftFoot, rightFoot;
        [SerializeField] private AnimationClip idle;
        [SerializeField] private AnimationClip walk;
        [SerializeField] private AnimationClip run;
        [SerializeField] private AnimationClip listen;
        [SerializeField] private AnimationClip strike;
        [SerializeField] private AnimationClip grabClaw;
        [SerializeField] private AnimationClip grabSlam;
        [SerializeField] private AnimationClip collapse;
        [SerializeField] private AnimationClip[] gaits;
        [SerializeField] private AnimationClip[] finishers;

        private const float WalkSpeed = 2f, RunSpeed = 4.8f;
        private StalkerController brain;
        private MonsterStats stats;
        private CharacterController controller;
        private PlayableGraph graph;
        private AnimationMixerPlayable locomotion, actions;
        private AnimationMixerPlayable gaitMixer, finisherMixer;
        private AnimationClipPlayable idlePose, walkPose, runPose, listenPose, strikePose, collapsePose;
        private AnimationClipPlayable clawPose, slamPose;
        private readonly AnimationClipPlayable[] gaitSlots = new AnimationClipPlayable[2];
        private AnimationClipPlayable[] finisherPoses;
        private int leadSlot, gaitIndex = -1, gaitSteps;
        private float gaitBlend, finishWeight, finishTime;
        private StalkerController.State gaitState;
        private CreatureFinisher finisher;
        private float speed, stride, listening, striking, grabbing, falling, collapseTime, grabTime;
        private float strikeTime, listenTime, carry;
        private Vector3 carryTarget;
        private bool slam;
        private Transform upperMouth, lowerMouth, throat;
        private StalkerSupport support;
        private float cycleDistance = 1.34f;

        public Vector3 MouthPosition => HasAnimatedMouth ? (upperMouth.position + lowerMouth.position) * .5f
            : head != null ? head.position + transform.forward * .14f
            : transform.position + Vector3.up * 1.58f + transform.forward * .45f;
        public bool HasAnimatedMouth => upperMouth != null && lowerMouth != null && throat != null;
        public Vector3 ThroatPosition => HasAnimatedMouth ? throat.position : MouthPosition;
        public bool HasGaitBank => gaits != null && gaits.Length == 50 && graph.IsValid();
        public Vector3 GrabPalmPosition => support != null && support.Ready ? support.PalmPosition : MouthPosition;

        private void Awake()
        {
            brain = GetComponent<StalkerController>();
            stats = GetComponent<MonsterStats>();
            controller = GetComponent<CharacterController>();
            if (skeleton != null) support = new StalkerSupport(transform, skeleton);
            if (head != null)
            {
                upperMouth = head.Find("MawUpper");
                lowerMouth = head.Find("Jaw/MawLower");
                throat = head.Find("MawThroat");
            }
        }

        private void OnEnable()
        {
            if (skeleton == null || idle == null || walk == null || run == null ||
                listen == null || strike == null || collapse == null)
                return;

            skeleton.applyRootMotion = false;
            graph = PlayableGraph.Create("Stalker animation");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            locomotion = AnimationMixerPlayable.Create(graph, 3);
            actions = AnimationMixerPlayable.Create(graph, 7);
            graph.Connect(locomotion, 0, actions, 0);
            idlePose = Connect(idle, locomotion, 0);
            if (HasGaitBank)
            {
                gaitMixer = AnimationMixerPlayable.Create(graph, 2);
                graph.Connect(gaitMixer, 0, locomotion, 1);
                gaitIndex = -1;
                ChooseGait();
                gaitBlend = 1f;
            }
            else walkPose = Connect(walk, locomotion, 1);
            runPose = Connect(run, locomotion, 2);
            listenPose = Connect(listen, actions, 1);
            strikePose = Connect(strike, actions, 2);
            collapsePose = Connect(collapse, actions, 3);
            clawPose = Connect(grabClaw != null ? grabClaw : strike, actions, 4);
            slamPose = Connect(grabSlam != null ? grabSlam : strike, actions, 5);
            finisherMixer = AnimationMixerPlayable.Create(graph, 3);
            graph.Connect(finisherMixer, 0, actions, 6);
            finisherPoses = new AnimationClipPlayable[3];
            for (int i = 0; i < finisherPoses.Length; i++)
                finisherPoses[i] = Connect(finishers != null && i < finishers.Length && finishers[i] != null
                    ? finishers[i] : strike, finisherMixer, i);
            AnimationPlayableOutput.Create(graph, "Stalker skeleton", skeleton).SetSourcePlayable(actions);
            graph.Play();
            Pose(0f);
        }

        private void OnDisable()
        {
            if (graph.IsValid()) graph.Destroy();
        }

        private void LateUpdate()
        {
            if (graph.IsValid()) Pose(Time.deltaTime);
        }

        private AnimationClipPlayable Connect(AnimationClip clip, AnimationMixerPlayable mixer, int index)
        {
            var input = AnimationClipPlayable.Create(graph, clip);
            input.SetApplyFootIK(false);
            graph.Connect(input, 0, mixer, index);
            return input;
        }

        private void Pose(float dt)
        {
            float velocity = brain.IsNetworkReplica ? brain.NetworkSpeed :
                Vector3.ProjectOnPlane(controller.velocity, Vector3.up).magnitude;
            speed = Mathf.Lerp(speed, velocity, 1f - Mathf.Exp(-dt * 10f));
            float moving = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.05f, 1.20f, speed));
            float sprint = Mathf.InverseLerp(WalkSpeed, RunSpeed, speed);

            if (HasGaitBank) PoseGaits(dt, moving);
            else PoseOriginalGait(dt, moving, sprint);
            idlePose.SetTime(Mathf.Repeat(Time.time, idle.length));

            // The controller can cancel a listen or a strike between frames. Keep the
            // outgoing sample under the incoming animation until its weight vanishes.
            if (brain.IsListening) listenTime = brain.ListeningProgress;
            if (brain.IsStriking) strikeTime = brain.AttackProgress;
            listening = Blend(listening, brain.IsListening, 9f, dt);
            striking = Blend(striking, brain.IsStriking, brain.IsStriking ? 12f : 8f, dt);
            grabbing = Blend(grabbing, brain.IsGrabbing || brain.IsFinishing, 9f, dt);
            if (brain.IsGrabbing)
            {
                grabTime = brain.GrabProgress;
                slam = brain.GrabStyle == CreatureGrabStyle.StalkerSlam;
                carryTarget = brain.CaptureHandTarget;
            }
            finishWeight = Blend(finishWeight, brain.IsFinishing, 10f, dt);
            if (brain.IsFinishing)
            {
                finishTime = brain.FinisherProgress;
                finisher = brain.Finisher;
            }
            falling = Mathf.MoveTowards(falling, stats.IsAlive ? 0f : 1f, dt * 11f);
            collapseTime = Mathf.Clamp(collapseTime + (stats.IsAlive ? -dt : dt), 0f, collapse.length);
            listenPose.SetTime(listenTime * listen.length);
            strikePose.SetTime(strikeTime * strike.length);
            collapsePose.SetTime(collapseTime);
            clawPose.SetTime(grabTime * clawPose.GetAnimationClip().length);
            slamPose.SetTime(grabTime * slamPose.GetAnimationClip().length);
            for (int i = 0; i < finisherPoses.Length; i++)
                finisherMixer.SetInputWeight(i, i == (int)finisher ? 1f : 0f);
            var finisherPose = finisherPoses[(int)finisher];
            finisherPose.SetTime(finishTime * finisherPose.GetAnimationClip().length);

            float alive = (1f - falling) * (1f - finishWeight);
            float active = alive * (1f - grabbing);
            actions.SetInputWeight(0, active * (1f - striking) * (1f - listening));
            actions.SetInputWeight(1, active * (1f - striking) * listening);
            actions.SetInputWeight(2, active * striking);
            actions.SetInputWeight(3, falling);
            actions.SetInputWeight(4, slam ? 0f : alive * grabbing);
            actions.SetInputWeight(5, slam ? alive * grabbing : 0f);
            actions.SetInputWeight(6, (1f - falling) * finishWeight);
            graph.Evaluate(0f);
            if (support != null && support.Ready)
            {
                float movingWeight = moving * active * (1f - striking) * (1f - listening);
                carry = Blend(carry, brain.IsGrabbing, brain.IsGrabbing ? 8f : 6f, dt);
                float handWeight = Mathf.SmoothStep(0f, 1f, carry) * (1f - falling);
                support.Pose(stride, movingWeight, speed, cycleDistance, handWeight,
                    carryTarget, slam, brain);
                support.Recoil(brain.RescueRecoil);
            }
        }

        private static float Blend(float value, bool active, float rate, float dt) =>
            Mathf.Lerp(value, active ? 1f : 0f, 1f - Mathf.Exp(-rate * dt));

        private void PoseOriginalGait(float dt, float moving, float sprint)
        {
            float strideLength = Mathf.Lerp(walk.length * WalkSpeed, run.length * RunSpeed, sprint);
            stride = Mathf.Repeat(stride + speed * dt / strideLength, 1f);
            walkPose.SetTime(stride * walk.length);
            runPose.SetTime(stride * run.length);
            locomotion.SetInputWeight(0, 1f - moving);
            locomotion.SetInputWeight(1, moving * (1f - sprint));
            locomotion.SetInputWeight(2, moving * sprint);
        }

        private void PoseGaits(float dt, float moving)
        {
            float nominal = gaitIndex < 20 ? WalkSpeed : gaitIndex < 35 ? 2.6f : RunSpeed;
            bool anchored = support != null && support.Ready;
            float distance = anchored
                ? Mathf.Lerp(1.13f, 1.73f, Mathf.InverseLerp(WalkSpeed, RunSpeed, speed))
                : gaits[gaitIndex].length * nominal;
            cycleDistance = distance;
            int planted = Mathf.FloorToInt(stride * 2f);
            stride = Mathf.Repeat(stride + speed * dt / Mathf.Max(.1f, distance), 1f);
            int nextPlant = Mathf.FloorToInt(stride * 2f);
            if (nextPlant != planted && moving > .45f)
            {
                Transform foot = nextPlant == 0 ? leftFoot : rightFoot;
                if (!anchored) brain.OnFootPlanted(foot != null ? foot.position : transform.position);
                if ((--gaitSteps <= 0 || gaitState != brain.CurrentState) && gaitBlend >= 1f) ChooseGait();
            }
            gaitBlend = Mathf.MoveTowards(gaitBlend, 1f, dt * 3.2f);
            for (int i = 0; i < gaitSlots.Length; i++)
            {
                if (gaitSlots[i].IsValid()) gaitSlots[i].SetTime(stride * gaitSlots[i].GetAnimationClip().length);
                float blend = Mathf.SmoothStep(0f, 1f, gaitBlend);
                gaitMixer.SetInputWeight(i, i == leadSlot ? blend : 1f - blend);
            }
            locomotion.SetInputWeight(0, 1f - moving);
            locomotion.SetInputWeight(1, moving);
            locomotion.SetInputWeight(2, 0f);
        }

        private void ChooseGait()
        {
            gaitState = brain.CurrentState;
            (int start, int end) = gaitState switch
            {
                StalkerController.State.Investigate or StalkerController.State.Search => (20, 35),
                StalkerController.State.Hunt => (35, 50),
                _ => (0, 20)
            };
            int next = Random.Range(start, end - (gaitIndex >= start && gaitIndex < end ? 1 : 0));
            if (gaitIndex >= start && gaitIndex < end && next >= gaitIndex) next++;
            leadSlot = 1 - leadSlot;
            if (gaitSlots[leadSlot].IsValid())
            {
                graph.Disconnect(gaitMixer, leadSlot);
                graph.DestroyPlayable(gaitSlots[leadSlot]);
            }
            gaitSlots[leadSlot] = Connect(gaits[next], gaitMixer, leadSlot);
            gaitIndex = next;
            gaitSteps = Random.Range(4, 8);
            gaitBlend = 0f;
        }
    }
}
