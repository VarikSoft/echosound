using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoSound.Prototype
{
    // Temporary: plays the real game, starts a training dive and saves what the player sees.
    [InitializeOnLoad]
    public static class VisorLiveShots
    {
        private const string Flag = "VisorLiveShots.Active";
        private static int frame, shots;
        private static float startAt = -1, nextShot;
        private static bool pulsed;

        static VisorLiveShots()
        {
            if (!SessionState.GetBool(Flag, false)) return;
            EditorApplication.update += Tick;
            // The game edits player settings at run time; a recompile mid-dive would reset it.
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
            if (frame % 300 == 0)
            {
                var s = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                Debug.Log($"VISOR beat {frame} t={Time.realtimeSinceStartup - startAt:0} stats={(s ? s.showHUD.ToString() : "none")} visor={(s && s.Visor)} ts={Time.timeScale}");
            }
            if (frame > 200000) { Finish("frame timeout"); return; }
            try
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
                var hub = !SessionState.GetBool("VisorLiveShots.Descended", false) && frame >= 200 ? Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>() : null;
                if (hub && hub.GetType().GetField("view", any).GetValue(hub) != null)
                {
                    Debug.Log("VISOR descend at frame " + frame);
                    SessionState.SetBool("VisorLiveShots.Descended", true);
                    hub.GetType().GetProperty("IsTraining", any).SetValue(hub, true);
                    hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", any).Invoke(hub, null));
                    startAt = Time.realtimeSinceStartup;
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD || stats.Visor == null) return;
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                float due = startAt + 20 + shots * 6;
                var body = stats.GetComponent<FirstPersonPlayer>().transform;
                if (!pulsed && Time.realtimeSinceStartup >= due - 2)
                {
                    pulsed = true;
                    if (shots == 1) body.Rotate(0, 150, 0);
                    EchoSound.Sound.SoundBus.Emit(body.position, 32, 1, EchoSound.Sound.SoundType.FootstepWalk, body.gameObject);
                }
                if (Time.realtimeSinceStartup < due) return;
                pulsed = false;
                Save(stats, "live" + shots);
                if (++shots == 2) Finish("done");
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Save(EchoSound.UI.PlayerStatsHUD stats, string name)
        {
            var eye = stats.GetComponent<FirstPersonPlayer>().view;
            var target = new RenderTexture(1920, 1080, 24);
            var overlay = eye.transform.Find("Visor camera").GetComponent<Camera>();
            eye.targetTexture = overlay.targetTexture = target;
            var fit = typeof(EchoSound.UI.VisorHUD).GetMethod("Fit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            fit.Invoke(stats.Visor, null);
            eye.Render(); overlay.Render();
            eye.targetTexture = overlay.targetTexture = null;
            RenderTexture.active = target;
            var image = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); image.Apply();
            RenderTexture.active = null;
            string dir = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT");
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), image.EncodeToPNG());
            Debug.Log("VISOR saved " + name);
        }

        private static void Finish(string message)
        {
            Debug.Log("VISOR end: " + message);
            SessionState.SetBool(Flag, false);
            SessionState.SetBool("VisorLiveShots.Descended", false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
