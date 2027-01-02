using System;
using System.Collections.Generic;
using UnityEngine;
using EchoSound.Rooms;
using UnityEngine.AI;
using EchoSound.VFX;

namespace EchoSound.Generation
{
    /// <summary>
    /// Places authored prefabs. Edit walls, bridges and walkways inside those prefabs.
    /// Flow: build connections, select prefabs, place rooms, publish the Generated event.
    /// </summary>
    public sealed class LevelGenerator : MonoBehaviour
    {
        [Header("Room assets")]
        public RoomCatalog catalog;
        [Tooltip("Optional single-door starting room for random layouts. Fixed sequences keep their own start.")]
        public GameObject spawnRoom;
        [Tooltip("Optional north/south corridor prefab. Its length must equal the catalog room size.")]
        public GameObject corridorPrefab;
        [Tooltip("Two 18m modules create a 36m corridor between connected rooms.")]
        [Range(0, 4)] public int corridorModulesPerConnection = 2;
        [Tooltip("Approximate maximum share of links using long corridors. Other rooms connect directly.")]
        [Range(0, 1)] public float longCorridorFraction = 0.15f;
        [Tooltip("Optional corridor module containing an ambush, with the same footprint and doorways.")]
        public GameObject corridorAmbushPrefab;
        [Range(0, 8)] public int corridorAmbushCount;
        public CorridorLayout Layout { get; private set; }

        [Header("Layout settings")]
        [Tooltip("The same seed and catalog settings produce the same layout.")]
        public int seed = 2026;
        [Range(2, 64)] public int roomCount = 12;
        [Tooltip("Probability of adding an extra connection between neighbouring rooms.")]
        [Range(0, 1)] public float loopChance = 0.2f;
        [Tooltip("Share of grid cells left empty inside the layout, so the plan has gaps between rooms.")]
        [Range(0, .5f)] public float holeChance = .12f;
        [Tooltip("Share of rooms paired with a neighbour into one long hall, the wall between them taken out.")]
        [Range(0, 1)] public float hallChance = .3f;
        [Tooltip("Share of grid rows and columns made a quarter to a whole room wider. Rooms there sit " +
                 "in a larger cell, and short links join them to their neighbours. Needs the corridor prefab.")]
        [Range(0, 1)] public float widenChance = .45f;
        [Tooltip("Share of rooms built as plain rooms sized to their cell, instead of a prefab.")]
        [Range(0, 1)] public float openHallChance = .75f;
        [Tooltip("Share of plain rooms with two doorways or more built as narrow hallways that bend where their doorways turn.")]
        [Range(0, 1)] public float hallwayChance = .45f;
        [Tooltip("Share of single plain halls given an L-shaped floor: one corner cut away.")]
        [Range(0, 1)] public float lShapeChance = .4f;
        [Tooltip("Share of links between two plain halls, or two hallways, that join them into one longer room.")]
        [Range(0, 1)] public float joinHallChance = .7f;

        /// <summary>What a room on the floor is built as.</summary>
        public enum Kind { Prefab, Hall, Hallway, Security }

        [Tooltip("Chance that a floor has a security office: a small dead-end room with camera monitors and a door that locks.")]
        [Range(0, 1)] public float securityRoomChance = 1;
        /// <summary>Security office floor size: along its door wall, and from that wall to the back.</summary>
        public const float SecurityWidth = 6.75f, SecurityDepth = 5.25f;
        public const string SecurityName = "Security Office";
        /// <summary>
        /// Fits a built security office with its desk, monitors and locking door: room, door side, doorway offset
        /// along that wall from the room's middle, materials. Set by the game code, which owns the monitors.
        /// Called before the floor's navigation is baked, so the fittings and the door count.
        /// </summary>
        public static Action<RoomTemplate, int, float, HallBuilder.Materials> FitSecurityRoom;

        [Header("Monster Spawning")]
        [Tooltip("Monster prefab to spawn in rooms away from the player spawn (e.g. StalkerMonster).")]
        public GameObject monsterPrefab;
        [Tooltip("B1–B6 set the total roster and starting distance. Zero uses the standalone scene settings.")]
        [Range(0, 6)] public int bunkerSector;
        [Tooltip("Number of stalkers in standalone scenes with no bunker sector.")]
        [Range(0, 10)] public int monsterCount = 2;
        [Tooltip("Optional sound-mimicking enemy. Uses a different room from the Stalkers.")]
        public GameObject mimicPrefab;
        [Tooltip("First eligible room index in standalone scenes.")]
        [Min(1)] public int minMonsterRoomIndex = 2;
        public SectorThreat Threat => SectorThreat.ForSector(bunkerSector);

        [Header("Fixed layout")]
        [Tooltip("Optional. When set, these room prefabs are built in this order as a straight chain instead of " +
                 "a random layout, for example to test specific rooms. The first room is the spawn; " +
                 "the first and last rooms need a single doorway, the others two opposite ones.")]
        public List<GameObject> fixedRooms = new List<GameObject>();
        private bool UsesFixedRooms => fixedRooms.Count > 0;

        [SerializeField, HideInInspector] private Transform generatedRoot;
        public GeneratedLevel Current { get; private set; }
        public event Action<GeneratedLevel> Generated;
        private readonly LevelNavigation navigation = new LevelNavigation();
        private HallBuilder.Materials linkMaterials;
        private int securityRoom = -1;
        private float bakedRadius;

