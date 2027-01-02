using System.Collections.Generic;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Sound;
using EchoSound.Rooms;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>
    /// Security cameras that are part of every generated level, owned tablet or not. One per room,
    /// high in its most open corner, sweeping slowly left and right. A tiny red light on each blinks
    /// a weak visual blip of about a metre; nothing hears it. The camera tablet looks through them.
    /// Their speakers run on one recharging cell: each ping takes a charge. A ping draws monsters to the
    /// camera, and a monster that comes right under a camera it was drawn to smashes it for the rest of
    /// the dive.
    /// </summary>
    public sealed class RoomCameras : MonoBehaviour
    {
        public const int MaxCameras = 10;
        // Vent cameras are counted apart: each vent opening gets one with this chance, so one in four
        // on average, up to their own limit.
        public const int MaxVentCameras = 6;
        private const float VentCameraChance = .25f, VentSweep = 9;
        private const float MinShare = .5f, MaxShare = .8f;
        private const float Sweep = 30, SweepPeriod = 14;
        private const float BlinkPeriod = 2.6f, BlinkRadius = .8f, BlinkRange = 30;
        private static readonly Color LedColor = new(1, .12f, .08f);

        public sealed class Rig
        {
            public Transform pivot, led, front;
            public Vector3 lookAt;
            public float yaw, pitch, phase, nextBlink, sweep = Sweep;
            public string room;
            public bool vent, broken;
            /// <summary>When its speaker last pinged; monsters drawn by it may smash it.</summary>
            public float lured = -100;
        }

        /// <summary>Pings the speaker cell holds when full, and seconds to win one back.</summary>
        public const int MaxCharge = 4;
        public const float RechargeSeconds = 20;
        private const float LureSeconds = 25, SmashReach = 2.6f;

        /// <summary>Pings left in the speaker cell, fractional while it recharges.</summary>
        public static float Charge { get; private set; } = MaxCharge;
        public static int Pings => Mathf.FloorToInt(Charge);
        /// <summary>Seconds until the next whole ping, 0 when the cell is full.</summary>
        public static float NextCharge => Charge >= MaxCharge ? 0 : (1 - (Charge - Mathf.Floor(Charge))) * RechargeSeconds;

        public static Rig Find(Transform part)
        {
            foreach (var rig in Current)
                if (part && (rig.front == part || rig.pivot == part)) return rig;
            return null;
        }

        /// <summary>A click from this camera's speaker, if it works and the cell has a charge.</summary>
        public static bool TryPing(Rig rig, float radius, float loudness, object tag)
        {
            if (rig == null || rig.broken || !rig.front || Charge < 1) return false;
            Charge -= 1;
            rig.lured = Time.time;
            SoundBus.Emit(rig.front.position, radius, loudness, SoundType.CameraPing, rig.front.gameObject, tag);
            return true;
        }

        private float nextSmashCheck;
        private MonoBehaviour[] monsters = System.Array.Empty<MonoBehaviour>();
        private float nextMonsterSearch;

        private void UpdateSmash()
        {
            if (Time.time < nextSmashCheck) return;
            nextSmashCheck = Time.time + .4f;
            if (!rigs.Exists(r => !r.broken && Time.time - r.lured < LureSeconds)) return;
            if (Time.time >= nextMonsterSearch)
            {
                nextMonsterSearch = Time.time + 2;
                var found = new List<MonoBehaviour>(FindObjectsByType<StalkerController>(FindObjectsSortMode.None));
                found.AddRange(FindObjectsByType<MimicController>(FindObjectsSortMode.None));
                monsters = found.ToArray();
            }
            foreach (var rig in rigs)
            {
                if (rig.broken || !rig.pivot || Time.time - rig.lured >= LureSeconds) continue;
                foreach (var monster in monsters)
                {
                    if (!monster || !monster.gameObject.activeInHierarchy) continue;
                    Vector3 offset = monster.transform.position - rig.pivot.position;
                    if (offset.y < -4.5f || offset.y > 1) continue;
                    offset.y = 0;
                    if (offset.sqrMagnitude > SmashReach * SmashReach) continue;
                    Smash(rig, monster.gameObject);
                    break;
                }
            }
        }

        /// <summary>Knocks the camera out: it sags on its mount, its light dies, the feed goes to static.</summary>
        public static void Smash(Rig rig, GameObject by)
        {
            if (rig == null || rig.broken) return;
            rig.broken = true;
            rig.sweep = 0;
            rig.pitch += 38;
            if (rig.led) rig.led.gameObject.SetActive(false);
            if (rig.pivot) SoundBus.Emit(rig.pivot.position, 12, .9f, SoundType.Impact, by);
        }

        private static RoomCameras instance;
        private static Material body, glass, light;
        private readonly List<Rig> rigs = new();
        private LevelGenerator generator;
        private GeneratedLevel builtFor;
        private float nextSearch;

        /// <summary>The current level's cameras, placed when it was generated.</summary>
        public static IReadOnlyList<Rig> Current
        {
            get
            {
                if (!instance) return System.Array.Empty<Rig>();
                instance.Refresh();
                return instance.rigs;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (instance) return;
            var holder = new GameObject("Room cameras") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(holder);
            instance = holder.AddComponent<RoomCameras>();
            // A teammate's ping arrives as a sound at the camera: it lures here as well, so every peer smashes alike.
            SoundBus.OnSoundEmitted += sound =>
            {
                if (sound.Type != SoundType.CameraPing || sound.IsReflection || !instance) return;
                foreach (var rig in instance.rigs)
                    if (rig.front && (rig.front.position - sound.Position).sqrMagnitude < .25f) rig.lured = Time.time;
            };
        }

        private void Update()
        {
            Refresh();
            Charge = Mathf.Min(MaxCharge, Charge + Time.deltaTime / RechargeSeconds);
            UpdateSmash();
            float t = Time.time;
            var eye = Camera.main;
            var echo = EcholocationManager.Instance;
            foreach (var rig in rigs)
            {
                if (!rig.pivot) continue;
                // A plain sine: slowest at the ends, like a motor reversing, and smooth through the middle.
                float swing = Mathf.Sin(t * Mathf.PI * 2 / SweepPeriod + rig.phase);
                rig.pivot.rotation = Quaternion.Euler(rig.pitch, rig.yaw + swing * rig.sweep, 0);
                if (rig.broken || t < rig.nextBlink) continue;
                rig.nextBlink = t + BlinkPeriod;
                // Only nearby lights take one of the few pulse slots.
                if (echo && eye && (eye.transform.position - rig.led.position).sqrMagnitude < BlinkRange * BlinkRange)
                    echo.EmitGlow(rig.led.position, BlinkRadius, 2f, LedColor, .7f);
            }
        }

        private void Refresh()
        {
            if (!generator && Time.unscaledTime >= nextSearch)
            {
                nextSearch = Time.unscaledTime + 1;
                generator = FindAnyObjectByType<LevelGenerator>();
            }
            var level = generator ? generator.Current : null;
            if (level == builtFor && !rigs.Exists(r => !r.pivot)) return;
            foreach (var rig in rigs) if (rig.pivot) Destroy(rig.pivot.parent.gameObject);
            rigs.Clear();
            builtFor = level;
            Charge = MaxCharge;
            if (level == null) return;
            foreach (int i in Pick(level, generator.seed))
                Place(level.Rooms[i], i);
            PlaceInVents(level, generator.seed);
        }

        private void PlaceInVents(GeneratedLevel level, int seed)
        {
            var random = new System.Random(seed * 3571 + 29);
            int placed = 0, index = 0;
            // One inside every network, at a junction where there is one, else halfway along the main duct.
            foreach (var network in Ventilation.Networks)
            {
                if (placed >= MaxVentCameras) break;
                index++;
                var main = network.lines[0];
                Vector3 at, along;
                if (network.junctions.Count > 0)
                {
                    at = network.junctions[0];
                    var branch = network.lines[1];
                    along = (branch[^2] - branch[^1]).normalized;
                }
                else
                {
                    int k = main.Count / 2;
                    at = Vector3.Lerp(main[k - 1], main[k], .5f);
                    along = (main[k] - main[k - 1]).normalized;
                }
                placed++;
                PlaceInDuct(network.root.transform, at, along, index);
            }
            // Now and then one more just inside an opening.
            var seen = new HashSet<Ventilation.Exit>();
            foreach (var vent in Ventilation.Current)
                foreach (var exit in new[] { vent.a, vent.b })
                {
                    if (!seen.Add(exit) || random.NextDouble() >= VentCameraChance || placed >= MaxVentCameras) continue;
                    placed++;
                    PlaceInVent(exit, level.Rooms[exit.room]);
                }
        }

        // Under the duct's ceiling in the middle of the network, looking along the duct.
        private void PlaceInDuct(Transform parent, Vector3 at, Vector3 along, int index)
        {
            var mount = new GameObject($"Duct camera {rigs.Count + 1:00}").transform;
            mount.SetParent(parent, true);
            mount.position = at + Vector3.up * (Ventilation.DuctHeight - .03f);
            Part(PrimitiveType.Cube, mount, Vector3.zero, new Vector3(.1f, .02f, .1f), Body);
            var pivot = new GameObject("Head").transform;
            pivot.SetParent(mount, false);
            pivot.localPosition = Vector3.down * .07f;
            Part(PrimitiveType.Cube, pivot, Vector3.zero, new Vector3(.09f, .07f, .15f), Body);
            var lens = Part(PrimitiveType.Cylinder, pivot, new Vector3(0, 0, .075f), new Vector3(.05f, .01f, .05f), Glass);
            lens.localRotation = Quaternion.Euler(90, 0, 0);
            var led = Part(PrimitiveType.Sphere, pivot, new Vector3(.032f, .024f, .078f), Vector3.one * .014f, Light);
            var front = new GameObject("Front").transform;
            front.SetParent(pivot, false);
            front.localPosition = new Vector3(0, 0, .09f);
            rigs.Add(new Rig
            {
                pivot = pivot, led = led, front = front, lookAt = at + along * 3,
                yaw = Quaternion.LookRotation(along).eulerAngles.y, pitch = 8, sweep = VentSweep,
                phase = rigs.Count * 1.7f, nextBlink = Time.time + rigs.Count * .37f,
                room = $"Vent {index}", vent = true
            });
        }

        // Under the duct's ceiling just past the wall, looking down the duct.
        private void PlaceInVent(Ventilation.Exit exit, RoomTemplate room)
        {
            var mount = new GameObject($"Vent camera {rigs.Count + 1:00}").transform;
            mount.SetParent(room.transform, true);
            mount.position = exit.wall + exit.outward * .75f + Vector3.up * (Ventilation.DuctHeight - .03f);
            Part(PrimitiveType.Cube, mount, Vector3.zero, new Vector3(.1f, .02f, .1f), Body);
            var pivot = new GameObject("Head").transform;
            pivot.SetParent(mount, false);
            pivot.localPosition = Vector3.down * .07f;
            Part(PrimitiveType.Cube, pivot, Vector3.zero, new Vector3(.09f, .07f, .15f), Body);
            var lens = Part(PrimitiveType.Cylinder, pivot, new Vector3(0, 0, .075f), new Vector3(.05f, .01f, .05f), Glass);
            lens.localRotation = Quaternion.Euler(90, 0, 0);
            var led = Part(PrimitiveType.Sphere, pivot, new Vector3(.032f, .024f, .078f), Vector3.one * .014f, Light);
            var front = new GameObject("Front").transform;
            front.SetParent(pivot, false);
            front.localPosition = new Vector3(0, 0, .09f);
            rigs.Add(new Rig
            {
                pivot = pivot, led = led, front = front, lookAt = exit.Front,
                yaw = Quaternion.LookRotation(exit.outward).eulerAngles.y, pitch = 10, sweep = VentSweep,
                phase = rigs.Count * 1.7f, nextBlink = Time.time + rigs.Count * .37f,
                room = "Vent " + (string.IsNullOrEmpty(room.displayName) ? "Room" : room.displayName), vent = true
            });
        }

        // Half to four fifths of the rooms get a camera, at most ten, spread over the floor: each next
        // camera goes to the room farthest from those already chosen. Seeded by the level, so every
        // diver in a crew sees the same cameras.
        private static List<int> Pick(GeneratedLevel level, int seed)
        {
            var rooms = new List<int>();
            // The security office watches the others; no camera of its own.
            for (int i = 0; i < level.Rooms.Count; i++) if (level.Rooms[i] && i != level.SecurityRoom) rooms.Add(i);
            var random = new System.Random(seed * 7919 + 17);
            float share = MinShare + (float)random.NextDouble() * (MaxShare - MinShare);
            int count = Mathf.Clamp(Mathf.RoundToInt(rooms.Count * share), Mathf.Min(1, rooms.Count), MaxCameras);
            var chosen = new List<int>();
            if (count == 0) return chosen;
            chosen.Add(rooms[random.Next(rooms.Count)]);
            while (chosen.Count < count)
            {
                int best = -1;
                float far = -1;
                foreach (int candidate in rooms)
                {
                    if (chosen.Contains(candidate)) continue;
                    var at = level.Rooms[candidate].transform.position;
                    float near = float.MaxValue;
                    foreach (int c in chosen) near = Mathf.Min(near, (level.Rooms[c].transform.position - at).sqrMagnitude);
                    // A little jitter so equal gaps do not always resolve the same way.
                    near *= 1 + (float)random.NextDouble() * .15f;
                    if (near > far) { far = near; best = candidate; }
                }
                chosen.Add(best);
            }
            // Numbered from the lift outward.
            chosen.Sort();
            return chosen;
        }

        private void Place(RoomTemplate room, int index)
        {
            var renderers = room.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            float floor = bounds.min.y;
            float ceiling = Mathf.Min(bounds.max.y, floor + room.roomHeight);
            float top = ceiling - .45f;
            var centre = new Vector3(bounds.center.x, top, bounds.center.z);
            // An L-shaped room's box has a corner with no floor: look from its gameplay anchor instead.
            if (!room.Covers(centre)) centre = new Vector3(room.AnchorPosition.x, top, room.AnchorPosition.z);

            // The high corner with the most free line of sight to the centre, pulled back from the first wall.
            // Cast at ceiling height, above props, so the camera ends up on a wall rather than on a crate.
            var position = centre;
            var direction = Vector3.forward;
            float best = -1;
            for (int c = 0; c < 4; c++)
            {
                var far = new Vector3(bounds.center.x + bounds.extents.x * (c % 2 == 0 ? -.85f : .85f), top,
                                      bounds.center.z + bounds.extents.z * (c < 2 ? -.85f : .85f));
                var toward = far - centre;
                float free = Physics.Raycast(centre, toward.normalized, out var hit, toward.magnitude, ~0, QueryTriggerInteraction.Ignore)
                    ? hit.distance : toward.magnitude;
                // Prefer a different corner in each room when several are equally open.
                free += ((c + index) % 4) * .01f;
                if (free <= best) continue;
                best = free;
                direction = toward;
                position = centre + toward.normalized * free;
            }
            position -= direction.normalized * .45f;

            // The mount stays fixed under the ceiling; the head turns on it.
            var mount = new GameObject($"Room camera {rigs.Count + 1:00}").transform;
            mount.SetParent(room.transform, true);
            mount.position = position;
            // The rod reaches the first thing overhead: a beam or the ceiling.
            float drop = Physics.Raycast(position, Vector3.up, out var above, ceiling - position.y + .5f, ~0, QueryTriggerInteraction.Ignore)
                ? above.distance : ceiling - position.y;
            drop = Mathf.Max(.08f, drop);
            Part(PrimitiveType.Cylinder, mount, new Vector3(0, (drop + .05f) * .5f, 0), new Vector3(.03f, (drop - .05f) * .5f, .03f), Body);
            Part(PrimitiveType.Cube, mount, new Vector3(0, drop, 0), new Vector3(.12f, .015f, .12f), Body);

            var pivot = new GameObject("Head").transform;
            pivot.SetParent(mount, false);
            var lookAt = new Vector3(bounds.center.x, floor + .3f, bounds.center.z);
            var look = Quaternion.LookRotation(lookAt - position).eulerAngles;
            // The head turns about the rod. The tablet's lens sits at the front, at Head/Lens, so the
            // body stays behind its near plane.
            Part(PrimitiveType.Cube, pivot, new Vector3(0, 0, 0), new Vector3(.11f, .09f, .2f), Body);
            Part(PrimitiveType.Cube, pivot, new Vector3(0, .052f, .025f), new Vector3(.13f, .012f, .25f), Body);
            var lens = Part(PrimitiveType.Cylinder, pivot, new Vector3(0, 0, .1f), new Vector3(.065f, .012f, .065f), Glass);
            lens.localRotation = Quaternion.Euler(90, 0, 0);
            var led = Part(PrimitiveType.Sphere, pivot, new Vector3(.042f, .03f, .103f), Vector3.one * .016f, Light);
            var front = new GameObject("Front").transform;
            front.SetParent(pivot, false);
            front.localPosition = new Vector3(0, 0, .115f);

            rigs.Add(new Rig
            {
                pivot = pivot, led = led, front = front, lookAt = lookAt,
                yaw = look.y, pitch = Mathf.Clamp(look.x > 180 ? look.x - 360 : look.x, 8, 40),
                phase = rigs.Count * 1.7f, nextBlink = Time.time + rigs.Count * .37f,
                room = string.IsNullOrEmpty(room.displayName) ? "Room" : room.displayName
            });
        }

        private static Transform Part(PrimitiveType shape, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(shape);
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part.transform;
        }

        private static Material Body => body ? body : body = new Material(Shader.Find("Standard")) { name = "Room camera", color = new Color(.55f, .58f, .58f) };
        private static Material Glass => glass ? glass : glass = new Material(Shader.Find("Standard")) { name = "Room camera lens", color = new Color(.04f, .05f, .06f) };
        private static Material Light => light ? light : light = new Material(Shader.Find("Unlit/Color")) { name = "Room camera light", color = LedColor };
    }
}
