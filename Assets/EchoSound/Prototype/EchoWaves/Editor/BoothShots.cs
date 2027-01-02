using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using EchoSound.Sound;
using EchoSound.Testing;

namespace EchoSound.Prototype
{
    // Check only: finds the security office on a patrol floor and saves to HUD_SHOTS_OUT
    //   booth_out.png     lit, from the corridor at its door,
    //   booth_cut.png     lit, roof off, from above,
    //   booth_in.png      lit, from the doorway to the desk,
    //   booth_seat.png    the diver's view sitting at the desk, monitors on,
    //   booth_switch.png  the same after switching cameras,
    //   booth_door.png    the diver's view of the locked door and its cell strip.
    [InitializeOnLoad]
    public static class BoothShots
    {
        private const string Flag = "BoothShots.Active";
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private static int frame, step;
        private static float startAt = -1, next;
        private static bool descended;
        private static SecurityRoom booth;
        private static RenderTexture ui;

        static BoothShots()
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

        /// <summary>Batch check: how many of 1000 patrol floors have a dead end for the office.</summary>
        public static void CountOffices()
        {
            int with = 0;
            for (int seed = 1; seed <= 1000; seed++)
            {
                var graph = new EchoSound.Generation.RoomGraph(seed, 32, .35f, true, .12f);
                var distances = graph.Distances();
                for (int i = 1; i < graph.Nodes.Count; i++)
                {
                    int doors = 0;
                    for (int side = 0; side < 4; side++) if ((graph.Nodes[i].Doors & EchoSound.Rooms.DoorLayout.Bit(side)) != 0) doors++;
                    if (doors == 1 && distances[i] >= 2) { with++; break; }
                }
            }
            Debug.Log($"BOOTH floors with an office spot: {with} of 1000");
        }

