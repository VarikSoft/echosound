using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Prototype
{
    // Check only: in a training dive, the same walk seen with the normal echo, with night vision,
    // and with night vision and a posed monster. Saves nv0..nv2.png to HUD_SHOTS_OUT.
    [InitializeOnLoad]
    public static class NightVisionShots
    {
        private const string Flag = "NightVisionShots.Active";
        private const int Steps = 6;
        private static int frame, scene, step, frozenFrames;
        private static float startAt = -1, nextStep;
        private static bool descended, frozen, turned;
        private static GameObject monster;
        // NV_TURN: how far the diver turns before the shots (degrees); NV_TAG prefixes the file names.
        private static float Turn => float.TryParse(System.Environment.GetEnvironmentVariable("NV_TURN"), out float v) ? v : 150;
        private static string Tag => System.Environment.GetEnvironmentVariable("NV_TAG") ?? "";

        static NightVisionShots()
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
            if (frame % 300 == 0) Debug.Log($"NV beat {frame} scene={scene} step={step}");
            if (frame > 200000) { Finish("frame timeout"); return; }
            try
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
                if (!descended && frame >= 200)
                {
                    var hub = Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>();
                    if (hub && hub.GetType().GetField("view", any).GetValue(hub) != null)
                    {
                        descended = true;
                        hub.GetType().GetProperty("IsTraining", any).SetValue(hub, true);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD) return;
                var player = stats.GetComponent<FirstPersonPlayer>();
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; nextStep = startAt + 18; return; }
                if (!turned && Time.realtimeSinceStartup > startAt + 14) { turned = true; player.transform.Rotate(0, Turn, 0); }
                var body = player.transform;
                if (!body.TryGetComponent<EchoSound.Testing.NightVision>(out var vision))
                {
                    vision = body.gameObject.AddComponent<EchoSound.Testing.NightVision>();
                    Debug.Log("NV component added");
                }

                if (frozen)
                {
                    if (++frozenFrames < 4) return;
                    Save(player.view);
                    Time.timeScale = 1;
                    frozen = false;
                    step = 0;
                    if (++scene == 3) { Finish("done"); return; }
                    EchoSound.VFX.EcholocationManager.Instance.ClearAllPulses();
                    vision.Set(true);
                    Debug.Log("NV active " + vision.Active);
                    if (scene == 2) SpawnMonster(body);
                    nextStep = Time.realtimeSinceStartup + 4;
                    return;
                }
                if (Time.realtimeSinceStartup < nextStep) return;
                if (step < Steps)
                {
                    var at = body.position - body.forward * ((Steps - 1 - step) * .6f);
                    SoundBus.Emit(at, 32, 1, SoundType.FootstepWalk, body.gameObject);
                    if (monster && (step == 2 || step == 5)) SoundBus.Emit(monster.transform.position + Vector3.up, 18, 1, SoundType.Enemy, monster);
                    if (!monster && step == 2) SoundBus.Emit(body.position + body.forward * 7 + body.right * 2, 20, 1, SoundType.Impact);
                    step++;
                    nextStep = Time.realtimeSinceStartup + (step == Steps ? .35f : .45f);
                    return;
                }
                Time.timeScale = 0;
                frozen = true;
                frozenFrames = 0;
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void SpawnMonster(Transform body)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/StalkerMonster.prefab");
            var at = body.position + body.forward * 5.5f + body.right * .8f;
            if (Physics.Raycast(at + Vector3.up * 2, Vector3.down, out var hit, 6)) at = hit.point;
            monster = Object.Instantiate(prefab, at, Quaternion.LookRotation(-body.forward));
            foreach (var c in monster.GetComponentsInChildren<EchoSound.Combat.StalkerController>()) c.enabled = false;
        }

        private static void Save(Camera eye)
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
            File.WriteAllBytes(Path.Combine(dir, $"{Tag}nv{scene}.png"), image.EncodeToPNG());
            Debug.Log($"NV saved {scene}");
        }

        private static void Finish(string message)
        {
            Debug.Log("NV end: " + message);
            Time.timeScale = 1;
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
