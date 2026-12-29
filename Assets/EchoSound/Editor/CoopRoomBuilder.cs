using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Puzzles;
using EchoSound.Rooms;
using EchoSound.Sound;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace EchoSound.Editor
{
    /// <summary>
    /// Builds the two-player puzzle rooms from the shells of existing rooms and adds them to the default catalog.
    /// Running it again rebuilds the prefabs in place, keeping their GUIDs.
    /// </summary>
    public static class CoopRoomBuilder
    {
        private const string RoomFolder = "Assets/EchoSound/Prefabs/Rooms/";
        private const string MaterialFolder = "Assets/EchoSound/Materials/MVP/";
        private const string CatalogPath = "Assets/EchoSound/Settings/DefaultRooms.asset";
        private const string TestScenePath = "Assets/EchoSound/Scenes/CompanionTest2.unity";
        private const string RattleCuePath = "Assets/EchoSound/Settings/Audio/SoundCues/Footsteps/Impact_Metal.asset";
        private const float WallHeight = 3.75f;
        private const int IgnoreRaycastLayer = 2;

        private static Material wall, treadplate, hazard, teal, violet, steel, graphite;
        private static Scene scene;

        [MenuItem("EchoSound/Build co-op rooms")]
        public static void BuildAll()
        {
            wall = LoadMaterial("Concrete panels");
            treadplate = LoadMaterial("Worn steel treadplate");
            hazard = LoadMaterial("Worn hazard paint");
            teal = LoadMaterial("Teal paint");
            violet = LoadMaterial("Violet paint");
            steel = LoadMaterial("Brushed steel");
            graphite = LoadMaterial("Graphite steel");

            scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var built = new List<GameObject>
                {
                    MutualGate(),
                    LaserRelay(),
                    DrainLure(),
                    SyncLevers(),
                    SplitKeypad(),
                    HeldBridge()
                };
                AddToCatalog(built);
                AssetDatabase.SaveAssets();
                AddToTestScene(built);
                Debug.Log($"Built {built.Count} co-op rooms in {RoomFolder}.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        // Idea 1. A gate in a wall opens only while someone stands on a plate. Plates on both sides:
        // first one player holds it for the other, then the other holds it from the far side.
        private static GameObject MutualGate()
        {
            GameObject room = Shell("Room_TwinSwitch", "Mutual gate");
            Transform puzzle = Group(room, "Puzzle - mutual gate");

            Wall(puzzle, "Partition west", -9, -1.1f, 0);
            Wall(puzzle, "Partition east", 1.1f, 9, 0);

            Signal south = Plate(puzzle, "Gate plate south", new Vector3(-6.5f, 0, -6.5f), "gate_plate_south", "south half, far west corner");
            Signal north = Plate(puzzle, "Gate plate north", new Vector3(6.5f, 0, 6.5f), "gate_plate_north", "north half, far east corner");
            Signal gate = Gate(puzzle, "Gate control", SignalGate.Rule.Any, false, south, north);
            // The barrier rests open inside the east wall, so the prefab's walkways stay connected,
            // and closes whenever no plate is held. Odd(always on, gate) is "not gate".
            Signal closed = Gate(puzzle, "Gate closed", SignalGate.Rule.Odd, false, AlwaysOn(puzzle), gate);

            GameObject barrier = Box(puzzle, "Gate barrier", new Vector3(2.3f, WallHeight / 2, 0), new Vector3(2.2f, WallHeight, 0.3f), hazard);
            Mover(barrier, closed, new Vector3(-2.3f, 0, 0), Vector3.zero, 0.45f);
            // The NavMesh is baked once per level; carving follows the moving barrier.
            var obstacle = barrier.AddComponent<NavMeshObstacle>();
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
            obstacle.size = Vector3.one;
            Lamp(puzzle, "Gate lamp south", new Vector3(-1.5f, 3f, -0.25f), gate);
            Lamp(puzzle, "Gate lamp north", new Vector3(-1.5f, 3f, 0.25f), gate);

            Signal exit = Gate(puzzle, "Exit lock", SignalGate.Rule.Any, true, north);
            Lamp(puzzle, "Exit lamp", new Vector3(2.8f, 2.8f, 8.55f), exit);
            Record(puzzle, "Gate note", new Vector3(-3.5f, 1.4f, -0.25f), 180, "Gate notice",
                "The gate stays open only while a plate is held. One plate on each side. Nobody gets through alone.");
            return Save(room, "Room_MutualGate", exit);
        }

        // Idea 2. The laser runs only while a plate in the south half is held.
        // One holds the key and watches the beam, the other turns the far mirror.
        private static GameObject LaserRelay()
        {
            GameObject room = Shell("Room_TwinSwitch", "Laser relay");
            Transform puzzle = Group(room, "Puzzle - laser relay");

            Wall(puzzle, "Partition west", -9, -1.5f, 0);
            Wall(puzzle, "Partition middle", 1.5f, 4.4f, 0);
            Box(puzzle, "Partition window sill", new Vector3(5, 0.4f, 0), new Vector3(1.2f, 0.8f, 0.4f), wall);
            Box(puzzle, "Partition window lintel", new Vector3(5, 2.675f, 0), new Vector3(1.2f, 2.15f, 0.4f), wall);
            Box(puzzle, "Window frame", new Vector3(5, 1.2f, 0), new Vector3(1.3f, 0.06f, 0.45f), hazard, false);
            Wall(puzzle, "Partition east", 5.6f, 9, 0);

            Signal key = Plate(puzzle, "Laser key plate", new Vector3(-6.5f, 0, -7.4f), "laser_key_plate", "south half, west corner by the emitter");
            GameObject emitter = Box(puzzle, "Laser emitter", new Vector3(-8.4f, 1.2f, -5), Vector3.one * 0.3f, graphite);
            emitter.transform.rotation = Quaternion.Euler(0, 90, 0);
            var laser = emitter.AddComponent<LaserEmitter>();
            laser.power = key;

            Mirror(puzzle, "Mirror south", new Vector3(5, 0, -5), 0, null, "relay_mirror_south", "south half, by the window");
            Mirror(puzzle, "Mirror north", new Vector3(5, 0, 5), 90, null, "relay_mirror_north", "north half, by the window");

            GameObject receiverBox = Box(puzzle, "Laser receiver", new Vector3(-8.4f, 1.2f, 5), new Vector3(0.3f, 0.5f, 0.5f), violet);
            var receiver = receiverBox.AddComponent<LaserReceiver>();
            Lamp(receiverBox, receiver.Output);

            Lamp(puzzle, "Laser power lamp", new Vector3(5, 2.2f, 0.25f), key);
            Signal exit = Gate(puzzle, "Exit lock", SignalGate.Rule.All, true, receiver.Output);
            Lamp(puzzle, "Exit lamp", new Vector3(2.8f, 2.8f, 8.55f), exit);
            Record(puzzle, "Laser note", new Vector3(-8.55f, 1.4f, -7.4f), 90, "Laser relay",
                "The beam is live only while the key plate is held. " +
                "Guide the beam to the receiver on the north wall.");
            return Save(room, "Room_LaserRelay", exit);
        }

        // Idea 3. The only way north runs past the drain creature. A loose grate rattles the pump next to it
        // while someone stands on the grate: one makes noise, the other walks past. Grates on both sides.
        private static GameObject DrainLure()
        {
            GameObject room = Shell("Room_ContainmentDrain", "Drain lure");
            RemoveNamed(room, "Drain cutoff station");
            Transform puzzle = Group(room, "Puzzle - drain lure");

            // The passage runs over the trap's detection space. A grille closes the gap up to the pump;
            // it ignores raycasts, so the creature can still reach into the passage.
            Wall(puzzle, "Partition west", -9, -0.7f, 0);
            GameObject grille = Box(puzzle, "Intake grille", new Vector3(2.925f, WallHeight / 2, 0), new Vector3(2.45f, WallHeight, 0.12f), graphite);
            grille.layer = IgnoreRaycastLayer;
            var obstacle = grille.AddComponent<NavMeshObstacle>();
            obstacle.carving = true;
            obstacle.size = Vector3.one;
            Wall(puzzle, "Partition east", 5.7f, 9, 0);

            Signal south = Plate(puzzle, "Rattling grate south", new Vector3(-6.5f, 0, -6.5f), "lure_grate_south", "south half, west corner");
            Signal north = Plate(puzzle, "Rattling grate north", new Vector3(-6.5f, 0, 6.5f), "lure_grate_north", "north half, west corner");
            Signal distracted = Gate(puzzle, "Creature distracted", SignalGate.Rule.Any, false, south, north);
            PumpRattle(room, distracted);

            var trap = new SerializedObject(room.GetComponent<TentacleTrap>());
            trap.FindProperty("cutoff").objectReferenceValue = distracted;
            trap.FindProperty("baseChance").floatValue = 1;
            trap.ApplyModifiedPropertiesWithoutUndo();

            Lamp(puzzle, "Passage lamp south", new Vector3(-1f, 2.6f, -0.25f), distracted);
            Lamp(puzzle, "Passage lamp north", new Vector3(-1f, 2.6f, 0.25f), distracted);
            Signal exit = Gate(puzzle, "Exit lock", SignalGate.Rule.Any, true, north);
            Lamp(puzzle, "Exit lamp", new Vector3(2.8f, 2.8f, 8.55f), exit);
            Record(puzzle, "Lure note", new Vector3(-3.5f, 1.4f, -0.25f), 180, "Maintenance log",
                "It goes for the loudest thing in the room. Stand on a loose grate and the pump by the drain rattles. " +
                "While it rattles, the thing in the drain ignores the passage.");

            var template = room.GetComponent<RoomTemplate>();
            template.hasEntrance = true;
            template.entrance = DoorSide.South;
            return Save(room, "Room_DrainLure", exit);
        }

        // Idea 4. Two levers far apart that spring back almost at once. They must be pulled together, on a count.
        private static GameObject SyncLevers()
        {
            GameObject room = Shell("Room_TwinSwitch", "Synchronised levers");
            Transform puzzle = Group(room, "Puzzle - synchronised levers");

            Box(puzzle, "Divider", new Vector3(0, WallHeight / 2, 1.5f), new Vector3(0.4f, WallHeight, 9), wall);
            Signal west = Lever(puzzle, "Relay lever west", new Vector3(-7.5f, 0, 2), 90, 0.6f, "sync_lever_west", "west half, by the west wall");
            Signal east = Lever(puzzle, "Relay lever east", new Vector3(7.5f, 0, 2), -90, 0.6f, "sync_lever_east", "east half, by the east wall");
            Lamp(puzzle, "Lever lamp west", new Vector3(-8.5f, 2.2f, 2), west);
            Lamp(puzzle, "Lever lamp east", new Vector3(8.5f, 2.2f, 2), east);

            Signal exit = Gate(puzzle, "Exit lock", SignalGate.Rule.All, true, west, east);
            Lamp(puzzle, "Exit lamp", new Vector3(2.8f, 2.8f, 8.55f), exit);
            Record(puzzle, "Relay note", new Vector3(-0.25f, 1.4f, -2.5f), -90, "Relay test",
                "Both relay levers spring back in under a second. Throw them in the same moment: count down together.");
            return Save(room, "Room_SyncLevers", exit);
        }

        // Idea 5. A keypad in one half, its code on a screen in the other. The screen has power only while
        // someone stands at the keypad, and a wrong button makes a new code: one reads, the other types.
        private static GameObject SplitKeypad()
        {
            GameObject room = Shell("Room_TwinSwitch", "Split keypad");
            Transform puzzle = Group(room, "Puzzle - split keypad");

            Box(puzzle, "Divider", new Vector3(0, WallHeight / 2, 1.5f), new Vector3(0.4f, WallHeight, 9), wall);
            Signal standing = Plate(puzzle, "Keypad plate", new Vector3(-6.9f, 0, 3), "keypad_plate", "west half, in front of the keypad",
                new Vector2(1.4f, 4.8f));

            var buttons = new List<Object>();
            for (int number = 1; number <= 4; number++)
            {
                float z = 1.2f + (number - 1) * 1.2f;
                buttons.Add(Button(puzzle, $"Keypad button {number}", new Vector3(-8.2f, 0, z), 90, 0.3f,
                    $"keypad_{number}", $"keypad on the west wall, button {number} counting from the south"));
                for (int dot = 0; dot < number; dot++)
                    Box(puzzle, $"Button {number} mark", new Vector3(-8.5f, 1.35f, z - 0.15f + dot * 0.1f), new Vector3(0.02f, 0.05f, 0.05f), hazard, false);
            }

            GameObject keypad = new GameObject("Keypad");
            Place(keypad, puzzle, new Vector3(-8.2f, 0, 3));
            keypad.AddComponent<Signal>();
            var sequence = keypad.AddComponent<ButtonSequence>();

            RoomRecord screen = Record(puzzle, "Code screen", new Vector3(8.5f, 1.5f, 3), -90, "Code screen", "");
            var screenFields = new SerializedObject(screen);
            screenFields.FindProperty("power").objectReferenceValue = standing;
            screenFields.FindProperty("unpoweredEntry").stringValue = "The screen is dark. It only has power while someone stands at the keypad.";
            screenFields.ApplyModifiedPropertiesWithoutUndo();
            Box(puzzle, "Screen bezel", new Vector3(8.58f, 1.5f, 3), new Vector3(0.05f, 0.7f, 1.1f), graphite, false);

            var fields = new SerializedObject(sequence);
            SetList(fields.FindProperty("buttons"), buttons);
            fields.FindProperty("display").objectReferenceValue = screen;
            fields.ApplyModifiedPropertiesWithoutUndo();

            Signal exit = keypad.GetComponent<Signal>();
            Lamp(puzzle, "Keypad lamp", new Vector3(-8.5f, 2.2f, 3), exit);
            Lamp(puzzle, "Exit lamp", new Vector3(2.8f, 2.8f, 8.55f), exit);
            Record(puzzle, "Keypad note", new Vector3(-8.55f, 1.4f, 5.6f), 90, "Keypad",
                "Buttons are numbered 1 to 4 from the south. The code is on the screen across the room.");
            return Save(room, "Room_SplitKeypad", exit);
        }

        // Idea 6. The bridge swings into place while a plate on the near side is held. The first across
        // pulls the lever on the far side, which keeps the bridge in place for the one who held it.
        private static GameObject HeldBridge()
        {
            GameObject room = Shell("Room_SwingBridge", "Held bridge");
            RemoveNamed(room, "Lever 1");
            Transform puzzle = room.transform.Find("Puzzle - swing bridge");

            Signal plate = Plate(puzzle, "Bridge plate south", new Vector3(-5, 0, -7.5f), "bridge_plate_south", "south landing, west side");
            Signal lever = Lever(puzzle, "Bridge lever north", new Vector3(4.5f, 0, 7.6f), 180, 0, "bridge_lever_north", "north landing, east side");

            var control = puzzle.Find("Bridge control").GetComponent<SignalGate>();
            var gateFields = new SerializedObject(control);
            gateFields.FindProperty("rule").enumValueIndex = (int)SignalGate.Rule.Any;
            SetList(gateFields.FindProperty("inputs"), new List<Object> { plate, lever });
            gateFields.ApplyModifiedPropertiesWithoutUndo();
            puzzle.GetComponentInChildren<SignalMover>().seconds = 1.5f;
            // The source room's anchor sits over the pit edge; move it onto the south landing.
            room.GetComponent<RoomTemplate>().anchor.position = new Vector3(0, 0, -7.5f);

            Record(puzzle, "Bridge note", new Vector3(-3.5f, 1.4f, -8.55f), 0, "Bridge control",
                "The bridge holds only while the plate is weighted. The far lever locks it in place.");
            return Save(room, "Room_HeldBridge", null);
        }

        // ---------- Room shell ----------

        private static GameObject Shell(string source, string displayName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RoomFolder + source + ".prefab");
            var room = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            PrefabUtility.UnpackPrefabInstance(room, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            // Drop the source room's own puzzle and its labels; walls, floor, ceiling and doors stay.
            RemoveNamed(room, "Encounter layout - editable geometry and markers", "Station rim", "Station surface",
                "Stencil - TWINSWITCH");
            var template = room.GetComponent<RoomTemplate>();
            template.displayName = displayName;
            if (template.anchor != null && source == "Room_TwinSwitch") template.anchor.position = new Vector3(0, 0, -5);
            return room;
        }

        private static GameObject Save(GameObject room, string name, Signal exit)
        {
            room.name = name;
            foreach (RoomDoor door in room.GetComponentsInChildren<RoomDoor>(true))
            {
                if (door.side != DoorSide.North) continue;
                door.TryGetComponent(out DoorwayLock doorLock);
                if (exit == null)
                {
                    if (doorLock != null) Object.DestroyImmediate(doorLock);
                    continue;
                }
                if (doorLock == null) doorLock = door.gameObject.AddComponent<DoorwayLock>();
                doorLock.unlockedBy = exit;
            }

            if (!room.GetComponent<RoomTemplate>().Validate(18, out string error))
                Debug.LogError($"{name}: {error}");
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(room, RoomFolder + name + ".prefab");
            Object.DestroyImmediate(room);
            return saved;
        }

        private static void AddToCatalog(List<GameObject> rooms)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoomCatalog>(CatalogPath);
            foreach (GameObject room in rooms)
            {
                if (catalog.rooms.Exists(entry => entry.prefab == room)) continue;
                catalog.rooms.Add(new RoomCatalog.Entry { prefab = room, weight = 2, allowRotation = true });
            }
            EditorUtility.SetDirty(catalog);
        }

        /// <summary>
        /// Puts the rooms into the test scene's fixed chain, before its last room (the chain's dead end).
        /// The chain runs north and every new room has north and south doors, so each fits unturned.
        /// </summary>
        private static void AddToTestScene(List<GameObject> rooms)
        {
            Scene testScene = SceneManager.GetSceneByPath(TestScenePath);
            bool wasOpen = testScene.isLoaded;
            if (!wasOpen) testScene = EditorSceneManager.OpenScene(TestScenePath, OpenSceneMode.Additive);

            LevelGenerator generator = null;
            foreach (GameObject root in testScene.GetRootGameObjects())
            {
                generator = root.GetComponentInChildren<LevelGenerator>(true);
                if (generator != null) break;
            }

            if (generator == null)
            {
                Debug.LogError($"No LevelGenerator in {TestScenePath}.");
            }
            else
            {
                List<GameObject> chain = generator.fixedRooms;
                int insertAt = Mathf.Max(chain.Count - 1, chain.Count > 0 ? 1 : 0);
                foreach (GameObject room in rooms)
                {
                    if (chain.Contains(room)) continue;
                    chain.Insert(insertAt++, room);
                }
                EditorUtility.SetDirty(generator);
                EditorSceneManager.MarkSceneDirty(testScene);
                EditorSceneManager.SaveScene(testScene);
            }

            if (!wasOpen) EditorSceneManager.CloseScene(testScene, true);
        }

        private static void RemoveNamed(GameObject root, params string[] names)
        {
            var doomed = new List<GameObject>();
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (System.Array.IndexOf(names, child.name) >= 0) doomed.Add(child.gameObject);
            foreach (GameObject item in doomed)
                if (item != null) Object.DestroyImmediate(item);
        }

        // ---------- Geometry ----------

        private static Transform Group(GameObject room, string name)
        {
            var group = new GameObject(name);
            Place(group, room.transform, Vector3.zero);
            return group.transform;
        }

        private static void Place(GameObject item, Transform parent, Vector3 localPosition)
        {
            if (item.scene != scene) SceneManager.MoveGameObjectToScene(item, scene);
            item.transform.SetParent(parent, false);
            item.transform.localPosition = localPosition;
        }

        private static GameObject Box(Transform parent, string name, Vector3 position, Vector3 size, Material material, bool solid = true)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            if (!solid) Object.DestroyImmediate(box.GetComponent<Collider>());
            Place(box, parent, position);
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
            return box;
        }

        /// <summary>A full-height wall along X, from one X to another, at the given Z.</summary>
        private static void Wall(Transform parent, string name, float fromX, float toX, float z)
        {
            Box(parent, name, new Vector3((fromX + toX) / 2, WallHeight / 2, z), new Vector3(toX - fromX, WallHeight, 0.4f), wall);
        }

        // ---------- Mechanisms ----------

        private static Signal Plate(Transform parent, string name, Vector3 position, string id, string hint, Vector2? size = null)
        {
            var root = new GameObject(name);
            Place(root, parent, position);
            Signal signal = root.AddComponent<Signal>();
            var plate = root.AddComponent<PressurePlate>();
            plate.size = size ?? new Vector2(1.5f, 1.5f);

            GameObject rim = Box(root.transform, "Plate rim", new Vector3(0, 0.012f, 0), new Vector3(plate.size.x + 0.16f, 0.024f, plate.size.y + 0.16f), hazard, false);
            GameObject top = Box(root.transform, "Plate top", new Vector3(0, 0.03f, 0), new Vector3(plate.size.x, 0.04f, plate.size.y), treadplate, false);
            rim.transform.SetAsFirstSibling();
            plate.top = top.transform;

            var marker = root.AddComponent<RoomMarker>();
            marker.kind = RoomMarkerKind.PressurePlate;
            marker.group = "coop";
            marker.designerNote = $"{id}: {hint}";
            return signal;
        }

        private static Signal Lever(Transform parent, string name, Vector3 position, float yaw, float onSeconds, string id, string hint)
        {
            var root = new GameObject(name);
            Place(root, parent, position);
            root.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            Signal signal = root.AddComponent<Signal>();
            var lever = root.AddComponent<Lever>();
            lever.id = id;
            lever.locationHint = hint;
            lever.onSeconds = onSeconds;

            Box(root.transform, "Base", new Vector3(0, 0.5f, 0), new Vector3(0.45f, 1, 0.35f), graphite);
            var handle = new GameObject("Handle");
            Place(handle, root.transform, new Vector3(0, 1, 0));
            Box(handle.transform, "Stick", new Vector3(0, 0.3f, 0), new Vector3(0.08f, 0.6f, 0.08f), steel);
            Box(handle.transform, "Grip", new Vector3(0, 0.6f, 0), new Vector3(0.22f, 0.1f, 0.1f), teal);
            lever.handle = handle.transform;
            return signal;
        }

        private static Signal Button(Transform parent, string name, Vector3 position, float yaw, float onSeconds, string id, string hint)
        {
            var root = new GameObject(name);
            Place(root, parent, position);
            root.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            Signal signal = root.AddComponent<Signal>();
            var button = root.AddComponent<PushButton>();
            button.id = id;
            button.locationHint = hint;
            button.onSeconds = onSeconds;
            button.standDistance = 1.2f;

            Box(root.transform, "Pedestal", new Vector3(0, 0.5f, 0), new Vector3(0.4f, 1, 0.4f), graphite);
            GameObject cap = Box(root.transform, "Cap", new Vector3(0, 1.04f, 0), new Vector3(0.24f, 0.08f, 0.24f), violet);
            button.handle = cap.transform;
            return signal;
        }

        private static void Mirror(Transform parent, string name, Vector3 position, float yaw, Signal turnableWhile, string id, string hint)
        {
            var root = new GameObject(name);
            Place(root, parent, position);
            root.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var mirror = root.AddComponent<LaserMirror>();
            mirror.id = id;
            mirror.locationHint = hint;
            mirror.turnableWhile = turnableWhile;
            Box(root.transform, "Stand", new Vector3(0, 0.55f, 0), new Vector3(0.25f, 1.1f, 0.25f), graphite);
            Box(root.transform, "Glass", new Vector3(0, 1.2f, 0), new Vector3(1, 0.8f, 0.05f), steel);
        }

        private static Signal Gate(Transform parent, string name, SignalGate.Rule rule, bool latch, params Signal[] inputs)
        {
            var root = new GameObject(name);
            Place(root, parent, Vector3.zero);
            Signal signal = root.AddComponent<Signal>();
            var gate = root.AddComponent<SignalGate>();
            gate.rule = rule;
            gate.latch = latch;
            var fields = new SerializedObject(gate);
            SetList(fields.FindProperty("inputs"), new List<Object>(inputs));
            fields.ApplyModifiedPropertiesWithoutUndo();
            return signal;
        }

        private static Signal AlwaysOn(Transform parent)
        {
            var root = new GameObject("Always on");
            Place(root, parent, Vector3.zero);
            Signal signal = root.AddComponent<Signal>();
            var fields = new SerializedObject(signal);
            fields.FindProperty("isOn").boolValue = true;
            fields.ApplyModifiedPropertiesWithoutUndo();
            return signal;
        }

        private static void Mover(GameObject target, Signal input, Vector3 offset, Vector3 rotation, float seconds)
        {
            var mover = target.AddComponent<SignalMover>();
            mover.target = target.transform;
            mover.onOffset = offset;
            mover.onRotation = rotation;
            mover.seconds = seconds;
            SetInput(mover, input);
        }

        private static void Lamp(Transform parent, string name, Vector3 position, Signal input)
        {
            GameObject lamp = Box(parent, name, position, new Vector3(0.18f, 0.18f, 0.18f), teal, false);
            Lamp(lamp, input);
        }

        private static void Lamp(GameObject lamp, Signal input)
        {
            var signalLamp = lamp.AddComponent<SignalLamp>();
            signalLamp.lamp = lamp.GetComponent<Renderer>();
            SetInput(signalLamp, input);
        }

        // The rattle sits in the pump next to the drain: an audible clang plus echolocation waves.
        private static void PumpRattle(GameObject room, Signal input)
        {
            Transform pump = null;
            foreach (Transform child in room.GetComponentsInChildren<Transform>(true))
                if (child.name == "Containment pump and intake") pump = child;
            if (pump == null) Debug.LogWarning("Containment pump and intake not found; the rattle sits at the room centre.");

            var source = new GameObject("Pump rattle");
            Place(source, pump != null ? pump : room.transform, new Vector3(0, 1.2f, 0));
            var noise = source.AddComponent<NoiseMaker>();
            noise.cue = AssetDatabase.LoadAssetAtPath<SoundCue>(RattleCuePath);
            if (noise.cue == null) Debug.LogWarning($"Sound cue {RattleCuePath} not found; the rattle is silent.");
            SetInput(noise, input);
        }

        private static RoomRecord Record(Transform parent, string name, Vector3 position, float yaw, string title, string entry)
        {
            GameObject plaque = Box(parent, name, position, new Vector3(0.6f, 0.4f, 0.04f), steel);
            plaque.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var record = plaque.AddComponent<RoomRecord>();
            record.id = name.ToLowerInvariant().Replace(' ', '_');
            var fields = new SerializedObject(record);
            fields.FindProperty("title").stringValue = title;
            fields.FindProperty("entry").stringValue = entry;
            fields.ApplyModifiedPropertiesWithoutUndo();
            return record;
        }

        // ---------- Serialized fields ----------

        private static void SetInput(SignalReceiver receiver, Signal input)
        {
            var fields = new SerializedObject(receiver);
            fields.FindProperty("input").objectReferenceValue = input;
            fields.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetList(SerializedProperty list, List<Object> values)
        {
            list.arraySize = values.Count;
            for (int index = 0; index < values.Count; index++)
                list.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        }

        private static Material LoadMaterial(string name)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + name + ".mat");
            if (material == null) Debug.LogWarning($"Material {name} not found in {MaterialFolder}.");
            return material;
        }
    }
}