        private static string Out(string name) => Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), name);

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
                        var generator = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>();
                        if (int.TryParse(System.Environment.GetEnvironmentVariable("FLOOR_SEED"), out int seed)) generator.seed = seed;
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, false);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD || stats.Visor == null) return;
                var player = stats.GetComponent<FirstPersonPlayer>();
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup < startAt + 14 || Time.realtimeSinceStartup < next) return;
                foreach (var c in Object.FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None)) c.enabled = false;
                var gen = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>();
                var level = gen.Current;
                player.view.aspect = 16 / 9f;
                switch (step)
                {
                    case 0:
                    {
                        booth = Object.FindAnyObjectByType<SecurityRoom>();
                        if (!booth) { Finish($"no security office on seed {gen.seed} (index {level.SecurityRoom})"); return; }
                        var room = level.Rooms[level.SecurityRoom];
                        Debug.Log($"BOOTH office is room {level.SecurityRoom + 1:00} '{room.displayName}', {booth.Size.x:0.##} x {booth.Size.y:0.##} m, " +
                                  $"{RoomCameras.Current.Count} cameras, monsters {Object.FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None).Length}");
                        step = 1;
                        next = Time.realtimeSinceStartup + 1;
                        return;
                    }
                    case 1:
                    {
                        var t = booth.transform;
                        var door = booth.Door.transform;
                        Lit(door.position - t.forward * 4.5f + Vector3.up * 1.8f + t.right * 1.2f, door.position + Vector3.up * 1.2f, "booth_out.png", false);
                        Lit(t.TransformPoint(new Vector3(0, 9, -3.5f)), t.TransformPoint(new Vector3(0, .5f, .3f)), "booth_cut.png", true);
                        Lit(door.position + t.forward * .4f + Vector3.up * 1.7f, t.TransformPoint(new Vector3(0, 1.2f, booth.Size.y * .5f)), "booth_in.png", false);
                        // Sit down at the desk, and make some noise in the camera rooms so the feeds show echoes.
                        booth.Sit(player);
                        ui = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                        var panel = booth.GetComponentInChildren<UIDocument>().panelSettings;
                        panel.targetTexture = ui;
                        panel.clearColor = true;
                        panel.colorClearValue = Color.clear;
                        Noise();
                        step = 2;
                        next = Time.realtimeSinceStartup + 1.2f;
                        return;
                    }
                    case 2:
                    {
                        SaveOver(player.view, ui, "booth_seat.png");
                        booth.GetType().GetMethod("Switch", Any).Invoke(booth, new object[] { 2 });
                        Noise();
                        step = 3;
                        next = Time.realtimeSinceStartup + 1.2f;
                        return;
                    }
                    case 3:
                    {
                        SaveOver(player.view, ui, "booth_switch.png");
                        Debug.Log($"BOOTH selected cam {booth.Selected + 1}, charge {booth.Charge:0} of {booth.Capacity:0} s");
                        booth.Stand();
                        // Stand inside facing the door, lock it, and pretend most of the cell is used.
                        var t = booth.transform;
                        var inside = booth.Door.transform.position + t.forward * 2.2f + t.right * .3f;
                        player.Teleport(inside, Quaternion.LookRotation(-t.forward));
                        player.view.transform.localRotation = Quaternion.Euler(-12, 0, 0);
                        booth.Toggle();
                        typeof(SecurityRoom).GetProperty("Charge").SetValue(booth, booth.Capacity * .42f);
                        step = 4;
                        next = Time.realtimeSinceStartup + 1.5f;
                        return;
                    }
                    case 4:
                    {
                        SoundBus.Emit(booth.transform.TransformPoint(new Vector3(0, .2f, 0)), 10, 1, SoundType.FootstepRun, null);
                        step = 5;
                        next = Time.realtimeSinceStartup + .5f;
                        return;
                    }
                    case 5:
                    {
                        SaveOver(player.view, ui, "booth_door.png");
                        Debug.Log($"BOOTH door locked {booth.Locked}, open {booth.Door.IsOpen}, state '{booth.LockState}'");
                        Finish("done");
                        return;
                    }
                }
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Noise()
        {
            foreach (var rig in RoomCameras.Current)
                SoundBus.Emit(rig.lookAt + Vector3.up * .2f, 18, 1, SoundType.FootstepRun, null);
        }

        // A plain lit render, no echo: to see the booth's shape.
        private static void Lit(Vector3 from, Vector3 to, string name, bool roofOff)
        {
            var hidden = new List<GameObject>();
            if (roofOff)
                foreach (var roof in Object.FindObjectsByType<EchoSound.Rooms.RoomCeiling>(FindObjectsSortMode.None))
                    if (roof.gameObject.activeSelf) { roof.gameObject.SetActive(false); hidden.Add(roof.gameObject); }
            var eye = new GameObject("Lit").AddComponent<Camera>();
            eye.transform.position = from;
            eye.transform.rotation = Quaternion.LookRotation(to - from);
            eye.fieldOfView = 60;
            eye.nearClipPlane = .05f;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = new Color(.05f, .06f, .07f);
            eye.cullingMask &= ~(1 << EchoSound.UI.VisorHUD.Layer);
            var sun = new GameObject("Lit sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(55, 35, 0);
            sun.intensity = .9f;
            var lamp = new GameObject("Lit lamp").AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.range = 6;
            lamp.intensity = 1.6f;
            lamp.range = 9;
            lamp.transform.position = booth.transform.TransformPoint(new Vector3(0, 3f, 0));
            bool culling = EchoSound.VFX.EchoCulling.Enabled;
            EchoSound.VFX.EchoCulling.Enabled = false;
            RenderSettings.ambientLight = new Color(.25f, .27f, .28f);
            var rt = new RenderTexture(1920, 1080, 24);
            eye.aspect = 16 / 9f;
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            File.WriteAllBytes(Out(name), Read(rt).EncodeToPNG());
            rt.Release();
            EchoSound.VFX.EchoCulling.Enabled = culling;
            Object.DestroyImmediate(eye.gameObject);
            Object.DestroyImmediate(sun.gameObject);
            Object.DestroyImmediate(lamp.gameObject);
            foreach (var g in hidden) g.SetActive(true);
            Debug.Log("BOOTH saved " + name);
        }

        private static void SaveOver(Camera eye, RenderTexture over, string name)
        {
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            var under = Read(rt);
            rt.Release();
            var top = Read(over);
            var a = under.GetPixels();
            var b = top.GetPixels();
            for (int i = 0; i < a.Length; i++) { a[i] = Color.Lerp(a[i], new Color(b[i].r, b[i].g, b[i].b, 1), b[i].a); a[i].a = 1; }
            under.SetPixels(a);
            under.Apply();
            File.WriteAllBytes(Out(name), under.EncodeToPNG());
            Debug.Log("BOOTH saved " + name);
        }

        private static Texture2D Read(RenderTexture source)
        {
            RenderTexture.active = source;
            var image = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            image.Apply();
            RenderTexture.active = null;
            return image;
        }

        private static void Finish(string message)
        {
            Debug.Log("BOOTH end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
