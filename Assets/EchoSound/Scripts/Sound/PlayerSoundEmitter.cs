using UnityEngine;

namespace EchoSound.Sound
{
    /// <summary>
    /// Tracks player character movement (footsteps, jumping, landing) and emits sound events into SoundBus.
    /// Works with any CharacterController-based player movement.
    /// Optionally plays audible sound cues mapped to the surface material via SurfaceAudioProfile.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [AddComponentMenu("EchoSound/Sound/Player Sound Emitter")]
    public class PlayerSoundEmitter : MonoBehaviour
    {
        [Header("Footsteps")]
        [Tooltip("Hearing/illumination radius for crouching silent walk footsteps in meters.")]
        public float crouchRadius = 3.5f;

        [Tooltip("Hearing/illumination radius for walking footsteps in meters.")]
        public float walkRadius = 14f;

        [Tooltip("Hearing/illumination radius for running footsteps in meters.")]
        public float runRadius = 24f;

        [Tooltip("Distance in meters traveled between footsteps while crouching.")]
        public float crouchStepDistance = 1.4f;

        [Tooltip("Distance in meters traveled between footsteps while walking.")]
        public float walkStepDistance = 2.0f;

        [Tooltip("Distance in meters traveled between footsteps while running.")]
        public float runStepDistance = 2.4f;

        [Tooltip("Sound intensity (0-1) emitted while crouching.")]
        [Range(0.05f, 1f)] public float crouchIntensity = 0.35f;

        [Tooltip("Audio volume multiplier for footstep SoundCue playback while crouching.")]
        [Range(0.05f, 1f)] public float crouchAudioVolumeScale = 0.22f;

        public bool IsCrouching { get; set; }
        // Controllers with stamina can report the actual gait. Standalone emitters still accept Shift.
        public bool? IsRunning { get; set; }

        [Header("Jumping & Landing")]
        [Tooltip("Hearing/illumination radius when jumping.")]
        public float jumpRadius = 16f;

        [Tooltip("Hearing/illumination radius when landing.")]
        public float landRadius = 22f;

        [Tooltip("Minimum fall distance/speed required to trigger a landing sound.")]
        public float minimumLandVelocity = 3f;

        [Header("Surface Audio (Optional)")]
        [Tooltip("Surface audio profile mapping acoustic materials to footstep and jump/land sound cues.")]
        public SurfaceAudioProfile surfaceAudio;

        private CharacterController controller;
        private Vector3 lastPosition;
        private float distanceTravelled;
        private bool wasGrounded;
        private float peakVerticalVelocity;
        private bool wasMoving;
        private float nextFootstepTime;
        private float footSide = -1f;

        /// <summary>
        /// When true, another component decides when contacts happen (e.g. animation-synced footsteps)
        /// and calls EmitFootstep / EmitJump / EmitLanding; built-in distance timing is skipped.
        /// </summary>
        public bool ExternalTiming { get; set; }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            lastPosition = transform.position;
            wasGrounded = controller.isGrounded;
        }

        /// <summary>
        /// Resets tracked movement state. Call this after teleporting the player
        /// to prevent a phantom footstep from the large position delta.
        /// </summary>
        public void ResetTracking()
        {
            lastPosition = transform.position;
            distanceTravelled = 0f;
            peakVerticalVelocity = 0f;
            wasGrounded = controller != null && controller.isGrounded;
            wasMoving = false;
            nextFootstepTime = 0;
        }

