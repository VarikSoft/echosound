using System.Collections.Generic;
using UnityEngine;

namespace EchoSound.VFX
{
    /// <summary>
    /// Skips work an echo camera cannot show. Level surfaces that no pulse is lighting use a cheap
    /// black stand-in, and creatures are hidden, because the echo composite draws them black.
    /// The geometry stays, so unlit surfaces still occlude what is lit behind them.
    /// Cameras without the echo effect see creatures unchanged.
    /// </summary>
    public static class EchoCulling
    {
        // Switch a little before the front arrives, so the first lit frame is complete.
        internal const float Lead = .08f;

        /// <summary>One room or corridor module and its renderers.</summary>
        public sealed class Cell
        {
            internal readonly Vector3 Centre;
            internal readonly float Half;
            internal readonly List<Renderer> Renderers = new();
            internal readonly List<Surface> Surfaces = new();
            internal Bounds Area;

            public Cell(Vector3 centre, float footprint)
            {
                Centre = centre;
                Half = footprint * .5f;
            }

            public void Add(Renderer renderer)
            {
                if (renderer) Renderers.Add(renderer);
            }
        }

        internal sealed class Surface
        {
            internal readonly Renderer Renderer;
            internal Material[] Lit;
            internal bool IsDark, Blocked;

            internal Surface(Renderer renderer, Material[] lit)
            {
                Renderer = renderer;
                Lit = lit;
            }
        }

        // Shaders whose depth pass is the plain one and whose colour has no alpha marker,
        // so a black stand-in changes nothing in the composite.
        private static readonly HashSet<string> Replaceable = new()
        {
            "Standard", "EchoSound/EnvironmentSurface", "EchoSound/ServiceLevel",
            "EchoSound/EcholocationSurface", "EchoSound/Pelagic"
        };

        /// <summary>Off draws everything at full detail, for comparison.</summary>
        public static bool Enabled = true;

        private static List<Cell> cells;
        private static bool hooked;
        private static int updatedFrame = -1;
        private static Material darkMaterial;
        private static readonly HashSet<Renderer> dark = new();
        private static readonly List<EchoRevealed> creatures = new();
        private static readonly List<Material> scratch = new();
        private static readonly Dictionary<int, Material[]> darkSlots = new();
        private static readonly int GripId = Shader.PropertyToID("_EchoGrip");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Camera.onPreCull -= PreCull;
            hooked = false;
            cells = null;
            updatedFrame = -1;
            dark.Clear();
            creatures.Clear();
            darkSlots.Clear();
            darkMaterial = null;
        }

        /// <summary>True when this renderer currently uses the black stand-in.</summary>
        internal static bool IsDark(Renderer renderer) => dark.Count > 0 && dark.Contains(renderer);

        /// <summary>Starts darkening unlit surfaces of a generated level. Call once its rooms are in place.</summary>
        public static void SetLevel(List<Cell> level)
        {
            ClearLevel();
            if (!Application.isPlaying || level == null || level.Count == 0) return;
            foreach (var cell in level)
            {
                var area = new Bounds(cell.Centre, new Vector3(cell.Half * 2, 0, cell.Half * 2));
                foreach (var renderer in cell.Renderers)
                {
                    // Inactive renderers report empty bounds at the origin.
                    if (renderer.enabled && renderer.gameObject.activeInHierarchy) area.Encapsulate(renderer.bounds);
                    if (renderer is not MeshRenderer || renderer.GetComponentInParent<EchoVoidSurface>()) continue;
                    renderer.GetSharedMaterials(scratch);
                    if (Suitable(scratch)) cell.Surfaces.Add(new Surface(renderer, scratch.ToArray()));
                }
                // Room for mechanisms that swing or slide past their resting bounds.
                area.Expand(2);
                cell.Area = area;
            }
            cells = level;
            Hook();
        }