        public void Generate(int newSeed)
        {
            if (catalog == null)
            {
                throw new InvalidOperationException("Assign a room catalog to the LevelGenerator.");
            }
            catalog.ValidateOrThrow();
            if (corridorPrefab != null) ValidateCorridor(corridorPrefab);
            if (corridorPrefab != null && corridorAmbushPrefab != null && corridorAmbushCount > 0) ValidateCorridor(corridorAmbushPrefab);

            RoomGraph graph = UsesFixedRooms ? RoomGraph.Chain(fixedRooms.Count) :
                new RoomGraph(newSeed, roomCount, loopChance, spawnRoom != null, holeChance);
            Kind[] kinds = ChooseKinds(graph, newSeed);
            bool[] open = Array.ConvertAll(kinds, k => k != Kind.Prefab);
            List<RoomCatalog.Match> selectedRooms = SelectPrefabs(graph, newSeed, open);
            var layout = new CorridorLayout(graph, newSeed, catalog.roomSize,
                corridorPrefab != null ? corridorModulesPerConnection : 0, longCorridorFraction,
                UsesFixedRooms || corridorPrefab == null ? 0 : widenChance);

            // Validate and select prefabs before removing the previous level.
            Clear();
            Layout = layout;
            seed = newSeed;
            generatedRoot = new GameObject("Generated rooms [seed " + seed + "]").transform;
            generatedRoot.SetParent(transform, false);

            var placedRooms = new List<RoomTemplate>();
            securityRoom = -1;
            var joins = new List<(int First, int Second)>();
            RoomPlan plan = PlanRooms(graph, kinds, newSeed, joins);
            var materials = HallBuilder.Materials.From(corridorPrefab);
            linkMaterials = materials;
            var names = new System.Random(unchecked(newSeed * 4241 + 3));
            for (int index = 0; index < graph.Nodes.Count; index++)
            {
                Vector2Int cell = graph.Nodes[index].Cell;
                RoomTemplate room;
                if (open[index])
                {
                    var doors = new List<(int side, float offset)>();
                    for (int side = 0; side < 4; side++)
                        if (((graph.Nodes[index].Doors & ~plan.joined[index]) & DoorLayout.Bit(side)) != 0)
                            doors.Add((side, plan.shift[index, side]));
                    string[] list = kinds[index] == Kind.Hallway ? HallBuilder.HallwayNames : HallBuilder.HallNames;
                    string name = list[names.Next(list.Length)];
                    if (kinds[index] == Kind.Security) name = SecurityName;
                    room = HallBuilder.Build(generatedRoot, Layout.Position(cell), plan.parts[index], doors,
                        plan.joined[index], materials, name);
                    if (kinds[index] == Kind.Security && doors.Count == 1)
                    {
                        securityRoom = index;
                        var box = plan.parts[index][0];
                        int side = doors[0].side;
                        float middle = side == 0 || side == 2 ? box.center.x : box.center.y;
                        FitSecurityRoom?.Invoke(room, side, doors[0].offset - middle, materials);
                    }
                }
                else
                {
                    room = CreateRoomInstance(selectedRooms[index].Prefab);
                    Vector2 moved = plan.prefabShift[index];
                    room.transform.localPosition = Layout.Position(cell) + new Vector3(moved.x, 0, moved.y);
                    room.transform.localRotation = Quaternion.Euler(0, selectedRooms[index].Turns * 90, 0);
                }
                room.name = $"{index + 1:00} {room.displayName}";
                placedRooms.Add(room);
            }

            var corridorRooms = new List<(int First, int Second)>();
            List<RoomTemplate> corridors = PlaceCorridors(graph, newSeed, placedRooms, corridorRooms, plan.shift);
            Current = new GeneratedLevel(graph, placedRooms, corridors, corridorRooms)
            {
                Layout = Layout, OpenHalls = open, Hallways = Array.ConvertAll(kinds, k => k == Kind.Hallway), doorShift = plan.shift,
                SecurityRoom = securityRoom
            };
            Current.Halls.AddRange(joins);
            MergeHalls(graph, placedRooms, newSeed);
            Physics.SyncTransforms();
            if (Application.isPlaying) EnsureNavigation(.32f);
            SpawnMonsters(placedRooms, graph, newSeed);
            if (Application.isPlaying) RegisterCulling();
            Generated?.Invoke(Current);
        }

        // Pairs of plain rooms joined door to door lose the wall between them and become one 1 x 2 hall.
        // Only rooms that lose nothing by it: a whole floor slab, no one-way entrance, nothing working
        // near that wall, and a wall made of plain pieces.
        private void MergeHalls(RoomGraph graph, List<RoomTemplate> rooms, int layoutSeed)
        {
            if (UsesFixedRooms || hallChance <= 0) return;
            var links = new List<(int First, int Side, int Second)>();
            for (int i = 1; i < graph.Nodes.Count; i++)
                for (int side = 0; side < 4; side++)
                {
                    var node = graph.Nodes[i];
                    if ((node.Doors & DoorLayout.Bit(side)) == 0 || Layout.HasCorridor(node.Cell, side)) continue;
                    int other = graph.Index[node.Cell + DoorLayout.Steps[side]];
                    if (other <= i || Current.OpenHalls[i] || Current.OpenHalls[other]) continue;
                    // Only rooms that touch: a short link between them keeps both walls.
                    Vector3 span = rooms[other].transform.position - rooms[i].transform.position;
                    if (Mathf.Abs(span.magnitude - rooms[i].Reach(span) - rooms[other].Reach(-span)) > .05f) continue;
                    links.Add((i, side, other));
                }
            var random = new System.Random(unchecked(layoutSeed * 7919 + 17));
            for (int i = links.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (links[i], links[j]) = (links[j], links[i]);
            }
            int budget = Mathf.RoundToInt(rooms.Count * hallChance * .5f);
            var used = new HashSet<int>();
            foreach (var (first, side, second) in links)
            {
                if (budget <= 0) break;
                if (used.Contains(first) || used.Contains(second)) continue;
                Vector3 toward = (rooms[second].transform.position - rooms[first].transform.position).normalized;
                Transform a = OpenableWall(rooms[first], toward), b = OpenableWall(rooms[second], -toward);
                if (a == null || b == null) continue;
                foreach (var wall in new[] { a, b })
                {
                    if (Application.isPlaying) DestroyImmediate(wall.gameObject);
                    else wall.gameObject.SetActive(false);
                }
                used.Add(first);
                used.Add(second);
                Current.Halls.Add((first, second));
                budget--;
            }
        }

