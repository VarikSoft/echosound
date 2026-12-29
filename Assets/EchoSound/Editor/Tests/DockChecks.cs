using System;
using System.Linq;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Testing;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Editor.Tests
{
    public static class DockChecks
    {
        [MenuItem("EchoSound/Checks/Validate dry dock")]
        public static void Validate()
        {
            var crew = new CrewManifest();
            Require(!crew.CanDepart && crew.Join("solo") == 0 && !crew.CanDepart, "Unready crew");
            crew.SetReady("solo", true);
            Require(crew.CanDepart && crew.Join("solo") < 0, "Solo departure");
            Require(crew.Join("second") == 1 && crew.Join("third") == 2 && !crew.CanDepart, "Crew capacity");
            Require(CrewManifest.Capacity == 10, "Expected ten berths");
            for (int i = 3; i < CrewManifest.Capacity; i++)
            {
                string member = $"diver-{i}";
                Require(crew.Join(member) == i, member);
                crew.SetReady(member, true);
            }
            Require(crew.Join("extra") < 0 && crew.Count == 10, "Overbooking");
            crew.SetReady("third", true);
            Require(!crew.CanDepart, "Missing a diver");
            crew.Leave("second");
            Require(crew.CanDepart && crew.Member(2) == "third" && crew.Join("new") == 1 &&
                !crew.IsReady(1) && !crew.CanDepart, "Seat reassignment");

            const string root = "Assets/EchoSound/";
            var dock = AssetDatabase.LoadAssetAtPath<GameObject>(root + "Prefabs/Dry Dock.prefab");
            foreach (string part in new[] { "Cabin", "LeafL", "LeafR", "Deck", "Supply", "Crew", "Hull", "Spine", "Portal", "Chart", "Water", "Glass", "Trench", "Drifter", "Ocean current/Watcher" })
            {
                Transform child = dock.transform.Find(part);
                Require(child && child.GetComponent<MeshFilter>().sharedMesh && child.GetComponent<MeshRenderer>().sharedMaterial, part);
                Require(!ShaderUtil.ShaderHasError(child.GetComponent<MeshRenderer>().sharedMaterial.shader), part + " shader");
                bool cabin = part is "Cabin" or "LeafL" or "LeafR";
                Require((child.gameObject.layer == dock.transform.Find("LeafL").gameObject.layer) == cabin, part + " layer");
            }

            var ocean = dock.transform.Find("Ocean current").GetComponent<DockCurrent>();
            Require(ocean && ocean.transform.childCount == 1, "Only the close encounter belongs to the strike rig.");
            var current = new SerializedObject(ocean);
            var body = current.FindProperty("watcher").objectReferenceValue as Transform;
            Require(body && body.parent == ocean.transform && !body.gameObject.activeSelf,
                "The encounter must start hidden.");
            var skin = body.GetComponent<MeshRenderer>().sharedMaterial;
            var drifter = current.FindProperty("drifter").objectReferenceValue as Transform;
            Require(drifter && drifter == dock.transform.Find("Drifter") && drifter.gameObject.activeSelf &&
                drifter.GetComponent<MeshFilter>().sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0),
                "The distant swimmer needs a separate body and cornea.");
            int seaQueue = drifter.GetComponent<MeshRenderer>().sharedMaterial.renderQueue;
            Require(seaQueue > dock.transform.Find("Trench").GetComponent<MeshRenderer>().sharedMaterial.renderQueue &&
                seaQueue < skin.renderQueue, "Draw the swimmer between the trench and the strike.");
            var form = body.GetComponent<MeshFilter>().sharedMesh;
            Require(form.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0) &&
                form.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color),
                "The mantle needs movement coordinates and baked cavity shadows.");
            Require(skin.FindPass("NEAREST_SKIN") >= 0 &&
                skin.FindPass("WATER_ATTENUATION") > skin.FindPass("NEAREST_SKIN") &&
                skin.renderQueue > dock.transform.Find("Trench").GetComponent<MeshRenderer>().sharedMaterial.renderQueue,
                "Resolve the nearest coil over the completed trench before blending it through the water.");
            var lens = current.FindProperty("lens").objectReferenceValue as Shader;
            Require(lens && !ShaderUtil.ShaderHasError(lens) && current.FindProperty("call").objectReferenceValue &&
                current.FindProperty("ping").objectReferenceValue,
                "Deck optics and exterior sound");
            Require(dock.transform.Find("Glass").GetComponent<MeshFilter>().sharedMesh ==
                dock.transform.Find("Water").GetComponent<MeshFilter>().sharedMesh, "Window masks");
            var deck = dock.transform.Find("Deck");
            int floor = deck.gameObject.layer;
            var ground = deck.GetComponentInChildren<BoxCollider>();
            var limits = new Bounds(ground.center, ground.size);
            foreach (float z in new[] { -11.65f, -8f, 0f, 3.7f, 6.14f })
            {
                var point = deck.TransformPoint(0, -.01f, z);
                Require(limits.Contains(ground.transform.InverseTransformPoint(point)), $"Missing deck floor at {z}");
            }
            Require(floor != dock.transform.Find("Hull").gameObject.layer &&
                floor != dock.transform.Find("Water").gameObject.layer, "Reflection layers");

            var ui = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(root + "UI/Game.uxml").Instantiate().Q("dock");
            for (int i = 1; i <= CrewManifest.Capacity; i++)
            {
                Require(dock.transform.Find($"Crew {i}") && ui.Q<Label>($"berth-{i}") != null, $"Missing seat {i}");
                for (int j = 1; j < i; j++)
                    Require(Vector3.Distance(dock.transform.Find($"Crew {i}").position, dock.transform.Find($"Crew {j}").position) > .7f, "Overlapping seats");
            }
            foreach (string name in new[] { "lift-progress", "lift-depth", "lift-destination", "lift-direction",
                "buy-pouch", "buy-hydrophone", "buy-cell", "buy-salvage-pack", "buy-night-vision", "buy-camera-tablet", "apply-suit", "palette", "portrait", "echo-trace", "ready", "turn-suit",
                "browse-supplies", "browse-suits", "crew-bank", "dye-name", "dye-price",
                "station-action", "station-prompt", "iris", "close-store", "close-crew", "roster-count", "enter-text" })
                Require(ui.Q(name) != null, name);
            var charts = ui.Q("charts");
            Require(charts.Q<Label>("map-title")?.text.StartsWith("LIFT") == true &&
                charts.Q<Label>("enter-text")?.text == "DESCEND", "Lift destination panel");
            Require(charts.Q<Button>("enter") != null && charts.Q<Button>("back") != null, "Lift controls");
            CheckLanding(AssetDatabase.LoadAssetAtPath<GameObject>(root + "Prefabs/Rooms/Room_Lift.prefab"));
            CheckCrewPracticeScene();
            ExtractionChecks.Validate();
            Debug.Log("[Dock] Crew, meshes, lift and interface passed.");
        }

        private static void CheckCrewPracticeScene()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene("Assets/EchoSound/Scenes/GenerationTest.unity");
            try
            {
                var hub = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DiveHub>(true)).Single();
                var fields = new SerializedObject(hub);
                var middle = fields.FindProperty("crewTrainingRoom").objectReferenceValue as GameObject;
                var end = fields.FindProperty("trainingRoom").objectReferenceValue as GameObject;
                Require(middle && end, "Crew practice needs both room prefabs assigned in GenerationTest.");
                var firstRoom = middle.GetComponent<RoomTemplate>();
                var lastRoom = end.GetComponent<RoomTemplate>();
                Require(firstRoom && lastRoom && firstRoom.Validate(18, out _) && lastRoom.Validate(18, out _) &&
                    RoomCatalog.TryFit(middle, DoorMask.North | DoorMask.South, out _) &&
                    RoomCatalog.TryFit(end, DoorMask.South, out _),
                    "Crew practice rooms need a continuous three-room route.");
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }

        private static void CheckLanding(GameObject prefab)
        {
            Require(prefab.GetComponent<RoomTemplate>().Validate(18, out _), "Invalid lift room");
            for (int seed = -500; seed < 500; seed++)
            {
                var graph = new RoomGraph(seed, 2 + Math.Abs(seed) % 63, (seed + 500) % 3 * .5f, true);
                Require(graph.Distances().All(distance => distance >= 0) &&
                    RoomCatalog.TryFit(prefab, graph.Nodes[0].Doors, out _), $"Disconnected lift {seed}");
            }
            // Echolocation runs after opaque geometry. A higher queue exposes the lit room in silence.
            foreach (var renderer in prefab.GetComponentsInChildren<MeshRenderer>())
                Require(renderer.sharedMaterial && renderer.sharedMaterial.renderQueue <= 2500,
                    $"Lift bypasses echolocation: {renderer.name}");
            var landing = UnityEngine.Object.Instantiate(prefab).GetComponent<LiftLanding>();
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    landing.transform.rotation = Quaternion.Euler(0, i * 90, 0);
                    Vector3 cabin = landing.transform.TransformPoint(0, 0, 5);
                    landing.SetAperture(0);
                    Require(!landing.Inside(cabin), "Locked gate");
                    landing.SetAperture(1);
                    Require(landing.Inside(cabin) && !landing.Inside(landing.transform.position) &&
                        !landing.Inside(landing.transform.TransformPoint(3, 0, 5)), "Cabin bounds");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(landing.gameObject); }
        }

        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("Dry dock check failed. " + detail);
        }
    }
}
