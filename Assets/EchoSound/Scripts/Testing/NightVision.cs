using System.Collections.Generic;
using EchoSound.UI;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>
    /// Bought night vision. The key swaps the echo composite to the long-range red sonar view
    /// (EchoWaves variant 8) and back. It still sees only sound, but further and clearer,
    /// and lying salvage glows green. Hearing and monster senses are unchanged.
    /// </summary>
    public sealed class NightVision : MonoBehaviour
    {
        public KeyCode toggleKey = KeyCode.N;
        [Min(1)] public float rangeScale = 1.8f;
        [Min(1)] public float brightness = 1.3f;

        internal const int Variant = 8;
        private static Shader view, marker;
        private static Material lootMaterial;
        private static readonly HashSet<Object> glowUsers = new();

        /// <summary>The red sonar view shared with the camera tablet.</summary>
        internal static Shader View => view ? view : view = Shader.Find("Hidden/EchoSound/EchoWaves");
        private EcholocationEffect effect;
        private VisorHUD visor;
        private float baseBrightness;

        public bool Active { get; private set; }

        private void Start()
        {
            var player = GetComponent<FirstPersonPlayer>();
            if (player && player.view) effect = player.view.GetComponent<EcholocationEffect>();
            visor = TryGetComponent<PlayerStatsHUD>(out var stats) ? stats.Visor : null;
            Hint();
        }

        private void Update()
        {
            if (!visor) { visor = TryGetComponent<PlayerStatsHUD>(out var stats) ? stats.Visor : null; Hint(); }
            if (Input.GetKeyDown(toggleKey) && Cursor.lockState == CursorLockMode.Locked && Time.timeScale > 0f) Set(!Active);
            if (Active) Glow(this, true);
        }

        private void OnDisable() => Set(false);

        public void Set(bool on)
        {
            if (!effect && TryGetComponent<FirstPersonPlayer>(out var player) && player.view) effect = player.view.GetComponent<EcholocationEffect>();
            if (on && (!effect || !View)) return;
            if (on == Active) return;
            Active = on;
            if (on)
            {
                baseBrightness = effect.masterBrightness;
                effect.masterBrightness = baseBrightness * brightness;
                Shader.SetGlobalFloat("_EchoWaveVariant", Variant);
                effect.UseShader(View);
                EcholocationManager.RangeScale = rangeScale;
            }
            else
            {
                if (effect)
                {
                    effect.masterBrightness = baseBrightness;
                    effect.UseShader(null);
                }
                EcholocationManager.RangeScale = 1f;
                Glow(this, false);
            }
            Hint();
        }

        // The view recognises pickups by the marker's alpha, so lying salvage wears it while any user needs it.
        // Users call this every frame while on, so salvage that appears later is marked too.
        internal static void Glow(Object user, bool on)
        {
            if (on) glowUsers.Add(user);
            else glowUsers.Remove(user);
            glowUsers.RemoveWhere(u => !u);
            if (glowUsers.Count > 0)
            {
                if (!marker) marker = Shader.Find("Hidden/EchoSound/LootMarker");
                if (!lootMaterial && marker) lootMaterial = new Material(marker) { name = "Night vision loot", hideFlags = HideFlags.DontSave };
                if (!lootMaterial) return;
                foreach (var find in VisorHUD.Finds)
                    if (find is SalvageCore core && core.TryGetComponent<Renderer>(out var renderer) && renderer.sharedMaterial != lootMaterial)
                    {
                        _ = core.OwnMaterial;
                        renderer.sharedMaterial = lootMaterial;
                    }
                return;
            }
            if (!lootMaterial) return;
            foreach (var core in FindObjectsByType<SalvageCore>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (core.TryGetComponent<Renderer>(out var renderer) && renderer.sharedMaterial == lootMaterial)
                    renderer.sharedMaterial = core.OwnMaterial;
        }

        private void Hint()
        {
            if (visor) visor.SetNightVision(toggleKey, Active);
        }
    }
}
