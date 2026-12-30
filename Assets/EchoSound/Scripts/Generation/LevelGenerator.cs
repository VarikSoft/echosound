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
        [Range(0, .5f)] public float holeChance = .22f;
        [Tooltip("Share of rooms paired with a neighbour into one long hall, the wall between them taken out.")]
        [Range(0, 1)] public float hallChance = .3f;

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
            List<RoomCatalog.Match> selectedRooms = SelectPrefabs(graph, newSeed);
            var layout = new CorridorLayout(graph, newSeed, catalog.roomSize,
                corridorPrefab != null ? corridorModulesPerConnection : 0, longCorridorFraction);

            // Validate and select prefabs before removing the previous level.
            Clear();
            Layout = layout;
            seed = newSeed;
            generatedRoot = new GameObject("Generated rooms [seed " + seed + "]").transform;
            generatedRoot.SetParent(transform, false);

            var placedRooms = new List<RoomTemplate>();
            for (int index = 0; index < graph.Nodes.Count; index++)
            {
                RoomTemplate room = CreateRoomInstance(selectedRooms[index].Prefab);
                Vector2Int cell = graph.Nodes[index].Cell;
                room.transform.localPosition = Layout.Position(cell);
                room.transform.localRotation = Quaternion.Euler(0, selectedRooms[index].Turns * 90, 0);
                room.name = $"{index + 1:00} {room.displayName}";
                placedRooms.Add(room);
            }

            var corridorRooms = new List<(int First, int Second)>();
            List<RoomTemplate> corridors = PlaceCorridors(graph, newSeed, corridorRooms);
            Current = new GeneratedLevel(graph, placedRooms, corridors, corridorRooms);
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
                    if (other > i) links.Add((i, side, other));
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
                var cell = new EchoCulling.Cell(module.transform.position, module.footprint);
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
                    var room = placedRooms[rooms[i]];
                    if (mimicPrefab && i == (prefab ? 1 : 0)) PlaceEnemy(mimicPrefab, room, "Mimic");
                    else if (prefab) PlaceEnemy(prefab, room, $"Stalker_{++stalkers:00}");
                }
                return;
            }

            var candidates = new List<int>();
            for (int i = Mathf.Max(1, minMonsterRoomIndex); i < placedRooms.Count; i++) candidates.Add(i);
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

        private List<RoomCatalog.Match> SelectPrefabs(RoomGraph graph, int layoutSeed)
        {
            // Separate random state keeps prefab selection independent of layout construction.
            var random = new System.Random(layoutSeed);
            if (!UsesFixedRooms) return PickRandomRooms(graph, random);

            List<RoomCatalog.Match> result = FitFixedRooms(graph);
            LevelReachability.MakeEveryRoomReachable(graph, result, null, random);
            return result;
        }

        private List<RoomCatalog.Match> PickRandomRooms(RoomGraph graph, System.Random random)
        {
            var result = new List<RoomCatalog.Match>();
            var prefabUseCounts = new Dictionary<GameObject, int>();
            foreach (RoomGraph.Node node in graph.Nodes)
            {
                int roomIndex = result.Count;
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

        // connects receives, for each placed segment, the indices of the two rooms it joins.
        private List<RoomTemplate> PlaceCorridors(RoomGraph graph, int layoutSeed, List<(int First, int Second)> connects)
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
                    if (!Layout.HasCorridor(node.Cell, side)) continue;
                    links.Add((roomIndex, side, neighbour));
                }
            }

            HashSet<int> ambushLinks = ChooseAmbushLinks(links, layoutSeed);
            for (int index = 0; index < links.Count; index++)
            {
                var (first, side, second) = links[index];
                Vector3 start = Layout.Position(graph.Nodes[first].Cell);
                Vector2Int step = DoorLayout.Steps[side];
                Vector3 direction = new Vector3(step.x, 0, step.y);
                var arrangement = new System.Random(unchecked(layoutSeed * 971 + index * 257));
                int ambushSegment = ambushLinks.Contains(index) ? arrangement.Next(1, count + 1) : 0;
                bool mirror = arrangement.Next(2) == 1;
                for (int segment = 1; segment <= count; segment++)
                {
                    bool ambush = segment == ambushSegment;
                    RoomTemplate corridor = CreateRoomInstance(ambush ? corridorAmbushPrefab : corridorPrefab);
                    corridor.transform.localPosition = start + direction * (catalog.roomSize * segment);
                    corridor.transform.localRotation = Quaternion.Euler(0, side * 90 + (ambush && mirror ? 180 : 0), 0);
                    corridor.name = $"Corridor {first + 1:00}-{second + 1:00} / {segment}";
                    result.Add(corridor);
                    connects.Add((first, second));
                }
            }
            return result;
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
