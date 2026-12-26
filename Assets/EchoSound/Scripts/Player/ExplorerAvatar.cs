using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoSound
{
    /// <summary>One articulated diver for the owner, other cameras and transform-driven teammates.</summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class ExplorerAvatar : MonoBehaviour, IDiverEcho
    {
        public Animator animator;
        public SkinnedMeshRenderer suitRenderer;
        public Renderer headRenderer;
        public Transform head;
        public Camera ownerCamera;
        public Color crewColor = new(1, .56f, .11f);
        public bool driveFromPlayer = true;
        public ExplorerEmotes Emotes { get; } = new();
        public ExplorerCarry Carry { get; } = new();

        private CharacterController controller;
        private FirstPersonPlayer player;
        private PushToTalkVoice voice;
        private Transform[] bones;
        public Transform RightHand => (bones ??= suitRenderer.bones)[9];
        public Transform Chest => (bones ??= suitRenderer.bones)[2];
        private Vector3 previousPosition;
        private float airTime, legYaw, motion;
        private float footwork = 1;
        private bool backwards;
        private ShadowCastingMode headShadows, suitShadows;
        private bool hidden;
        private static readonly int Speed = Animator.StringToHash("Speed");
        private static readonly int Grounded = Animator.StringToHash("Grounded");
        private static readonly int Rising = Animator.StringToHash("Rising");
        private static readonly int Rate = Animator.StringToHash("Rate");
        private static readonly int CrewColor = Shader.PropertyToID("_CrewColor");
        private static readonly int FabricColor = Shader.PropertyToID("_FabricColor");
        private Color fabricColor;
        public Color UniformFabric => fabricColor.a > 0 ? fabricColor : crewColor;
        private float remotePitch;
        private bool remoteCrouched;
        private bool remoteControlled;
        private Vector3 crewGripFocus;
        private float crewGripProgress, crewGripWeight;
        private int crewGripRole;
        private bool crewGripLever;
        private bool teamLift;
        private float teamLiftWeight;
        private Vector3 teamContact, teamSide;
        public enum AidPose { None, Downed, Dragging, Reviving }
        private AidPose aidPose;
        private Vector3 aidContact, aidFacing;
        private float aidProgress, aidWeight;
        private bool aidActive;

        public void SetAidPose(AidPose pose, Vector3 contact, Vector3 facing, float progress)
        {
            aidActive = pose != AidPose.None;
            if (!aidActive) return;
            if (aidPose != pose && aidWeight <= .01f) aidWeight = 0;
            aidPose = pose;
            aidContact = contact;
            aidFacing = facing;
            aidProgress = progress;
        }

        public void SetTeamLift(bool active, Vector3 contact, Vector3 side)
        {
            teamLift = active;
            if (!active) return;
            teamContact = contact;
            teamSide = side;
        }

        public void SetCrewGripPose(int role, Vector3 focus, float progress, bool lever = false)
        {
            crewGripRole = role;
            if (role == 0) return;
            crewGripFocus = focus;
            crewGripProgress = progress;
            crewGripLever = lever;
        }

        public void SetRemotePose(float pitch, bool crouched)
        {
            remoteControlled = true;
            remotePitch = pitch;
            remoteCrouched = crouched;
        }

        public Color EchoColor
        {
            get
            {
                // Older standalone rigs only have a crew colour. Preserve hue and keep
                // the same peak response even for the darkest fabric in the locker.
                Color tint = fabricColor.a > 0 ? fabricColor : crewColor;
                float gain = .82f / Mathf.Max(.001f, tint.maxColorComponent);
                return new Color(tint.r * gain, tint.g * gain, tint.b * gain, 1f);
            }
        }

        private void Awake()
        {
            controller = GetComponentInParent<CharacterController>();
            player = GetComponentInParent<FirstPersonPlayer>();
            voice = GetComponentInParent<PushToTalkVoice>();
            if (ownerCamera == null && player != null) ownerCamera = player.view;
        }

        private void OnEnable()
        {
            ResetMotion();
            if (player && player.Health) player.Health.OnDamageTaken += Hit;
            SetCrewColor(crewColor);
            EcholocationEffect.RegisterCrew(suitRenderer, ownerCamera);
            EcholocationEffect.RegisterCrew(headRenderer, ownerCamera);
            Camera.onPreCull += BeforeCamera;
            Camera.onPostRender += AfterCamera;
        }

        private void OnDisable()
        {
            if (player && player.Health) player.Health.OnDamageTaken -= Hit;
            Emotes.Reset();
            EcholocationEffect.UnregisterCrew(suitRenderer);
            EcholocationEffect.UnregisterCrew(headRenderer);
            Camera.onPreCull -= BeforeCamera;
            Camera.onPostRender -= AfterCamera;
            Restore();
        }

        private void Hit(Combat.DamageInfo _) => Emotes.Reset();

        public void SetCrewColor(Color colour)
        {
            crewColor = colour;
            var block = new MaterialPropertyBlock();
            block.SetColor(CrewColor, colour);
            block.SetColor(FabricColor, fabricColor);
            suitRenderer.SetPropertyBlock(block);
            headRenderer.SetPropertyBlock(block);
        }

        public void SetUniform(Color fabric, Color tape)
        {
            fabricColor = fabric;
            SetCrewColor(tape);
        }

        internal void CopyUniformFrom(ExplorerAvatar diver) => SetUniform(diver.fabricColor, diver.crewColor);

        public void ResetMotion()
        {
            Emotes.Reset();
            previousPosition = transform.position;
            airTime = motion = legYaw = 0;
            footwork = 1;
            backwards = false;
            if (!driveFromPlayer || !animator || !animator.runtimeAnimatorController || !animator.isInitialized) return;
            animator.SetFloat(Speed, 0);
            animator.SetFloat(Rate, 1);
            animator.SetBool(Grounded, true);
            animator.SetBool(Rising, false);
            animator.Play("Locomotion", 0, 0);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            if (!driveFromPlayer) { Emotes.Tick(null, true); return; }
            Vector3 delta = transform.position - previousPosition;
            previousPosition = transform.position;
            if (delta.sqrMagnitude > 25) { ResetMotion(); return; }

            Vector3 local = transform.InverseTransformDirection(delta) / dt;
            float speed = new Vector2(local.x, local.z).magnitude;
            float angle = 0;
            if (speed > .2f)
            {
                angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                backwards = Mathf.Abs(angle) > (backwards ? 80 : 100);
                if (backwards) angle = Mathf.DeltaAngle(180, angle);
            }
            else backwards = false;
            float blend = 1 - Mathf.Exp(-dt * 12);
            legYaw = Mathf.Lerp(legYaw, Mathf.Clamp(angle, -65, 65), blend);
            float walk = player ? player.walkSpeed : 4.5f;
            float run = player ? player.runSpeed : 7.5f;
            motion = Mathf.Lerp(motion, Mathf.Clamp01(speed / Mathf.Max(.1f, run)), blend);
            bool onFloor = !controller || (controller.enabled && controller.isGrounded);
            Emotes.Tick(player, onFloor);
            // Keep the gesture's clock running while the movement clips take over the legs.
            if (!onFloor || (player ? player.IsCrouching : remoteCrouched)) footwork = 0;
            else if (speed > .18f) footwork = Mathf.MoveTowards(footwork, 0, dt * 10);
            else footwork = Mathf.MoveTowards(footwork, 1, dt * 5);

            // The Room Secrets player supplies its clips through CharacterAnimator's PlayableGraph.
            if (!animator.runtimeAnimatorController) return;
            float stride = speed <= walk ? speed / Mathf.Max(.1f, walk) * 4.5f :
                4.5f + 3 * Mathf.InverseLerp(walk, run, speed);
            // Before the first Move after a teleport the capsule has no contact flags yet.
            bool grounded = !controller || !controller.enabled || controller.isGrounded ||
                (airTime == 0 && Mathf.Abs(local.y) < .001f);
            airTime = grounded ? 0 : airTime + dt;
            bool rising = !grounded && local.y > .1f;
            animator.SetFloat(Speed, stride, .095f, dt);
            float rate = (player ? player.IsCrouching : remoteCrouched) && speed > .2f ? .5f : 1;
            animator.SetFloat(Rate, backwards ? -rate : rate);
            animator.SetBool(Grounded, airTime < .08f && !rising);
            animator.SetBool(Rising, rising);
        }

        private void LateUpdate()
        {
            if (!driveFromPlayer || Time.deltaTime <= 0 || !animator.isActiveAndEnabled) return;
            bool attached = ownerCamera && (!player || player.ViewAttached);
            float pitch = attached ? Mathf.DeltaAngle(0, ownerCamera.transform.localEulerAngles.x) : remotePitch;
            float drop = attached && player ? player.CameraDrop : (!player && remoteCrouched ? .55f : 0);
            PoseBody(pitch, drop, attached, footwork);
        }

        // All modifications follow animation evaluation. The camera and the collision capsule stay fixed.
        public void PoseBody(float pitch, float drop, bool firstPerson, float danceLegs = 1)
        {
            bones ??= suitRenderer.bones;
            float low = Mathf.Clamp01(drop / (player ? player.crouchCameraDrop : .55f));
            float down = Mathf.Clamp(pitch, 0, 85);
            float tuck = firstPerson ? Mathf.SmoothStep(0, 1, down / 85) : 0;
            var hips = bones[0];
            float lean = Mathf.DeltaAngle(0, bones[1].localEulerAngles.x);
            // Shift weight back over the heels and fold the knees, keeping the boots under the eye.
            float back = firstPerson ? .124f + .143f * tuck + Mathf.Max(0, lean) * .006f : 0;
            float squat = drop + .056f * tuck * (1 - low);
            hips.localPosition = new Vector3(0, hips.localPosition.y - squat, -back - .042f * low);
            bones[1].localRotation *= Quaternion.Euler(-12 * tuck, 0, 0);

            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                int leg = 10 + i * 3;
                if (squat > 0) BendLeg(leg, side, low, tuck, squat);
                bones[leg].localRotation = Quaternion.Euler(0, legYaw, 0) * bones[leg].localRotation;
                if (firstPerson) RaiseHand(4 + i * 3, side, down - (low * 24 + 7) * tuck, low * tuck);
            }

            if (voice == null && player != null) voice = player.GetComponent<PushToTalkVoice>();
            float speaking = voice ? voice.Level : 0;
            head.localRotation *= Quaternion.Euler(Mathf.Clamp(pitch * .45f, -25, 30)
                + Mathf.Sin(Time.time * 16) * speaking * 3, 0, 0);
            Emotes.Pose(transform, bones, firstPerson, tuck, danceLegs, pitch, drop);
            Carry.Pose(transform, bones, pitch, drop, motion, firstPerson || remoteControlled);
            PoseCrewGrip();
            PoseTeamLift();
            PoseAid();
        }

        private void PoseAid()
        {
            aidWeight = Mathf.MoveTowards(aidWeight, aidActive ? 1f : 0f, Time.deltaTime * (aidActive ? 3.8f : 2.45f));
            if (aidWeight <= 0f) return;
            float blend = Mathf.SmoothStep(0f, 1f, aidWeight);
            if (aidPose == AidPose.Downed)
            {
                Transform hips = bones[0];
                Vector3 forward = Vector3.ProjectOnPlane(aidFacing, Vector3.up).normalized;
                if (forward.sqrMagnitude < .01f) forward = transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, forward);
                float breath = .012f * Mathf.Sin(Time.time * 4.7f);
                hips.position = Vector3.Lerp(hips.position, transform.position + Vector3.up * (.25f + breath), blend);
                float yaw = Vector3.SignedAngle(transform.forward, forward, Vector3.up);
                hips.rotation = Quaternion.AngleAxis(88f * blend, right) *
                    Quaternion.AngleAxis(yaw * blend, Vector3.up) * hips.rotation;
                bones[2].localRotation *= Quaternion.Euler(9f * blend, 0, 7f * blend);
                bones[10].localRotation *= Quaternion.Euler(-14f * blend, -7f * blend, -5f * blend);
                bones[13].localRotation *= Quaternion.Euler(-21f * blend, 8f * blend, 7f * blend);
                bones[11].localRotation *= Quaternion.Euler(15f * blend, 0, 0);
                bones[14].localRotation *= Quaternion.Euler(25f * blend, 0, 0);
                bones[4].localRotation *= Quaternion.Euler(0, -16f * blend, -18f * blend);
                bones[7].localRotation *= Quaternion.Euler(6f * blend, 14f * blend, 22f * blend);
                return;
            }

            bool drag = aidPose == AidPose.Dragging;
            float rise = drag ? 0f : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.78f, 1f, aidProgress));
            float dip = (drag ? .28f : Mathf.Lerp(.49f, .20f, rise)) * blend;
            Vector3 local = transform.InverseTransformPoint(aidContact);
            float yawToPatient = Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(.07f, local.z)) * Mathf.Rad2Deg, -68, 68);
            bones[0].localPosition += Vector3.down * dip;
            bones[2].localRotation *= Quaternion.Euler((drag ? 23f : 42f - 18f * rise) * blend,
                yawToPatient * blend * .62f, (drag ? 8f : -9f) * blend);
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                BendLeg(10 + i * 3, side, drag ? .50f : .91f, 0, dip);
                Vector3 wrist = aidContact + transform.right * (.18f * side) +
                    Vector3.up * (drag ? 0 : .055f * Mathf.Sin(Time.time * 9f + side) + .28f * rise);
                PoseArmAt(4 + i * 3, side, wrist, transform.rotation * Quaternion.Euler(-45f, side * 16f, side * 21f), blend);
            }
        }

        private void PoseTeamLift()
        {
            teamLiftWeight = Mathf.MoveTowards(teamLiftWeight, teamLift ? 1f : 0f, Time.deltaTime * 6f);
            if (teamLiftWeight <= 0f || crewGripRole != 0) return;
            float dip = 1 - Mathf.InverseLerp(.37f, 1.05f, teamContact.y - transform.position.y);
            Vector3 local = transform.InverseTransformPoint(teamContact);
            float yaw = Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(.08f, local.z)) * Mathf.Rad2Deg, -45, 45);
            bones[0].localPosition += Vector3.down * (.32f * dip * teamLiftWeight);
            bones[2].localRotation *= Quaternion.Euler((12f + dip * 29f) * teamLiftWeight, yaw * .64f * teamLiftWeight, 0);
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                if (dip > .06f) BendLeg(10 + i * 3, side, dip, 0f, .32f * dip * teamLiftWeight);
                Vector3 target = teamContact + teamSide * (side * .19f);
                PoseArmAt(4 + i * 3, side, target, transform.rotation * Quaternion.Euler(-46f, side * 12f, side * 20f),
                    teamLiftWeight);
            }
        }

        private void PoseCrewGrip()
        {
            crewGripWeight = Mathf.MoveTowards(crewGripWeight, crewGripRole == 0 ? 0f : 1f, Time.deltaTime * 8f);
            if (crewGripWeight <= 0f) return;
            bool helping = crewGripRole == 1;
            bool release = crewGripRole == 3;
            float tension = helping ? Mathf.SmoothStep(0f, 1f, crewGripProgress) :
                .56f + .44f * Mathf.Sin(Time.time * 14f);
            Vector3 local = transform.InverseTransformPoint(crewGripFocus);
            float yaw = Mathf.Clamp(Mathf.Atan2(local.x, Mathf.Max(.06f, local.z)) * Mathf.Rad2Deg, -40, 40);
            bones[2].localRotation *= Quaternion.Euler((helping ? 24f - 19f * tension : -12f * tension) * crewGripWeight,
                yaw * .43f * crewGripWeight, (helping ? -5f : 11f * tension) * crewGripWeight);
            bones[0].localPosition += transform.InverseTransformDirection(Vector3.down) * (.075f * crewGripWeight);
            Vector3 center = release ? Chest.position + transform.forward * .35f - Vector3.up * .32f : crewGripFocus;
            float spread = helping && crewGripLever ? .105f : .23f + .1f * tension;
            if (helping && !crewGripLever) center -= transform.forward * (.16f * tension);
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                int arm = 4 + 3 * i;
                Vector3 target = center + transform.right * (side * spread) + Vector3.up * (helping ? 0 : .10f * side);
                PoseArmAt(arm, side, target, transform.rotation * Quaternion.Euler(-14f, side * 11f, side * 24f),
                    crewGripWeight);
            }
        }

        private void PoseArmAt(int arm, int side, Vector3 target, Quaternion glove, float weight)
        {
            Transform upper = bones[arm], elbow = bones[arm + 1], hand = bones[arm + 2];
            Vector3 delta = target - upper.position;
            float span = elbow.localPosition.magnitude + hand.localPosition.magnitude;
            target = upper.position + Vector3.ClampMagnitude(delta, span * .96f);
            Quaternion shoulderPose = upper.localRotation, elbowPose = elbow.localRotation, handPose = hand.localRotation;
            ExplorerCarry.PlaceArm(transform, bones, arm, side, target, glove);
            upper.localRotation = Quaternion.Slerp(shoulderPose, upper.localRotation, weight);
            elbow.localRotation = Quaternion.Slerp(elbowPose, elbow.localRotation, weight);
            hand.localRotation = Quaternion.Slerp(handPose, hand.localRotation, weight);
        }

        private void BendLeg(int leg, int side, float low, float tuck, float squat)
        {
            Transform thigh = bones[leg], shin = bones[leg+1], shoe = bones[leg+2];
            // Solve the bent knee from the two segment lengths and the animated ankle's stride.
            Vector3 ankle = transform.InverseTransformPoint(shoe.position);
            Vector3 hip = transform.InverseTransformPoint(thigh.position);
            float stride = (ankle.z - hip.z) * (1 - low * .55f);
            float reach = stride + Mathf.Lerp((.224f - .025f * side) * tuck, .126f + .04f * tuck, low);
            float lift = Mathf.Max(0, ankle.y + squat - .105f) * (1 - low * .5f);
            float height = Mathf.Max(.12f, hip.y - .105f - lift);
            float a = shin.localPosition.magnitude, b = shoe.localPosition.magnitude;
            float knee = Mathf.Acos(Mathf.Clamp((height*height + reach*reach - a*a - b*b) / (2*a*b), -1, 1));
            float bend = Mathf.Atan2(reach, height) + Mathf.Atan2(b*Mathf.Sin(knee), a+b*Mathf.Cos(knee));
            float thighAngle = -bend * Mathf.Rad2Deg;
            thigh.localRotation = Quaternion.Euler(thighAngle, side * 14 * low, side * 2);
            shin.localRotation = Quaternion.Euler(knee * Mathf.Rad2Deg, 0, 0);
            shoe.localRotation = Quaternion.Euler(-thighAngle - knee * Mathf.Rad2Deg, side * 6, -side * 2);
        }

        private void RaiseHand(int arm, int side, float down, float spread)
        {
            // Forearms are part of the same skeleton the other cameras see. Lower the hands
            // towards the thighs as the wearer checks their footing.
            float swing = Mathf.DeltaAngle(0, bones[arm].localEulerAngles.x);
            float breath = Mathf.Sin(Time.time * 2.1f + side * .32f);
            float lift = -42 + down * .49f + swing * .34f + breath + side * 2;
            float elbow = -126 + down * .87f + swing * .29f + motion * 6;
            float hand = -100 + down * .93f + swing * .31f + breath * 2;
            bones[arm].rotation = transform.rotation * Quaternion.Euler(lift, side * 6, side * (20 + 13 * spread));
            bones[arm+1].rotation = transform.rotation * Quaternion.Euler(elbow, -side * 10, -side * 6)
                * Quaternion.Euler(0, -side * 22, 0);
            bones[arm+2].rotation = transform.rotation * Quaternion.Euler(hand, -side * 19, -side * 10)
                * Quaternion.Euler(0, -side * 58, 0);
        }

        private void BeforeCamera(Camera camera)
        {
            if (camera != ownerCamera || hidden) return;
            headShadows = headRenderer.shadowCastingMode;
            suitShadows = suitRenderer.shadowCastingMode;
            headRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            // Cutaways, the lift ride and monster grabs move the camera through the rig.
            if (player && !player.ViewAttached) suitRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            hidden = true;
        }

        private void AfterCamera(Camera camera) { if (camera == ownerCamera) Restore(); }

        private void Restore()
        {
            if (!hidden) return;
            if (headRenderer) headRenderer.shadowCastingMode = headShadows;
            if (suitRenderer) suitRenderer.shadowCastingMode = suitShadows;
            hidden = false;
        }
    }
}
