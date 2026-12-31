using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Prototype
{
    // Check only: starts a training dive, then opens each screen seen during a dive (pause, settings,
    // confirm, death, report, grab, record, floor map) and saves it over the game view as menu_*.png
    // in HUD_SHOTS_OUT. The screen controllers are paused so they do not hide what is shown.
    [InitializeOnLoad]
    public static class MenuShots
    {
        private const string Flag = "MenuShots.Active";
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static readonly string[] Screens = { "pause", "settings", "confirm", "death", "debrief", "struggle", "record", "map", "oldhud" };
        private static int frame, index = -1, wait;
        private static float startAt = -1;
        private static bool descended;
        private static UIDocument document;
        private static PanelSettings panel;
        private static RenderTexture ui, view;
        private static bool oldClear;
        private static Color oldClearColor;

        static MenuShots()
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
                    var hub = Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>();
                    if (hub && hub.GetType().GetField("view", Any).GetValue(hub) != null)
                    {
                        descended = true;
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, true);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD || stats.Visor == null) return;
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup < startAt + 14) return;
                if (index < 0) { Setup(stats); index = 0; Show(Screens[0]); wait = 6; return; }
                if (--wait > 0) return;
                Save(stats, "menu_" + Screens[index]);
                if (++index == Screens.Length) { Finish("done"); return; }
                Show(Screens[index]);
                wait = 6;
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Setup(EchoSound.UI.PlayerStatsHUD stats)
        {
            foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (doc.rootVisualElement?.Q("pause") != null) document = doc;
            foreach (var type in new[] { typeof(EchoSound.UI.PauseMenuController), typeof(EchoSound.UI.PlayerStatsHUD), typeof(EchoSound.Testing.ExtractionMission) })
                foreach (var b in Object.FindObjectsByType(type, FindObjectsSortMode.None)) ((Behaviour)b).enabled = false;
            panel = document.panelSettings;
            ui = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32);
            view = new RenderTexture(1920, 1080, 24);
            oldClear = panel.clearColor;
            oldClearColor = panel.colorClearValue;
            panel.targetTexture = ui;
            panel.clearColor = true;
            panel.colorClearValue = Color.clear;
            // Something to show through: a pulse at the diver.
            var body = stats.transform;
            EchoSound.Sound.SoundBus.Emit(body.position, 32, 1, EchoSound.Sound.SoundType.FootstepWalk, body.gameObject);
        }

        private static void Show(string screen)
        {
            var root = document.rootVisualElement;
            foreach (var name in new[] { "pause", "death", "debrief", "record", "struggle", "floor-plan", "dock" })
                root.Q(name)?.AddToClassList("hidden");
            root.Q("live").RemoveFromClassList("hidden");
            var pause = root.Q("pause");
            pause.Q("paused").RemoveFromClassList("hidden");
            pause.Q("options").AddToClassList("hidden");
            pause.Q("confirm").AddToClassList("hidden");
            var map = Object.FindAnyObjectByType<EchoSound.Testing.FacilityMap>();
            map.GetType().GetField("open", Any).SetValue(map, screen == "map");
            switch (screen)
            {
                case "pause": pause.RemoveFromClassList("hidden"); break;
                case "settings": pause.RemoveFromClassList("hidden"); pause.Q("paused").AddToClassList("hidden"); pause.Q("options").RemoveFromClassList("hidden"); break;
                case "confirm": pause.RemoveFromClassList("hidden"); pause.Q("paused").AddToClassList("hidden"); pause.Q("confirm").RemoveFromClassList("hidden"); break;
                case "death": root.Q("death").RemoveFromClassList("hidden"); break;
                case "debrief": root.Q("debrief").RemoveFromClassList("hidden"); break;
                case "struggle": root.Q("struggle").RemoveFromClassList("hidden"); break;
                case "record": root.Q("record").RemoveFromClassList("hidden"); break;
                case "oldhud": OldHud(root); break;
            }
        }

        // The old screen HUD's prompts and notices, all at once, to see their style.
        private static void OldHud(VisualElement root)
        {
            void On(string name, string text = null)
            {
                var e = root.Q(name);
                if (e == null) { Debug.Log("MENU missing " + name); return; }
                e.RemoveFromClassList("hidden");
                if (text != null && e is Label label) label.text = text;
            }
            On("aim"); On("prompt"); On("use-key"); On("verb", "Open"); On("kind", "door");
            On("cargo-notice", "+40 cr  Brass sextant");
            On("bin-marker");
            var bin = root.Q("bin-marker");
            if (bin != null) { bin.style.position = Position.Absolute; bin.style.left = 1300; bin.style.top = 420; }
            On("crew-rescue"); On("crew-rescue-text", "Hold E  free diver 02");
            On("crew-aid"); On("crew-aid-text", "Hold E  patch diver 02");
            var aid = root.Q("crew-aid");
            if (aid != null) { aid.style.position = Position.Absolute; aid.style.top = 760; }
            On("objective"); On("instruction", "Find salvage and carry it to the bin");
            On("bonus-contract"); On("bonus-instruction", "Recover the core from room 14");
            // The bought radio, switched on, in the visor's item row.
            var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
            if (stats && stats.Visor)
            {
                stats.Visor.Show(true);
                stats.Visor.SetRadio(KeyCode.K, true);
            }
        }

        private static void Save(EchoSound.UI.PlayerStatsHUD stats, string name)
        {
            var eye = stats.GetComponent<FirstPersonPlayer>().view;
            var overlay = eye.transform.Find("Visor camera").GetComponent<Camera>();
            eye.targetTexture = overlay.targetTexture = view;
            typeof(EchoSound.UI.VisorHUD).GetMethod("Fit", Any).Invoke(stats.Visor, null);
            eye.Render(); overlay.Render();
            eye.targetTexture = overlay.targetTexture = null;
            var under = Read(view);
            var over = Read(ui);
            var a = under.GetPixels();
            var b = over.GetPixels();
            for (int i = 0; i < a.Length; i++) a[i] = Color.Lerp(a[i], new Color(b[i].r, b[i].g, b[i].b, 1), b[i].a);
            under.SetPixels(a); under.Apply();
            string dir = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT");
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), under.EncodeToPNG());
            Debug.Log("MENU saved " + name);
        }

        private static Texture2D Read(RenderTexture source)
        {
            RenderTexture.active = source;
            var image = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); image.Apply();
            RenderTexture.active = null;
            return image;
        }

        private static void Finish(string message)
        {
            if (panel) { panel.targetTexture = null; panel.clearColor = oldClear; panel.colorClearValue = oldClearColor; }
            Debug.Log("MENU end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
