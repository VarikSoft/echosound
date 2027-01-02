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
    /// Builds the Synchronised levers room (two levers pulled in the same moment) from the shell of an existing room
    /// and adds it to the default catalog.
    /// Running it again rebuilds the prefabs in place, keeping their GUIDs.
    /// </summary>
    public static class CoopRoomBuilder
    {
        private const string RoomFolder = "Assets/EchoSound/Prefabs/Rooms/";
        private const string MaterialFolder = "Assets/EchoSound/Materials/MVP/";
        private const string CatalogPath = "Assets/EchoSound/Settings/DefaultRooms.asset";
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
                var built = new List<GameObject> { SyncLevers() };
                AddToCatalog(built);
                AssetDatabase.SaveAssets();
                Debug.Log($"Built {built.Count} co-op rooms in {RoomFolder}.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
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

        // ---------- Mechanisms ----------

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
