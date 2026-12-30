using System.Collections;
using System.Collections.Generic;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Sound;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Testing
{
    /// <summary>
    /// Crawl-through vents in the walls, as on a security plan: a grated opening at the foot of a room's
    /// wall, a duct 0.9 m wide and 0.8 m high running level through an empty cell of the layout (a gap
    /// between rooms or the space outside the floor), and an opening in another room's wall. A diver
    /// crouching into the opening drops to a crawl. The grate comes off once, by holding E, with a loud
    /// clang; after that the opening stays open for everyone. Crawling in the duct knocks loudly.
    /// Mimics use the vents too. Seeded by the level, so every diver in a crew gets the same vents.
    /// </summary>
    public sealed class Ventilation : MonoBehaviour
    {
        public const int MaxVents = 6;
        private const float RoomsPerVent = 3.5f;
        // Duct interior: on the room floor's level, 0.8 m high, 0.9 m wide.
        public const float DuctHeight = .8f;
        private const float Inner = .9f, Skin = .06f;
        private const float GrateHold = 1.5f, GrateReach = 2.2f;
        private const float KnockEvery = 1.1f;
        // Where along a wall an opening may sit: off the middle, clear of the corner pillars.
        private static readonly float[] Slots = { 4.29f, 1.43f };

        public sealed class Exit
        {
            public int room;
            /// <summary>Where the duct leaves the room: the outer face of the wall, at floor level.</summary>
            public Vector3 wall;
            /// <summary>Middle of the opening at floor level, on the room side of the wall.</summary>
            public Vector3 face;
            /// <summary>From the room out through the wall.</summary>
            public Vector3 outward;
            public Transform grate;
            public bool open;
            /// <summary>A spot on the room floor in front of the opening.</summary>
            public Vector3 Front => face - outward * .7f;
        }

        public sealed class Vent
        {
            public Exit a, b;
            /// <summary>Duct centreline at floor height, from a's opening to b's.</summary>
            public List<Vector3> path = new();
            public readonly List<Bounds> zones = new();
            public GameObject root;
        }

        private static Ventilation instance;
        private static Material metal, dark;
        private readonly List<Vent> vents = new();
        private LevelGenerator generator;
        private GeneratedLevel builtFor;
        private float nextSearch;

        public static IReadOnlyList<Vent> Current
        {
            get
            {
                if (!instance) return System.Array.Empty<Vent>();
                instance.Refresh();
                return instance.vents;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (instance) return;
            var holder = new GameObject("Ventilation") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(holder);
            instance = holder.AddComponent<Ventilation>();
        }

        private void Update()
        {
            Refresh();
            if (vents.Count == 0) return;
            UpdateDiver();
            UpdateMimics();
        }

        private void Refresh()
        {
            if (!generator && Time.unscaledTime >= nextSearch)
            {
                nextSearch = Time.unscaledTime + 1;
                generator = FindAnyObjectByType<LevelGenerator>();
            }
            var level = generator ? generator.Current : null;
            if (level == builtFor) return;
            RestoreDiver();
            foreach (var vent in vents) if (vent.root) Destroy(vent.root);
            vents.Clear();
            crawlers.Clear();
            builtFor = level;
            if (level == null || level.Rooms.Count < 3 || !level.Rooms[0]) return;
            Build(level, generator.seed);
        }

        // ---- Layout ----

        // A closed wall of a room that faces an empty cell.
        private sealed class Side
        {
            public int room;
            public Transform group, shell;
            public Vector3 outward;
            public bool used;
        }

        private static bool Verbose => System.Environment.GetEnvironmentVariable("VENT_LOG") == "1";
        private static void Log(string message) { if (Verbose) Debug.Log("VENT build: " + message); }
        private static readonly string[] SideNames = { "North", "East", "South", "West" };

        private void Build(GeneratedLevel level, int seed)
        {
            Physics.SyncTransforms();
            var frame = level.Rooms[0].transform.parent;
            float size = level.Rooms[0].footprint;
            Vector2Int Cell(Vector3 world)
            {
                var local = frame ? frame.InverseTransformPoint(world) : world;
                return new Vector2Int(Mathf.RoundToInt(local.x / size), Mathf.RoundToInt(local.z / size));
            }
            var taken = new HashSet<Vector2Int>();
            foreach (var room in level.Rooms) if (room) taken.Add(Cell(room.transform.position));
            foreach (var corridor in level.Corridors) if (corridor) taken.Add(Cell(corridor.transform.position));

            // Closed walls grouped by the empty cell they face.
            var facing = new Dictionary<Vector2Int, List<Side>>();
            var cells = new List<Vector2Int>();
            for (int i = 0; i < level.Rooms.Count; i++)
            {
                var room = level.Rooms[i];
                if (!room) continue;
                foreach (string name in SideNames)
                {
                    var group = room.transform.Find(name);
                    var shell = group ? group.Find("Shell") : null;
                    if (!shell || !shell.TryGetComponent<BoxCollider>(out _)) continue;
                    Vector3 outward = Vector3.ProjectOnPlane(group.position - room.transform.position, Vector3.up).normalized;
                    var beyond = Cell(room.transform.position + outward * size);
                    if (taken.Contains(beyond)) continue;
                    if (!facing.TryGetValue(beyond, out var list)) { facing[beyond] = list = new List<Side>(); cells.Add(beyond); }
                    list.Add(new Side { room = i, group = group, shell = shell, outward = outward });
                }
            }
            var random = new System.Random(seed * 104729 + 5);
            for (int i = cells.Count - 1; i > 0; i--)
            {
                int k = random.Next(i + 1);
                (cells[i], cells[k]) = (cells[k], cells[i]);
            }
            int target = Mathf.Clamp(Mathf.RoundToInt(level.Rooms.Count / RoomsPerVent), 1, MaxVents);
            var exits = new int[level.Rooms.Count];
            var parent = frame ? frame : level.Rooms[0].transform;
            foreach (var cell in cells)
            {
                if (vents.Count >= target) break;
                var sides = facing[cell];
                if (sides.Count < 2) continue;
                // One vent to an empty cell, between two different rooms (not two halves of one hall).
                bool made = false;
                for (int x = 0; x < sides.Count && !made; x++)
                    for (int y = x + 1; y < sides.Count && !made; y++)
                    {
                        Side first = sides[x], second = sides[y];
                        if (first.room == second.room || level.SameHall(first.room, second.room)) continue;
                        if (exits[first.room] >= 2 || exits[second.room] >= 2) continue;
                        var vent = TryBuild(first, second, parent);
                        if (vent == null) continue;
                        exits[first.room]++;
                        exits[second.room]++;
                        vents.Add(vent);
                        made = true;
                    }
            }
            Log($"rooms {level.Rooms.Count}, empty cells faced by two walls or more {cells.FindAll(c => facing[c].Count >= 2).Count}, vents {vents.Count} of {target}");
        }

        // An opening in each wall and a level duct between them: straight across the cell when the walls
        // face each other, one turn when they meet at a corner of it.
        private Vent TryBuild(Side first, Side second, Transform parent)
        {
            bool across = Vector3.Dot(first.outward, second.outward) < -.9f;
            foreach (float slot in Slots)
                foreach (int sign in new[] { 1, -1 })
                {
                    // At a corner, both openings sit toward the corner the walls share.
                    float a = slot * sign;
                    if (!across) a = slot * Toward(first, -second.outward);
                    if (!Opening(first, a, out var aIn, out var aOut)) continue;
                    float b;
                    if (across)
                    {
                        b = second.group.InverseTransformPoint(aIn).x;
                        if (Mathf.Abs(Mathf.Abs(b) - slot) > .05f) continue;
                    }
                    else b = slot * Toward(second, -first.outward);
                    if (!Opening(second, b, out var bIn, out var bOut)) continue;
                    var path = new List<Vector3> { aIn, aOut };
                    if (!across) path.Add(aOut + first.outward * Vector3.Dot(bOut - aOut, first.outward));
                    path.Add(bOut);
                    path.Add(bIn);
                    path = Simplify(path);
                    if (!Clear(path, aOut, bOut)) { Log($"{first.group.parent.name}-{second.group.parent.name}: duct blocked"); continue; }
                    var vent = new Vent
                    {
                        a = new Exit { room = first.room, wall = aOut, face = aIn, outward = first.outward },
                        b = new Exit { room = second.room, wall = bOut, face = bIn, outward = second.outward },
                        path = path
                    };
                    Make(vent, first, a, second, b, parent);
                    first.used = second.used = true;
                    return vent;
                }
            return null;
        }

        // +1 or -1: which way along the wall (its group's x axis) the given direction points.
        private static float Toward(Side side, Vector3 direction) => Vector3.Dot(side.group.right, direction) >= 0 ? 1 : -1;

        // The opening at this spot along the wall: its middle at floor level on the room side and on the
        // outside. Only where nothing in the room stands in front of it.
        private static bool Opening(Side side, float x, out Vector3 inside, out Vector3 outside)
        {
            inside = outside = default;
            if (side.used) return false;
            var shell = side.shell;
            float near = shell.localPosition.z + shell.localScale.z * .5f, far = shell.localPosition.z - shell.localScale.z * .5f;
            inside = side.group.TransformPoint(new Vector3(x, 0, near));
            outside = side.group.TransformPoint(new Vector3(x, 0, far));
            Vector3 n = side.outward, along = Vector3.Cross(Vector3.up, n);
            Vector3 centre = inside - n * .8f + Vector3.up * .5f;
            var extents = Abs(along * .55f) + Abs(n * .75f) + Vector3.up * .45f;
            foreach (var hit in Physics.OverlapBox(centre, extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(side.group) || hit.GetComponentInParent<CharacterController>() || hit.attachedRigidbody) continue;
                return false;
            }
            return true;
        }

        private static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static List<Vector3> Simplify(List<Vector3> points)
        {
            var result = new List<Vector3>();
            foreach (var p in points)
            {
                if (result.Count > 0 && Vector3.Distance(result[^1], p) < .05f) continue;
                if (result.Count >= 2)
                {
                    var a = (result[^1] - result[^2]).normalized;
                    var b = (p - result[^1]).normalized;
                    if (Vector3.Dot(a, b) > .999f) { result[^1] = p; continue; }
                }
                result.Add(p);
            }
            return result;
        }

        // Outside the walls the duct runs through empty space only, and crosses no other vent.
        private bool Clear(List<Vector3> path, Vector3 aOut, Vector3 bOut)
        {
            var outside = new List<Vector3>(path);
            outside[0] = aOut;
            outside[^1] = bOut;
            for (int k = 1; k < outside.Count; k++)
            {
                Vector3 from = outside[k - 1], to = outside[k], d = (to - from).normalized;
                if (k == 1) from += d * .08f;
                if (k == outside.Count - 1) to -= d * .08f;
                if (Vector3.Distance(from, to) < .05f) continue;
                var b = Leg(from, to, .05f);
                foreach (var vent in vents)
                    foreach (var zone in vent.zones)
                        if (zone.Intersects(b)) return false;
                foreach (var hit in Physics.OverlapBox(b.center, b.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.GetComponentInParent<CharacterController>() && !hit.attachedRigidbody) return false;
            }
            return true;
        }

        private static Bounds Leg(Vector3 from, Vector3 to, float margin)
        {
            var b = new Bounds((from + to) * .5f + Vector3.up * DuctHeight * .5f, Vector3.zero);
            b.Encapsulate(from + Vector3.up * DuctHeight * .5f);
            b.Encapsulate(to + Vector3.up * DuctHeight * .5f);
            var d = (to - from).normalized;
            var across = Abs(Vector3.Cross(Vector3.up, d)) * (Inner + Skin * 2 + margin * 2);
            b.size = new Vector3(Mathf.Max(b.size.x, across.x) + Mathf.Abs(d.x) * margin * 2, DuctHeight + Skin * 2 + margin * 2,
                                 Mathf.Max(b.size.z, across.z) + Mathf.Abs(d.z) * margin * 2);
            return b;
        }

        // ---- Geometry ----

        private void Make(Vent vent, Side first, float a, Side second, float b, Transform parent)
        {
            vent.root = new GameObject($"Vent {vent.a.room + 1:00}-{vent.b.room + 1:00}");
            vent.root.transform.SetParent(parent, true);
            var surface = vent.root.AddComponent<AcousticSurface>();
            surface.profile = MetalProfile;

            for (int k = 1; k < vent.path.Count; k++)
            {
                Vector3 prev = k >= 2 ? (vent.path[k - 1] - vent.path[k - 2]).normalized : Vector3.zero;
                Vector3 next = k + 1 < vent.path.Count ? (vent.path[k + 1] - vent.path[k]).normalized : Vector3.zero;
                Duct(vent.root.transform, vent.path[k - 1], vent.path[k], prev, next);
                vent.zones.Add(Leg(vent.path[k - 1], vent.path[k], .05f));
            }
            Mouth(vent, vent.a, first, a);
            Mouth(vent, vent.b, second, b);
        }

        // One straight leg of the duct. At a turn the outer wall runs on to close the corner and the
        // inner wall stops short to leave the way open.
        private static void Duct(Transform parent, Vector3 from, Vector3 to, Vector3 prev, Vector3 next)
        {
            Vector3 d = (to - from).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, d);
            float length = Vector3.Distance(from, to);
            float cap = Inner * .5f + Skin;
            float start = prev != Vector3.zero ? cap : 0, end = next != Vector3.zero ? cap : 0;
            // Floor and ceiling.
            Vector3 middle = from + d * (length + end - start) * .5f;
            float span = length + start + end;
            Slab(parent, middle + Vector3.up * (-Skin * .5f), Size(d, span, Inner + Skin * 2, Skin), Metal);
            Slab(parent, middle + Vector3.up * (DuctHeight + Skin * .5f), Size(d, span, Inner + Skin * 2, Skin), Metal);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 offset = side * s * (Inner * .5f + Skin * .5f);
                // At a turn, a wall on the side the next leg leaves toward is the inner one.
                float a = prev == Vector3.zero ? 0 : Vector3.Dot(side * s, -prev) > .5f ? -Inner * .5f : cap;
                float b = next == Vector3.zero ? 0 : Vector3.Dot(side * s, next) > .5f ? -Inner * .5f : cap;
                float wallSpan = length + a + b;
                if (wallSpan <= .01f) continue;
                Vector3 centre = from + d * (length + b - a) * .5f + offset + Vector3.up * DuctHeight * .5f;
                Slab(parent, centre, Size(d, wallSpan, Skin, DuctHeight), Metal);
            }
        }

        // Box size with length along d, width across it and the given height.
        private static Vector3 Size(Vector3 d, float length, float width, float height) =>
            Mathf.Abs(d.x) > .5f ? new Vector3(length, height, width) : new Vector3(width, height, length);

        // The opening: the wall is cut around it, whatever stood against that stretch of wall is taken
        // away, and a frame and a grate go in.
        private static void Mouth(Vent vent, Exit exit, Side side, float x)
        {
            var group = side.group;
            var shell = side.shell;
            float width = Inner + Skin * 2;
            float x0 = x - width * .5f, x1 = x + width * .5f;
            // Things on the wall over the opening: decorations and the collider that goes with them.
            foreach (var box in group.GetComponents<BoxCollider>())
                if (Mathf.Abs(box.center.x - x) < box.size.x * .5f + width * .5f && box.center.y - box.size.y * .5f < DuctHeight) box.enabled = false;
            foreach (var renderer in group.GetComponentsInChildren<Renderer>())
            {
                if (renderer.transform == shell) continue;
                var local = group.InverseTransformPoint(renderer.bounds.center);
                var extent = group.InverseTransformVector(renderer.bounds.extents);
                if (Mathf.Abs(local.x - x) < Mathf.Abs(extent.x) + width * .5f && local.y - Mathf.Abs(extent.y) < DuctHeight)
                {
                    renderer.enabled = false;
                    foreach (var c in renderer.GetComponents<Collider>()) c.enabled = false;
                }
            }
            // The wall itself, rebuilt in three pieces around the hole (or cut again if already cut).
            var material = shell.GetComponent<Renderer>() ? shell.GetComponent<Renderer>().sharedMaterial : Metal;
            float half = shell.localScale.x * .5f, height = shell.localScale.y, bottom = shell.localPosition.y - height * .5f;
            float z = shell.localPosition.z, depth = shell.localScale.z;
            if (shell.TryGetComponent<Renderer>(out var wall)) wall.enabled = false;
            if (shell.TryGetComponent<Collider>(out var block)) block.enabled = false;
            Piece(group, material, new Vector3((shell.localPosition.x - half + x0) * .5f, bottom + height * .5f, z), new Vector3(x0 - (shell.localPosition.x - half), height, depth));
            Piece(group, material, new Vector3((x1 + shell.localPosition.x + half) * .5f, bottom + height * .5f, z), new Vector3(shell.localPosition.x + half - x1, height, depth));
            Piece(group, material, new Vector3(x, (DuctHeight + bottom + height) * .5f, z), new Vector3(width, bottom + height - DuctHeight, depth));

            // A dark metal frame round the opening on the room side.
            Vector3 n = exit.outward, along = group.right;
            Vector3 face = exit.face;
            for (int s = -1; s <= 1; s += 2)
                Slab(vent.root.transform, face + along * s * (width * .5f + .04f) + Vector3.up * (DuctHeight + .08f) * .5f - n * .03f,
                    Size(n, .08f, .08f, DuctHeight + .08f), Dark);
            Slab(vent.root.transform, face + Vector3.up * (DuctHeight + .04f) - n * .03f, Size(n, .08f, width + .16f, .08f), Dark);
            exit.grate = Grate(vent.root.transform, face - n * .03f, n, along);
        }

        private static void Piece(Transform group, Material material, Vector3 centre, Vector3 size)
        {
            if (size.x < .01f || size.y < .01f) return;
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.name = "Shell piece";
            piece.transform.SetParent(group, false);
            piece.transform.localPosition = centre;
            piece.transform.localRotation = Quaternion.identity;
            piece.transform.localScale = size;
            var renderer = piece.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
        }

        private static Transform Grate(Transform parent, Vector3 face, Vector3 n, Vector3 side)
        {
            var grate = new GameObject("Grate").transform;
            grate.SetParent(parent, true);
            grate.SetPositionAndRotation(face + Vector3.up * DuctHeight * .5f, Quaternion.LookRotation(-n));
            var block = grate.gameObject.AddComponent<BoxCollider>();
            block.size = new Vector3(Inner, DuctHeight, .05f);
            var frame = new Vector3(Inner - .02f, DuctHeight - .02f, .04f);
            Bar(grate, new Vector3(0, frame.y * .5f - .02f, 0), new Vector3(frame.x, .04f, .04f));
            Bar(grate, new Vector3(0, -frame.y * .5f + .02f, 0), new Vector3(frame.x, .04f, .04f));
            Bar(grate, new Vector3(frame.x * .5f - .02f, 0, 0), new Vector3(.04f, frame.y, .04f));
            Bar(grate, new Vector3(-frame.x * .5f + .02f, 0, 0), new Vector3(.04f, frame.y, .04f));
            for (int k = 1; k <= 6; k++)
                Bar(grate, new Vector3(0, -frame.y * .5f + frame.y * k / 7f, 0), new Vector3(frame.x - .04f, .022f, .025f));
            return grate;
        }

        private static void Bar(Transform grate, Vector3 at, Vector3 size)
        {
            var bar = Slab(grate, Vector3.zero, size, Metal, collide: false);
            bar.localPosition = at;
            bar.localRotation = Quaternion.identity;
        }

        private static void SetWorldScale(Transform t, Vector3 size)
        {
            var parentScale = t.parent ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(size.x / parentScale.x, size.y / parentScale.y, size.z / parentScale.z);
        }

        private static Transform Slab(Transform parent, Vector3 centre, Vector3 size, Material material, bool collide = true)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = "Vent panel";
            if (!collide) Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, true);
            part.transform.SetPositionAndRotation(centre, Quaternion.identity);
            SetWorldScale(part.transform, size);
            var renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part.transform;
        }

        private static AcousticMaterial metalProfile;
        private static AcousticMaterial MetalProfile
        {
            get
            {
                if (metalProfile) return metalProfile;
                metalProfile = ScriptableObject.CreateInstance<AcousticMaterial>();
                metalProfile.name = "Vent metal";
                metalProfile.kind = AcousticMaterialKind.Metal;
                metalProfile.displayName = "Metal";
                metalProfile.playerHint = "Strong echoes, loud footsteps";
                metalProfile.hintStrength = .8f;
                metalProfile.reflection = .95f;
                metalProfile.reflectionDamping = .005f;
                metalProfile.echoPersistence = 1;
                metalProfile.contactLoudness = 1.25f;
                return metalProfile;
            }
        }

        private static Material Metal => metal ? metal : metal = new Material(Shader.Find("Standard")) { name = "Vent metal", color = new Color(.5f, .53f, .55f) };
        private static Material Dark => dark ? dark : dark = new Material(Shader.Find("Standard")) { name = "Vent shadow", color = new Color(.12f, .13f, .14f) };

        // ---- The local diver ----

        private FirstPersonPlayer diver;
        private Vent inside;
        private float crawled, hold;
        private Exit aimed;

        private void UpdateDiver()
        {
            if (!diver || !diver.isActiveAndEnabled)
            {
                RestoreDiver();
                diver = FindAnyObjectByType<FirstPersonPlayer>();
                if (!diver) return;
            }
            Vector3 probe = diver.transform.position + Vector3.up * .3f;
            Vent now = null;
            foreach (var vent in vents)
                foreach (var zone in vent.zones)
                    if (zone.Contains(probe)) { now = vent; break; }
            if (now != inside)
            {
                inside = now;
                crawled = 0;
            }
            // Crawling in a metal duct knocks loudly, as a walking step does.
            if (inside != null && diver.PlanarSpeed > .3f)
            {
                crawled += diver.PlanarSpeed * Time.deltaTime;
                if (crawled >= KnockEvery)
                {
                    crawled = 0;
                    SoundBus.Emit(diver.transform.position + Vector3.up * .3f, 11f, .8f, SoundType.FootstepWalk, diver.gameObject);
                }
            }
            UpdateGrate();
        }

        private void RestoreDiver()
        {
            inside = null;
            hold = 0;
            aimed = null;
            if (prompt != null) prompt.style.display = DisplayStyle.None;
        }

        // Holding E at a closed grate pulls it off.
        private void UpdateGrate()
        {
            aimed = null;
            var eye = diver.view;
            RaycastHit hit = default;
            if (eye && UnityEngine.Cursor.lockState == CursorLockMode.Locked &&
                Physics.Raycast(eye.transform.position, eye.transform.forward, out hit, GrateReach, ~0, QueryTriggerInteraction.Ignore))
                foreach (var vent in vents)
                {
                    if (!vent.a.open && vent.a.grate && hit.collider.transform == vent.a.grate) aimed = vent.a;
                    if (!vent.b.open && vent.b.grate && hit.collider.transform == vent.b.grate) aimed = vent.b;
                }
            hold = aimed != null && Input.GetKey(KeyCode.E) ? hold + Time.deltaTime : 0;
            if (aimed != null && hold >= GrateHold)
            {
                Open(aimed, diver.gameObject);
                aimed = null;
                hold = 0;
            }
            ShowPrompt(aimed != null, hold / GrateHold);
        }

        /// <summary>Pulls the grate off and lays it on the floor beside the opening, with a loud clang.</summary>
        public static void Open(Exit exit, GameObject by)
        {
            if (exit.open || !exit.grate) return;
            exit.open = true;
            if (exit.grate.TryGetComponent<Collider>(out var block)) block.enabled = false;
            Vector3 side = Vector3.Cross(Vector3.up, exit.outward);
            exit.grate.SetPositionAndRotation(exit.face - exit.outward * .55f + side * (Inner * .5f + .65f) + Vector3.up * .03f,
                Quaternion.LookRotation(Vector3.up, exit.outward) * Quaternion.Euler(0, 0, 8));
            SoundBus.Emit(exit.face + Vector3.up * .4f, 14f, 1f, SoundType.Impact, by);
        }

        private VisualElement prompt, fill;

        private void ShowPrompt(bool show, float progress)
        {
            if (prompt == null)
            {
                if (!show) return;
                var settings = ScriptableObject.CreateInstance<PanelSettings>();
                settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("Visor/Theme");
                settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                settings.referenceResolution = new Vector2Int(1920, 1080);
                settings.match = 1;
                settings.sortingOrder = 40;
                var holder = new GameObject("Vent prompt");
                holder.transform.SetParent(transform, false);
                holder.SetActive(false);
                var document = holder.AddComponent<UIDocument>();
                document.panelSettings = settings;
                holder.SetActive(true);
                var root = document.rootVisualElement;
                root.pickingMode = PickingMode.Ignore;
                prompt = new VisualElement { pickingMode = PickingMode.Ignore };
                prompt.style.position = Position.Absolute;
                prompt.style.left = Length.Percent(40);
                prompt.style.width = Length.Percent(20);
                prompt.style.top = Length.Percent(60);
                var label = new Label("Hold E to pull off the grate") { pickingMode = PickingMode.Ignore };
                var font = Resources.Load<Font>("Visor/Tiny5");
                if (font) label.style.unityFontDefinition = new StyleFontDefinition(font);
                label.style.fontSize = 26;
                label.style.color = new Color(.75f, .95f, .9f);
                label.style.unityTextAlign = TextAnchor.MiddleCenter;
                prompt.Add(label);
                var track = new VisualElement { pickingMode = PickingMode.Ignore };
                track.style.height = 6;
                track.style.marginTop = 6;
                track.style.backgroundColor = new Color(1, 1, 1, .18f);
                fill = new VisualElement { pickingMode = PickingMode.Ignore };
                fill.style.height = Length.Percent(100);
                fill.style.backgroundColor = new Color(.75f, .95f, .9f);
                track.Add(fill);
                prompt.Add(track);
                root.Add(prompt);
            }
            prompt.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            fill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100);
        }

        // ---- Mimics ----

        private readonly Dictionary<MimicController, float> crawlers = new();
        private readonly HashSet<MimicController> moving = new();
        private float nextMimicSearch;
        private MimicController[] mimics = System.Array.Empty<MimicController>();

        private void UpdateMimics()
        {
            if (Time.time >= nextMimicSearch)
            {
                nextMimicSearch = Time.time + 3;
                mimics = FindObjectsByType<MimicController>(FindObjectsSortMode.None);
            }
            foreach (var mimic in mimics)
            {
                if (!mimic || moving.Contains(mimic) || !mimic.isActiveAndEnabled || !mimic.Idle) continue;
                if (!crawlers.TryGetValue(mimic, out float next)) { crawlers[mimic] = Time.time + Random.Range(12f, 25f); continue; }
                if (Time.time < next) continue;
                crawlers[mimic] = Time.time + Random.Range(25f, 45f);
                if (Random.value > .6f) continue;
                if (diver && (diver.transform.position - mimic.transform.position).sqrMagnitude < 10 * 10) continue;
                // An opening near enough to reach across the open floor.
                foreach (var vent in vents)
                {
                    var from = Near(vent.a, mimic) ? vent.a : Near(vent.b, mimic) ? vent.b : null;
                    if (from == null) continue;
                    StartCoroutine(Cross(mimic, vent, from == vent.a));
                    break;
                }
            }
        }

        /// <summary>For checks: sends this mimic through the vent from its first opening now.</summary>
        public static bool SendThrough(MimicController mimic, Vent vent)
        {
            if (!instance || instance.moving.Contains(mimic)) return false;
            instance.StartCoroutine(instance.Cross(mimic, vent, true));
            return true;
        }

        public static bool IsCrossing(MimicController mimic) => instance && instance.moving.Contains(mimic);

        private static bool Near(Exit exit, MimicController mimic)
        {
            Vector3 at = mimic.transform.position + Vector3.up * .5f, front = exit.Front + Vector3.up * .5f;
            return (front - at).sqrMagnitude < 8 * 8 && !Physics.Linecast(at, front, ~0, QueryTriggerInteraction.Ignore);
        }

        // The mimic squeezes in, flattens itself through the duct with loud knocks, and comes out at the
        // other end, where it patrols from then on.
        private IEnumerator Cross(MimicController mimic, Vent vent, bool forward)
        {
            moving.Add(mimic);
            var start = forward ? vent.a : vent.b;
            var end = forward ? vent.b : vent.a;
            mimic.enabled = false;
            var t = mimic.transform;
            var scale = t.localScale;
            var hull = mimic.GetComponent<SphereCollider>();
            if (hull) hull.enabled = false;

            var route = new List<Vector3> { start.Front };
            var path = new List<Vector3>(vent.path);
            if (!forward) path.Reverse();
            route.AddRange(path);
            route.Add(end.Front);

            float knock = 0;
            for (int k = 1; k < route.Count && mimic; k++)
            {
                Vector3 a = route[k - 1], b = route[k];
                // The grate in the way comes off first.
                if (k == 1 && !start.open) { yield return new WaitForSeconds(1.2f); Open(start, mimic.gameObject); }
                if (k == route.Count - 1 && !end.open) { yield return new WaitForSeconds(1.2f); Open(end, mimic.gameObject); }
                bool squeezed = k >= 2 && k <= route.Count - 2;
                float speed = squeezed ? 1.5f : 1.8f;
                float length = Vector3.Distance(a, b);
                for (float s = 0; s < length && mimic; s += speed * Time.deltaTime)
                {
                    Vector3 p = Vector3.Lerp(a, b, s / length);
                    var flat = Vector3.ProjectOnPlane(b - a, Vector3.up);
                    if (flat.sqrMagnitude > .001f) t.rotation = Quaternion.Slerp(t.rotation, Quaternion.LookRotation(flat), Time.deltaTime * 8);
                    t.position = p;
                    var target = squeezed ? new Vector3(scale.x * .85f, scale.y * .45f, scale.z) : scale;
                    t.localScale = Vector3.Lerp(t.localScale, target, Time.deltaTime * 6);
                    if (squeezed && (knock += speed * Time.deltaTime) >= 1.3f)
                    {
                        knock = 0;
                        SoundBus.Emit(p + Vector3.up * .3f, 10f, .85f, SoundType.Enemy, mimic.gameObject);
                    }
                    yield return null;
                }
            }
            if (mimic)
            {
                t.localScale = scale;
                if (hull) hull.enabled = true;
                mimic.enabled = true;
                mimic.Relocate(end.Front, -end.outward);
            }
            moving.Remove(mimic);
            if (mimic) crawlers[mimic] = Time.time + Random.Range(30f, 50f);
        }
    }
}