        private static readonly string[] WallNames = { "North", "East", "South", "West" };

        private static Transform OpenableWall(RoomTemplate room, Vector3 toward)
        {
            if (room.hasEntrance) return null;
            var tile = room.transform.Find("Tile");
            if (tile == null || !tile.TryGetComponent(out BoxCollider floor) ||
                floor.bounds.size.x < room.footprint - .1f || floor.bounds.size.z < room.footprint - .1f) return null;
            Transform wall = null;
            foreach (string name in WallNames)
            {
                var side = room.transform.Find(name);
                if (side != null && Vector3.Dot((side.position - room.transform.position).normalized, toward) > .9f) wall = side;
            }
            if (wall == null) return null;
            foreach (var part in wall.GetComponentsInChildren<Component>(true))
                if (!(part is Transform || part is MeshFilter || part is Renderer || part is Collider || part.GetType().Name == "AcousticSurface"))
                    return null;
            // Nothing that works (a lever, a gate, a trap) close to that wall.
            Vector3 seam = room.transform.position + toward * (room.footprint * .5f);
            foreach (var behaviour in room.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour is RoomTemplate || behaviour is RoomDoor || behaviour.GetType().Name == "AcousticSurface") continue;
                if (behaviour.transform.IsChildOf(wall)) continue;
                Vector3 offset = behaviour.transform.position - seam;
                if (Mathf.Abs(Vector3.Dot(offset, toward)) < 3f) return null;
            }
            return wall;
        }

        public void EnsureNavigation(float radius)
        {
            if (Current == null || Mathf.Approximately(radius, bakedRadius)) return;
            var rooms = new List<RoomTemplate>(Current.Rooms);
            rooms.AddRange(Current.Corridors);
            navigation.Bake(rooms, radius);
            bakedRadius = radius;
        }

        private void OnDestroy()
        {
            navigation.Dispose();
            if (Current != null) EchoCulling.ClearLevel();
        }

        // Unlit surfaces of the level switch to a black stand-in while no pulse reaches them.
        private void RegisterCulling()
        {
            var modules = new List<RoomTemplate>(Current.Rooms);
            modules.AddRange(Current.Corridors);
            var cells = new List<EchoCulling.Cell>(modules.Count);
            foreach (var module in modules)
            {
                var area = module.WorldArea;
                var cell = new EchoCulling.Cell(new Vector3(area.center.x, module.transform.position.y, area.center.z),
                    Mathf.Max(area.size.x, area.size.z));
                foreach (var renderer in module.GetComponentsInChildren<Renderer>(true))
                {
                    // Anything that can leave its room keeps its own materials.
                    if (renderer.GetComponentInParent<Rigidbody>() || renderer.GetComponentInParent<CharacterController>()) continue;
                    cell.Add(renderer);
                }
                cells.Add(cell);
            }
            EchoCulling.SetLevel(cells);
        }

        private void SpawnMonsters(List<RoomTemplate> placedRooms, RoomGraph graph, int layoutSeed)
        {
            GameObject prefab = monsterPrefab;
#if UNITY_EDITOR
            if (prefab == null)
            {
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/EchoSound/Prefabs/Monsters/StalkerMonster.prefab");
                monsterPrefab = prefab;
            }
#endif
            if (placedRooms.Count < 2) return;
            if (bunkerSector > 0)
            {
                var rooms = Threat.SpawnRooms(graph, Layout, catalog.roomSize, layoutSeed);
                int stalkers = 0;
                for (int i = 0; i < rooms.Count; i++)
                {
                    // Never inside the security office: next door instead.
                    if (rooms[i] == securityRoom)
                        for (int side = 0; side < 4; side++)
                            if ((graph.Nodes[securityRoom].Doors & DoorLayout.Bit(side)) != 0)
                                rooms[i] = graph.Index[graph.Nodes[securityRoom].Cell + DoorLayout.Steps[side]];
                    var room = placedRooms[rooms[i]];
                    if (mimicPrefab && i == (prefab ? 1 : 0)) PlaceEnemy(mimicPrefab, room, "Mimic");
                    else if (prefab) PlaceEnemy(prefab, room, $"Stalker_{++stalkers:00}");
                }
                return;
            }

            var candidates = new List<int>();
            for (int i = Mathf.Max(1, minMonsterRoomIndex); i < placedRooms.Count; i++) if (i != securityRoom) candidates.Add(i);
            var rng = new System.Random(layoutSeed ^ 0x5F3759DF);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }

            int toSpawn = prefab == null ? 0 : Mathf.Clamp(monsterCount, 0, candidates.Count);
            for (int i = 0; i < toSpawn; i++)
            {
                RoomTemplate room = placedRooms[candidates[i]];
                PlaceEnemy(prefab, room, $"Stalker_{i + 1:00}");
            }
            if (mimicPrefab != null && toSpawn < candidates.Count)
                PlaceEnemy(mimicPrefab, placedRooms[candidates[toSpawn]], "Mimic");
        }

        private void PlaceEnemy(GameObject prefab, RoomTemplate room, string label)
        {
            Vector3 spawnPos = room.AnchorPosition + Vector3.up * 0.1f;
            if (Application.isPlaying && NavMesh.SamplePosition(spawnPos, out NavMeshHit walkable, 2.5f, NavMesh.AllAreas)
                && Mathf.Abs(walkable.position.y - spawnPos.y) < .7f)
                spawnPos = walkable.position + Vector3.up * .1f;
            GameObject instance;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, generatedRoot);
                instance.transform.position = spawnPos;
            }
            else
