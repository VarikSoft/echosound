using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace EchoSound.Prototype
{
    // Check only: photographs the screens still in the old style. The main menu and its pages first, then
    // the dry dock and each of its stations, then the screen HUD's prompts and notices during a training
    // dive, and the floor map. Saves old_*.png from the game view to HUD_SHOTS_OUT. Logs OLDUI lines.
    [InitializeOnLoad]
    public static class OldUiShots
    {
        private const string Flag = "OldUiShots.Active";
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static int frame, step, wait;
        private static float startAt = -1;

        static OldUiShots()
        {
            if (!SessionState.GetBool(Flag, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += change => { if (change == PlayModeStateChange.EnteredPlayMode) EditorApplication.LockReloadAssemblies(); };
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/MainMenu.unity");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static readonly string[] MenuPages = { "home", "sectors", "options", "confirm", "lan-page", "loading" };
        private static readonly string[] DockPages = { "None", "Supply", "Crew", "Charts", "Lift" };

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            frame++;
            if (frame > 200000) { Finish("frame timeout"); return; }
            if (--wait > 0) return;
            try
            {
                // 0-3: main menu pages, each shown alone.
                if (step < MenuPages.Length)
                {
                    if (frame < 300) return;
                    var root = Menu();
                    if (root == null) return;
                    foreach (var page in MenuPages) root.Q(page)?.EnableInClassList("hidden", page != MenuPages[step]);
                    Shot("ui_menu_" + MenuPages[step], 20);
                    step++;
                    return;
                }
                if (step == MenuPages.Length)
                {
                    SceneManager.LoadScene("GenerationTest");
                    step++;
                    wait = 400;
                    return;
                }
                // Dry dock stations.
                int dockStart = MenuPages.Length + 1;
                var hub = Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>();
                if (step < dockStart + DockPages.Length)
                {
                    var view = hub ? hub.GetType().GetField("view", Any).GetValue(hub) : null;
                    if (view == null) return;
                    var stationType = typeof(EchoSound.Testing.DiveHub).GetNestedType("Station", Any);
                    var page = System.Enum.Parse(stationType, DockPages[step - dockStart]);
                    view.GetType().GetMethod("Show").Invoke(view, new[] { page });
                    if (DockPages[step - dockStart] == "Lift") view.GetType().GetMethod("Lift").Invoke(view, new object[] { true, true, 0 });
                    Shot("ui_dock_" + DockPages[step - dockStart].ToLower(), 20);
                    step++;
                    return;
                }
                if (step == dockStart + DockPages.Length)
                {
                    var view = hub.GetType().GetField("view", Any).GetValue(hub);
                    view.GetType().GetMethod("Show").Invoke(view, new[] { System.Enum.Parse(typeof(EchoSound.Testing.DiveHub).GetNestedType("Station", Any), "None") });
                    // The dive screens are photographed by MenuShots, which renders the cameras itself.
                    Finish("done");
                    return;
                }
                // In the dive: the old screen HUD bits, all shown at once, then the floor map.
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD || stats.Visor == null) return;
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup < startAt + 14) return;
                var game = Game();
                game.Q("dock")?.AddToClassList("hidden");
                var blackout = game.Q("blackout");
                if (blackout != null) blackout.style.opacity = 0;
                if (step == dockStart + DockPages.Length + 1)
                {
                    foreach (var type in new[] { typeof(EchoSound.UI.PlayerStatsHUD), typeof(EchoSound.Testing.ExtractionMission) })
                        foreach (var b in Object.FindObjectsByType(type, FindObjectsSortMode.None)) ((Behaviour)b).enabled = false;
                    void Show(string name, string text = null)
                    {
                        var e = game.Q(name);
                        if (e == null) { Debug.Log("OLDUI missing " + name); return; }
                        e.RemoveFromClassList("hidden");
                        e.style.display = DisplayStyle.Flex;
                        if (text != null && e is Label label) label.text = text;
                    }
                    Show("prompt"); Show("verb", "Open"); Show("kind", "door"); Show("use-key");
                    Show("cargo-notice", "+40 cr  Brass sextant");
                    Show("bin-marker");
                    var bin = game.Q("bin-marker");
                    if (bin != null) { bin.style.position = Position.Absolute; bin.style.left = 1300; bin.style.top = 420; }
                    Show("crew-rescue"); Show("crew-rescue-text", "Hold E  free diver 02");
                    Show("crew-aid"); Show("crew-aid-text", "Hold E  patch diver 02");
                    Show("objective"); Show("instruction", "Find salvage and carry it to the bin");
                    Show("bonus-contract"); Show("bonus-instruction", "Recover the core from room 14");
                    Shot("old_hud", 20);
                    step++;
                    return;
                }
                if (step == dockStart + DockPages.Length + 2)
                {
                    foreach (var name in new[] { "prompt", "cargo-notice", "bin-marker", "crew-rescue", "crew-aid", "objective" })
                        game.Q(name)?.AddToClassList("hidden");
                    var map = Object.FindAnyObjectByType<EchoSound.Testing.FacilityMap>();
                    map.GetType().GetField("open", Any).SetValue(map, true);
                    Shot("old_map_keys", 30);
                    step++;
                    return;
                }
                Finish("done");
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static VisualElement Menu()
        {
            foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (doc.rootVisualElement?.Q("home") != null) return doc.rootVisualElement;
            return null;
        }

        private static VisualElement Game()
        {
            foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                if (doc.rootVisualElement?.Q("hud") != null) return doc.rootVisualElement;
            return null;
        }

        // The game view is captured at the end of the frame after the UI has laid out.
        private static void Shot(string name, int frames)
        {
            string dir = System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT");
            string path = Path.Combine(dir, name + ".png");
            int at = frame + frames / 2;
            void Capture()
            {
                if (frame < at) return;
                EditorApplication.update -= Capture;
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log("OLDUI saved " + name);
            }
            EditorApplication.update += Capture;
            wait = frames;
        }

        private static void Finish(string message)
        {
            Debug.Log("OLDUI end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