        /// <summary>Restores every surface of the current level.</summary>
        public static void ClearLevel()
        {
            if (cells == null) return;
            foreach (var cell in cells)
                foreach (var surface in cell.Surfaces) SetDark(surface, false);
            cells = null;
            dark.Clear();
        }

        internal static void Add(EchoRevealed creature)
        {
            if (!creatures.Contains(creature)) creatures.Add(creature);
            Hook();
        }

        internal static void Remove(EchoRevealed creature) => creatures.Remove(creature);

        private static void Hook()
        {
            if (hooked) return;
            hooked = true;
            Camera.onPreCull += PreCull;
        }

        private static void PreCull(Camera camera)
        {
            bool echo = Application.isPlaying && EcholocationEffect.EchoCameras.Contains(camera);
            var manager = EcholocationManager.Instance;
            if (manager != null && !manager.isActiveAndEnabled) manager = null;
            if (!echo || !Enabled) manager = null;
            if (!Enabled) updatedFrame = -1;
            if (!Enabled && cells != null)
                foreach (var cell in cells)
                    foreach (var surface in cell.Surfaces) SetDark(surface, false);

            // Pulses light the world the same for every camera: once a frame is enough.
            if (cells != null && manager != null && updatedFrame != Time.frameCount && DarkMaterial())
            {
                updatedFrame = Time.frameCount;
                foreach (var cell in cells)
                {
                    bool reached = manager.Lights(cell.Area, Lead);
                    foreach (var surface in cell.Surfaces)
                        if (surface.Renderer)
                            SetDark(surface, !reached || !manager.Lights(surface.Renderer.bounds, Lead));
                }
            }

            Vector4 grip = Shader.GetGlobalVector(GripId);
            for (int i = creatures.Count - 1; i >= 0; i--)
            {
                if (creatures[i]) creatures[i].Refresh(manager, grip);
                else creatures.RemoveAt(i);
            }
        }

        private static void SetDark(Surface surface, bool value)
        {
            if (surface.IsDark == value || surface.Blocked) return;
            var renderer = surface.Renderer;
            if (!renderer) return;
            if (value)
            {
                // Another script may have changed the materials since the last swap.
                renderer.GetSharedMaterials(scratch);
                if (!Same(scratch, surface.Lit))
                {
                    if (!Suitable(scratch))
                    {
                        surface.Blocked = true;
                        return;
                    }
                    surface.Lit = scratch.ToArray();
                }
                renderer.sharedMaterials = DarkSlots(surface.Lit.Length);
                dark.Add(renderer);
            }
            else
            {
                // Keep a material assigned by another script while the surface was dark.
                if (renderer.sharedMaterial == darkMaterial) renderer.sharedMaterials = surface.Lit;
                dark.Remove(renderer);
            }
            surface.IsDark = value;
        }

        private static bool Suitable(List<Material> materials)
        {
            if (materials.Count == 0) return false;
            foreach (var material in materials)
            {
                if (!material || material.renderQueue >= 2450 || !material.shader ||
                    !Replaceable.Contains(material.shader.name) || material.GetTag("RenderType", true) != "Opaque")
                    return false;
            }
            return true;
        }

        private static bool Same(List<Material> current, Material[] cached)
        {
            if (current.Count != cached.Length) return false;
            for (int i = 0; i < cached.Length; i++)
                if (current[i] != cached[i]) return false;
            return true;
        }

        private static bool DarkMaterial()
        {
            if (darkMaterial) return true;
            var shader = Resources.Load<Shader>("EchoDark");
            if (!shader || !shader.isSupported) return false;
            darkMaterial = new Material(shader) { name = "Echo dark", hideFlags = HideFlags.HideAndDontSave };
            darkSlots.Clear();
            return true;
        }

        private static Material[] DarkSlots(int count)
        {
            if (darkSlots.TryGetValue(count, out var slots)) return slots;
            slots = new Material[count];
            for (int i = 0; i < count; i++) slots[i] = darkMaterial;
            darkSlots[count] = slots;
            return slots;
        }
    }
}
