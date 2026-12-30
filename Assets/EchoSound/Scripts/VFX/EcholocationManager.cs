using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.VFX
{
    // Implemented by the visible suit. VFX does not depend on the player assembly.
    public interface IDiverEcho
    {
        Color EchoColor { get; }
    }

    /// <summary>Bounded visual sphere pulses; gameplay hearing remains on the acoustic sound bus.</summary>
    [ExecuteAlways]
    [AddComponentMenu("EchoSound/VFX/Echolocation Manager")]
    public class EcholocationManager : MonoBehaviour
    {
        public const int MaxPulses = 32;
        public static EcholocationManager Instance { get; private set; }
        /// <summary>Scales the visual reach of new pulses; night vision raises it. Hearing is unchanged.</summary>
        public static float RangeScale = 1f;
        public EcholocationConfig config;
        public bool logPulses;
        private struct Pulse
        {
            public Vector3 Origin;
            public float Start, Radius, Speed, Intensity, Decay, Width;
            public Color Color;
            public bool Active;
            public int Owner; // emitting object's key; 0 for none
            public bool Linear; // constant-speed front (night vision and camera waves)
            public bool Diver; // a diver's own step or voice: other sounds outrank it in the wide view
        }
        // Glow blips (camera lights) share one owner, so they never crowd out sounds.
        private const int GlowOwner = int.MinValue;
        private readonly System.Collections.Generic.Dictionary<int, float> lastStep = new();

        /// <summary>Seconds after its start that a front reaches dist; it slows to a stop at radius.</summary>
        public static float Arrival(float dist, float radius, float speed)
        {
            float travel = 2 * radius / (1.7f * Mathf.Max(1, speed));
            return travel * (1 - Mathf.Sqrt(Mathf.Clamp01(1 - dist / Mathf.Max(.01f, radius))));
        }
        private static float ArriveAt(in Pulse p, float dist) => p.Linear ? dist / p.Speed : Arrival(dist, p.Radius, p.Speed);
        private static float Travel(in Pulse p) => ArriveAt(p, p.Radius);
        // Night vision and room cameras keep the original waves: every step, far reach, fast front.
        // They read their own arrays, so the main view can stay calm.
        public const int WidePulses = 32;
        private readonly Pulse[] wide = new Pulse[WidePulses];
        private readonly Vector4[] wideOrigins = new Vector4[WidePulses];
        private readonly Vector4[] wideParameters = new Vector4[WidePulses];
        private readonly Vector4[] wideColors = new Vector4[WidePulses];
        private readonly Pulse[] pulses = new Pulse[MaxPulses];
        private readonly Vector4[] origins = new Vector4[MaxPulses];
        private readonly Vector4[] parameters = new Vector4[MaxPulses];
        private readonly Vector4[] colors = new Vector4[MaxPulses];
        private EcholocationConfig ownedConfig;
        private static float Now => Application.isPlaying ? Time.time : Time.realtimeSinceStartup;

        private void OnEnable()
        {
            if (Instance != null && Instance != this) { enabled = false; return; }
            Instance = this;
            EnsureConfig();
            SoundBus.OnSoundEmitted += HandleSoundEmitted;
            ClearAllPulses();
        }
        private void OnDisable()
        {
            SoundBus.OnSoundEmitted -= HandleSoundEmitted;
            if (Instance != this) return;
            ClearAllPulses();
            Instance = null;
            if (ownedConfig != null) DestroyImmediate(ownedConfig);
            ownedConfig = null;
        }
        private void EnsureConfig()
        {
            if (config != null) return;
            ownedConfig = ScriptableObject.CreateInstance<EcholocationConfig>();
            ownedConfig.hideFlags = HideFlags.HideAndDontSave;
            ownedConfig.PopulateDefaults();
            config = ownedConfig;
        }
        private void Update()
        {
            EnsureConfig();
            float now = Now;
            Shader.SetGlobalFloat("_EchoTime", now);
            Publish(pulses, origins, parameters, colors, now, "_EchoPulse");
            Publish(wide, wideOrigins, wideParameters, wideColors, now, "_EchoWidePulse", true);
            Shader.SetGlobalFloat("_EchoGridScale", config.gridScale);
            Shader.SetGlobalFloat("_EchoGridIntensity", config.gridIntensity);
            Shader.SetGlobalFloat("_EchoEdgeIntensity", config.edgeHighlightIntensity);
            Shader.SetGlobalFloat("_EchoSurfaceTint", config.surfaceTint);
            Shader.SetGlobalFloat("_EchoFresnelIntensity", config.fresnelIntensity);
            Shader.SetGlobalFloat("_EchoCeilingVisibility", config.ceilingVisibility);
            Shader.SetGlobalVector("_EchoContactStyle", new Vector4(config.floorVisibility,config.nearFloorVisibility,
                config.contactIntensity,config.contactVariation));
        }
        // The wide view reads a negative width as a diver's own sound.
        private static void Publish(Pulse[] set, Vector4[] o, Vector4[] pa, Vector4[] c, float now, string name, bool markDiver = false)
        {
            int count = 0;
            for (int i = 0; i < set.Length; i++)
            {
                var p = set[i];
                if (!p.Active) continue;
                float elapsed = now - p.Start;
                if (elapsed < 0 || elapsed > Travel(p) + p.Decay)
                { set[i].Active = false; continue; }
                o[count] = new Vector4(p.Origin.x, p.Origin.y, p.Origin.z, p.Radius);
                pa[count] = new Vector4(p.Start, p.Speed, p.Intensity, p.Decay);
                c[count] = new Vector4(p.Color.r, p.Color.g, p.Color.b, markDiver && p.Diver ? -p.Width : p.Width);
                count++;
            }
            Shader.SetGlobalInt(name + "Count", count);
            Shader.SetGlobalVectorArray(name + "Origins", o);
            Shader.SetGlobalVectorArray(name + "Params", pa);
            Shader.SetGlobalVectorArray(name + "Colors", c);
        }
        private void AddWide(Pulse pulse)
        {
            pulse.Linear = true;
            Place(wide, pulse);
        }
        private static Color PulseColor(SoundEvent sound, Color fallback, out bool diverSound)
        {
            diverSound = false;
            if (!sound.Source || sound.Type is not (SoundType.FootstepWalk or SoundType.FootstepRun
                or SoundType.Jump or SoundType.Land or SoundType.Voice)) return fallback;

            // Locomotion and voice originate on the player root. Showcase and remote
            // rigs can also emit directly from the avatar or one of its bones.
            var diver = sound.Source.GetComponentInChildren<IDiverEcho>()
                        ?? sound.Source.GetComponentInParent<IDiverEcho>();
            diverSound = diver != null;
            return diver?.EchoColor ?? fallback;
        }

        public void HandleSoundEmitted(SoundEvent sound)
        {
            if (sound.Intensity <= 0) return;
            EnsureConfig();
            var profile = config.GetProfile(sound.Type);
            bool footstep = sound.Type == SoundType.FootstepWalk || sound.Type == SoundType.FootstepRun;
            bool isCrouchStep = sound.Tag is string tag && tag == "Crouch";
            float radius = VisualRadius(sound.Radius, sound.Intensity) * (profile.rangeMultiplier > 0 ? profile.rangeMultiplier : 1f);
            float intensity = sound.Intensity * profile.intensityMultiplier;
            // Unity objects hash by identity: one key per emitting object.
            int owner = sound.Source ? sound.Source.GetHashCode() | 1 : 0;
            bool landing = sound.Type is SoundType.Jump or SoundType.Land;
            Color color = PulseColor(sound, profile.waveColor, out bool diverSound);
            bool step = footstep && !isCrouchStep;
            AddWide(new Pulse
            {
                Origin = sound.Position, Start = Now,
                Radius = (step ? Mathf.Max(radius, config.wideFootstepRadius) : radius) * Mathf.Max(.1f, RangeScale),
                Speed = Mathf.Max(1, config.wideWaveSpeed),
                Intensity = step ? Mathf.Max(intensity, config.minimumFootstepVisualIntensity) : intensity,
                Decay = Mathf.Max(0.1f, config.wideTrailDecayDuration * profile.decayMultiplier),
                Width = Mathf.Max(0.05f, config.waveFrontWidth),
                Color = color, Active = true, Owner = owner, Diver = diverSound
            });
            if (footstep && !isCrouchStep)
            {
                // Each gait has its own reach, so running reads louder than walking.
                bool run = sound.Type == SoundType.FootstepRun;
                radius = run ? config.runVisualRadius : config.walkVisualRadius;
                intensity = Mathf.Max(intensity, config.minimumFootstepVisualIntensity);
            }
            if (landing) radius = Mathf.Max(radius, config.landVisualRadius);
            if (owner != 0 && (footstep || landing))
            {
                // Walking draws about every other step; a step after standing still reaches further.
                float now = Now;
                bool known = lastStep.TryGetValue(owner, out float last);
                if (known && sound.Type == SoundType.FootstepWalk && !isCrouchStep && now - last < config.walkVisualInterval) return;
                if (!known || now - last >= config.restBonusAfter)
                {
                    radius *= config.restBonusRadius;
                    intensity *= config.restBonusIntensity;
                }
                lastStep[owner] = now;
            }
            Add(new Pulse
            {
                Origin = sound.Position, Start = Now,
                Radius = radius * Mathf.Max(.1f, RangeScale),
                Speed = Mathf.Max(1, config.waveSpeed),
                Intensity = intensity,
                Decay = Mathf.Max(0.1f, config.trailDecayDuration * profile.decayMultiplier),
                Width = Mathf.Max(0.05f, config.waveFrontWidth),
                Color = color, Active = true, Owner = owner
            });
            if (logPulses) Debug.Log($"Echo sphere: {sound.Type}, radius {VisualRadius(sound.Radius, sound.Intensity):F1}m", this);
        }
        /// <summary>A visual-only blip, such as an indicator light. Nothing hears it.</summary>
        public void EmitGlow(Vector3 position, float radius, float intensity, Color color, float decay = .45f)
        {
            EnsureConfig();
            var glow = new Pulse
            {
                Origin = position, Start = Now, Radius = radius, Speed = Mathf.Max(1, config.waveSpeed),
                Intensity = intensity, Decay = decay, Width = Mathf.Max(.05f, config.waveFrontWidth),
                Color = color, Active = true, Owner = GlowOwner
            };
            Add(glow);
            glow.Speed = Mathf.Max(1, config.wideWaveSpeed);
            AddWide(glow);
        }

        // A source with too many live spheres replaces its oldest; otherwise a free slot is used,
        // and only when none is free the oldest sphere overall gives way.
        private void Add(Pulse pulse) => Place(pulses, pulse);
        private void Place(Pulse[] set, Pulse pulse)
        {
            float now = Now;
            int slot = -1, oldestOwn = -1, oldest = -1, own = 0;
            for (int i = 0; i < set.Length; i++)
            {
                var p = set[i];
                bool live = p.Active && now - p.Start <= Travel(p) + p.Decay;
                if (!live) { if (slot < 0) slot = i; continue; }
                if (oldest < 0 || p.Start < set[oldest].Start) oldest = i;
                if (pulse.Owner == 0 || p.Owner != pulse.Owner) continue;
                own++;
                if (oldestOwn < 0 || p.Start < set[oldestOwn].Start) oldestOwn = i;
            }
            // The far views keep every step of a walking diver: about five live at once.
            int cap = pulse.Owner == GlowOwner ? 4 : pulse.Linear ? config.widePulsesPerSource : Mathf.Max(1, config.pulsesPerSource);
            if (pulse.Owner != 0 && own >= cap) slot = oldestOwn;
            else if (slot < 0) slot = oldest;
            set[slot] = pulse;
        }

        public static float VisualRadius(float sourceRange, float loudness)
            => loudness <= 0 ? 0 : Mathf.Max(0.1f, sourceRange) * Mathf.Sqrt(Mathf.Clamp(loudness, 0f, 4f));

        /// <summary>
        /// True while a pulse front has reached the bounds, or will within lead seconds,
        /// and its trail has not yet passed them. Unlit geometry is black in the echo composite.
        /// </summary>
        public bool Lights(Bounds bounds, float lead = .05f) => Lights(pulses, bounds, lead) || Lights(wide, bounds, lead);
        private static bool Lights(Pulse[] set, Bounds bounds, float lead)
        {
            float now = Now;
            for (int i = 0; i < set.Length; i++)
            {
                var p = set[i];
                if (!p.Active) continue;
                float elapsed = now - p.Start;
                float near = Mathf.Sqrt(bounds.SqrDistance(p.Origin));
                if (near >= p.Radius || elapsed + lead < ArriveAt(p, near)) continue;
                float far = Mathf.Min(p.Radius, Vector3.Distance(bounds.center, p.Origin) + bounds.extents.magnitude);
                if (elapsed < ArriveAt(p, far) + p.Decay) return true;
            }
            return false;
        }

        /// <summary>Distance from a point to the furthest place any active pulse can light.</summary>
        public float Reach(Vector3 from)
        {
            float reach = 0, now = Now;
            foreach (var p in pulses)
                if (p.Active && now - p.Start <= Travel(p) + p.Decay)
                    reach = Mathf.Max(reach, Vector3.Distance(from, p.Origin) + p.Radius);
            foreach (var p in wide)
                if (p.Active && now - p.Start <= Travel(p) + p.Decay)
                    reach = Mathf.Max(reach, Vector3.Distance(from, p.Origin) + p.Radius);
            return reach;
        }

        /// <summary>Checks current surface memory without revealing materials ahead of an arriving pulse.</summary>
        public float SurfaceVisibility(Vector3 position, AcousticMaterial material, float sampleTime = -1)
        {
            if (material == null || !isActiveAndEnabled) return 0;
            float now = sampleTime < 0 ? Now : sampleTime;
            float visible = 0;
            foreach (Pulse pulse in pulses)
            {
                if (!pulse.Active) continue;
                float distance = Vector3.Distance(position, pulse.Origin);
                if (distance >= pulse.Radius) continue;
                float age = now - pulse.Start - Arrival(distance, pulse.Radius, pulse.Speed);
                float duration = pulse.Decay * Mathf.Clamp(material.echoPersistence, 0.35f, 1);
                if (age <= 0 || age >= duration) continue;
                float progress = age / duration;
                float onset = Mathf.SmoothStep(0, 1, Mathf.Clamp01(age * pulse.Speed / (pulse.Width * 0.16f)));
                float edge = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(pulse.Radius * 0.6f, pulse.Radius, distance));
                float visualReflection = material.reflection <= 0 ? 0 : Mathf.Lerp(0.25f, 1, Mathf.Clamp01(material.reflection));
                visible = Mathf.Max(visible, pulse.Intensity * visualReflection * (1-progress) * (1-progress)
                    * Mathf.Exp(-progress * 1.5f) * onset * edge);
            }
            return visible;
        }

        // During scripted movement the simulation is held, but the sound and camera
        // continue. Advance only the existing visual returns, using the same clock as the ride.
        public void AdvanceWhileHeld(float delta)
        {
            if (Time.timeScale > 0) return;
            for (int i = 0; i < MaxPulses; i++)
                if (pulses[i].Active) pulses[i].Start -= delta;
            for (int i = 0; i < WidePulses; i++)
                if (wide[i].Active) wide[i].Start -= delta;
        }

        public void ClearAllPulses()
        {
            for (int i = 0; i < MaxPulses; i++) pulses[i].Active = false;
            for (int i = 0; i < WidePulses; i++) wide[i].Active = false;
            lastStep.Clear();
            Shader.SetGlobalInt("_EchoPulseCount", 0);
            Shader.SetGlobalInt("_EchoWidePulseCount", 0);
        }
        [ContextMenu("Emit Test Pulse (Center)")]
        public void EmitTestPulse() => SoundBus.Emit(transform.position, 20, 1.2f, SoundType.CameraPing);
    }
}