#endif
            {
                Quaternion rotation = generatedRoot.rotation * prefab.transform.localRotation;
                instance = Instantiate(prefab, spawnPos, rotation, generatedRoot);
            }
            instance.name = $"{label} ({room.displayName})";
        }

        private List<RoomCatalog.Match> SelectPrefabs(RoomGraph graph, int layoutSeed, bool[] open)
        {
            // Separate random state keeps prefab selection independent of layout construction.
            var random = new System.Random(layoutSeed);
            if (!UsesFixedRooms) return PickRandomRooms(graph, random, open);

            List<RoomCatalog.Match> result = FitFixedRooms(graph);
            LevelReachability.MakeEveryRoomReachable(graph, result, null, random);
            return result;
        }

        private List<RoomCatalog.Match> PickRandomRooms(RoomGraph graph, System.Random random, bool[] open)
        {
            var result = new List<RoomCatalog.Match>();
            var prefabUseCounts = new Dictionary<GameObject, int>();
            foreach (RoomGraph.Node node in graph.Nodes)
            {
                int roomIndex = result.Count;
                if (open[roomIndex]) { result.Add(default); continue; }
                if (roomIndex == 0 && spawnRoom != null)
                {
                    if (!RoomCatalog.TryFit(spawnRoom, node.Doors, out var start) ||
                        !spawnRoom.GetComponent<RoomTemplate>().Validate(catalog.roomSize, out _))
                        throw new InvalidOperationException("The starting room needs one doorway and the catalog footprint.");
                    result.Add(start);
                    continue;
                }
                // Every room was connected to an earlier room when the graph grew from the spawn.
                // Face one-sided entrances toward an already reachable room.
                RoomCatalog.Match match = catalog.Pick(node.Doors, random,
                    candidate => roomIndex == 0 || candidate.EntranceSide < 0 ||
                        LevelReachability.Neighbour(graph, roomIndex, candidate.EntranceSide) < roomIndex,
                    prefabUseCounts);
                result.Add(match);
                prefabUseCounts.TryGetValue(match.Prefab, out int uses);
                prefabUseCounts[match.Prefab] = uses + 1;
            }
            return result;
        }

        private List<RoomCatalog.Match> FitFixedRooms(RoomGraph graph)
        {
            var result = new List<RoomCatalog.Match>();
            for (int index = 0; index < graph.Nodes.Count; index++)
            {
                GameObject prefab = fixedRooms[index];
                string label = $"Fixed room {index + 1} ({(prefab != null ? prefab.name : "empty")})";
                RoomTemplate template = prefab != null ? prefab.GetComponent<RoomTemplate>() : null;
                if (template == null) throw new InvalidOperationException(label + " needs RoomTemplate on its root.");
                if (!template.Validate(catalog.roomSize, out string error)) throw new InvalidOperationException(label + ": " + error);

                DoorMask required = graph.Nodes[index].Doors;
                if (!RoomCatalog.TryFit(prefab, required, out RoomCatalog.Match match))
                {
                    throw new InvalidOperationException($"{label} cannot be turned to have exactly these doors: {required}.");
                }
                result.Add(match);
            }
            return result;
        }

        private void ValidateCorridor(GameObject prefab)
        {
            var corridor = prefab.GetComponent<RoomTemplate>();
            if (corridor == null || !corridor.Validate(catalog.roomSize, out _) ||
                corridor.Doors != (DoorMask.North | DoorMask.South))
                throw new InvalidOperationException(prefab.name + " must be a north/south RoomTemplate with matching footprint.");
        }

        // What each room is built as: never the spawn, and only prefabs in a fixed layout. Plain rooms with
        // two doorways or more may be hallways.
        private Kind[] ChooseKinds(RoomGraph graph, int layoutSeed)
        {
            var kinds = new Kind[graph.Nodes.Count];
            if (UsesFixedRooms || openHallChance <= 0 || corridorPrefab == null) return kinds;
            var random = new System.Random(unchecked(layoutSeed * 389 + 11));
            var shapes = new System.Random(unchecked(layoutSeed * 2203 + 7));
            for (int i = 1; i < kinds.Length; i++)
            {
                // Prefab rooms are square: next to another one it is almost always a hall, so they never run in rows.
                bool besidePrefab = false;
                for (int side = 0; side < 4; side++)
                {
                    // Next cell over, door or no door: two squares side by side read as a row either way.
                    if (graph.Index.TryGetValue(graph.Nodes[i].Cell + DoorLayout.Steps[side], out int other) &&
                        other < i && kinds[other] == Kind.Prefab) besidePrefab = true;
                }
                if (random.NextDouble() >= (besidePrefab ? Mathf.Max(openHallChance, .93f) : openHallChance)) continue;
                int doors = 0;
                for (int side = 0; side < 4; side++) if ((graph.Nodes[i].Doors & DoorLayout.Bit(side)) != 0) doors++;
                kinds[i] = doors >= 2 && shapes.NextDouble() < hallwayChance ? Kind.Hallway : Kind.Hall;
            }
            // One dead end, at least two doors from the lift, becomes the security office.
            var offices = new System.Random(unchecked(layoutSeed * 6151 + 29));
            if (offices.NextDouble() < securityRoomChance)
            {
                var distances = graph.Distances();
                var ends = new List<int>();
                for (int i = 1; i < kinds.Length; i++)
                {
                    int doors = 0;
                    for (int side = 0; side < 4; side++) if ((graph.Nodes[i].Doors & DoorLayout.Bit(side)) != 0) doors++;
                    if (doors == 1 && distances[i] >= 2) ends.Add(i);
                }
                if (ends.Count > 0) kinds[ends[offices.Next(ends.Count)]] = Kind.Security;
            }
            return kinds;
        }

        private sealed class RoomPlan
        {
            /// <summary>Each plain room's floor as rectangles around its cell's middle.</summary>
            public Rect[][] parts;
            /// <summary>Sides where a plain room opens into the next part of the same longer room.</summary>
            public DoorMask[] joined;
            /// <summary>Per room and side, where along the wall the doorway is, from the cell's middle line.</summary>
            public float[,] shift;
            /// <summary>How far each prefab room sits from its cell's middle (x, z).</summary>
            public Vector2[] prefabShift;
        }

        private static float Step(float value) => Mathf.Round(value / .75f) * .75f;

        // The shape of every plain room, where prefabs sit in their cells, and where each doorway is along its
        // wall. Prefabs in a wider cell move toward their doorways, so they meet the next room with no link.
        // Halls stop short of the cell on closed sides by a random amount; some lose a corner and are L-shaped.
        // Hallways are a corridor wide, with arms to each doorway. Some neighbours of one kind in a line open
        // into one longer hall or hallway. Between two halls the doorway can be anywhere both walls share.
        private RoomPlan PlanRooms(RoomGraph graph, Kind[] kinds, int layoutSeed, List<(int First, int Second)> joins)
        {
            int count = graph.Nodes.Count;
            var plan = new RoomPlan
            {
                parts = new Rect[count][], joined = new DoorMask[count], shift = new float[count, 4], prefabShift = new Vector2[count]
            };
            var random = new System.Random(unchecked(layoutSeed * 1777 + 5));
            var group = new int[count];
            var axis = new int[count];
            for (int i = 0; i < count; i++) { group[i] = i; axis[i] = -1; }
            int Find(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
            var size = new Dictionary<int, int>();
            int Size(int root) => size.TryGetValue(root, out int n) ? n : 1;
            bool Has(int room, int side) => (graph.Nodes[room].Doors & DoorLayout.Bit(side)) != 0;
            Kind Across(int room, int side) { int other = LevelReachability.Neighbour(graph, room, side); return other < 0 ? Kind.Hall : kinds[other]; }

            var links = new List<(int First, int Side, int Second)>();
            for (int i = 0; i < count; i++)
                for (int side = 0; side < 2; side++)
                {
                    int other = LevelReachability.Neighbour(graph, i, side);
                    if (other < 0 || kinds[i] == Kind.Prefab || kinds[other] != kinds[i] || Layout.HasCorridor(graph.Nodes[i].Cell, side)) continue;
                    links.Add((i, side, other));
                }
            for (int i = links.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (links[i], links[j]) = (links[j], links[i]);
            }
            foreach (var (first, side, second) in links)
            {
                if (random.NextDouble() >= joinHallChance) continue;
                int a = Find(first), b = Find(second);
                if (a == b) continue;
                int along = side == 0 ? 1 : 0;
                if (kinds[first] == Kind.Hall)
                {
                    // Halls join only in a straight line, so the whole hall stays one rectangle.
                    if (Size(a) + Size(b) > 3) continue;
                    if ((axis[a] >= 0 && axis[a] != along) || (axis[b] >= 0 && axis[b] != along)) continue;
                }
                else if (Size(a) + Size(b) > 4) continue;
                group[b] = a;
                size[a] = Size(a) + Size(b);
                axis[a] = along;
                plan.joined[first] |= DoorLayout.Bit(side);
                plan.joined[second] |= DoorLayout.Bit(DoorLayout.Opposite(side));
                joins.Add((first, second));
            }

            // Prefabs move along an axis only where no doorway across it leads anywhere but a hall, which can
            // put its own doorway wherever the prefab's is.
            float roomSize = catalog.roomSize;
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != Kind.Prefab || UsesFixedRooms) continue;
                Vector2 margin = (Layout.CellSize(graph.Nodes[i].Cell) - Vector2.one * roomSize) * .5f;
                float Move(float room, bool plus, bool minus)
                {
                    if (room < .1f || (plus && minus)) return 0;
                    if (plus) return room;
                    if (minus) return -room;
                    return Mathf.Clamp(Step(Mathf.Lerp(-room, room, (float)random.NextDouble())), -room, room);
                }
                bool alongX = (!Has(i, 0) || Across(i, 0) == Kind.Hall) && (!Has(i, 2) || Across(i, 2) == Kind.Hall);
                bool alongZ = (!Has(i, 1) || Across(i, 1) == Kind.Hall) && (!Has(i, 3) || Across(i, 3) == Kind.Hall);
                plan.prefabShift[i] = new Vector2(alongX ? Move(margin.x, Has(i, 1), Has(i, 3)) : 0,
                                                  alongZ ? Move(margin.y, Has(i, 0), Has(i, 2)) : 0);
            }

            // Doorways a prefab or a hallway fixes.
            var settled = new bool[count, 4];
            for (int i = 0; i < count; i++)
                for (int side = 0; side < 4; side++)
                {
                    int other = LevelReachability.Neighbour(graph, i, side);
                    if (other < 0) continue;
                    bool northSouth = side == 0 || side == 2;
                    Vector2 moved = kinds[i] == Kind.Prefab ? plan.prefabShift[i] : kinds[other] == Kind.Prefab ? plan.prefabShift[other] : Vector2.zero;
                    settled[i, side] = kinds[i] != Kind.Hall || kinds[other] != Kind.Hall;
                    plan.shift[i, side] = northSouth ? moved.x : moved.y;
                }

            // Hall extents from the cell's middle to each side: north, east, south, west.
            const float Clearance = HallBuilder.DoorWidth * .5f + 1;
            var extents = new float[count][];
            var needed = new float[count][];
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != Kind.Hall) continue;
                var node = graph.Nodes[i];
                Vector2 half = Layout.CellSize(node.Cell) * .5f;
                extents[i] = new float[4];
                needed[i] = new float[4];
                for (int side = 0; side < 4; side++)
                {
                    if (!Has(i, side) || !settled[i, side]) continue;
                    float o = plan.shift[i, side];
                    // A doorway in a north or south wall needs the hall to reach past it east and west.
                    int plus = side == 0 || side == 2 ? 1 : 0, minus = side == 0 || side == 2 ? 3 : 2;
                    needed[i][plus] = Mathf.Max(needed[i][plus], o + Clearance);
                    needed[i][minus] = Mathf.Max(needed[i][minus], -o + Clearance);
                }
                for (int side = 0; side < 4; side++)
                {
                    float full = side == 0 || side == 2 ? half.y : half.x;
                    bool reaches = ((node.Doors | plan.joined[i]) & DoorLayout.Bit(side)) != 0;
                    float shortest = Mathf.Max(4, full * .3f);
                    float e = reaches ? full : Step(Mathf.Lerp(shortest, full, (float)random.NextDouble()));
                    extents[i][side] = Mathf.Min(full, Mathf.Max(e, needed[i][side]));
                }
            }
            // One long hall is one rectangle: its parts share the sides along its length.
            var members = new Dictionary<int, List<int>>();
            for (int i = 0; i < count; i++)
                if (kinds[i] != Kind.Prefab)
                {
                    int root = Find(i);
                    if (!members.TryGetValue(root, out var list)) members[root] = list = new List<int>();
                    list.Add(i);
                }
            foreach (var (root, list) in members)
            {
                if (list.Count < 2 || kinds[root] != Kind.Hall) continue;
                int[] sides = axis[root] == 0 ? new[] { 0, 2 } : new[] { 1, 3 };
                foreach (int side in sides)
                {
                    float shared = float.MaxValue, need = 0;
                    bool door = false;
                    foreach (int m in list)
                    {
                        shared = Mathf.Min(shared, extents[m][side]);
                        need = Mathf.Max(need, needed[m][side]);
                        door |= Has(m, side);
                    }
                    Vector2 half = Layout.CellSize(graph.Nodes[list[0]].Cell) * .5f;
                    shared = door ? (side == 0 || side == 2 ? half.y : half.x) : Mathf.Max(shared, need);
                    foreach (int m in list) extents[m][side] = shared;
                }
            }

            // A lone hall that came out about square is cut shorter across a closed side, so it reads as a long
            // room; one with doorways on every side keeps its size and is more often given an L shape below.
            var squarish = new bool[count];
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != Kind.Hall || Size(Find(i)) != 1) continue;
                var e = extents[i];
                float width = e[1] + e[3], depth = e[0] + e[2];
                if (Mathf.Max(width, depth) / Mathf.Min(width, depth) >= 1.35f) continue;
                // Shorten the axis that is shorter already, or the other one if that has no closed side.
                int[] alongZ = { 0, 2 }, alongX = { 1, 3 };
                bool cut = false;
                foreach (var pair in width <= depth ? new[] { alongX, alongZ } : new[] { alongZ, alongX })
                {
                    float other = pair == alongX ? depth : width;
                    float target = other / Mathf.Lerp(1.45f, 2f, (float)random.NextDouble());
                    float now = e[pair[0]] + e[pair[1]];
                    foreach (int side in random.Next(2) == 0 ? pair : new[] { pair[1], pair[0] })
                    {
                        if (Has(i, side) || (plan.joined[i] & DoorLayout.Bit(side)) != 0) continue;
                        float shorter = Mathf.Max(needed[i][side], 4, e[side] - (now - target));
                        now -= e[side] - Step(shorter);
                        e[side] = Mathf.Max(needed[i][side], Step(shorter));
                    }
                    if (Mathf.Max(e[1] + e[3], e[0] + e[2]) / Mathf.Min(e[1] + e[3], e[0] + e[2]) >= 1.35f) { cut = true; break; }
                }
                squarish[i] = !cut;
            }

            // Between two halls the doorway goes anywhere along the wall they share, clear of its ends.
            for (int i = 0; i < count; i++)
                for (int side = 0; side < 2; side++)
                {
                    int other = LevelReachability.Neighbour(graph, i, side);
                    if (other < 0 || settled[i, side] || (plan.joined[i] & DoorLayout.Bit(side)) != 0) continue;
                    // North doorways move along x (east 1, west 3); east doorways along z (north 0, south 2).
                    int plus = side == 0 ? 1 : 0, minus = side == 0 ? 3 : 2;
                    float lo = Mathf.Max(-extents[i][minus], -extents[other][minus]) + Clearance;
                    float hi = Mathf.Min(extents[i][plus], extents[other][plus]) - Clearance;
                    float o = hi > lo ? Mathf.Clamp(Step(Mathf.Lerp(lo, hi, (float)random.NextDouble())), lo, hi) : 0;
                    plan.shift[i, side] = plan.shift[other, DoorLayout.Opposite(side)] = o;
                }

            // Floors: halls as their rectangle, some with a corner cut away; hallways as a spine and arms.
            var widths = new Dictionary<int, float>();
            for (int i = 0; i < count; i++)
            {
                if (kinds[i] == Kind.Prefab) continue;
                var node = graph.Nodes[i];
                if (kinds[i] == Kind.Security)
                {
                    // A small room round the cell's middle, its doorway in the middle of its door wall.
                    // Links reach it across the rest of the cell.
                    for (int side = 0; side < 4; side++)
                    {
                        if (!Has(i, side)) continue;
                        float o = plan.shift[i, side], w = SecurityWidth * .5f, d = SecurityDepth * .5f;
                        plan.parts[i] = new[] { side == 0 || side == 2 ? new Rect(o - w, -d, w * 2, d * 2) : new Rect(-d, o - w, d * 2, w * 2) };
                    }
                    continue;
                }
                if (kinds[i] == Kind.Hall)
                {
                    var e = extents[i];
                    var box = new Rect(-e[3], -e[2], e[3] + e[1], e[2] + e[0]);
                    var doors = new List<(int side, float offset)>();
                    for (int side = 0; side < 4; side++) if (Has(i, side)) doors.Add((side, plan.shift[i, side]));
                    plan.parts[i] = Size(Find(i)) == 1 && random.NextDouble() < (squarish[i] ? .85f : lShapeChance) && box.width >= 11 && box.height >= 11
                        ? Notched(box, doors, random) : new[] { box };
                    continue;
                }
                int key = Find(i);
                if (!widths.TryGetValue(key, out float width))
                    widths[key] = width = 5.25f + .75f * random.Next(5);
                float h = width * .5f;
                Vector2 cell = Layout.CellSize(node.Cell) * .5f;
                DoorMask arms = node.Doors | plan.joined[i];
                bool n = (arms & DoorMask.North) != 0, east = (arms & DoorMask.East) != 0,
                     s = (arms & DoorMask.South) != 0, west = (arms & DoorMask.West) != 0;
                var pieces = new List<Rect>();
                if (n || s)
                {
                    pieces.Add(Rect.MinMaxRect(-h, s ? -cell.y : -h, h, n ? cell.y : h));
                    if (east) pieces.Add(Rect.MinMaxRect(h, -h, cell.x, h));
                    if (west) pieces.Add(Rect.MinMaxRect(-cell.x, -h, -h, h));
                }
                else pieces.Add(Rect.MinMaxRect(west ? -cell.x : -h, -h, east ? cell.x : h, h));
                plan.parts[i] = pieces.ToArray();
            }
            return plan;
        }

        // A hall with one corner cut away, clear of its doorways and of its middle: a full-width strip and an
        // arm beside the cut.
        private static Rect[] Notched(Rect box, List<(int side, float offset)> doors, System.Random random)
        {
            int first = random.Next(4);
            float nx = Step(box.width * Mathf.Lerp(.35f, .6f, (float)random.NextDouble()));
            float nz = Step(box.height * Mathf.Lerp(.35f, .6f, (float)random.NextDouble()));
            for (int k = 0; k < 4; k++)
            {
                int corner = (first + k) % 4;
                bool north = corner < 2, east = corner == 1 || corner == 2;
                float x0 = east ? box.xMax - nx : box.xMin, x1 = east ? box.xMax : box.xMin + nx;
                float z0 = north ? box.yMax - nz : box.yMin, z1 = north ? box.yMax : box.yMin + nz;
                bool clear = !(x0 < 1 && x1 > -1 && z0 < 1 && z1 > -1);
                foreach (var (side, o) in doors)
                {
                    float a = o - HallBuilder.DoorWidth * .5f - 1, b = o + HallBuilder.DoorWidth * .5f + 1;
                    if (side == (north ? 0 : 2) && b > x0 && a < x1) clear = false;
                    if (side == (east ? 1 : 3) && b > z0 && a < z1) clear = false;
                }
                if (!clear) continue;
                Rect strip = north ? Rect.MinMaxRect(box.xMin, box.yMin, box.xMax, z0) : Rect.MinMaxRect(box.xMin, z1, box.xMax, box.yMax);
                Rect arm = east ? Rect.MinMaxRect(box.xMin, z0, x0, z1) : Rect.MinMaxRect(x1, z0, box.xMax, z1);
                return new[] { strip, arm };
            }
            return new[] { box };
        }

        // connects receives, for each placed piece, the indices of the two rooms it joins. A long link is
        // the corridor modules between the two cells; anything left between a doorway and its cell edge, or
        // between two rooms in wider cells, is a short piece of the same corridor stretched to fit.
        private List<RoomTemplate> PlaceCorridors(RoomGraph graph, int layoutSeed, List<RoomTemplate> rooms,
            List<(int First, int Second)> connects, float[,] shifts)
        {
            var result = new List<RoomTemplate>();
            if (corridorPrefab == null) return result;
            int count = Mathf.Clamp(corridorModulesPerConnection, 0, 4);
            var links = new List<(int First, int Side, int Second)>();
            for (int roomIndex = 0; roomIndex < graph.Nodes.Count; roomIndex++)
            {
                var node = graph.Nodes[roomIndex];
                for (int side = 0; side < 4; side++)
                {
                    if ((node.Doors & DoorLayout.Bit(side)) == 0) continue;
                    var step = DoorLayout.Steps[side];
                    int neighbour = graph.Index[node.Cell + step];
                    if (neighbour <= roomIndex) continue;
                    links.Add((roomIndex, side, neighbour));
                }
            }
            var longLinks = links.FindAll(l => Layout.HasCorridor(graph.Nodes[l.First].Cell, l.Side));
            HashSet<int> ambushLinks = ChooseAmbushLinks(longLinks, layoutSeed);
            int longIndex = 0;
            for (int index = 0; index < links.Count; index++)
            {
                var (first, side, second) = links[index];
                Vector2Int cellA = graph.Nodes[first].Cell, cellB = graph.Nodes[second].Cell;
                Vector3 a = Layout.Position(cellA), b = Layout.Position(cellB);
                Vector2Int step = DoorLayout.Steps[side];
                Vector3 direction = new Vector3(step.x, 0, step.y);
                Vector3 world = generatedRoot.TransformDirection(direction);
                float reachA = rooms[first].Reach(world), reachB = rooms[second].Reach(-world);
                bool northSouth = side == 0 || side == 2;
                float halfA = (northSouth ? Layout.CellSize(cellA).y : Layout.CellSize(cellA).x) * .5f;
                float halfB = (northSouth ? Layout.CellSize(cellB).y : Layout.CellSize(cellB).x) * .5f;
                // The link runs along the doorways' line, which may lie off the cells' middle; the rooms' walls
                // are measured from their own roots, which a prefab may have moved.
                Vector3 across = new Vector3(Mathf.Abs(step.y), 0, Mathf.Abs(step.x));
                Vector3 line = across * (Vector3.Dot(a, across) + shifts[first, side]);
                Vector3 At(float along) => line + direction * along;
                float wallA = Vector3.Dot(rooms[first].transform.localPosition, direction) + reachA;
                float wallB = Vector3.Dot(rooms[second].transform.localPosition, direction) - reachB;
                float edgeA = Vector3.Dot(a, direction) + halfA, edgeB = Vector3.Dot(b, direction) - halfB;
                if (!Layout.HasCorridor(cellA, side))
                {
                    Stub(result, connects, first, second, side, At(wallA), At(wallB));
                    continue;
                }
                int linkIndex = longIndex++;
                Stub(result, connects, first, second, side, At(wallA), At(edgeA));
                Stub(result, connects, first, second, side, At(edgeB), At(wallB));
                Vector3 start = At(edgeA);
                var arrangement = new System.Random(unchecked(layoutSeed * 971 + linkIndex * 257));
                int ambushSegment = ambushLinks.Contains(linkIndex) ? arrangement.Next(1, count + 1) : 0;
                bool mirror = arrangement.Next(2) == 1;
                for (int segment = 1; segment <= count; segment++)
                {
                    bool ambush = segment == ambushSegment;
                    RoomTemplate corridor = CreateRoomInstance(ambush ? corridorAmbushPrefab : corridorPrefab);
                    corridor.transform.localPosition = start + direction * (catalog.roomSize * (segment - .5f));
                    corridor.transform.localRotation = Quaternion.Euler(0, side * 90 + (ambush && mirror ? 180 : 0), 0);
                    corridor.name = $"Corridor {first + 1:00}-{second + 1:00} / {segment}";
                    corridor.area = CorridorArea;
                    result.Add(corridor);
                    connects.Add((first, second));
                }
            }
            return result;
        }

        // A corridor module's walkway between its walls, before stretching: as wide as its floor slab.
        private Rect CorridorArea
        {
            get
            {
                float width = 6.4f;
                foreach (var name in new[] { "Tile", "Floor" })
                {
                    var floor = corridorPrefab ? corridorPrefab.transform.Find(name) : null;
                    if (floor) { width = floor.localScale.x; break; }
                }
                float length = catalog.roomSize;
                return new Rect(-width * .5f, -length * .5f, width, length);
            }
        }

        // A corridor piece from one point to another along a link, stretched to the length; none if they meet.
        private void Stub(List<RoomTemplate> result, List<(int First, int Second)> connects, int first, int second,
            int side, Vector3 from, Vector3 to)
        {
            float length = Vector3.Distance(from, to);
            if (length < .05f) return;
            // Built to length, not a corridor module squeezed to fit: a squeezed gateway closes the way.
            float width = CorridorArea.width;
            RoomTemplate stub = HallBuilder.Build(generatedRoot, (from + to) * .5f,
                new[] { new Rect(-width * .5f, -length * .5f, width, length) }, new List<(int side, float offset)>(),
                DoorMask.North | DoorMask.South, linkMaterials ?? HallBuilder.Materials.From(corridorPrefab), "Corridor");
            stub.transform.localRotation = Quaternion.Euler(0, side * 90, 0);
            stub.name = $"Link {first + 1:00}-{second + 1:00}";
            result.Add(stub);
            connects.Add((first, second));
        }

        private HashSet<int> ChooseAmbushLinks(List<(int First, int Side, int Second)> links, int layoutSeed)
        {
            var selected = new HashSet<int>();
            if (corridorAmbushPrefab == null || corridorAmbushCount <= 0) return selected;

            var candidates = new List<int>(links.Count);
            for (int index = 0; index < links.Count; index++)
                if (bunkerSector == 0 || links[index].First != 0) candidates.Add(index);
            int budget = bunkerSector > 0 ? Mathf.Min(corridorAmbushCount, Threat.Doorways) : corridorAmbushCount;
            var random = new System.Random(layoutSeed ^ 0x37B81C);
            for (int index = 0; index < Mathf.Min(budget, candidates.Count); index++)
            {
                int next = random.Next(index, candidates.Count);
                (candidates[index], candidates[next]) = (candidates[next], candidates[index]);
                selected.Add(candidates[index]);
            }
            return selected;
        }

        private RoomTemplate CreateRoomInstance(GameObject prefab)
        {
#if UNITY_EDITOR
            // Keep prefab links intact when generating a preview in the editor.
            if (!Application.isPlaying)
            {
                var instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, generatedRoot);
                return instance.GetComponent<RoomTemplate>();
            }
#endif
            return Instantiate(prefab, generatedRoot).GetComponent<RoomTemplate>();
        }

        public void Clear()
        {
            if (Current != null) EchoCulling.ClearLevel();
            navigation.Dispose();
            bakedRadius = 0f;
            if (generatedRoot != null)
            {
                generatedRoot.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(generatedRoot.gameObject);
                else DestroyImmediate(generatedRoot.gameObject);
            }
            generatedRoot = null;
            Current = null;
            Layout = null;
        }
    }
}
