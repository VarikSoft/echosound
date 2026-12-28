using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using EchoSound.Generation;
using EchoSound.Sound;
using EchoSound.VFX;

namespace EchoSound.Prototype
{
    // Prototype: plays the generated level, lights a corridor with one pulse and saves the HUD
    // concept in three states. Batch: -executeMethod EchoSound.Prototype.HudConceptShots.Run
    // without -quit or -nographics; HUD_SHOTS_OUT names the folder.
    [InitializeOnLoad]
    public static class HudConceptShots
    {
        private const string Flag = "HudConceptShots.Active";
        private static int frame, step, state, wait;
        private static float lightUntil;
        private static Camera eye;
        private static HudConcept hud;
        private static RenderTexture target;
        private static Vector3 position, forward;
        private static readonly System.Collections.Generic.List<(Vector3, string, int)> finds = new();

        static HudConceptShots()
        {
            if (SessionState.GetBool(Flag, false)) EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/GenerationTest.unity");
            foreach (var hub in Object.FindObjectsByType<EchoSound.Testing.DiveHub>(FindObjectsInactive.Include)) hub.enabled = false;
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (++frame > 6000) { Finish(2, "timeout"); return; }
            try
            {
                var generator = Object.FindAnyObjectByType<LevelGenerator>();
                switch (step)
                {
                    case 0:
                        if (generator == null || generator.Current == null || frame < 60) return;
                        Setup(generator);
                        SoundBus.Emit(position - Vector3.up * 1.5f, 32, 1, SoundType.FootstepWalk);
                        lightUntil = Time.time + 1.5f; step = 1;
                        break;
                    case 1:
                        if (Time.timeScale > 0 && Time.time < lightUntil) return;
                        Time.timeScale = 0;
                        Apply(state);
                        wait = frame + 4; step = 2;
                        break;
                    case 2:
                        if (frame < wait) return;
                        eye.Render();
                        eye.transform.Find("Visor camera").GetComponent<Camera>().Render();
                        Save(new[] { "calm", "pulse", "danger" }[state]);
                        if (++state == 3) { Finish(0, "done"); return; }
                        step = 1;
                        break;
                }
            }
            catch (System.Exception e) { Finish(3, e.ToString()); }
        }

        private static void Setup(LevelGenerator generator)
        {
            foreach (var camera in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude)) camera.enabled = false;
            foreach (var document in Object.FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsInactive.Exclude)) document.enabled = false;
            if (EcholocationManager.Instance == null) new GameObject("Echo manager").AddComponent<EcholocationManager>();
            var level = generator.Current;
            var (first, _) = level.CorridorRooms[0];
            var room = level.Rooms[first];
            forward = level.Corridors[0].transform.position - room.transform.position; forward.y = 0; forward.Normalize();
            position = room.transform.position + forward * 8 + Vector3.up * (room.AnchorPosition.y - room.transform.position.y + 1.6f);

            var go = new GameObject("Shot camera");
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward));
            eye = go.AddComponent<Camera>();
            eye.fieldOfView = 70; eye.nearClipPlane = .05f; eye.farClipPlane = 500;
            eye.clearFlags = CameraClearFlags.SolidColor; eye.backgroundColor = Color.black;
            target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            eye.targetTexture = target; eye.enabled = false;
            go.AddComponent<EcholocationEffect>();
            hud = new GameObject("HUD concept").AddComponent<HudConcept>();
            hud.Attach(eye);

            Vector3 right = Vector3.Cross(Vector3.up, forward), floor = position - Vector3.up * 1.45f;
            finds.Add((floor + forward * 3.2f - right * 1.1f, "обломок трубы", 12));
            finds.Add((floor + forward * 4.5f + right * 1.2f, "сонарный буй", 35));
            finds.Add((floor + forward * 9f + right * 2.8f + Vector3.up * .9f, "медный кабель", 8));
            foreach (var (point, _, _) in finds) hud.contacts.Add((point, false));
            hud.contacts.Add((floor + forward * 6.5f - right * 3.5f, true));
            hud.contacts.Add((floor - forward * 4f + right * 2f, false));
        }

        private static void Apply(int index)
        {
            hud.noise = new[] { .06f, .4f, .92f }[index];
            hud.stamina = new[] { 1f, .7f, .25f }[index];
            hud.damage = index == 2 ? .6f : 0;
            hud.cargo = index == 1 ? 52 : 40;
            hud.deposit = index == 1 ? 12 : 0;
            hud.prompt = index == 1;
            hud.carrying = index == 2; hud.weight = index == 2 ? 14 : 0;
            hud.ascent = index == 2;
            hud.finds.Clear();
            if (index == 1) hud.finds.AddRange(finds);
            hud.Refresh();
        }

        private static void Save(string name)
        {
            var readback = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            readback.Apply(false);
            RenderTexture.active = null;
            string folder = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT") ?? "C:/Temp";
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "unity_" + name + ".png"), readback.EncodeToPNG());
        }

        private static void Finish(int code, string reason)
        {
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            Debug.Log("HUD SHOTS end: " + reason);
            EditorApplication.Exit(code);
        }
    }
}
