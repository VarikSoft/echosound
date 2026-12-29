using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Prototype
{
    // Check only: on a full patrol floor, counts every sound pulse by source and type for 40 s
    // while the diver stands still, and how many spheres are live at once. Logs CENSUS lines.
    [InitializeOnLoad]
    public static class WaveCensus
    {
        private const string Flag = "WaveCensus.Active";
        private const float Span = 40;
        private const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        private static int frame, samples;
        private static float startAt = -1;
        private static bool descended, listening;
        private static readonly Dictionary<string, List<float>> seen = new();
        private static readonly Dictionary<string, float> radius = new();
        private static float mainSum, wideSum; private static int mainMax, wideMax;

        static WaveCensus()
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

        private static void Heard(SoundEvent s)
        {
            if (startAt < 0) return;
            string who = s.Source ? s.Source.name.Replace("(Clone)", "") : "(none)";
            string key = $"{who} / {s.Type}";
            if (!seen.TryGetValue(key, out var list)) seen[key] = list = new List<float>();
            list.Add(Time.time);
            radius[key] = Mathf.Max(radius.TryGetValue(key, out float r) ? r : 0, s.Radius);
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
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, false);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD) return;
                if (!listening) { listening = true; SoundBus.OnSoundEmitted += Heard; }
                if (startAt < 0) { startAt = Time.time + 4; return; }
                if (Time.time < startAt) return;
                int main = Shader.GetGlobalInt("_EchoPulseCount"), wide = Shader.GetGlobalInt("_EchoWidePulseCount");
                mainSum += main; wideSum += wide; samples++;
                mainMax = Mathf.Max(mainMax, main); wideMax = Mathf.Max(wideMax, wide);
                if (Time.time < startAt + Span) return;
                Debug.Log($"CENSUS spheres live: main avg {mainSum / samples:F1} max {mainMax} | wide avg {wideSum / samples:F1} max {wideMax}");
                foreach (var pair in seen.OrderByDescending(p => p.Value.Count))
                {
                    var t = pair.Value;
                    float gap = t.Count > 1 ? (t[^1] - t[0]) / (t.Count - 1) : 0;
                    Debug.Log($"CENSUS {pair.Key}: {t.Count} in {Span}s ({t.Count / Span:F2}/s), mean gap {gap:F2}s, radius {radius[pair.Key]:F0}");
                }
                Finish("done");
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        private static void Finish(string message)
        {
            Debug.Log("CENSUS end: " + message);
            SoundBus.OnSoundEmitted -= Heard;
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
