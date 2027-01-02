using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using EchoSound.Combat;
using EchoSound.Sound;
using EchoSound.Testing;

namespace EchoSound.Prototype
{
    // Check only: a monster at the security office's locked door. The diver stands locked in the office and
    // runs on the spot every two seconds; one monster (BOOTH_SIM=mimic for a mimic, else the stalker) starts
    // 7 m outside the door. After 40 s the cell runs flat and the door opens. Logs BSIM lines every second:
    // state, distance to the door, whether it is inside the office, whether the diver is caught.
    [InitializeOnLoad]
    public static class BoothSim
    {
        private const string Flag = "BoothSim.Active";
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static int frame, step;
        private static float startAt = -1, simStart, nextLog, nextNoise;
        private static bool descended, everInside, insideLocked, caught;
        private static SecurityRoom booth;
        private static MonoBehaviour monster;
        private static float closest = float.MaxValue;

        static BoothSim()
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

        private static bool Mimic => System.Environment.GetEnvironmentVariable("BOOTH_SIM") == "mimic";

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
                        var generator = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>();
                        if (int.TryParse(System.Environment.GetEnvironmentVariable("FLOOR_SEED"), out int seed)) generator.seed = seed;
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
                    booth = Object.FindAnyObjectByType<SecurityRoom>();
                    if (!booth) { Finish("no security office on this floor"); return; }
                    var t = booth.transform;
                    Vector3 door = booth.Door.transform.position;
                    if (!NavMesh.SamplePosition(door - t.forward * 7, out var outside, 3, NavMesh.AllAreas)) { Finish("no floor outside the door"); return; }
                    // Keep one monster of the kind asked for; park the rest.
                    foreach (var c in Object.FindObjectsByType<StalkerController>(FindObjectsSortMode.None))
                        if (!Mimic && !monster && c.GetComponent<StalkerBody>()) monster = c;
                        else c.gameObject.SetActive(false);
                    foreach (var m in Object.FindObjectsByType<MimicController>(FindObjectsSortMode.None))
                        if (Mimic && !monster) monster = m;
                        else m.gameObject.SetActive(false);
                    if (!monster && Mimic)
                    {
                        // Not every floor has one: bring one in.
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/MimicMonster.prefab");
                        monster = Object.Instantiate(prefab, outside.position, Quaternion.LookRotation(t.forward)).GetComponent<MimicController>();
                        Debug.Log("BSIM mimic brought in");
                    }
                    if (!monster) { Finish("no " + (Mimic ? "mimic" : "stalker")); return; }
                    if (monster is MimicController mimic) mimic.Relocate(outside.position, t.forward);
                    else
                    {
                        var body = monster.GetComponent<CharacterController>();
                        if (body) body.enabled = false;
                        monster.transform.SetPositionAndRotation(outside.position, Quaternion.LookRotation(t.forward));
                        if (body) body.enabled = true;
                    }
                    player.Teleport(door + t.forward * 2.4f, Quaternion.LookRotation(-t.forward));
                    booth.Toggle();
                    Debug.Log($"BSIM {monster.GetType().Name} at {Vector3.Distance(outside.position, door):F1} m from the door, locked {booth.Locked}, door open {booth.Door.IsOpen}");
                    simStart = Time.time;
                    step = 1;
                }
                float time = Time.time - simStart;
                if (time >= nextNoise && !player.IsCaptured)
                {
                    nextNoise = time + 2;
                    SoundBus.Emit(player.transform.position + Vector3.up * .1f, 14, 1, SoundType.FootstepRun, player.gameObject);
                }
                if (step == 1 && time > 40)
                {
                    typeof(SecurityRoom).GetProperty("Charge").SetValue(booth, .5f);
                    step = 2;
                    Debug.Log("BSIM cell run flat");
                }
                Vector3 local = booth.transform.InverseTransformPoint(monster.transform.position);
                bool inside = Mathf.Abs(local.x) < booth.Size.x * .5f && local.z > -booth.Size.y * .5f + .3f && local.z < booth.Size.y * .5f;
                float toDoor = Vector3.Distance(monster.transform.position, booth.Door.transform.position);
                if (inside) { everInside = true; if (booth.Locked) insideLocked = true; }
                if (booth.Locked) closest = Mathf.Min(closest, toDoor);
                if (player.IsCaptured) caught = true;
                if (time >= nextLog)
                {
                    nextLog = time + 1;
                    string state = monster is StalkerController s ? s.CurrentState + (s.IsListening ? " listening" : "") + (s.WaitingAtDoor ? " at door" : "")
                        : ((MimicController)monster).Idle ? "idle" : "active";
                    float speed = monster.TryGetComponent<CharacterController>(out var cc) ? Vector3.ProjectOnPlane(cc.velocity, Vector3.up).magnitude : 0;
                    Debug.Log($"BSIM t {time:F0} {state} door {toDoor:F1} m speed {speed:F1} inside {inside} locked {booth.Locked} open {booth.Door.IsOpen} caught {player.IsCaptured}");
                }
                // A catch ends the dive and stops game time, so it ends the check too.
                if (caught)
                    Finish($"done: closest while locked {closest:F1} m, inside while locked {insideLocked}, caught at t {time:F0} with the door open {booth.Door.IsOpen}");
                else if (time > 75)
                    Finish($"done: closest while locked {closest:F1} m, inside while locked {insideLocked}, inside after opening {everInside}, diver caught {caught}");
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Finish(string message)
        {
            Debug.Log("BSIM end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
