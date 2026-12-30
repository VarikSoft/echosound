using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using EchoSound.Generation;
using EchoSound.Interaction;
using EchoSound.Puzzles;
using EchoSound.Rooms;

namespace EchoSound.Editor.Tests
{
    /// <summary>Layout checks and physical traversal checks, kept outside runtime code.</summary>
    public static class GenerationChecks
    {
        [MenuItem("EchoSound/Checks/Validate 1000 layouts")]
        public static void ValidateLayouts()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoomCatalog>("Assets/EchoSound/Settings/DefaultRooms.asset");
            catalog.ValidateOrThrow();

            for (int seed = -500; seed < 500; seed++)
            {
                int count = 2 + Math.Abs(seed) % 63;
                float loopChance = Math.Abs(seed) % 3 * 0.5f;
                // Every other layout leaves holes in the grid, as patrol floors do.
                float holes = seed % 2 == 0 ? .3f : 0;
                var graph = new RoomGraph(seed, count, loopChance, false, holes);
                var repeated = new RoomGraph(seed, count, loopChance, false, holes);
                foreach (var node in graph.Nodes) Require(!graph.Holes.Contains(node.Cell), "Room in a hole.");
                int[] distances = graph.Distances();
                Require(graph.Nodes.Count == count, "Wrong room count.");

                for (int index = 0; index < count; index++)
                {
                    RoomGraph.Node node = graph.Nodes[index];
                    Require(distances[index] >= 0, "Disconnected room.");
                    Require(node.Cell == repeated.Nodes[index].Cell && node.Doors == repeated.Nodes[index].Doors, "Non-deterministic layout.");

                    RoomCatalog.Match match = catalog.Pick(node.Doors, new System.Random(seed));
                    DoorMask prefabDoors = match.Prefab.GetComponent<RoomTemplate>().Doors;
                    Require(DoorLayout.Rotate(prefabDoors, match.Turns) == node.Doors, "Incorrect prefab rotation.");

                    for (int side = 0; side < 4; side++)
                    {
                        if ((node.Doors & DoorLayout.Bit(side)) == 0) continue;
                        Require(graph.Index.TryGetValue(node.Cell + DoorLayout.Steps[side], out int neighbour), "Door opens into empty space.");
                        Require((graph.Nodes[neighbour].Doors & DoorLayout.Bit(DoorLayout.Opposite(side))) != 0, "Door has no matching neighbour.");
                    }
                }
            }
            Debug.Log("Generation checks: 1000 layouts passed.");
        }

        [MenuItem("EchoSound/Checks/Validate sector spawns")]
        public static void ValidateSectorSpawns()
        {
            const float size = 18f;
            for (int sector = 2; sector <= 6; sector++)
            {
                var previous = SectorThreat.ForSector(sector - 1);
                var current = SectorThreat.ForSector(sector);
                Require(current.MimicAttackChance > previous.MimicAttackChance && current.MimicAttackChance < 1f,
                    $"B{sector} should raise the chance of an ambush without guaranteeing it.");
                Require(current.MinimumDoors >= 2 && current.MinimumDoors <= previous.MinimumDoors &&
                    current.Guards <= current.Monsters - 1, $"Invalid starting distances or guards on B{sector}.");
            }
            for (int seed = -500; seed < 500; seed++)
            {
                var graph = new RoomGraph(seed, 32, .35f, true);
                var layout = new CorridorLayout(graph, seed, size, 2, .31f);
                int[] distance = graph.Distances();
                float Gap(int room) => (layout.Position(graph.Nodes[room].Cell) -
                    layout.Position(graph.Nodes[0].Cell)).sqrMagnitude;
                int farthest = 0;
                for (int i = 1; i < distance.Length; i++)
                    if (Gap(i) >= 4 * size * size) farthest = Mathf.Max(farthest, distance[i]);

                for (int sector = 1; sector <= 6; sector++)
                {
                    var threat = SectorThreat.ForSector(sector);
                    var rooms = threat.SpawnRooms(graph, layout, size, seed);
                    var repeat = threat.SpawnRooms(graph, layout, size, seed);
                    Require(rooms.Count == sector && new HashSet<int>(rooms).Count == sector,
                        $"B{sector} seed {seed} has an incorrect roster.");
                    if (sector == 1)
                        Require(distance[rooms[0]] == farthest && threat.Guards == 0 && threat.Doorways == 0,
                            "Easy needs one distant patrol with no extra doorway encounters.");
                    int preferred = 0;
                    for (int i = 1; i < distance.Length; i++)
                        if (distance[i] >= threat.MinimumDoors && Gap(i) >= 4 * size * size) preferred++;
                    Require(rooms.FindAll(room => distance[room] >= threat.MinimumDoors).Count == Mathf.Min(preferred, sector),
                        $"B{sector} seed {seed} ignored available distant rooms.");
                    for (int i = 0; i < rooms.Count; i++)
                    {
                        Require(rooms[i] == repeat[i], "Spawn choices must be repeatable.");
                        Require(distance[rooms[i]] >= 2 && Gap(rooms[i]) >= 4 * size * size,
                            $"B{sector} seed {seed} placed a monster too close to the lift.");
                    }
                }
            }
            foreach (int sector in new[] { 1, 6 })
            {
                var chain = RoomGraph.Chain(2);
                var tiny = new CorridorLayout(chain, 5, size, 0, 0);
                Require(SectorThreat.ForSector(sector).SpawnRooms(chain, tiny, size, 5).Count == 0,
                    "A tiny map must keep the only exit safe.");
            }
            Debug.Log("Sector checks passed on all six sectors across 1000 layouts.");
        }

