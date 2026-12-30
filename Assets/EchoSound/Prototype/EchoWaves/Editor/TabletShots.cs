using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using EchoSound.Sound;

namespace EchoSound.Prototype
{
    // Check only: in a training dive, raises the camera tablet and saves the diver's view with
    // the tablet on top: tab0 first camera, tab1 next camera, tab2 a calling monster in view.
    [InitializeOnLoad]
    public static class TabletShots
    {
        private const string Flag = "TabletShots.Active";
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private static int frame, scene;
        private static float startAt = -1, shootAt, pingAt;
        private static bool descended, opened;
        private static RenderTexture ui;
        private static GameObject monster;
        private static Vector3 closeAt;

        static TabletShots()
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
            if (frame % 300 == 0) Debug.Log($"TAB beat {frame} scene={scene}");
            if (frame > 200000) { Finish("frame timeout"); return; }
            try
            {
                if (!descended && frame >= 200)
                {
                    var hub = Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>();
                    if (hub && hub.GetType().GetField("view", Any).GetValue(hub) != null)
                    {
                        descended = true;
                        // TAB_FULL=1: a full patrol floor instead of the two-room training dive.
                        bool full = System.Environment.GetEnvironmentVariable("TAB_FULL") == "1";
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, !full);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD) return;
                var player = stats.GetComponent<FirstPersonPlayer>();
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup < startAt + 16) return;
                // Monsters stay still, so a patrol floor cannot end the check early.
                foreach (var c in Object.FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None)) c.enabled = false;
                if (!player.TryGetComponent<EchoSound.Testing.CameraTablet>(out var tablet))
                {
                    tablet = player.gameObject.AddComponent<EchoSound.Testing.CameraTablet>();
                    return;
                }
                var type = tablet.GetType();
                if (!opened)
                {
                    opened = true;
                    var level = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>().Current;
                    Debug.Log($"TAB layout: rooms {level.Rooms.Count}, holes {level.Graph.Holes.Count}, halls {level.Halls.Count}: " +
                        string.Join(", ", level.Halls.ConvertAll(h => $"{level.Rooms[h.First].name}+{level.Rooms[h.Second].name}")));
                    // The window is fitted with the screen's aspect; the shots render at 16:9.
                    player.view.aspect = 16 / 9f;
                    var document = (UIDocument)type.GetField("document", Any).GetValue(tablet);
                    ui = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                    document.panelSettings.targetTexture = ui;
                    document.panelSettings.clearColor = true;
                    document.panelSettings.colorClearValue = Color.clear;
                    type.GetMethod("Open", Any).Invoke(tablet, null);
                    var feeds = (System.Collections.IList)type.GetField("feeds", Any).GetValue(tablet);
                    Debug.Log($"TAB feeds {feeds.Count}");
                    foreach (var f in feeds)
                    {
                        var pivot = (Transform)f.GetType().GetField("pivot").GetValue(f);
                        Debug.Log($"TAB camera {pivot.name} at {pivot.position} room {f.GetType().GetField("room").GetValue(f)}");
                    }
                    shootAt = Time.realtimeSinceStartup + 3.5f;
                    pingAt = Time.realtimeSinceStartup + 1.5f;
                    return;
                }
                if (pingAt > 0 && Time.realtimeSinceStartup >= pingAt)
                {
                    pingAt = 0;
                    type.GetField("nextPing", Any).SetValue(tablet, 0f);
                    type.GetMethod("Ping", Any).Invoke(tablet, null);
                    Debug.Log("TAB ping");
                }
                if (Time.realtimeSinceStartup < shootAt) return;
                if (scene == 3)
                {
                    SaveOutside(player);
                    // Close-up of a room camera: tablet put away, a blink and a step nearby.
                    type.GetMethod("Close", Any).Invoke(tablet, null);
                    var rig = EchoSound.Testing.RoomCameras.Current[0];
                    var at = rig.pivot.position + (rig.lookAt - rig.pivot.position).normalized * 1.3f;
                    EchoSound.VFX.EcholocationManager.Instance.ClearAllPulses();
                    EchoSound.VFX.EcholocationManager.Instance.EmitGlow(rig.led.position, .8f, 2f, new Color(1, .12f, .08f), .7f);
                    closeAt = at;
                    scene = 4;
                    shootAt = Time.realtimeSinceStartup + .2f;
                    return;
                }
                if (scene == 4)
                {
                    var rig = EchoSound.Testing.RoomCameras.Current[0];
                    SaveFrom(closeAt, rig.pivot.position, "tab4.png", 50);
                    // The same camera with a step lighting the room, to see the whole model.
                    SoundBus.Emit(closeAt, 4, .5f, SoundType.FootstepWalk, null);
                    scene = 5;
                    shootAt = Time.realtimeSinceStartup + .5f;
                    return;
                }
                if (scene == 5)
                {
                    var rig = EchoSound.Testing.RoomCameras.Current[0];
                    SaveFrom(closeAt, rig.pivot.position, "tab5.png", 50);
                    Finish("done");
                    return;
                }
                Save(player.view);
                var raw = Read((RenderTexture)type.GetField("screen", Any).GetValue(tablet));
                File.WriteAllBytes(Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), $"raw{scene}.png"), raw.EncodeToPNG());
                scene++;
                if (scene == 3)
                {
                    if (monster) Object.Destroy(monster);
                    // Steps around the diver so the onlooker sees the body and the tablet.
                    for (int i = 0; i < 3; i++)
                        SoundBus.Emit(player.transform.position + player.transform.forward * (1 + i), 14, 1, SoundType.FootstepWalk, player.gameObject);
                    shootAt = Time.realtimeSinceStartup + .9f;
                    return;
                }
                if (scene == 1)
                {
                    type.GetMethod("Switch", Any).Invoke(tablet, new object[] { 1 });
                    pingAt = Time.realtimeSinceStartup + .8f;
                }
                if (scene == 2)
                {
                    type.GetMethod("Switch", Any).Invoke(tablet, new object[] { -1 });
                    var feeds = (System.Collections.IList)type.GetField("feeds", Any).GetValue(tablet);
                    var feed = feeds[(int)type.GetField("current", Any).GetValue(tablet)];
                    var at = (Vector3)feed.GetType().GetField("lookAt").GetValue(feed);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/StalkerMonster.prefab");
                    if (Physics.Raycast(at + Vector3.up * 2, Vector3.down, out var hit, 6)) at = hit.point;
                    monster = Object.Instantiate(prefab, at, Quaternion.identity);
                    foreach (var c in monster.GetComponentsInChildren<EchoSound.Combat.StalkerController>()) c.enabled = false;
                    for (int i = 0; i < 3; i++)
                        SoundBus.Emit(at + Vector3.up, 16, 1, SoundType.Enemy, monster);
                }
                shootAt = Time.realtimeSinceStartup + (scene == 2 ? 1.2f : 2.5f);
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        // How a teammate sees the diver: a separate echo camera in front, looking back at them.
        private static void SaveOutside(FirstPersonPlayer player)
        {
            var body = player.transform;
            var eye = new GameObject("Onlooker").AddComponent<Camera>();
            eye.transform.position = body.position + body.forward * 1.9f + body.right * .9f + Vector3.up * 1.55f;
            eye.transform.LookAt(body.position + Vector3.up * 1.25f);
            eye.fieldOfView = 55;
            eye.cullingMask &= ~(1 << EchoSound.UI.VisorHUD.Layer);
            eye.gameObject.AddComponent<EchoSound.VFX.EcholocationEffect>();
            var target = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = target;
            eye.Render();
            eye.Render();
            eye.targetTexture = null;
            var image = Read(target);
            target.Release();
            File.WriteAllBytes(Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), "tab3.png"), image.EncodeToPNG());
            Debug.Log("TAB saved 3");
            Object.DestroyImmediate(eye.gameObject);
        }

        private static void SaveFrom(Vector3 from, Vector3 target, string name, float fov)
        {
            var eye = new GameObject("Onlooker").AddComponent<Camera>();
            eye.transform.position = from;
            eye.transform.LookAt(target);
            eye.fieldOfView = fov;
            eye.nearClipPlane = .02f;
            eye.cullingMask &= ~(1 << EchoSound.UI.VisorHUD.Layer);
            eye.gameObject.AddComponent<EchoSound.VFX.EcholocationEffect>();
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.Render();
            eye.targetTexture = null;
            File.WriteAllBytes(Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), name), Read(rt).EncodeToPNG());
            rt.Release();
            Debug.Log("TAB saved " + name);
            Object.DestroyImmediate(eye.gameObject);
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

        private static void Save(Camera eye)
        {
            var target = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = target;
            eye.Render();
            eye.targetTexture = null;
            var view = Read(target);
            target.Release();
            var top = Read(ui);
            var a = view.GetPixels();
            var b = top.GetPixels();
            for (int i = 0; i < a.Length; i++)
            {
                var c = b[i];
                a[i] = Color.Lerp(a[i], c, c.a);
                a[i].a = 1;
            }
            view.SetPixels(a);
            view.Apply();
            string dir = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT");
            File.WriteAllBytes(Path.Combine(dir, $"tab{scene}.png"), view.EncodeToPNG());
            Debug.Log($"TAB saved {scene}");
        }

        private static void Finish(string message)
        {
            Debug.Log("TAB end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
