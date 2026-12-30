using System;
using UnityEngine;
using EchoSound.Sound;
using EchoSound.VFX;
using EchoSound.Combat;

namespace EchoSound
{
    /// <summary>Player controls, sound emission, and camera echolocation integration.</summary>
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(PlayerSoundEmitter))]
    public sealed class FirstPersonPlayer : MonoBehaviour, ITrapTarget
    {
        [Header("Movement")]
        public float crouchSpeed = 1.6f;
        public float walkSpeed = 4.5f;
        public float runSpeed = 7.5f;
        public float jumpSpeed = 5f;

        [Header("Crouch / Silent Walk")]
        [Min(0.6f)] public float crouchHeight = 1.05f;
        [Min(0.1f)] public float crouchCameraDrop = 0.55f;
        [Min(1f)] public float crouchTransitionSpeed = 10f;

        [Header("Crawl (openings lower than a crouch)")]
        [Tooltip("Capsule height while crawling, for vents and other low openings.")]
        [Min(0.6f)] public float crawlHeight = .64f;
        [Tooltip("Eye height above the feet while crawling.")]
        [Min(0.2f)] public float crawlEyeHeight = .42f;
        public float crawlSpeed = 1.2f;

        [Header("Input Options")]
        [Tooltip("When enabled, uses WASD and Arrow keys exclusively, ignoring any connected CAD controllers (e.g. 3Dconnexion SpaceMouse) or virtual joysticks.")]
        public bool useKeyboardOnly = true;

        [Tooltip("Allow movement input from connected joysticks/gamepads if useKeyboardOnly is false.")]
        public bool enableGamepad = false;

        [Tooltip("Deadzone threshold for joystick axis input to prevent controller drift.")]
        [Range(0.05f, 0.5f)] public float joystickDeadzone = 0.35f;

        [Header("Camera")]
        public Camera view;
        public float sensitivity = 2f;

        [Header("Creature grabs")]
        [SerializeField] private KeyCode escapeGrabKey = KeyCode.Space;
        [SerializeField, Min(2)] private int escapeGrabPresses = 7;

        private CharacterController controller;
        private PlayerSoundEmitter soundEmitter;
        private StaminaComponent stamina;
        private HealthComponent health;
        private float cameraPitch;
        private float verticalSpeed;
        private bool hasPauseMenu;
        private float standingHeight;
        private float standingCenterY;
        private float standingCameraY;
        private MonoBehaviour grabber;
        private float grabStarted;
        private float grabRoll;
        private Vector3 grabVelocity;
        private Vector3 grabLookAt;
        private Vector3 grabViewPosition;
        private float grabNearClip;
        private readonly RaycastHit[] swallowHits = new RaycastHit[16];
        private Quaternion grabViewRotation;
        private bool insideDrain;
        private Vector3 safePullPosition;
        private float throatProgress;
        private bool captureCamera;
        private bool fallingFromGrip;
        private CreatureGrabStyle grabStyle;
        private float grabDuration, grabImmuneUntil, lastStruggle;
        private int strugglePresses;
        private bool finishing;
        private CreatureFinisher finisher;
        private float finisherProgress, finisherBlackout;
        private MimicBody slime;
        private Vector3 transitionEye, caughtAt;
        private Quaternion transitionRotation;
        private float transitionStarted, releaseStarted = float.NegativeInfinity;
        private static readonly int GripLight = Shader.PropertyToID("_EchoGrip");
        private Vector4 contactLight;

        public bool IsCrouching { get; private set; }
        /// <summary>Lower than a crouch: entered by crouching into an opening too low for it.</summary>
        public bool IsCrawling { get; private set; }
        public bool IsCaptured => grabber != null;
        public MonoBehaviour GrabOwner => grabber;
        public int GrabSerial { get; private set; }
        public bool IsInsideDrain => insideDrain;
        public Vector3 GrabFocus => grabLookAt;
        public Vector3 EyePosition => view.transform.position;
        public System.Action CrewStruggle { get; set; }
        public bool MapOpen { get; set; }
        public int CargoKg { get; set; }
        public bool CarryingPressureCase { get; set; }
        public bool CrewDowned { get; private set; }
        public bool CrewDragging { get; set; }
        public bool CrewReviving { get; set; }
        public bool CrewHelping => CrewDragging || CrewReviving;
        public float LoadSpeed => CrewDragging ? .51f : CrewReviving ? 0f :
            CarryingPressureCase ? .62f : Mathf.Max(.65f, 1f - CargoKg * .025f);
        private float woundedCamera, injuredYaw;
        internal bool ViewAttached => isActiveAndEnabled && !captureCamera && releaseStarted == float.NegativeInfinity;
        internal float CameraDrop => Mathf.Clamp(standingCameraY - view.transform.localPosition.y, 0, crouchCameraDrop);
        public float PlanarSpeed => Vector3.ProjectOnPlane(controller.velocity, Vector3.up).magnitude;
        public StaminaComponent Stamina => stamina != null ? stamina : (stamina = GetComponent<StaminaComponent>());
        public HealthComponent Health => health != null ? health : (health = GetComponent<HealthComponent>());

        public void SetSensitivity(float value)
        {
            sensitivity = Mathf.Clamp(value, 0.2f, 10f);
        }

        private void Awake()
        {
            if (TryGetComponent<PlayerDecoyThrower>(out var decoys))
                decoys.CanThrow = () => !CrewDowned && !CrewHelping;
            controller = GetComponent<CharacterController>();
            soundEmitter = GetComponent<PlayerSoundEmitter>();
            stamina = GetComponent<StaminaComponent>();
            health = GetComponent<HealthComponent>();
            hasPauseMenu = GetComponent("PauseMenuController") != null;
            sensitivity = PlayerPrefs.GetFloat("EchoSound_MouseSensitivity", sensitivity);
            standingHeight = controller.height;
            standingCenterY = controller.center.y;
            if (view != null) standingCameraY = view.transform.localPosition.y;

            if (view == null)
            {
                Debug.LogError("Assign a camera to the player prefab.", this);
                enabled = false;
                return;
            }

            // Auto-detect 3Dconnexion / virtual joystick emulators that pollute axis 0 & 1
            string[] joyNames = Input.GetJoystickNames();
            if (joyNames != null)
            {
                foreach (string joy in joyNames)
                {
                    if (string.IsNullOrEmpty(joy)) continue;
                    if (joy.IndexOf("SpaceMouse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        joy.IndexOf("3Dconnexion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        joy.IndexOf("3Dx", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        joy.IndexOf("vJoy", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        useKeyboardOnly = true;
                        enableGamepad = false;
                        Debug.Log($"[FirstPersonPlayer] Detected 3D device '{joy}'. Keyboard-only mode enforced to prevent drift.");
                        break;
                    }
                }
            }

            var voice = GetComponent<PushToTalkVoice>();
            if (voice == null) voice = gameObject.AddComponent<PushToTalkVoice>();
            if (voice.mouth == null) voice.mouth = view.transform;

            // Scene-local players as well as the shared prefab can give a nearby mimic a phrase.
            if (TryGetComponent(out PushToTalkVoice _) && !TryGetComponent(out MimicVoiceMemory _))
                gameObject.AddComponent<MimicVoiceMemory>();

            // Ensure Echolocation effect is active on the player's view camera
            if (view.GetComponent<EcholocationEffect>() == null)
            {
                view.gameObject.AddComponent<EcholocationEffect>();
            }

            // Ensure EcholocationManager is present in the scene
            if (EcholocationManager.Instance == null)
            {
                var mgrGo = new GameObject("EcholocationManager");
                mgrGo.AddComponent<EcholocationManager>();
            }

            SetCursorLocked(true);
        }

        private void Update()
        {
            if (Time.timeScale <= 0f) return;
            if (CrewDowned)
            {
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    injuredYaw = Mathf.Clamp(injuredYaw + Input.GetAxisRaw("Mouse X") * sensitivity, -95, 95);
                    cameraPitch = Mathf.Clamp(cameraPitch - Input.GetAxisRaw("Mouse Y") * sensitivity, -62, 70);
                }
                return;
            }
            if (health != null && !health.IsAlive) return;
            if (!hasPauseMenu && Input.GetKeyDown(KeyCode.Escape))
            {
                SetCursorLocked(Cursor.lockState != CursorLockMode.Locked);
            }
            if (captureCamera && grabber == null) ReleaseGrab(grabber);
            if (fallingFromGrip && controller.isGrounded) fallingFromGrip = false;
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                // Losing mouse focus during release must not leave the capsule suspended.
                if (fallingFromGrip && controller.enabled)
                {
                    verticalSpeed += Physics.gravity.y * Time.deltaTime;
                    controller.Move(Vector3.up * (verticalSpeed * Time.deltaTime));
                }
                return;
            }
            if (grabber != null)
            {
                if (CanStruggle && Input.GetKeyDown(escapeGrabKey)) Struggle();
                return;
            }

            if (HoldStill) return;
            UpdateCamera();
            UpdateMovement();
        }

        /// <summary>Set while the diver holds a hand-held screen: no looking or walking.</summary>
        public bool HoldStill { get; set; }

        private void UpdateCamera()
        {
            float horizontalLook = Input.GetAxisRaw("Mouse X") * sensitivity;
            float verticalLook = Input.GetAxisRaw("Mouse Y") * sensitivity;
            transform.Rotate(0, horizontalLook, 0);
            cameraPitch = Mathf.Clamp(cameraPitch - verticalLook, -85, 85);
            view.transform.localRotation = Quaternion.Euler(cameraPitch, 0, 0);
        }

        private void LateUpdate()
        {
            if (view == null) return;
            if (CrewDowned || woundedCamera > 0f)
            {
                woundedCamera = Mathf.MoveTowards(woundedCamera, CrewDowned ? 1f : 0f,
                    Time.deltaTime * (CrewDowned ? 3.2f : 1.65f));
                float down = Mathf.SmoothStep(0f, 1f, woundedCamera);
                view.transform.localPosition = new Vector3(.045f * down,
                    Mathf.Lerp(standingCameraY - (IsCrouching ? crouchCameraDrop : 0), .37f, down), -.13f * down);
                view.transform.localRotation = Quaternion.Euler(cameraPitch, injuredYaw * down, -16f * down);
                if (CrewDowned) return;
            }
            if (!captureCamera)
            {
                if (releaseStarted > float.NegativeInfinity) ReturnFromGrab();
                return;
            }
            float elapsed = Time.time - grabStarted;
            if (grabStyle != CreatureGrabStyle.Trap)
            {
                Quaternion last = view.transform.rotation;
                if (finishing)
                {
                    PoseFinisherCamera();
                    float blend = SmoothRange(0f, .22f, Time.time - transitionStarted);
                    view.transform.localPosition = Vector3.Lerp(transitionEye, view.transform.localPosition, blend);
                    view.transform.rotation = Quaternion.Slerp(transitionRotation, view.transform.rotation, blend);
                }
                else
                {
                    PoseCreatureGrab(elapsed);
                    Vector3 desired = Vector3.Lerp(caughtAt, view.transform.position, SmoothRange(0f, .29f, elapsed));
                    view.transform.position = ConstrainGrabCamera(grabber, transform.TransformPoint(grabViewPosition), desired);
                    // Track the jaw without inheriting every small oscillation of its rig.
                    view.transform.rotation = Quaternion.Slerp(last, view.transform.rotation, 1f - Mathf.Exp(-Time.deltaTime * 24f));
                }
            }
            else PoseTrapGrab(elapsed);

            Vector3 contact = slime != null && slime.isActiveAndEnabled ? slime.Mouth : grabLookAt;
            if (insideDrain) contact = view.transform.position + view.transform.forward * .4f;
            float pressure = SmoothRange(0f, .18f, elapsed) * (1f - finisherBlackout);
            if (grabStyle == CreatureGrabStyle.Trap) pressure *= .74f;
            contactLight = new Vector4(contact.x, contact.y, contact.z, pressure);
            Shader.SetGlobalVector(GripLight, contactLight);
        }

        private void PoseTrapGrab(float elapsed)
        {
            float impact = Mathf.Sin(elapsed * 20f) * Mathf.Clamp01(1f - elapsed / .67f);
            // Lower the player's view before it crosses the lip of the opening.
            float lower = Mathf.SmoothStep(0f, 1f, throatProgress / .36f);
            Vector3 eye = grabViewPosition;
            float squeeze = Mathf.Sin(throatProgress * Mathf.PI * 4f) * Mathf.Sin(throatProgress * Mathf.PI);
            eye.x += grabRoll * impact * .075f + squeeze * .07f;
            eye.y = Mathf.Lerp(eye.y - Mathf.Abs(impact) * .10f, .43f, lower);
            view.transform.localPosition = eye;

            Vector3 direction = grabLookAt - view.transform.position;
            if (direction.sqrMagnitude < .001f) return;
            Quaternion look = Quaternion.LookRotation(direction, Vector3.up);
            float turn = Mathf.SmoothStep(0f, 1f, elapsed / .29f);
            float roll = grabRoll * (impact * 18f + lower * 11f) + squeeze * 9f;
            view.transform.rotation = Quaternion.Slerp(grabViewRotation, look, turn) * Quaternion.Euler(0, 0, roll);
        }

        public bool CanStruggle => captureCamera && !finishing && IsHeldBy(grabber);
        public KeyCode EscapeGrabKey => escapeGrabKey;
        public float EscapeProgress => Mathf.Clamp01((float)strugglePresses / escapeGrabPresses);
        public int GrabEscapePresses => escapeGrabPresses;
        public void SetCrewEscapeProgress(int presses) => strugglePresses = presses;
        public float GripRemaining => Mathf.Clamp01(1f - (Time.time - grabStarted) / grabDuration);
        public float Blackout => finisherBlackout;

        private void PoseFinisherCamera()
        {
            float t = finisherProgress;
            if (slime != null && slime.isActiveAndEnabled)
            {
                PoseEngulfCamera(t, finisher == CreatureFinisher.Undertow);
                return;
            }
            float surge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.39f, .90f, t));
            Vector3 eye = grabViewPosition;
            float roll;
            switch (finisher)
            {
                case CreatureFinisher.SideTear:
                    float whip = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(.03f, .74f, t));
                    eye += new Vector3(.26f * grabRoll * whip, -.12f * whip, -.10f * whip);
                    roll = grabRoll * (25f * whip - 17f * surge);
                    break;
                case CreatureFinisher.GroundFeed:
                    float impact = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .38f, t));
                    eye.y = Mathf.Lerp(eye.y, .34f, impact);
                    eye.x += grabRoll * (.14f * impact + .06f * Mathf.Sin(t * 27f));
                    roll = grabRoll * (35f * impact + 5f * Mathf.Sin(t * 25f));
                    break;
                default:
                    eye.y -= .12f * Mathf.Sin(t * Mathf.PI);
                    eye.z -= .15f * Mathf.Sin(t * Mathf.PI);
                    roll = grabRoll * Mathf.Sin(t * 19f) * 5f;
                    break;
            }

            Vector3 origin = transform.TransformPoint(eye);
            if (grabber is StalkerController stalker && stalker.HasAnimatedMouth)
            {
                PoseSwallowCamera(stalker, origin, roll, t);
                return;
            }
            Vector3 toward = grabLookAt - origin;
            if (toward.sqrMagnitude < .001f) return;
            float advance = Mathf.Clamp(toward.magnitude - .24f, 0f, .78f) * surge;
            Vector3 direction = toward.normalized;
            if (Physics.Raycast(origin, direction, out RaycastHit obstruction, advance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
                advance = Mathf.Max(0f, obstruction.distance - .11f);
            view.transform.position = origin + direction * advance;
            Vector3 up = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > .96f ? transform.forward : Vector3.up;
            view.transform.rotation = Quaternion.LookRotation(direction, up) * Quaternion.Euler(0f, 0f, roll);
            finisherBlackout = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.76f, .96f, t));
        }

        private void PoseEngulfCamera(float t, bool drop)
        {
            Vector3 lip = slime.Mouth;
            Vector3 deep = slime.Throat;
            Vector3 axis = (deep - lip).normalized;
            Vector3 side = slime.transform.right;
            Vector3 eye = transform.TransformPoint(grabViewPosition);
            float resist = Mathf.Sin(Mathf.PI * SmoothRange(0f, .43f, t));
            float draw = SmoothRange(.13f, .56f, t);
            float gulp = SmoothRange(.48f, .82f, t);
            // The overhead attack pins the head low. The coil winds sideways,
            // briefly pulling back against the first contraction before it gives.
            Vector3 start = eye + side * (grabRoll * (drop ? -.10f : .26f) * resist)
                + Vector3.up * (drop ? -.51f * resist : .11f * resist) - axis * (.12f * resist);
            if (grabStyle == CreatureGrabStyle.MimicSuspended)
                start = lip - axis * (.84f + .13f * resist) + side * (.14f * grabRoll * resist);
            Vector3 outside = lip - axis * .47f + side * (.09f * grabRoll * resist);
            Vector3 inside = Vector3.Lerp(lip, deep, .54f);
            Vector3 desired = Vector3.Lerp(Vector3.Lerp(start, outside, draw), inside, gulp);
            view.nearClipPlane = Mathf.Min(.016f, grabNearClip);
            view.transform.position = ConstrainGrabCamera(slime, eye, desired);
            Vector3 look = Vector3.Lerp(lip, deep, .15f + .85f * draw) - view.transform.position;
            if (look.sqrMagnitude > .0001f)
            {
                float tilt = (drop ? -24f : 20f) * resist + (drop ? 13f : -17f) * Mathf.Sin(Mathf.PI * gulp);
                view.transform.rotation = SlimeLook(slime, look) * Quaternion.Euler(0, 0, tilt * grabRoll);
            }
            finisherBlackout = SmoothRange(.68f, .86f, t);
        }

        private void PoseSwallowCamera(StalkerController stalker, Vector3 origin, float roll, float progress)
        {
            Vector3 entrance = stalker.MouthPosition;
            Vector3 throat = stalker.ThroatPosition;
            Vector3 intoMouth = (throat - entrance).normalized;
            Vector3 approach = entrance - intoMouth * .34f;
            float lunge = SmoothRange(.23f, .58f, progress);
            float swallow = SmoothRange(.54f, .83f, progress);
            Vector3 desired = Vector3.Lerp(Vector3.Lerp(origin, approach, lunge),
                Vector3.Lerp(entrance, throat, .67f), swallow);
            desired = ConstrainGrabCamera(stalker, origin, desired);

            view.nearClipPlane = Mathf.Min(grabNearClip, .025f);
            view.transform.position = desired;
            Vector3 focus = Vector3.Lerp(entrance, throat, .20f + .80f * Mathf.Max(lunge, swallow));
            Vector3 look = (focus - desired).normalized;
            if (look.sqrMagnitude > .001f)
            {
                view.transform.rotation = FaceStalker(stalker, look)
                    * Quaternion.Euler(0f, 0f, roll * (1f - .75f * swallow));
            }
            finisherBlackout = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.70f, .88f, progress));
        }

        // The jaw sweeps through vertical. Transport the facing frame from the
        // stalker's chest instead of swapping the up vector at a pitch threshold.
        private static Quaternion FaceStalker(StalkerController stalker, Vector3 direction)
        {
            Vector3 forward = -stalker.transform.forward;
            return Quaternion.FromToRotation(forward, direction) * Quaternion.LookRotation(forward, Vector3.up);
        }

        private Vector3 ConstrainGrabCamera(Component creature, Vector3 origin, Vector3 desired)
        {
            Vector3 travel = desired - origin;
            float distance = travel.magnitude;
            if (distance <= .001f) return origin;
            Vector3 direction = travel / distance;
            int count = Physics.RaycastNonAlloc(origin, direction, swallowHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Transform hit = swallowHits[i].transform;
                if (hit.IsChildOf(creature.transform) || hit.IsChildOf(transform)) continue;
                distance = Mathf.Min(distance, Mathf.Max(0f, swallowHits[i].distance - .075f));
            }
            return origin + direction * distance;
        }

        private void PoseCreatureGrab(float elapsed)
        {
            if (grabber is StalkerController stalker && stalker.HasAnimatedMouth)
            {
                PoseStalkerGrab(stalker, elapsed);
                return;
            }
            if (slime != null && slime.isActiveAndEnabled)
            {
                PoseSlimeGrab(slime, elapsed);
                return;
            }
            float opening = 1f - Mathf.SmoothStep(0f, 1f, elapsed / .58f);
            float hit = Mathf.Sin(elapsed * 15f) * opening;
            float pulse = Mathf.Sin(elapsed * 7f);
            float strain = Mathf.Exp(-Mathf.Max(0f, Time.time - lastStruggle) * 13f);
            Vector3 eye = grabViewPosition;
            float tilt;
            switch (grabStyle)
            {
                case CreatureGrabStyle.Hoist:
                    eye.y -= .09f * pulse;
                    tilt = grabRoll * (11f * pulse + 8f * hit);
                    break;
                case CreatureGrabStyle.Snare:
                    eye.y -= .24f * (1f - opening);
                    tilt = grabRoll * (14f * opening + 4f * pulse);
                    break;
                case CreatureGrabStyle.CrossPull:
                    eye.x += grabRoll * (.14f * hit + .05f * pulse);
                    tilt = grabRoll * (21f * opening + 9f * pulse);
                    break;
                case CreatureGrabStyle.StalkerClaw:
                    eye += new Vector3(.13f * grabRoll * opening, .10f * hit, -.10f * opening);
                    tilt = grabRoll * (13f * opening + 5f * pulse);
                    break;
                case CreatureGrabStyle.StalkerSlam:
                    float shove = Mathf.Sin(Mathf.PI * Mathf.Clamp01(elapsed / .46f));
                    eye += new Vector3(-.12f * grabRoll * shove, -.34f * shove - .08f, -.07f * shove);
                    tilt = grabRoll * (24f * shove + 5f * pulse);
                    break;
                case CreatureGrabStyle.MimicDrop:
                    eye += new Vector3(.12f * grabRoll * hit, -.22f * opening, -.16f * opening);
                    tilt = grabRoll * (25f * opening + 7f * pulse);
                    break;
                default:
                    eye += new Vector3(.084f * grabRoll * pulse, -.14f + .06f * hit, -.12f * opening);
                    tilt = grabRoll * (13f + pulse * 8f) * Mathf.SmoothStep(0f, 1f, elapsed / .25f);
                    break;
            }
            eye.x += grabRoll * strain * .048f;
            view.transform.localPosition = eye;
            Vector3 direction = grabLookAt - view.transform.position;
            if (direction.sqrMagnitude < .001f) return;
            Vector3 up = Mathf.Abs(Vector3.Dot(direction.normalized, Vector3.up)) > .96f ? transform.forward : Vector3.up;
            if (grabStyle is CreatureGrabStyle.Snare or CreatureGrabStyle.Hoist)
                up = direction.y > 0 ? -transform.forward : transform.forward;
            Quaternion look = Quaternion.LookRotation(direction, up);
            float turn = Mathf.SmoothStep(0f, 1f, elapsed / .22f);
            view.transform.rotation = Quaternion.Slerp(grabViewRotation, look, turn)
                * Quaternion.Euler(0f, 0f, tilt - grabRoll * strain * 9f);
        }

        private Quaternion SlimeLook(MimicBody body, Vector3 direction)
        {
            // At the zenith, world up is parallel to the sight line. Use the
            // ceiling tangent as the top of the frame throughout the hoist.
            Vector3 up = grabStyle == CreatureGrabStyle.MimicSuspended && body.transform.up.y < -.5f
                ? body.transform.forward : Vector3.up;
            return Quaternion.LookRotation(direction, up);
        }

        private void PoseSlimeGrab(MimicBody body, float elapsed)
        {
            bool drop = grabStyle == CreatureGrabStyle.MimicDrop;
            float t = Mathf.Clamp01(elapsed / grabDuration);
            float catchWeight = SmoothRange(0f, .42f, elapsed);
            float impact = Mathf.Sin(Mathf.PI * SmoothRange(0f, .63f, elapsed));
            float pull = Mathf.Sin(t * Mathf.PI * (drop ? 6f : 4f));
            float resist = Mathf.Exp(-Mathf.Max(0f, Time.time - lastStruggle) * 11f);
            Vector3 origin = transform.TransformPoint(grabViewPosition);
            Vector3 side = body.transform.right * grabRoll;
            float height = drop ? -.24f - .25f * impact : -.15f + .105f * pull;
            Vector3 pose = origin + Vector3.up * height + side * (.12f * pull + .10f * resist);
            pose = Vector3.MoveTowards(pose, body.Mouth, .15f + .105f * pull - .09f * resist);
            if (grabStyle == CreatureGrabStyle.MimicSuspended)
            {
                Vector3 outward = (body.Mouth - body.Throat).normalized;
                Vector3 hanging = body.Mouth + outward * (.84f + .095f * pull + .12f * resist);
                pose = Vector3.Lerp(origin, hanging, SmoothRange(.14f, .8f, t))
                    + side * (.095f * pull + .08f * resist);
            }
            Vector3 desired = Vector3.Lerp(origin, pose, catchWeight);
            view.transform.position = ConstrainGrabCamera(body, origin, desired);
            Vector3 toward = body.Mouth - view.transform.position;
            if (toward.sqrMagnitude < .001f) return;
            float tilt = grabRoll * ((drop ? -26f : 14f) * impact + 9f * pull - 8f * resist);
            Quaternion look = SlimeLook(body, toward) * Quaternion.Euler(0f, 0f, tilt);
            view.transform.rotation = Quaternion.Slerp(grabViewRotation, look, catchWeight);
        }

        private void PoseStalkerGrab(StalkerController stalker, float elapsed)
        {
            float t = stalker.GrabProgress;
            bool slam = grabStyle == CreatureGrabStyle.StalkerSlam;
            float caught = SmoothRange(.02f, .14f, t);
            float haul = SmoothRange(.12f, .34f, t);
            float recovery = SmoothRange(.77f, 1f, t);
            float struggle = Mathf.Exp(-Mathf.Max(0f, Time.time - lastStruggle) * 11f);
            float pull = Mathf.Max(SnapPull(t, stalker.FirstSnapTime), SnapPull(t, stalker.SecondSnapTime));
            Vector3 side = stalker.transform.right;
            Vector3 eye = transform.TransformPoint(grabViewPosition);
            Vector3 jaw = stalker.MouthPosition;
            Vector3 outside = Vector3.Slerp(stalker.transform.forward,
                (jaw - stalker.ThroatPosition).normalized, slam ? .83f : .63f);
            float range = .65f - .23f * pull + .10f * struggle;
            Vector3 framed = jaw + outside * range + side * ((slam ? -.13f : .035f) * (1f - recovery) - .065f * struggle);
            float heave = Mathf.Sin(haul * Mathf.PI);
            framed.y += (slam ? -.26f : .13f) * heave;
            Vector3 pose = Vector3.Lerp(eye, framed, caught);
            view.transform.position = ConstrainGrabCamera(stalker, eye, pose);

            float glimpse = caught * (1f - haul) * .58f;
            Vector3 focus = Vector3.Lerp(stalker.MouthPosition, stalker.GrabPalmPosition, glimpse);
            Vector3 direction = focus - view.transform.position;
            if (direction.sqrMagnitude < .001f) return;
            float roll = (slam ? -25f : 17f) * caught * (1f - .72f * recovery) - 12f * struggle + 7f * pull;
            Quaternion look = FaceStalker(stalker, direction) * Quaternion.Euler(0f, 0f, roll);
            view.transform.rotation = Quaternion.Slerp(grabViewRotation, look, SmoothRange(0f, .33f, elapsed));
        }

        private static float SmoothRange(float from, float to, float t) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

        private static float SnapPull(float progress, float snap)
        {
            float approach = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(snap - .13f, snap - .018f, progress));
            float recoil = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(snap - .018f, snap + .048f, progress));
            return approach * (1f - recoil);
        }

        private void Struggle()
        {
            lastStruggle = Time.time;
            if (CrewStruggle != null)
            {
                CrewStruggle();
                return;
            }
            if (++strugglePresses < escapeGrabPresses) return;
            grabImmuneUntil = Time.time + 1.4f;
            MonoBehaviour owner = grabber;
            // Release restores the last collision-checked position if we're already inside the drain.
            ReleaseGrab(owner);
            Vector3 away = Vector3.ProjectOnPlane(transform.position - owner.transform.position, Vector3.up).normalized;
            Vector3 position = view.transform.position;
            GetComponentInChildren<ExplorerAvatar>()?.Emotes.Escaped();
            controller.Move(away * .22f);
            transitionEye = transform.InverseTransformPoint(position);
        }

        private void UpdateMovement()
        {
            UpdateCrouch();

            Vector2 input = GetMovementInput();
            bool wantsToRun = !CrewHelping && !CarryingPressureCase && !IsCrouching && Input.GetKey(KeyCode.LeftShift);
            bool isMoving = input.sqrMagnitude > 0.01f;

            bool isRunning = wantsToRun && isMoving && (stamina == null || stamina.CanSprint);
            soundEmitter.IsRunning = isRunning;
            float speed = (IsCrawling ? crawlSpeed : IsCrouching ? crouchSpeed : (isRunning ? runSpeed : walkSpeed)) * LoadSpeed;

            if (isRunning && stamina != null)
            {
                stamina.ConsumeSprint(Time.deltaTime * (1f + CargoKg * .04f));
            }

            Vector3 velocity = (transform.right * input.x + transform.forward * input.y) * speed;

            // A small downward velocity keeps the CharacterController grounded.
            if (controller.isGrounded && verticalSpeed < 0) verticalSpeed = -2;
            if (controller.isGrounded && !CrewHelping && !CarryingPressureCase && !IsCrouching && Input.GetKeyDown(KeyCode.Space))
            {
                if (stamina == null || stamina.TryConsumeJump())
                {
                    verticalSpeed = jumpSpeed;
                }
            }
            verticalSpeed += Physics.gravity.y * Time.deltaTime;
            velocity.y = verticalSpeed;
            controller.Move(velocity * Time.deltaTime);
        }

        private void UpdateCrouch()
        {
            bool wantsToCrouch = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            // Crouching into an opening too low for a crouch drops to a crawl; it lasts while
            // there is no room to crouch overhead, or the way ahead is still that low.
            if (wantsToCrouch || IsCrawling)
                IsCrawling = IsCrawling ? !Fits(crouchHeight) || LowAhead() : LowAhead();
            if (IsCrawling) wantsToCrouch = true;
            if (!wantsToCrouch && IsCrouching && !HasHeadroomToStand())
            {
                wantsToCrouch = true;
            }

            IsCrouching = wantsToCrouch;
            if (soundEmitter != null)
            {
                soundEmitter.IsCrouching = IsCrouching;
            }

            float targetHeight = IsCrawling ? Mathf.Max(crawlHeight, controller.radius * 2 + .02f)
                : IsCrouching ? Mathf.Min(crouchHeight, standingHeight) : standingHeight;
            controller.height = Mathf.Lerp(controller.height, targetHeight, crouchTransitionSpeed * Time.deltaTime);
            float heightDelta = standingHeight - controller.height;
            controller.center = new Vector3(controller.center.x, standingCenterY - heightDelta * 0.5f, controller.center.z);

            if (view != null)
            {
                float targetCamY = IsCrawling ? Mathf.Min(crawlEyeHeight, standingCameraY - crouchCameraDrop)
                    : IsCrouching ? standingCameraY - crouchCameraDrop : standingCameraY;
                Vector3 camPos = view.transform.localPosition;
                camPos.y = Mathf.Lerp(camPos.y, targetCamY, crouchTransitionSpeed * Time.deltaTime);
                view.transform.localPosition = camPos;
            }
        }

        private static readonly Collider[] overlaps = new Collider[16];

        // Whether a capsule of this height, standing where we are, touches nothing but ourselves.
        private bool Fits(float height)
        {
            float r = controller.radius * .95f;
            Vector3 bottom = transform.position + Vector3.up * (r + .04f);
            Vector3 top = transform.position + Vector3.up * Mathf.Max(r + .05f, height - r);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, r, overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!overlaps[i].transform.IsChildOf(transform) && !Physics.GetIgnoreCollision(controller, overlaps[i])) return false;
            return true;
        }

        // Moving into something a crouch cannot pass under but a crawl can.
        private bool LowAhead()
        {
            Vector2 input = GetMovementInput();
            if (input.sqrMagnitude < .01f) return false;
            Vector3 direction = (transform.right * input.x + transform.forward * input.y).normalized;
            float r = controller.radius * .9f;
            // Just clear of the floor, so a kerb ahead does not count as a low ceiling.
            Vector3 bottom = transform.position + Vector3.up * (r + .08f);
            bool Blocked(float height) => Physics.CapsuleCast(bottom, transform.position + Vector3.up * Mathf.Max(r + .09f, height - r),
                r, direction, out var hit, .45f, ~0, QueryTriggerInteraction.Ignore) && !Physics.GetIgnoreCollision(controller, hit.collider);
            return Blocked(Mathf.Min(crouchHeight, standingHeight)) && !Blocked(crawlHeight);
        }

        private bool HasHeadroomToStand()
        {
            float extraHeight = standingHeight - controller.height;
            if (extraHeight <= 0.05f) return true;
            Vector3 top = transform.position + Vector3.up * (controller.height - controller.radius);
            return !Physics.SphereCast(top, controller.radius * 0.9f, Vector3.up, out _, extraHeight, ~0, QueryTriggerInteraction.Ignore);
        }

        private Vector2 GetMovementInput()
        {
            float h = 0f;
            float v = 0f;

            // Direct keyboard keys
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) h += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) h -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) v += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) v -= 1f;

            // Only query joystick axes if keyboard is not active AND keyboard-only is false AND gamepad is enabled
            if (!useKeyboardOnly && enableGamepad && Mathf.Approximately(h, 0f) && Mathf.Approximately(v, 0f))
            {
                float rawH = Input.GetAxisRaw("Horizontal");
                float rawV = Input.GetAxisRaw("Vertical");

                if (Mathf.Abs(rawH) > joystickDeadzone)
                {
                    h = Mathf.Sign(rawH) * Mathf.InverseLerp(joystickDeadzone, 1f, Mathf.Abs(rawH));
                }

                if (Mathf.Abs(rawV) > joystickDeadzone)
                {
                    v = Mathf.Sign(rawV) * Mathf.InverseLerp(joystickDeadzone, 1f, Mathf.Abs(rawV));
                }
            }

            Vector2 result = new Vector2(h, v);
            return Vector2.ClampMagnitude(result, 1f);
        }

        public void Teleport(Vector3 position)
        {
            CancelReturn();
            grabber = null;
            grabImmuneUntil = 0f;
            fallingFromGrip = false;
            insideDrain = false;
            finisherBlackout = 0f;
            RestorePlayerView();
            // Disable the controller while teleporting so collision resolution does not resist the move.
            if (controller == null) controller = GetComponent<CharacterController>();
            controller.enabled = false;
            transform.position = position;
            controller.enabled = true;
            verticalSpeed = 0;

            if (soundEmitter == null) soundEmitter = GetComponent<PlayerSoundEmitter>();
            if (soundEmitter != null) soundEmitter.ResetTracking();
            var avatar = GetComponentInChildren<ExplorerAvatar>();
            if (avatar != null) avatar.ResetMotion();
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            Teleport(position);
            transform.rotation = rotation;
            cameraPitch = 0f;
            if (view != null) view.transform.localRotation = Quaternion.identity;
        }

        public void AlertToStrike(MonoBehaviour attacker)
        {
            if (attacker && ViewAttached && Health && Health.IsAlive)
                GetComponentInChildren<ExplorerAvatar>()?.Emotes.Incoming(attacker.transform, transform.position);
        }

        public bool TryGrab(MonoBehaviour owner, Vector3 launchVelocity, Vector3 lookAt, float roll,
            CreatureGrabStyle style = CreatureGrabStyle.Trap, float duration = 0f)
        {
            if (owner == null || grabber != null || !isActiveAndEnabled || !controller.enabled || !Health || !Health.IsAlive ||
                Time.time < grabImmuneUntil) return false;
            grabber = owner;
            GrabSerial++;
            GetComponentInChildren<ExplorerAvatar>()?.Emotes.Reset();
            fallingFromGrip = false;
            CancelReturn();
            slime = owner.GetComponent<MimicBody>();
            grabStyle = style;
            finishing = false;
            finisherBlackout = 0f;
            grabDuration = Mathf.Max(.1f, duration);
            strugglePresses = 0;
            lastStruggle = float.NegativeInfinity;
            grabStarted = Time.time;
            grabVelocity = Vector3.ClampMagnitude(controller.velocity * .35f, 2.4f) + launchVelocity;
            grabLookAt = lookAt;
            grabRoll = roll;
            grabViewPosition = view.transform.localPosition;
            caughtAt = view.transform.position;
            grabNearClip = view.nearClipPlane;
            grabViewRotation = view.transform.rotation;
            captureCamera = true;
            verticalSpeed = 0;
            return true;
        }

        public void AimGrab(MonoBehaviour owner, Vector3 lookAt)
        {
            if (IsHeldBy(owner)) grabLookAt = lookAt;
        }

        public bool PoseFinisher(MonoBehaviour owner, CreatureFinisher style, float progress, Vector3 mouth)
        {
            if (!IsHeldBy(owner)) return false;
            if (!finishing)
            {
                transitionEye = view.transform.localPosition;
                transitionRotation = view.transform.rotation;
                transitionStarted = Time.time;
            }
            finishing = true;
            finisher = style;
            finisherProgress = progress;
            grabLookAt = mouth;
            if (progress >= 1f) finisherBlackout = 1f;
            return true;
        }

        public bool PullToward(MonoBehaviour owner, Vector3 destination, float speed, float dt)
        {
            if (!IsHeldBy(owner) || !controller.enabled) return false;
            if (grabStyle is CreatureGrabStyle.MimicSuspended or CreatureGrabStyle.Hoist)
            {
                Vector3 pull = Vector3.ClampMagnitude((destination - transform.position) * 9f, speed);
                grabVelocity = Vector3.MoveTowards(grabVelocity, pull, 22f * dt);
                controller.Move(grabVelocity * dt);
                return true;
            }
            Vector3 planar = Vector3.ProjectOnPlane(grabVelocity, Vector3.up);
            Vector3 wanted = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(destination - transform.position, Vector3.up) * 7f, speed);
            planar = Vector3.MoveTowards(planar, wanted, 19f * dt);
            grabVelocity = planar + Vector3.up * (grabVelocity.y + Physics.gravity.y * dt);
            CollisionFlags hit = controller.Move(grabVelocity * dt);
            if ((hit & CollisionFlags.Above) != 0 && grabVelocity.y > 0) grabVelocity.y = 0;
            if ((hit & CollisionFlags.Below) != 0 && grabVelocity.y < 0) grabVelocity.y = -1f;
            return true;
        }

        public bool StartSwallow(TentacleTrap trap)
        {
            if (!IsHeldBy(trap)) return false;
            // After alignment at the mouth, the victim moves through the opening behind the solid room wall.
            safePullPosition = transform.position;
            insideDrain = true;
            view.nearClipPlane = Mathf.Min(grabNearClip, .016f);
            controller.enabled = false;
            return true;
        }

        public bool PushIntoDrain(TentacleTrap trap, Vector3 position, Vector3 lookAt, float progress)
        {
            if (!IsHeldBy(trap) || !insideDrain) return false;
            transform.position = position;
            grabLookAt = lookAt;
            throatProgress = progress;
            return true;
        }

        private bool IsHeldBy(MonoBehaviour owner) => owner != null && grabber == owner &&
            isActiveAndEnabled && Health != null && Health.IsAlive;

        public void ProtectAfterRescue() => grabImmuneUntil = Time.time + 1.4f;

        public void SetCrewDowned(bool down)
        {
            if (CrewDowned == down) return;
            CrewDowned = down;
            if (down)
            {
                if (grabber) ReleaseGrab(grabber);
                CancelReturn();
                finisherBlackout = 0;
                injuredYaw = 0;
                CrewDragging = CrewReviving = false;
                verticalSpeed = 0;
                controller.height = Mathf.Max(.65f, controller.radius * 2f);
                controller.center = Vector3.up * (controller.height * .5f);
                GetComponentInChildren<ExplorerAvatar>()?.Emotes.Reset();
            }
            else
            {
                controller.height = Mathf.Min(crouchHeight, standingHeight);
                controller.center = Vector3.up * (standingCenterY - (standingHeight - controller.height) * .5f);
                IsCrouching = true;
                ProtectAfterRescue();
            }
            soundEmitter.ResetTracking();
        }

        public void MoveDownedDiver(Vector3 motion)
        {
            if (CrewDowned && controller.enabled) controller.Move(motion);
        }

        public void PlaceDuringCrewGrab(Vector3 position)
        {
            bool enabledBefore = controller.enabled;
            controller.enabled = false;
            transform.position = position;
            controller.enabled = enabledBefore;
            soundEmitter.ResetTracking();
        }

        public void ReleaseGrab(MonoBehaviour owner)
        {
            if (grabber != owner) return;
            grabber = null;
            fallingFromGrip = grabStyle is CreatureGrabStyle.MimicSuspended or CreatureGrabStyle.Hoist or CreatureGrabStyle.Trap;
            if (insideDrain)
            {
                transform.position = safePullPosition;
                controller.enabled = true;
                soundEmitter.ResetTracking();
                insideDrain = false;
            }
            if (captureCamera && isActiveAndEnabled &&
                view != null && Health != null && Health.IsAlive)
            {
                transitionEye = view.transform.localPosition;
                transitionRotation = view.transform.localRotation;
                releaseStarted = Time.time;
            }
            RestorePlayerView();
            if (releaseStarted > float.NegativeInfinity) ReturnFromGrab();
        }

        private void ReturnFromGrab()
        {
            float t = SmoothRange(0f, .38f, Time.time - releaseStarted);
            view.transform.localPosition = Vector3.Lerp(transitionEye, grabViewPosition, t);
            view.transform.localRotation = Quaternion.Slerp(transitionRotation, Quaternion.Euler(cameraPitch, 0, 0), t);
            Vector4 fading = contactLight;
            fading.w *= 1f - t;
            Shader.SetGlobalVector(GripLight, fading);
            if (t >= 1f) CancelReturn();
        }

        private void CancelReturn()
        {
            if (releaseStarted > float.NegativeInfinity && view != null)
            {
                view.transform.localPosition = grabViewPosition;
                view.transform.localRotation = Quaternion.Euler(cameraPitch, 0, 0);
            }
            releaseStarted = float.NegativeInfinity;
            Shader.SetGlobalVector(GripLight, Vector4.zero);
        }

        private void RestorePlayerView()
        {
            throatProgress = 0f;
            finishing = false;
            slime = null;
            Shader.SetGlobalVector(GripLight, Vector4.zero);
            if (Health == null || Health.IsAlive) finisherBlackout = 0f;
            if (!captureCamera) return;
            captureCamera = false;
            if (view != null)
            {
                view.transform.localPosition = grabViewPosition;
                view.nearClipPlane = grabNearClip;
                view.transform.localRotation = Quaternion.Euler(cameraPitch, 0, 0);
            }
        }

        private static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void OnDisable()
        {
            GetComponentInChildren<ExplorerAvatar>()?.Emotes.Reset();
            if (captureCamera) ReleaseGrab(grabber);
            CancelReturn();
            SetCursorLocked(false);
        }
    }
}