        [MenuItem("EchoSound/Checks/Validate prefab walkways")]
        public static void ValidatePrefabs()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoomCatalog>("Assets/EchoSound/Settings/DefaultRooms.asset");
            catalog.ValidateOrThrow();
            foreach (RoomCatalog.Entry entry in catalog.rooms)
            {
                // Use an isolated physics scene so objects in the user's scene cannot affect results.
                var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
                try
                {
                    GameObject instance = UnityEngine.Object.Instantiate(entry.prefab);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, scene);
                    instance.transform.position = Vector3.zero;
                    Physics.SyncTransforms();
                    var room = instance.GetComponent<RoomTemplate>();
                    if (AssetDatabase.GetAssetPath(entry.prefab).StartsWith("Assets/EchoSound/Prefabs/Pelagic/", StringComparison.Ordinal))
                        CheckGrounding(room, scene.GetPhysicsScene());
                    var movers = instance.GetComponentsInChildren<SignalMover>();
                    var locks = instance.GetComponentsInChildren<DoorLock>();
                    // Some mechanisms close a passage when switched on, such as the mutual gate's barrier,
                    // so a door or marker reached with the mechanisms at rest counts as reachable.
                    var reachedAtRest = new HashSet<Component>();
                    if (movers.Length > 0 || locks.Length > 0)
                    {
                        CheckWalkways(room, scene.GetPhysicsScene(), beforeUnlock: true, reachedHere: reachedAtRest);
                        // Pose the preview clone at the end of the mechanisms' travel.
                        // Edit mode doesn't run the animation or the signal graph.
                        foreach (var mover in movers)
                        {
                            Require(mover.Input != null, room.name + ": disconnected mover " + mover.name);
                            var target = mover.target != null ? mover.target : mover.transform;
                            target.localPosition += mover.onOffset;
                            target.localRotation *= Quaternion.Euler(mover.onRotation);
                        }
                        foreach (var gate in locks)
                        {
                            var door = gate.door != null ? gate.door : gate.GetComponent<Door>();
                            Require(gate.Input != null && door != null && door.panel != null,
                                room.name + ": incomplete door lock " + gate.name);
                            if (gate.driveDoor) door.panel.localPosition = new Vector3(door.width, door.height * .5f, 0);
                        }
                        Physics.SyncTransforms();
                    }
                    CheckWalkways(room, scene.GetPhysicsScene(), alreadyReached: reachedAtRest);
                }
                finally
                {
                    UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                }
            }
            Debug.Log("Generation checks: every prefab anchor connects to every doorway, including pit walkways.");
        }

        // Freestanding Pelagic models have their origin at the base. Check both
        // feet of an arch separately, since a centre ray would miss unsupported legs.
        internal static void CheckGrounding(RoomTemplate room, PhysicsScene physics)
        {
            const string kit = "Assets/EchoSound/Geometry/Pelagic.fbx";
            foreach (var filter in room.GetComponentsInChildren<MeshFilter>())
            {
                var prop = filter.transform;
                var mesh = filter.sharedMesh;
                // The tentacle has a disabled renderer and creates its mesh at runtime.
                if (!mesh && filter.TryGetComponent(out MeshRenderer renderer) && !renderer.enabled) continue;
                Require(mesh != null, room.name + ": missing mesh on " + prop.name);
                if (AssetDatabase.GetAssetPath(mesh) != kit) continue;
                // Railings and mirror feet are nested under their mechanisms.
                if (prop.parent != room.transform && mesh.name != "Baluster" && mesh.name != "Lens") continue;
                var bottom = prop.TransformPoint(Vector3.up * mesh.bounds.min.y);
                Require(Mathf.Abs(bottom.y - room.transform.position.y) < .03f,
                    room.name + ": misplaced base on " + prop.name);
                if (mesh.name == "Baleen")
                {
                    var legs = prop.GetComponents<BoxCollider>();
                    Require(legs.Length == 2, room.name + ": incomplete arch.");
                    foreach (var leg in legs)
                        CheckFoot(prop, prop.TransformPoint(new Vector3(leg.center.x, 0, leg.center.z)));
                }
                else if (mesh.name == "Baluster")
                {
                    // Distances to the two post centres in Pelagic.blend, before span scaling.
                    CheckFoot(prop, prop.TransformPoint(Vector3.left * 1.412f));
                    CheckFoot(prop, prop.TransformPoint(Vector3.right * 1.412f));
                }
                else CheckFoot(prop, bottom);
            }

            void CheckFoot(Transform prop, Vector3 foot)
            {
                bool supported = physics.Raycast(foot + Vector3.up * .06f, Vector3.down, out var hit, .12f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                Require(supported && hit.normal.y > .9f && !hit.transform.IsChildOf(prop),
                    room.name + ": unsupported " + prop.name + " at " + foot);
            }
        }

        private static void CheckWalkways(RoomTemplate room, PhysicsScene physics, bool beforeUnlock = false,
            ISet<Component> reachedHere = null, ISet<Component> alreadyReached = null)
        {
            if (room.displayName == "Bridge" || room.displayName == "PitWalkways" || room.displayName == "Zigzag" ||
                room.displayName == "BrokenWalkways" || room.displayName == "ObservationGallery")
            {
                Vector3 pitProbe = room.displayName == "Bridge" ? new Vector3(3, 1, 0) :
                    room.displayName == "ObservationGallery" ? new Vector3(6, 1, 6) : Vector3.up;
                Require(physics.Raycast(pitProbe, Vector3.down, out RaycastHit hit, 100) && hit.point.y < -60,
                    room.name + ": expected a physical pit below the walkways.");
            }
            if (room.transform.Find("Sounding shaft") != null)
            {
                var opening = room.displayName switch
                {
                    "Caldera" => Vector3.up,
                    "Terrace" => new Vector3(6, 1, 5),
                    "Fathoms" => new Vector3(-5, 1, 2),
                    _ => new Vector3(6, 1, 1)
                };
                Require(physics.Raycast(opening, Vector3.down, out var bed, 75f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) && Mathf.Abs(bed.point.y + 72) < .02f,
                    room.name + ": the shaft is covered or missing its bed.");
            }
            const float spacing = 0.5f;
            float first = -room.footprint / 2 + spacing;
            int size = Mathf.RoundToInt(room.footprint / spacing) - 1;
            var walkable = new bool[size, size];
            var reached = new bool[size, size];
            var overlaps = new Collider[8];

            for (int x = 0; x < size; x++)
            {
                for (int z = 0; z < size; z++)
                {
                    Vector3 point = new Vector3(first + x * spacing, 0, first + z * spacing);
                    // Interaction triggers neither block the player nor support them over a pit.
                    bool hasFloor = physics.Raycast(point + Vector3.up * 0.3f, Vector3.down, out _, 0.6f,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    // The capsule starts at the player's step height (0.25 m): low plates are climbed, not walls.
                    int obstacles = physics.OverlapCapsule(point + Vector3.up * 0.55f,
                        point + Vector3.up * 1.45f, 0.3f, overlaps, Physics.AllLayers, QueryTriggerInteraction.Ignore);
                    walkable[x, z] = hasFloor && obstacles == 0;
                }
            }

            Vector2Int ToGrid(Vector3 point) => new Vector2Int(
                Mathf.RoundToInt((point.x - first) / spacing), Mathf.RoundToInt((point.z - first) / spacing));
            Vector2Int start = ToGrid(room.AnchorPosition);
            Require(start.x >= 0 && start.y >= 0 && start.x < size && start.y < size, room.name + ": anchor outside footprint.");
            Require(walkable[start.x, start.y], room.name + ": anchor has no safe floor.");
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            reached[start.x, start.y] = true;

            while (queue.Count > 0)
            {
                Vector2Int current = queue.Dequeue();
                foreach (Vector2Int step in DoorLayout.Steps)
                {
                    Vector2Int next = current + step;
                    if (next.x < 0 || next.y < 0 || next.x >= size || next.y >= size) continue;
                    if (reached[next.x, next.y] || !walkable[next.x, next.y]) continue;
                    reached[next.x, next.y] = true;
                    queue.Enqueue(next);
                }
            }

            foreach (RoomDoor door in room.GetComponentsInChildren<RoomDoor>())
            {
                Vector3 insideDoor = DoorLayout.Position(door.side, room.footprint - 1);
                Vector2Int cell = ToGrid(insideDoor);
                if (reached[cell.x, cell.y]) reachedHere?.Add(door);
                if (beforeUnlock && room.hasEntrance && door.side != room.entrance) continue;
                Require(reached[cell.x, cell.y] || alreadyReached != null && alreadyReached.Contains(door),
                    room.name + ": unreachable door " + door.side);
            }

            // Planned interaction and encounter locations must also be accessible on foot.
            foreach (RoomMarker marker in room.GetComponentsInChildren<RoomMarker>())
            {
                Vector2Int cell = ToGrid(marker.transform.position);
                Require(cell.x >= 0 && cell.y >= 0 && cell.x < size && cell.y < size,
                    room.name + ": marker outside the room: " + marker.name);
                if (reached[cell.x, cell.y]) reachedHere?.Add(marker);
                if (beforeUnlock && marker.kind == RoomMarkerKind.Reward) continue;
                Require(reached[cell.x, cell.y] || alreadyReached != null && alreadyReached.Contains(marker),
                    room.name + ": unreachable marker: " + marker.name);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
