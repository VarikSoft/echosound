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
    public sealed class FirstPersonPlayer : MonoBehaviour, ICreatureGrabTarget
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
        private Quaternion grabViewRotation;
        private bool insideDrain;
        private Vector3 safePullPosition;
        private float throatProgress;
        private bool captureCamera;
        private CreatureGrabStyle grabStyle;
        private float grabDuration, grabImmuneUntil, lastStruggle;
        private int strugglePresses;
        private GUIStyle grabPrompt;
        private bool finishing;
        private CreatureFinisher finisher;
        private float finisherProgress, finisherBlackout;

        public bool IsCrouching { get; private set; }
        public float PlanarSpeed => Vector3.ProjectOnPlane(controller.velocity, Vector3.up).magnitude;
        public StaminaComponent Stamina => stamina != null ? stamina : (stamina = GetComponent<StaminaComponent>());
        public HealthComponent Health => health != null ? health : (health = GetComponent<HealthComponent>());

        public void SetSensitivity(float value)
        {
            sensitivity = Mathf.Clamp(value, 0.2f, 10f);
        }

        private void Awake()
        {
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
            if (Time.timeScale <= 0f || health != null && !health.IsAlive) return;
            if (!hasPauseMenu && Input.GetKeyDown(KeyCode.Escape))
            {
                SetCursorLocked(Cursor.lockState != CursorLockMode.Locked);
            }
            if (captureCamera && grabber == null) ReleaseGrab(grabber);
            if (Cursor.lockState != CursorLockMode.Locked) return;
            if (grabber != null)
            {
                if (!finishing && grabStyle != CreatureGrabStyle.Trap && Input.GetKeyDown(escapeGrabKey))
                    Struggle();
                return;
            }

            UpdateCamera();
            UpdateMovement();
        }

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
            if (!captureCamera || view == null) return;
            float elapsed = Time.time - grabStarted;
            if (grabStyle != CreatureGrabStyle.Trap)
            {
                if (finishing) PoseFinisherCamera();
                else PoseCreatureGrab(elapsed);
                return;
            }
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

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (captureCamera && !finishing && grabStyle != CreatureGrabStyle.Trap && grabber != null &&
                Health != null && Health.IsAlive && Time.timeScale > 0f)
                DrawStruggle();
            float blackout = Mathf.Max(finisherBlackout, Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(.84f, 1f, throatProgress)));
            if (blackout <= 0f) return;
            Color previous = GUI.color;
            int depth = GUI.depth;
            GUI.depth = 100;
            GUI.color = new Color(0, 0, 0, blackout);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.depth = depth;
        }

        private void PoseFinisherCamera()
        {
            float t = finisherProgress;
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

        private void PoseCreatureGrab(float elapsed)
        {
            float opening = 1f - Mathf.SmoothStep(0f, 1f, elapsed / .58f);
            float hit = Mathf.Sin(elapsed * 15f) * opening;
            float pulse = Mathf.Sin(elapsed * 7f);
            float strain = Mathf.Exp(-Mathf.Max(0f, Time.time - lastStruggle) * 13f);
            Vector3 eye = grabViewPosition;
            float tilt;
            switch (grabStyle)
            {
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
            Quaternion look = Quaternion.LookRotation(direction, up);
            float turn = Mathf.SmoothStep(0f, 1f, elapsed / .22f);
            view.transform.rotation = Quaternion.Slerp(grabViewRotation, look, turn)
                * Quaternion.Euler(0f, 0f, tilt - grabRoll * strain * 9f);
        }

        private void DrawStruggle()
        {
            if (grabPrompt == null)
                grabPrompt = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            Color previous = GUI.color;
            int depth = GUI.depth;
            GUI.depth = -20;
            float width = Mathf.Min(Screen.width * .76f, 320f);
            float left = (Screen.width - width) * .5f;
            float top = Screen.height * .76f;
            grabPrompt.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height * .026f), 13, 23);
            grabPrompt.normal.textColor = Color.white;
            GUI.color = new Color(.035f, .030f, .035f, .95f);
            GUI.DrawTexture(new Rect(left, top, width, 54f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(left, top, width, 37f), $"TAP {escapeGrabKey.ToString().ToUpperInvariant()} TO BREAK FREE", grabPrompt);
            GUI.color = new Color(.32f, .11f, .13f);
            GUI.DrawTexture(new Rect(left + 8f, top + 39f, (width - 16f) *
                Mathf.Clamp01(1f - (Time.time - grabStarted) / grabDuration), 2f), Texture2D.whiteTexture);
            GUI.color = new Color(.82f, .81f, .78f);
            GUI.DrawTexture(new Rect(left + 8f, top + 44f, (width - 16f) * strugglePresses / escapeGrabPresses, 4f),
                Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.depth = depth;
        }

        private void Struggle()
        {
            lastStruggle = Time.time;
            if (++strugglePresses < escapeGrabPresses) return;
            grabImmuneUntil = Time.time + 1.4f;
            MonoBehaviour owner = grabber;
            Vector3 away = Vector3.ProjectOnPlane(transform.position - owner.transform.position, Vector3.up).normalized;
            ReleaseGrab(owner);
            controller.Move(away * .22f);
        }

        private void UpdateMovement()
        {
            UpdateCrouch();

            Vector2 input = GetMovementInput();
            bool wantsToRun = !IsCrouching && Input.GetKey(KeyCode.LeftShift);
            bool isMoving = input.sqrMagnitude > 0.01f;

            bool isRunning = wantsToRun && isMoving && (stamina == null || stamina.CanSprint);
            float speed = IsCrouching ? crouchSpeed : (isRunning ? runSpeed : walkSpeed);

            if (isRunning && stamina != null)
            {
                stamina.ConsumeSprint(Time.deltaTime);
            }

            Vector3 velocity = (transform.right * input.x + transform.forward * input.y) * speed;

            // A small downward velocity keeps the CharacterController grounded.
            if (controller.isGrounded && verticalSpeed < 0) verticalSpeed = -2;
            if (controller.isGrounded && !IsCrouching && Input.GetKeyDown(KeyCode.Space))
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
            if (!wantsToCrouch && IsCrouching && !HasHeadroomToStand())
            {
                wantsToCrouch = true;
            }

            IsCrouching = wantsToCrouch;
            if (soundEmitter != null)
            {
                soundEmitter.IsCrouching = IsCrouching;
            }

            float targetHeight = IsCrouching ? Mathf.Min(crouchHeight, standingHeight) : standingHeight;
            controller.height = Mathf.Lerp(controller.height, targetHeight, crouchTransitionSpeed * Time.deltaTime);
            float heightDelta = standingHeight - controller.height;
            controller.center = new Vector3(controller.center.x, standingCenterY - heightDelta * 0.5f, controller.center.z);

            if (view != null)
            {
                float targetCamY = IsCrouching ? standingCameraY - crouchCameraDrop : standingCameraY;
                Vector3 camPos = view.transform.localPosition;
                camPos.y = Mathf.Lerp(camPos.y, targetCamY, crouchTransitionSpeed * Time.deltaTime);
                view.transform.localPosition = camPos;
            }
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
            grabber = null;
            grabImmuneUntil = 0f;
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

        public bool TryGrab(MonoBehaviour owner, Vector3 launchVelocity, Vector3 lookAt, float roll,
            CreatureGrabStyle style = CreatureGrabStyle.Trap, float duration = 0f)
        {
            if (owner == null || grabber != null || !isActiveAndEnabled || !controller.enabled || !Health || !Health.IsAlive ||
                (style != CreatureGrabStyle.Trap && Time.time < grabImmuneUntil)) return false;
            grabber = owner;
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
            Vector3 planar = Vector3.ProjectOnPlane(grabVelocity, Vector3.up);
            Vector3 wanted = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(destination - transform.position, Vector3.up) * 7f, speed);
            planar = Vector3.MoveTowards(planar, wanted, 19f * dt);
            grabVelocity = planar + Vector3.up * (grabVelocity.y + Physics.gravity.y * dt);
            CollisionFlags hit = controller.Move(grabVelocity * dt);
            if ((hit & CollisionFlags.Above) != 0 && grabVelocity.y > 0) grabVelocity.y = 0;
            if ((hit & CollisionFlags.Below) != 0 && grabVelocity.y < 0) grabVelocity.y = -1f;
            return true;
        }

        internal bool StartSwallow(TentacleTrap trap)
        {
            if (!IsHeldBy(trap)) return false;
            // After alignment at the mouth, the victim moves through the opening behind the solid room wall.
            safePullPosition = transform.position;
            insideDrain = true;
            controller.enabled = false;
            return true;
        }

        internal bool PushIntoDrain(TentacleTrap trap, Vector3 position, Vector3 lookAt, float progress)
        {
            if (!IsHeldBy(trap) || !insideDrain) return false;
            transform.position = position;
            grabLookAt = lookAt;
            throatProgress = progress;
            return true;
        }

        private bool IsHeldBy(MonoBehaviour owner) => owner != null && grabber == owner &&
            isActiveAndEnabled && Health != null && Health.IsAlive;

        public void ReleaseGrab(MonoBehaviour owner)
        {
            if (grabber != owner) return;
            grabber = null;
            if (grabStyle == CreatureGrabStyle.Trap && (Health == null || !Health.IsAlive)) return;
            if (insideDrain)
            {
                transform.position = safePullPosition;
                if (Health != null && Health.IsAlive) controller.enabled = true;
                insideDrain = false;
            }
            RestorePlayerView();
        }

        private void RestorePlayerView()
        {
            throatProgress = 0f;
            finishing = false;
            if (Health == null || Health.IsAlive) finisherBlackout = 0f;
            if (!captureCamera) return;
            captureCamera = false;
            if (view != null)
            {
                view.transform.localPosition = grabViewPosition;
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
            if (captureCamera) ReleaseGrab(grabber);
            SetCursorLocked(false);
        }
    }
}
