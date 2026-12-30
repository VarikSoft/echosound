using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using EchoSound.Combat;
using EchoSound.Sound;
using EchoSound.Testing;

namespace EchoSound.Prototype
{
    // Check only: on a full patrol floor, keeps one stalker, parks the diver far away and feeds the
    // stalker a faint walk, a clear run and a thrown decoy. Logs STALK lines twice a second:
    // state, position, destination, distance to the sound, listening.
    [InitializeOnLoad]
    public static class StalkerSim
    {
        private const string Flag = "StalkerSim.Active";
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static int frame, step;
        private static float startAt = -1, simStart, nextLog;
        private static bool descended;
        private static StalkerController stalker;
        private static string lastState;
        private static Vector3 firstSpot;

        static StalkerSim()
        {
            if (!SessionState.GetBool(Flag, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += change => { if (change == PlayModeStateChange.EnteredPlayMode) EditorApplication.LockReloadAssemblies(); };
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/GenerationTest.unity");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            frame++;
            if (frame > 400000) { Finish("frame timeout"); return; }
            try
            {
                if (!descended && frame >= 200)
                {
                    var hub = Object.FindAnyObjectByType<DiveHub>();
                    if (hub && hub.GetType().GetField("view", Any).GetValue(hub) != null)
                    {
                        descended = true;
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, false);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD) return;
                var player = stats.GetComponent<FirstPersonPlayer>();
                if (startAt < 0) { startAt = Time.time; return; }
                if (Time.time < startAt + 6) return;
                if (step == 0)
                {
                    var all = Object.FindObjectsByType<StalkerController>(FindObjectsSortMode.None);
                    Debug.Log($"STALK stalkers {all.Length}");
                    foreach (var c in all)
                        if (stalker == null && c.GetComponent<StalkerBody>()) stalker = c;
                        else c.gameObject.SetActive(false);
                    if (stalker == null) { Finish("no stalker"); return; }
                    // STALK_PREFAB=Clicker swaps in another creature built on the same controller.
                    string other = System.Environment.GetEnvironmentVariable("STALK_PREFAB");
                    if (!string.IsNullOrEmpty(other))
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<StalkerController>($"Assets/EchoSound/Prefabs/Monsters/{other}Monster.prefab");
                        if (prefab == null) { Finish("no prefab " + other); return; }
                        var swap = Object.Instantiate(prefab, stalker.transform.position, stalker.transform.rotation);
                        swap.roamFullMap = stalker.roamFullMap;
                        stalker.gameObject.SetActive(false);
                        stalker = swap;
                        Debug.Log("STALK using " + other);
                    }
                    // Park the diver far from the creature so only scripted sounds reach it.
                    Vector3 far = FarthestPoint(stalker.transform.position);
                    var body = player.GetComponent<CharacterController>();
                    body.enabled = false;
                    player.transform.position = far + Vector3.up * .05f;
                    body.enabled = true;
                    Debug.Log($"STALK diver parked {Vector3.Distance(far, stalker.transform.position):F0} m away");
                    simStart = Time.time;
                    step = 1;
                }
                float t = Time.time - simStart;
                if (step == 1 && t > 2)
                {
                    Emit(player.gameObject, 13f, SoundType.FootstepWalk, .55f, "faint walk");
                    step = 2;
                }
                if (step == 2 && t > 3.2f)
                {
                    // The diver takes a couple more steps from the first spot.
                    Emit(player.gameObject, 13f, SoundType.FootstepWalk, .55f, "second faint walk", firstSpot);
                    step = 3;
                }
                if (step == 3 && t > 40)
                {
                    Emit(player.gameObject, 9f, SoundType.FootstepRun, 1f, "run");
                    step = 4;
                }
                if (step == 4 && t > 75)
                {
                    Emit(null, 12f, SoundType.Impact, 1f, "decoy");
                    step = 5;
                }
                if (t >= nextLog)
                {
                    nextLog = t + .5f;
                    string state = stalker.CurrentState + (stalker.IsWary ? "/wary" : "") + (stalker.IsListening ? " listening" : "");
                    var p = stalker.transform.position;
                    float speed = Vector3.ProjectOnPlane(stalker.GetComponent<CharacterController>().velocity, Vector3.up).magnitude;
                    Debug.Log($"STALK t {t:F1} {state} pos ({p.x:F1},{p.z:F1}) dest ({stalker.Destination.x:F1},{stalker.Destination.z:F1}) " +
                        $"heard ({stalker.LastHeardPosition.x:F1},{stalker.LastHeardPosition.z:F1}) speed {speed:F1}");
                    if (state != lastState) lastState = state;
                }
                if (t > 105) Finish("done");
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        // A walkable spot at the given distance from the stalker, in the open.
        private static void Emit(GameObject source, float distance, SoundType type, float intensity, string label, Vector3? near = null)
        {
            Vector3 origin = stalker.transform.position;
            for (int i = 0; i < 64; i++)
            {
                float angle = i * 137.5f;
                Vector3 spot = near.HasValue ? near.Value + Quaternion.Euler(0, angle, 0) * Vector3.forward * 2.2f
                    : origin + Quaternion.Euler(0, angle, 0) * Vector3.forward * distance;
                if (!NavMesh.SamplePosition(spot, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
                // In the open: a sound from behind a wall is muffled and may not count.
                if (Physics.Linecast(origin + Vector3.up * 1.2f, hit.position + Vector3.up * 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (!near.HasValue) firstSpot = hit.position;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(origin, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                GameObject temp = null;
                if (source == null) { temp = new GameObject("Sim decoy"); source = temp; }
                SoundBus.Emit(hit.position + Vector3.up * .1f, 24f, intensity, type, source);
                if (temp) Object.Destroy(temp, 1f);
                Debug.Log($"STALK sound {label} at ({hit.position.x:F1},{hit.position.z:F1}), {Vector3.Distance(hit.position, origin):F1} m");
                return;
            }
            Debug.Log($"STALK sound {label}: no spot");
        }

        private static Vector3 FarthestPoint(Vector3 from)
        {
            var mesh = NavMesh.CalculateTriangulation();
            Vector3 best = from;
            foreach (var v in mesh.vertices)
                if ((v - from).sqrMagnitude > (best - from).sqrMagnitude) best = v;
            return best;
        }

        private static void Finish(string message)
        {
            Debug.Log("STALK end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