        // Read the result of CharacterController.Move, including stamina denial and ceiling hits.
        private void LateUpdate()
        {
            if (controller == null || Time.deltaTime <= 0f) return;
            if (ExternalTiming || !controller.enabled)
            {
                ResetTracking();
                return;
            }

            bool grounded = controller.isGrounded;
            Vector3 delta = transform.position - lastPosition;
            if (!grounded)
            {
                if (wasGrounded && controller.velocity.y > 1f)
                    EmitContact(jumpRadius, 1f, SoundType.Jump, groundOffset: -delta);
                peakVerticalVelocity = Mathf.Min(peakVerticalVelocity, controller.velocity.y);
                wasMoving = false;
            }
            else
            {
                // Touchdown already is the first contact of the new stride.
                bool landed = !wasGrounded && -peakVerticalVelocity >= minimumLandVelocity;
                if (landed)
                {
                    EmitLanding(-peakVerticalVelocity);
                    distanceTravelled = 0f;
                    nextFootstepTime = Time.time + 0.18f;
                }
                peakVerticalVelocity = 0f;

                delta.y = 0f;
                float distance = delta.magnitude;
                bool moving = distance > 0.001f && distance < 5f;
                if (moving && !landed)
                {
                    bool crouch = IsCrouching || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                    bool run = !crouch && (IsRunning ?? Input.GetKey(KeyCode.LeftShift));
                    float stride = crouch ? crouchStepDistance : run ? runStepDistance : walkStepDistance;
                    if (!wasMoving) distanceTravelled = stride;
                    distanceTravelled += distance;
                    if (distanceTravelled >= stride && Time.time >= nextFootstepTime)
                    {
                        distanceTravelled -= stride;
                        nextFootstepTime = Time.time + 0.18f;
                        if (crouch) EmitCrouchFootstep();
                        else EmitFootstep(run);
                    }
                }
                wasMoving = moving;
            }
            lastPosition = transform.position;
            wasGrounded = grounded;
        }

        public void EmitCrouchFootstep() => EmitContact(crouchRadius, crouchIntensity, SoundType.FootstepWalk,
            crouching: true, audioVolumeScale: crouchAudioVolumeScale);

        public void EmitFootstep(bool running)
        {
            if (running) EmitContact(runRadius, 1.0f, SoundType.FootstepRun);
            else EmitContact(walkRadius, 0.6f, SoundType.FootstepWalk);
        }

        public void EmitJump() => EmitContact(jumpRadius, 1f, SoundType.Jump);

        /// <param name="fallSpeed">Downward speed at touchdown, m/s. Soft landings stay silent.</param>
        public void EmitLanding(float fallSpeed)
        {
            if (fallSpeed < minimumLandVelocity) return;
            float intensity = Mathf.Clamp01(fallSpeed / 10f);
            EmitContact(landRadius * Mathf.Max(0.5f, intensity), intensity, SoundType.Land, audioVolumeScale: Mathf.Lerp(0.45f, 1f, intensity));
        }

        private void EmitContact(float radius, float intensity, SoundType type, bool crouching = false,
            float audioVolumeScale = 1f, Vector3 groundOffset = default)
        {
            Bounds bounds = controller.bounds;
            Vector3 feet = bounds.center - Vector3.up * bounds.extents.y + groundOffset;
            AcousticSurface surface = AcousticSurface.FindGround(feet, transform);
            float gain = AcousticSurface.ContactGain(surface);
            SoundBus.Emit(transform.position, radius, intensity * gain, type, gameObject, crouching ? "Crouch" : null);
            if (surfaceAudio == null || gain <= 0f) return;

            AcousticMaterialKind kind = surface != null ? surface.profile.kind : AcousticMaterialKind.Unmarked;
            SoundCue cue = type switch
            {
                SoundType.FootstepWalk when crouching => surfaceAudio.GetCrouchCue(kind),
                SoundType.FootstepWalk => surfaceAudio.GetFootstepCue(kind, false),
                SoundType.FootstepRun => surfaceAudio.GetFootstepCue(kind, true),
                SoundType.Jump => surfaceAudio.GetJumpCue(kind),
                SoundType.Land => surfaceAudio.GetLandCue(kind),
                _ => null
            };
            if (cue == null) return;

            float pitch = type == SoundType.Land ? Mathf.Lerp(1.05f, 0.92f, intensity) : 1f;
            if (type is SoundType.FootstepWalk or SoundType.FootstepRun)
            {
                feet += transform.right * (footSide * 0.14f);
                pitch += footSide * 0.012f;
                footSide = -footSide;
            }

            var manager = AudioManager.Instance;
            float volume = audioVolumeScale * Mathf.Sqrt(gain);
            if (manager.Play(cue, feet, transform, volume, pitch) == null) return;

            // Fabric follows the torso. It stays audible on carpet and gets more pronounced at speed.
            if (surfaceAudio.clothingCue != null)
            {
                float movement = type == SoundType.FootstepWalk ? 0.55f : 1f;
                manager.Play(surfaceAudio.clothingCue, bounds.center, transform, audioVolumeScale * movement);
            }
        }
    }
}
