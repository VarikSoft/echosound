using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Prototype
{
    // Mock only: renders each MenuConcept screen over a game frame (CONCEPT_BACK) inside the helmet mask,
    // and saves concept_*.png to HUD_SHOTS_OUT.
    [InitializeOnLoad]
    public static class ConceptShots
    {
        private const string Flag = "ConceptShots.Active";
        private const string Folder = "Assets/EchoSound/Prototype/MenuConcept/";
        private static readonly string[] Screens = { "pause", "settings", "confirm", "death", "debrief", "struggle", "record", "map" };
        private static int index = -1, wait;
        private static UIDocument document;
        private static RenderTexture ui;

        static ConceptShots()
        {
            if (!SessionState.GetBool(Flag, false)) return;
            EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            try
            {
                if (index < 0)
                {
                    ui = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32);
                    var panel = ScriptableObject.CreateInstance<PanelSettings>();
                    panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/EchoSound/Resources/Visor/Theme.tss");
                    panel.scaleMode = PanelScaleMode.ConstantPixelSize;
                    panel.targetTexture = ui;
                    panel.clearColor = true;
                    panel.colorClearValue = Color.clear;
                    document = new GameObject("Concept").AddComponent<UIDocument>();
                    document.panelSettings = panel;
                    index = 0; Load(); return;
                }
                if (--wait > 0) return;
                Save(Screens[index]);
                if (++index == Screens.Length) { Finish("done"); return; }
                Load();
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Load()
        {
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Folder + Screens[index] + ".uxml");
            wait = 8;
        }

        private static void Save(string name)
        {
            var back = new Texture2D(2, 2);
            back.LoadImage(File.ReadAllBytes(System.Environment.GetEnvironmentVariable("CONCEPT_BACK")));
            var mask = new Texture2D(2, 2);
            mask.LoadImage(File.ReadAllBytes("Assets/EchoSound/Resources/Visor/HelmetMask.png"));
            RenderTexture.active = ui;
            var over = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            over.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); over.Apply();
            RenderTexture.active = null;
            var a = back.GetPixels(); var m = mask.GetPixels(); var b = over.GetPixels();
            for (int i = 0; i < a.Length; i++)
            {
                var c = Color.Lerp(a[i], new Color(b[i].r, b[i].g, b[i].b, 1), b[i].a);
                c *= Mathf.Lerp(1f, 0.04f, m[i].a); c.a = 1; a[i] = c;
            }
            back.SetPixels(a); back.Apply();
            File.WriteAllBytes(Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), "concept_" + name + ".png"), back.EncodeToPNG());
            Debug.Log("CONCEPT saved " + name);
        }

        private static void Finish(string message)
        {
            Debug.Log("CONCEPT end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
