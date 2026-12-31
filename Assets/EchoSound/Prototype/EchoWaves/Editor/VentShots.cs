using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using EchoSound.Sound;
using EchoSound.Testing;

namespace EchoSound.Prototype
{
    // Check only: on a full patrol floor, lists the vents, photographs a vent box with its grate on and
    // off, then crawls a diver-sized capsule (crawl height) through the whole vent and logs whether it
    // came out at the far room. Saves vent*.png to HUD_SHOTS_OUT. Logs VENT lines.
    [InitializeOnLoad]
    public static class VentShots
    {
        private const string Flag = "VentShots.Active";
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static int frame, step, shot, leg;
        private static float startAt = -1, waitUntil, stuckSince;
        private static bool descended;
        private static List<Vector3> route;
        private static Vector3 lastPos;
        private static EchoSound.Combat.MimicController mimic;
        private static float crossStart;

        static VentShots()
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
            if (frame > 200000) { Finish("frame timeout"); return; }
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
                if (Time.time < startAt + 8 || Time.time < waitUntil) return;
                foreach (var c in Object.FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None)) c.enabled = false;
                var vents = Ventilation.Current;
                var body = player.GetComponent<CharacterController>();
                var view = player.view;
                view.aspect = 16 / 9f;
                if (step == 0)
                {
                    Debug.Log($"VENT count {vents.Count}");
                    foreach (var v in vents)
                    {
                        float length = 0;
                        for (int k = 1; k < v.path.Count; k++) length += Vector3.Distance(v.path[k - 1], v.path[k]);
                        Debug.Log($"VENT {v.root.name}: rooms {v.a.room + 1}-{v.b.room + 1}, legs {v.path.Count - 1}, {length:F1} m");
                    }
                    Debug.Log($"VENT cameras {CountVentCameras()} of {RoomCameras.Current.Count}");
                    if (vents.Count == 0) { Finish("no vents"); return; }
                    step = 1;
                }
                var vent = vents[int.TryParse(System.Environment.GetEnvironmentVariable("VENT_INDEX"), out int pick) && pick < vents.Count ? pick : 0];
                var exit = vent.a;
                if (step == 1)
                {
                    // In the room, a few metres in front of the box, looking at it.
                    Stand(player, body, exit.Front - exit.outward * 1.6f, exit.outward, 5);
                    SoundBus.Emit(player.transform.position + Vector3.up * .2f, 14, 1, SoundType.FootstepRun, player.gameObject);
                    waitUntil = Time.time + .7f;
                    step = 2;
                    return;
                }
                if (step == 2) { Save(view, "vent0"); Ventilation.Open(exit, player.gameObject); waitUntil = Time.time + 1.5f; step = 3; return; }
                if (step == 3)
                {
                    Stand(player, body, exit.Front - exit.outward * 1.2f, exit.outward, 18);
                    SoundBus.Emit(player.transform.position + Vector3.up * .2f, 14, 1, SoundType.FootstepRun, player.gameObject);
                    waitUntil = Time.time + .7f;
                    step = 4;
                    return;
                }
                if (step == 4)
                {
                    Save(view, "vent1");
                    Ventilation.Open(vent.b, player.gameObject);
                    // Crawl from in front of one box to in front of the other.
                    body.height = .64f;
                    body.center = Vector3.up * .32f;
                    view.transform.localPosition = new Vector3(0, .42f, 0);
                    route = new List<Vector3> { exit.Front };
                    route.AddRange(vent.path);
                    route.Add(vent.b.Front);
                    Stand(player, body, exit.Front, exit.outward, 0);
                    leg = 1;
                    stuckSince = Time.time;
                    lastPos = player.transform.position;
                    step = 5;
                    return;
                }
                if (step == 5)
                {
                    var p = player.transform.position;
                    var goal = route[leg];
                    var flat = Vector3.ProjectOnPlane(goal - p, Vector3.up);
                    if (flat.magnitude < .25f)
                    {
                        leg++;
                        if (leg == 2 && shot == 0)
                        {
                            shot = 1;
                            player.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(route[2] - route[1], Vector3.up));
                            SoundBus.Emit(p + Vector3.up * .3f, 11, .8f, SoundType.FootstepWalk, player.gameObject);
                            waitUntil = Time.time + .5f;
                            step = 6;
                            return;
                        }
                        if (leg >= route.Count)
                        {
                            Debug.Log($"VENT crawl ok: out at {p}, front {vent.b.Front}, off by {Vector3.Distance(p, vent.b.Front):F2} m");
                            step = 7;
                        }
                        return;
                    }
                    if ((p - lastPos).sqrMagnitude > .0025f) { lastPos = p; stuckSince = Time.time; }
                    if (Time.time - stuckSince > 3)
                    {
                        Debug.Log($"VENT crawl STUCK on leg {leg} at {p}, heading to {goal}, grounded {body.isGrounded}");
                        Vector3 bottom = p + Vector3.up * body.radius, top = p + Vector3.up * (body.height - body.radius);
                        foreach (var h in Physics.CapsuleCastAll(bottom, top, body.radius * .95f, flat.normalized, .3f, ~0, QueryTriggerInteraction.Ignore))
                            if (!h.collider.transform.IsChildOf(player.transform))
                                Debug.Log($"VENT hit {h.collider.name}<{h.collider.transform.parent?.name}> at {h.point} n {h.normal} bounds {h.collider.bounds.min}..{h.collider.bounds.max}");
                        foreach (var c in Physics.OverlapCapsule(bottom, top, body.radius, ~0, QueryTriggerInteraction.Ignore))
                            if (!c.transform.IsChildOf(player.transform))
                                Debug.Log($"VENT overlap {c.name}<{c.transform.parent?.name}>");
                        Save(view, "vent_stuck");
                        Finish("stuck");
                        return;
                    }
                    player.transform.rotation = Quaternion.Slerp(player.transform.rotation, Quaternion.LookRotation(flat), .2f);
                    body.Move(flat.normalized * 1.2f * Time.deltaTime + Vector3.down * 3f * Time.deltaTime);
                    return;
                }
                if (step == 6) { Save(view, "vent2"); step = 5; return; }
                if (step == 7)
                {
                    // Back in the far room, looking back at the box.
                    player.transform.rotation = Quaternion.LookRotation(vent.b.outward);
                    view.transform.localRotation = Quaternion.Euler(10, 0, 0);
                    SoundBus.Emit(player.transform.position + Vector3.up * .2f, 14, 1, SoundType.FootstepRun, player.gameObject);
                    waitUntil = Time.time + .7f;
                    step = 8;
                    return;
                }
                if (step == 8)
                {
                    if (!mimic) Save(view, "vent3");
                    if (!mimic) mimic = Object.FindAnyObjectByType<EchoSound.Combat.MimicController>();
                    if (!mimic)
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/MimicMonster.prefab");
                        mimic = Object.Instantiate(prefab, vent.a.Front, Quaternion.LookRotation(vent.a.outward)).GetComponent<EchoSound.Combat.MimicController>();
                        waitUntil = Time.time + 2;
                        return;
                    }
                    // Out of the way of the mimic's way out.
                    Stand(player, body, vent.b.Front - vent.b.outward * 6, vent.b.outward, 5);
                    mimic.Relocate(vent.a.Front, vent.a.outward);
                    waitUntil = Time.time + 1;
                    step = 9;
                    return;
                }
                if (step == 9)
                {
                    Debug.Log($"VENT mimic at {mimic.transform.position}, idle {mimic.Idle}, start {Ventilation.SendThrough(mimic, vent)}");
                    crossStart = Time.time;
                    step = 10;
                    return;
                }
                if (step == 10)
                {
                    if (Ventilation.IsCrossing(mimic) && Time.time - crossStart < 90) return;
                    Debug.Log($"VENT mimic crossed in {Time.time - crossStart:F1} s: at {mimic.transform.position}, far front {vent.b.Front}, off {Vector3.Distance(mimic.transform.position, vent.b.Front):F2} m, enabled {mimic.enabled}");
                    waitUntil = Time.time + 4;
                    step = 11;
                    return;
                }
                if (step == 11)
                {
                    Debug.Log($"VENT mimic 4 s later at {mimic.transform.position}, idle {mimic.Idle}, scale {mimic.transform.localScale}");
                    Finish("done");
                }
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }


        private static int CountVentCameras()
        {
            int n = 0;
            foreach (var rig in RoomCameras.Current) if (rig.vent) n++;
            return n;
        }

        private static void Stand(FirstPersonPlayer player, CharacterController body, Vector3 feet, Vector3 facing, float pitch)
        {
            body.enabled = false;
            player.transform.SetPositionAndRotation(feet + Vector3.up * .05f, Quaternion.LookRotation(facing));
            body.enabled = true;
            player.view.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
            EchoSound.VFX.EcholocationManager.Instance.ClearAllPulses();
        }

        private static void Save(Camera eye, string name)
        {
            var target = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = target;
            eye.Render();
            eye.targetTexture = null;
            RenderTexture.active = target;
            var image = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            image.Apply();
            RenderTexture.active = null;
            target.Release();
            string dir = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT");
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), image.EncodeToPNG());
            Debug.Log("VENT saved " + name);
        }

        private static void Finish(string message)
        {
            Debug.Log("VENT end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
