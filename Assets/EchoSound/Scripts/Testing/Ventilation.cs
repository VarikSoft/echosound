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
    /// Crawl-through vents in the walls, as on a security plan: grated openings at the foot of rooms'
    /// walls joined by ducts 0.9 m wide and 0.8 m high, running level through the empty space between
    /// rooms. A few small networks per floor, each a main duct with up to two branches, laid only where
    /// crawling through is clearly shorter than walking round through the doors. A diver
    /// crouching into the opening drops to a crawl. The grate comes off once, by holding E, with a loud
    /// clang; after that the opening stays open for everyone. Crawling in the duct knocks loudly.
    /// Mimics use the vents too. Seeded by the level, so every diver in a crew gets the same vents.
    /// </summary>
    public sealed class Ventilation : MonoBehaviour
    {
        public const int MaxVents = 6;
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
            networks.Clear();
            networkSpots.Clear();
            crawlers.Clear();
            builtFor = level;
            if (level == null || level.Rooms.Count < 3 || !level.Rooms[0]) return;
            Build(level, generator.seed);
        }

        // ---- Layout ----

        // A wall piece a vent may open through: a prefab's side or a built room's wall piece.
        private sealed class Side
        {
            public int room;
            public Transform group, shell;
            public Vector3 outward;
            public bool used;
            // How far along the group's x an opening may sit from its middle.
            public float reach;
        }

        // A place for an opening: on a wall, at a grid line, with a free grid node outside it.
        private sealed class Spot
        {
            public Side side;
            public float x;
            public Vector3 inside, outside;
            public int node;
            public Vector3 Front => inside - side.outward * .7f;
        }

        /// <summary>
        /// Ducts joined into one small network: a main duct between two openings and up to two branches off
        /// it, each to an opening of its own. Every pair of its openings is also listed as a Vent.
        /// </summary>
        public sealed class Network
        {
            public readonly List<Exit> exits = new();
            /// <summary>Duct centrelines at floor height: the main duct first, then each branch from its opening to the junction.</summary>
            public readonly List<List<Vector3>> lines = new();
            public readonly List<Vector3> junctions = new();
            public GameObject root;
        }

        public static IReadOnlyList<Network> Networks
        {
            get
            {
                if (!instance) return System.Array.Empty<Network>();
                instance.Refresh();
                return instance.networks;
            }
        }

        private readonly List<Network> networks = new();

        // ---- Crew ----

        /// <summary>
        /// Set on a crew guest: a grate this diver pulls off is asked of the host by its index, and comes off
        /// here when the host's state says so.
        /// </summary>
        public static System.Action<int> ForwardOpen { get; set; }

        /// <summary>Every opening on the floor in a fixed order, network by network, the same on every peer.</summary>
        public static bool TryExit(int index, out Exit exit)
        {
            exit = null;
            foreach (var network in Networks)
            {
                if (index < network.exits.Count) { exit = index >= 0 ? network.exits[index] : null; return exit != null; }
                index -= network.exits.Count;
            }
            return false;
        }

        private static int IndexOf(Exit exit)
        {
            int index = 0;
            foreach (var network in Networks)
            {
                int at = network.exits.IndexOf(exit);
                if (at >= 0) return index + at;
                index += network.exits.Count;
            }
            return -1;
        }

        /// <summary>One character per opening: 1 where its grate is off.</summary>
        public static string OpenState()
        {
            var text = new System.Text.StringBuilder();
            foreach (var network in Networks)
                foreach (var exit in network.exits) text.Append(exit.open ? '1' : '0');
            return text.ToString();
        }

        public static void ApplyOpenState(string state)
        {
            if (!instance || state == null) return;
            for (int i = 0; i < state.Length; i++)
                if (state[i] == '1' && TryExit(i, out var exit) && !exit.open) Open(exit, instance.gameObject);
        }

        private const float Grid = 1.5f;
        // A vent is worth it only when walking round through the doors is clearly longer.
        private const float MinDuct = 10, MaxDuct = 70, MinBranch = 6, MaxBranch = 45, Saving = 1.4f, SavingAdd = 8;
        private const int MaxNetworks = 6;
        private const float RoomsPerNetwork = 6;

        private static bool Verbose => System.Environment.GetEnvironmentVariable("VENT_LOG") == "1";
        private static void Log(string message) { if (Verbose) Debug.Log("VENT build: " + message); }
        private static readonly string[] SideNames = { "North", "East", "South", "West" };

        // The free-space grid over the floor, in the generator's space.
        private Transform frame;
        private Vector3 gridOrigin;
        private int nx, nz;
        private bool[] free;
        private Vector3 Node(int n) => frame.TransformPoint(gridOrigin + new Vector3(n % nx * Grid, 0, n / nx * Grid));
        private static readonly int[] StepX = { 0, 1, 0, -1 }, StepZ = { 1, 0, -1, 0 };

        private void Build(GeneratedLevel level, int seed)
        {
            Physics.SyncTransforms();
            frame = level.Rooms[0].transform.parent;
            var random = new System.Random(seed * 104729 + 5);
            var modules = new List<RoomTemplate>();
            foreach (var r in level.Rooms) if (r) modules.Add(r);
            foreach (var c in level.Corridors) if (c) modules.Add(c);
            BuildGrid(modules);

            var sides = Sides(level);
            var spots = new List<Spot>();
            foreach (var side in sides) Spots(side, spots, random);
            for (int i = spots.Count - 1; i > 0; i--)
            {
                int k = random.Next(i + 1);
                (spots[i], spots[k]) = (spots[k], spots[i]);
            }
            int target = Mathf.Clamp(Mathf.RoundToInt(level.Rooms.Count / RoomsPerNetwork), 1, MaxNetworks);
            var exits = new int[level.Rooms.Count];
            var blocked = new bool[free.Length];
            int attempts = 0;
            foreach (var start in spots)
            {
                if (networks.Count >= target || attempts >= 90) break;
                if (start.side.used || exits[start.side.room] >= 2 || blocked[start.node]) continue;
                attempts++;
                var plan = PlanNetwork(level, start, spots, exits, blocked, random);
                if (plan == null) continue;
                networks.Add(plan);
            }
            var parent = frame ? frame : level.Rooms[0].transform;
            foreach (var network in networks) MakeNetwork(network, parent);
            Log($"rooms {level.Rooms.Count}, wall spots {spots.Count}, networks {networks.Count} of {target}, openings {CountExits()}, vents {vents.Count}");
        }

        private int CountExits()
        {
            int n = 0;
            foreach (var network in networks) n += network.exits.Count;
            return n;
        }

        // Every grid node is free when the duct fits there: outside every room and corridor, and nothing
        // solid in the duct's space.
        private void BuildGrid(List<RoomTemplate> modules)
        {
            var low = new Vector3(float.MaxValue, 0, float.MaxValue);
            var high = new Vector3(float.MinValue, 0, float.MinValue);
            foreach (var m in modules)
            {
                var b = m.WorldArea;
                foreach (var corner in new[] { b.min, b.max, new Vector3(b.min.x, 0, b.max.z), new Vector3(b.max.x, 0, b.min.z) })
                {
                    var local = frame.InverseTransformPoint(corner);
                    low = Vector3.Min(low, new Vector3(local.x, 0, local.z));
                    high = Vector3.Max(high, new Vector3(local.x, 0, local.z));
                }
            }
            low -= new Vector3(6, 0, 6);
            high += new Vector3(6, 0, 6);
            gridOrigin = new Vector3(Mathf.Floor(low.x / Grid) * Grid, 0, Mathf.Floor(low.z / Grid) * Grid);
            nx = Mathf.CeilToInt((high.x - gridOrigin.x) / Grid) + 1;
            nz = Mathf.CeilToInt((high.z - gridOrigin.z) / Grid) + 1;
            free = new bool[nx * nz];
            var hits = new Collider[8];
            var boxes = modules.ConvertAll(m => { var b = m.WorldArea; b.Expand(2.4f); return b; });
            for (int n = 0; n < free.Length; n++)
            {
                var p = Node(n);
                bool inside = false;
                for (int i = 0; i < modules.Count && !inside; i++)
                    if (boxes[i].Contains(p) && modules[i].Covers(p, .6f)) inside = true;
                if (inside) continue;
                int count = Physics.OverlapBoxNonAlloc(p + Vector3.up * .5f, new Vector3(.6f, .45f, .6f), hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                bool clear = true;
                for (int h = 0; h < count; h++)
                    if (!hits[h].GetComponentInParent<CharacterController>() && !hits[h].attachedRigidbody) { clear = false; break; }
                free[n] = clear;
            }
        }

        private List<Side> Sides(GeneratedLevel level)
        {
            var sides = new List<Side>();
            for (int i = 0; i < level.Rooms.Count; i++)
            {
                var room = level.Rooms[i];
                // No vent into the security office: its locked door must be the only way in.
                if (!room || i == level.SecurityRoom) continue;
                foreach (string name in SideNames)
                {
                    var group = room.transform.Find(name);
                    var shell = group ? group.Find("Shell") : null;
                    if (!shell || !shell.TryGetComponent<BoxCollider>(out _)) continue;
                    Vector3 outward = Vector3.ProjectOnPlane(group.position - room.transform.position, Vector3.up).normalized;
                    // Off the middle, clear of the corner pillars.
                    sides.Add(new Side { room = i, group = group, shell = shell, outward = outward, reach = 5f });
                }
                foreach (var group in room.GetComponentsInChildren<Transform>())
                {
                    if (group.name != "Wall side") continue;
                    var shell = group.Find("Shell");
                    if (!shell) continue;
                    sides.Add(new Side { room = i, group = group, shell = shell, outward = -group.forward, reach = shell.localScale.x * .5f - .9f });
                }
            }
            return sides;
        }

        // Openings on this wall where its along-coordinate meets a grid line, a free node lies just outside,
        // and nothing in the room stands in the way of going in or coming out. A few per wall.
        private void Spots(Side side, List<Spot> spots, System.Random random)
        {
            if (side.reach < .5f) return;
            Vector3 n = frame.InverseTransformDirection(side.outward);
            bool alongX = Mathf.Abs(n.z) > Mathf.Abs(n.x);
            int dir = alongX ? (n.z > 0 ? 0 : 2) : (n.x > 0 ? 1 : 3);
            Vector3 centre = frame.InverseTransformPoint(side.group.TransformPoint(new Vector3(side.shell.localPosition.x, 0, 0)));
            Vector3 along = frame.InverseTransformDirection(side.group.right);
            float c = alongX ? centre.x : centre.z;
            var found = new List<Spot>();
            for (float g = Mathf.Ceil((c - side.reach - gridOrigin[alongX ? 0 : 2]) / Grid) * Grid + gridOrigin[alongX ? 0 : 2];
                 g <= c + side.reach; g += Grid)
            {
                // The opening's place along the group's x.
                float x = side.shell.localPosition.x + (g - c) * (alongX ? Mathf.Sign(along.x) : Mathf.Sign(along.z));
                if (!Opening(side, x, out var inside, out var outside)) continue;
                var outLocal = frame.InverseTransformPoint(outside);
                // The first grid line past the outer face, with room for half the duct and its skin.
                float face = alongX ? outLocal.z : outLocal.x, o = alongX ? gridOrigin.z : gridOrigin.x;
                float sign = dir == 0 || dir == 1 ? 1 : -1;
                float line = sign > 0 ? Mathf.Ceil((face + .7f - o) / Grid) * Grid + o : Mathf.Floor((face - .7f - o) / Grid) * Grid + o;
                int ix = Mathf.RoundToInt(((alongX ? g : line) - gridOrigin.x) / Grid), iz = Mathf.RoundToInt(((alongX ? line : g) - gridOrigin.z) / Grid);
                if (ix < 0 || iz < 0 || ix >= nx || iz >= nz || !free[iz * nx + ix]) continue;
                var spot = new Spot { side = side, x = x, inside = inside, outside = outside, node = iz * nx + ix };
                // A diver must be able to walk up to it.
                if (!UnityEngine.AI.NavMesh.SamplePosition(spot.Front, out _, .8f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                found.Add(spot);
            }
            for (int i = found.Count - 1; i > 0; i--)
            {
                int k = random.Next(i + 1);
                (found[i], found[k]) = (found[k], found[i]);
            }
            for (int i = 0; i < Mathf.Min(3, found.Count); i++) spots.Add(found[i]);
        }

        // A main duct from this opening to one worth reaching, then branches off it to others.
        private Network PlanNetwork(GeneratedLevel level, Spot start, List<Spot> spots, int[] exits, bool[] blocked, System.Random random)
        {
            var forbidden = new HashSet<int>();
            var cost = Search(new List<int> { start.node }, blocked, forbidden, null, out var parent);
            var good = new List<(float gain, Spot spot)>();
            // Most promising first: many doors apart, little duct between.
            var doors = DoorSteps(level, start.side.room);
            var ranked = new List<(float score, Spot spot, float duct)>();
            foreach (var t in spots)
            {
                if (!Allowed(level, t, exits, new List<int> { start.side.room }) || blocked[t.node] || t.node == start.node) continue;
                float duct = Cost(cost, t.node) * Grid + 2;
                if (duct < MinDuct || duct > MaxDuct || doors[t.side.room] < 2 || doors[t.side.room] >= 999) continue;
                ranked.Add((doors[t.side.room] * 16 - duct, t, duct));
            }
            ranked.Sort((x, y) => y.score.CompareTo(x.score));
            for (int r = 0; r < Mathf.Min(12, ranked.Count); r++)
            {
                var (_, t, duct) = ranked[r];
                float walk = Walk(start.Front, t.Front);
                if (walk < 0 || walk < duct * Saving + SavingAdd) continue;
                good.Add((walk - duct + (float)random.NextDouble() * 4, t));
            }
            if (good.Count == 0) { Log($"from room {start.side.room + 1}: {ranked.Count} ducts in reach, none worth it"); return null; }
            good.Sort((x, y) => y.gain.CompareTo(x.gain));
            Spot best = null;
            List<int> nodes = null;
            List<Vector3> main = null;
            foreach (var (_, t) in good)
            {
                nodes = Trace(parent, cost, t.node);
                main = Line(start, nodes, t);
                if (Clear(main, start.outside, t.outside, null)) { best = t; break; }
                Log($"{start.side.room + 1}-{t.side.room + 1}: duct blocked");
            }
            if (best == null) return null;
            // Checked with the wall legs apart; built as straight runs, so no seams step inside a duct.
            main = Simplify(main);

            var network = new Network();
            var spotsUsed = new List<Spot> { start, best };
            network.lines.Add(main);
            var rooms = new List<int> { start.side.room, best.side.room };
            var junctionNodes = new List<int>();
            var mainSet = new HashSet<int>(nodes);
            // Branches leave a straight stretch of the main duct, away from its ends, turns and other junctions.
            for (int b = 0; b < 2; b++)
            {
                if (random.NextDouble() > (b == 0 ? .75f : .45f)) break;
                var sources = new List<int>();
                for (int k = 2; k < nodes.Count - 2; k++)
                {
                    bool straight = Dir(nodes[k - 1], nodes[k]) == Dir(nodes[k], nodes[k + 1]) &&
                                    Dir(nodes[k - 2], nodes[k - 1]) == Dir(nodes[k + 1], nodes[k + 2]);
                    if (!straight || junctionNodes.Exists(j => Mathf.Abs(nodes.IndexOf(j) - k) < 3)) continue;
                    sources.Add(nodes[k]);
                }
                if (sources.Count == 0) break;
                var near = new HashSet<int>();
                foreach (int m in nodes)
                    for (int d = 0; d < 4; d++) { int q = Neighbour(m, d); if (q >= 0 && !mainSet.Contains(q)) near.Add(q); }
                var branchCost = Search(sources, blocked, mainSet, near, out var branchParent);
                Spot pick = null;
                float pickGain = 0;
                var fromEnds = new[] { DoorSteps(level, rooms[0]), DoorSteps(level, rooms[1]) };
                var branchRanked = new List<(float score, Spot spot, float branch)>();
                foreach (var u in spots)
                {
                    if (!Allowed(level, u, exits, rooms) || blocked[u.node] || mainSet.Contains(u.node) || near.Contains(u.node)) continue;
                    float length = Cost(branchCost, u.node) * Grid + 1;
                    int apart = Mathf.Max(fromEnds[0][u.side.room], fromEnds[1][u.side.room]);
                    int nearest = Mathf.Min(fromEnds[0][u.side.room], fromEnds[1][u.side.room]);
                    if (length < MinBranch || length > MaxBranch || apart < 2 || apart >= 999 || nearest >= 999) continue;
                    branchRanked.Add((apart * 16 - length, u, length));
                }
                branchRanked.Sort((x, y) => y.score.CompareTo(x.score));
                for (int r = 0; r < Mathf.Min(10, branchRanked.Count); r++)
                {
                    var (_, u, branch) = branchRanked[r];
                    var trace = Trace(branchParent, branchCost, u.node);
                    int at = nodes.IndexOf(trace[0]);
                    if (at < 0) continue;
                    // Worth it toward either end of the main duct.
                    float gain = float.MinValue;
                    float[] along = { at * Grid + branch, (nodes.Count - 1 - at) * Grid + branch };
                    for (int e = 0; e < 2; e++)
                    {
                        float walk = Walk(u.Front, spotsUsed[e].Front);
                        if (walk >= 0 && walk >= along[e] * Saving + SavingAdd) gain = Mathf.Max(gain, walk - along[e]);
                    }
                    if (gain > pickGain) { pickGain = gain; pick = u; }
                }
                if (pick == null) break;
                var branchNodes = Trace(branchParent, branchCost, pick.node);
                int junction = branchNodes[0];
                branchNodes.Reverse();
                var line = Line(pick, branchNodes, null);
                if (!Clear(line, pick.outside, Node(junction), network)) break;
                network.lines.Add(Simplify(line));
                network.junctions.Add(Node(junction));
                junctionNodes.Add(junction);
                spotsUsed.Add(pick);
                rooms.Add(pick.side.room);
                foreach (int m in branchNodes) mainSet.Add(m);
            }

            foreach (var spot in spotsUsed)
            {
                spot.side.used = true;
                exits[spot.side.room]++;
                network.exits.Add(new Exit { room = spot.side.room, wall = spot.outside, face = spot.inside, outward = spot.side.outward });
            }
            // Other networks keep a node clear of this one.
            foreach (int m in mainSet)
            {
                blocked[m] = true;
                for (int d = 0; d < 4; d++) { int q = Neighbour(m, d); if (q >= 0) blocked[q] = true; }
            }
            networkSpots[network] = spotsUsed;
            Log($"network {string.Join(", ", rooms.ConvertAll(r => (r + 1).ToString()))}: {network.lines.Count - 1} branches");
            return network;
        }

        private readonly Dictionary<Network, List<Spot>> networkSpots = new();

        // Doorways to cross from this room to each other room; a large number where there is no way.
        private static int[] DoorSteps(GeneratedLevel level, int from)
        {
            var steps = new int[level.Rooms.Count];
            for (int i = 0; i < steps.Length; i++) steps[i] = 999;
            steps[from] = 0;
            var next = new Queue<int>();
            next.Enqueue(from);
            while (next.Count > 0)
            {
                int room = next.Dequeue();
                for (int side = 0; side < 4; side++)
                {
                    int other = LevelReachability.Neighbour(level.Graph, room, side);
                    if (other < 0 || steps[other] <= steps[room] + 1) continue;
                    steps[other] = steps[room] + 1;
                    next.Enqueue(other);
                }
            }
            return steps;
        }

        private bool Allowed(GeneratedLevel level, Spot spot, int[] exits, List<int> rooms)
        {
            if (spot.side.used || exits[spot.side.room] >= 2) return false;
            foreach (int r in rooms)
                if (r == spot.side.room || level.SameHall(r, spot.side.room)) return false;
            return true;
        }

        // Walking distance between two points over the level's navigation mesh, or -1 with no full path.
        private static readonly UnityEngine.AI.NavMeshPath navPath = new();
        private static float Walk(Vector3 from, Vector3 to)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(from, out var a, 1f, UnityEngine.AI.NavMesh.AllAreas) ||
                !UnityEngine.AI.NavMesh.SamplePosition(to, out var b, 1f, UnityEngine.AI.NavMesh.AllAreas)) return -1;
            if (!UnityEngine.AI.NavMesh.CalculatePath(a.position, b.position, UnityEngine.AI.NavMesh.AllAreas, navPath) ||
                navPath.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) return -1;
            float length = 0;
            var corners = navPath.corners;
            for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
            return length;
        }

        private int Neighbour(int n, int d)
        {
            int x = n % nx + StepX[d], z = n / nx + StepZ[d];
            return x < 0 || z < 0 || x >= nx || z >= nz ? -1 : z * nx + x;
        }

        private int Dir(int from, int to)
        {
            for (int d = 0; d < 4; d++) if (Neighbour(from, d) == to) return d;
            return -1;
        }

        // Cheapest routes over free nodes from the sources, a turn costing two steps. Never through a
        // forbidden node; a node in near only straight from a source, so a branch leaves square to its duct.
        private float[] Search(List<int> sources, bool[] blocked, HashSet<int> forbidden, HashSet<int> near, out int[] parent)
        {
            int states = free.Length * 4;
            var cost = new float[states];
            parent = new int[states];
            for (int i = 0; i < states; i++) { cost[i] = float.MaxValue; parent[i] = -1; }
            var heap = new List<(float cost, int state)>();
            var sourceSet = new HashSet<int>(sources);
            foreach (int s in sources)
                for (int d = 0; d < 4; d++) { cost[s * 4 + d] = 0; Push(heap, (0, s * 4 + d)); }
            while (heap.Count > 0)
            {
                var (c, state) = Pop(heap);
                if (c > cost[state]) continue;
                int node = state / 4, dir = state % 4;
                if (c * Grid > MaxDuct) break;
                for (int d = 0; d < 4; d++)
                {
                    int next = Neighbour(node, d);
                    if (next < 0 || !free[next] || blocked[next] || forbidden.Contains(next) || sourceSet.Contains(next)) continue;
                    if (near != null && near.Contains(next) && !sourceSet.Contains(node)) continue;
                    if ((d + 2) % 4 == dir && !sourceSet.Contains(node)) continue;
                    float step = c + 1 + (d != dir && !sourceSet.Contains(node) ? 2 : 0);
                    int to = next * 4 + d;
                    if (step >= cost[to]) continue;
                    cost[to] = step;
                    parent[to] = state;
                    Push(heap, (step, to));
                }
            }
            return cost;
        }

        private static float Cost(float[] cost, int node)
        {
            float best = float.MaxValue;
            for (int d = 0; d < 4; d++) best = Mathf.Min(best, cost[node * 4 + d]);
            return best;
        }

        // The nodes from the search's source to this node, in order.
        private List<int> Trace(int[] parent, float[] cost, int node)
        {
            int state = -1;
            float best = float.MaxValue;
            // The cheapest way in.
            for (int d = 0; d < 4; d++)
            {
                int s = node * 4 + d;
                if (cost[s] < best) { best = cost[s]; state = s; }
            }
            var nodes = new List<int>();
            for (int p = state; p >= 0; p = parent[p])
                if (nodes.Count == 0 || nodes[^1] != p / 4) nodes.Add(p / 4);
            nodes.Reverse();
            return nodes;
        }

        // A duct's centreline: through the first opening, along the nodes, and out through the last one.
        private List<Vector3> Line(Spot from, List<int> nodes, Spot to)
        {
            // The legs through the walls stay legs of their own, so the checks and the openings find them.
            var middle = new List<Vector3>();
            foreach (int n in nodes) middle.Add(Node(n));
            var path = new List<Vector3> { from.inside, from.outside };
            path.AddRange(Simplify(middle));
            if (to != null) { path.Add(to.outside); path.Add(to.inside); }
            return path;
        }

        private static void Push(List<(float cost, int state)> heap, (float cost, int state) item)
        {
            heap.Add(item);
            int i = heap.Count - 1;
            while (i > 0)
            {
                int up = (i - 1) / 2;
                if (heap[up].cost <= heap[i].cost) break;
                (heap[up], heap[i]) = (heap[i], heap[up]);
                i = up;
            }
        }

        private static (float cost, int state) Pop(List<(float cost, int state)> heap)
        {
            var top = heap[0];
            heap[0] = heap[^1];
            heap.RemoveAt(heap.Count - 1);
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < heap.Count && heap[l].cost < heap[m].cost) m = l;
                if (r < heap.Count && heap[r].cost < heap[m].cost) m = r;
                if (m == i) break;
                (heap[m], heap[i]) = (heap[i], heap[m]);
                i = m;
            }
            return top;
        }

        // The opening at this spot along the wall: its middle at floor level on the room side and on the
        // outside. Only where nothing in the room stands in the way of crouching in or standing up after
        // coming out: clear to head height in front of it.
        private static bool Opening(Side side, float x, out Vector3 inside, out Vector3 outside)
        {
            inside = outside = default;
            if (side.used) return false;
            var shell = side.shell;
            float near = shell.localPosition.z + shell.localScale.z * .5f, far = shell.localPosition.z - shell.localScale.z * .5f;
            inside = side.group.TransformPoint(new Vector3(x, 0, near));
            outside = side.group.TransformPoint(new Vector3(x, 0, far));
            Vector3 n = side.outward, along = Vector3.Cross(Vector3.up, n);
            Vector3 centre = inside - n * .9f + Vector3.up * 1.0f;
            var extents = Abs(along * .6f) + Abs(n * .85f) + Vector3.up * .9f;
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

        // Outside the walls the duct runs through empty space only, and crosses no other vent. A branch may
        // meet its own network's main duct at its end.
        private bool Clear(List<Vector3> path, Vector3 aOut, Vector3 bOut, Network own)
        {
            int first = path.IndexOf(aOut), last = path.LastIndexOf(bOut);
            if (first < 0) first = 1;
            if (last < 0) last = path.Count - 1;
            for (int k = first + 1; k <= last; k++)
            {
                Vector3 from = path[k - 1], to = path[k], d = (to - from).normalized;
                if (k == first + 1) from += d * .08f;
                if (k == last && own == null) to -= d * .08f;
                if (Vector3.Distance(from, to) < .05f) continue;
                var b = Leg(from, to, .05f);
                foreach (var network in networks)
                    foreach (var zone in Zones(network))
                        if (zone.Intersects(b)) return false;
                foreach (var hit in Physics.OverlapBox(b.center, b.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                    if (!hit.GetComponentInParent<CharacterController>() && !hit.attachedRigidbody)
                    {
                        if (Verbose) Log($"leg {k} of {path.Count - 1} hits {hit.transform.parent?.parent?.name}/{hit.transform.parent?.name}/{hit.name} at {hit.bounds.center}");
                        return false;
                    }
            }
            return true;
        }

        private static IEnumerable<Bounds> Zones(Network network)
        {
            foreach (var line in network.lines)
                for (int k = 1; k < line.Count; k++) yield return Leg(line[k - 1], line[k], .05f);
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

        // The ducts, the openings, and a Vent for every pair of openings with its route through the network.
        private void MakeNetwork(Network network, Transform parent)
        {
            var spots = networkSpots[network];
            network.root = new GameObject("Vent network " + string.Join("-", network.exits.ConvertAll(e => (e.room + 1).ToString("00"))));
            network.root.transform.SetParent(parent, true);
            network.root.AddComponent<AcousticSurface>().profile = MetalProfile;
            var main = new List<Vector3>(network.lines[0]);
            // Junction points sit on the main duct; put each in as a corner of its own so the side opens there.
            var tees = new Dictionary<int, Vector3>();
            for (int j = 0; j < network.junctions.Count; j++)
            {
                Vector3 at = network.junctions[j];
                for (int k = 1; k < main.Count; k++)
                {
                    Vector3 a = main[k - 1], b = main[k];
                    if (Vector3.Distance(a, at) + Vector3.Distance(at, b) - Vector3.Distance(a, b) > .01f) continue;
                    main.Insert(k, at);
                    break;
                }
            }
            for (int j = 0; j < network.junctions.Count; j++)
            {
                var branch = network.lines[j + 1];
                tees[main.IndexOf(network.junctions[j])] = (branch[^1] - branch[^2]).normalized * -1;
            }
            network.lines[0] = main;
            var zones = new List<Bounds>();
            for (int k = 1; k < main.Count; k++)
            {
                Vector3 prev = k >= 2 ? (main[k - 1] - main[k - 2]).normalized : Vector3.zero;
                Vector3 next = k + 1 < main.Count ? (main[k + 1] - main[k]).normalized : Vector3.zero;
                // At a junction the side toward the branch opens, as at a turn.
                if (tees.TryGetValue(k - 1, out var outFrom)) prev = -outFrom;
                if (tees.TryGetValue(k, out var outTo)) next = outTo;
                Duct(network.root.transform, main[k - 1], main[k], prev, next, false);
                zones.Add(Leg(main[k - 1], main[k], .05f));
            }
            for (int j = 1; j < network.lines.Count; j++)
            {
                var line = network.lines[j];
                for (int k = 1; k < line.Count; k++)
                {
                    Vector3 prev = k >= 2 ? (line[k - 1] - line[k - 2]).normalized : Vector3.zero;
                    Vector3 next = k + 1 < line.Count ? (line[k + 1] - line[k]).normalized : Vector3.zero;
                    Duct(network.root.transform, line[k - 1], line[k], prev, next, k == line.Count - 1);
                    zones.Add(Leg(line[k - 1], line[k], .05f));
                }
            }
            for (int e = 0; e < network.exits.Count; e++) Mouth(network.root.transform, network.exits[e], spots[e].side, spots[e].x);

            // Routes between openings: the main duct's ends are openings 0 and 1, branch j leads to opening j + 1.
            List<Vector3> ToJunction(int exit, out int index)
            {
                if (exit == 0) { index = 0; return new List<Vector3>(); }
                if (exit == 1) { index = main.Count - 1; return new List<Vector3>(); }
                var branch = network.lines[exit - 1];
                index = main.IndexOf(network.junctions[exit - 2]);
                return new List<Vector3>(branch.GetRange(0, branch.Count - 1));
            }
            for (int a = 0; a < network.exits.Count; a++)
                for (int b = a + 1; b < network.exits.Count; b++)
                {
                    var path = ToJunction(a, out int ia);
                    var tail = ToJunction(b, out int ib);
                    if (ia <= ib) for (int k = ia; k <= ib; k++) path.Add(main[k]);
                    else for (int k = ia; k >= ib; k--) path.Add(main[k]);
                    tail.Reverse();
                    path.AddRange(tail);
                    var vent = new Vent { a = network.exits[a], b = network.exits[b], path = Simplify(path), root = network.root };
                    vent.zones.AddRange(zones);
                    vents.Add(vent);
                }
        }

        // One straight leg of the duct. At a turn the outer wall runs on to close the corner and the
        // inner wall stops short to leave the way open. A branch's last leg stops both walls at the main
        // duct's side, where that side is open.
        private static void Duct(Transform parent, Vector3 from, Vector3 to, Vector3 prev, Vector3 next, bool tee)
        {
            Vector3 d = (to - from).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, d);
            float length = Vector3.Distance(from, to);
            float cap = Inner * .5f + Skin;
            float start = prev != Vector3.zero ? cap : 0, end = tee ? -Inner * .5f : next != Vector3.zero ? cap : 0;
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
                float b = tee ? -Inner * .5f : next == Vector3.zero ? 0 : Vector3.Dot(side * s, next) > .5f ? -Inner * .5f : cap;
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
        private static void Mouth(Transform root, Exit exit, Side side, float x)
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
                Slab(root, face + along * s * (width * .5f + .04f) + Vector3.up * (DuctHeight + .08f) * .5f - n * .03f,
                    Size(n, .08f, .08f, DuctHeight + .08f), Dark);
            Slab(root, face + Vector3.up * (DuctHeight + .04f) - n * .03f, Size(n, .08f, width + .16f, .08f), Dark);
            exit.grate = Grate(root, face - n * .03f, n, along);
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
                if (ForwardOpen != null) ForwardOpen(IndexOf(aimed));
                else Open(aimed, diver.gameObject);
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
