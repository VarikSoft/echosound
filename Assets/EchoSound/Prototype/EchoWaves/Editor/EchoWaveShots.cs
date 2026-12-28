using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Prototype
{
    // Prototype only: freezes one walking moment in a training dive and renders it
    // with every wave variant of Hidden/EchoSound/EchoWaves. The game itself is untouched.
    [InitializeOnLoad]
    public static class EchoWaveShots
    {
        private const string Flag = "EchoWaveShots.Active";
        private const int Steps = 6;
        private static readonly int[] Variants = { 8 };
        private static int frame, scene, step, frozenFrames;
        private static float startAt = -1, nextStep;
        private static bool descended, frozen;

        static EchoWaveShots()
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
            if (frame % 300 == 0) Debug.Log($"WAVES beat {frame} scene={scene} step={step}");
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
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; nextStep = startAt + 18; return; }
                if (lootScene != scene) { lootScene = scene; PlaceLoot(stats.transform); }
                var player = stats.GetComponent<FirstPersonPlayer>();
                var body = player.transform;

                if (frozen)
                {
                    if (++frozenFrames < 4) return;
                    foreach (int v in Variants) Save(player.view, v);
                    Time.timeScale = 1;
                    frozen = false;
                    step = 0;
                    if (++scene == 3) { Finish("done"); return; }
                    if (scene == 1) body.Rotate(0, 150, 0);
                    else SpawnMonster(body);
                    nextStep = Time.realtimeSinceStartup + 4;
                    return;
                }
                if (Time.realtimeSinceStartup < nextStep) return;
                if (step < Steps)
                {
                    // A walk towards the view: earlier steps lie behind the diver.
                    var at = body.position - body.forward * ((Steps - 1 - step) * .6f);
                    SoundBus.Emit(at, 32, 1, SoundType.FootstepWalk, body.gameObject);
                    if (monster)
                    {
                        // The monster calls twice; its sound paints the area around it.
                        if (step == 2 || step == 5) SoundBus.Emit(monster.transform.position + Vector3.up, 18, 1, SoundType.Enemy, monster);
                    }
                    else
                    {
                        if (step == 2) SoundBus.Emit(body.position + body.forward * 7 + body.right * 2, 20, 1, SoundType.Impact);
                    }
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

        private static GameObject monster;
        private static int lootScene = -1;

        // Test pickups in view, plus every salvage core of the level, drawn with the loot marker.
        private static void PlaceLoot(Transform body)
        {
            var marker = new Material(Shader.Find("Hidden/EchoSound/LootMarker"));
            foreach (var core in Object.FindObjectsByType<EchoSound.Testing.SalvageCore>(FindObjectsSortMode.None))
                core.GetComponent<Renderer>().sharedMaterial = marker;
            var catalog = AssetDatabase.LoadAssetAtPath<EchoSound.Testing.SalvageCatalog>("Assets/EchoSound/Settings/Salvage.asset");
            var spots = new[] { body.forward * 2.2f - body.right * 1.1f, body.forward * 2.8f + body.right * 1.6f };
            for (int i = 0; i < spots.Length; i++)
            {
                var at = body.position + spots[i];
                if (Physics.Raycast(at + Vector3.up * 2, Vector3.down, out var hit, 6)) at = hit.point;
                var item = new GameObject("Test loot", typeof(MeshFilter), typeof(MeshRenderer));
                var mesh = catalog.items[(i * 3 + scene) % catalog.items.Length].mesh;
                item.GetComponent<MeshFilter>().sharedMesh = mesh;
                item.GetComponent<MeshRenderer>().sharedMaterial = marker;
                float scale = .6f / Mathf.Max(.05f, mesh.bounds.size.magnitude);
                item.transform.localScale = Vector3.one * Mathf.Max(1, scale);
                item.transform.position = at - Vector3.up * mesh.bounds.min.y * Mathf.Max(1, scale);
                item.transform.rotation = Quaternion.Euler(0, 37 * i + 20, 0);
            }
            Debug.Log("WAVES loot placed");
        }

        private static void SpawnMonster(Transform body)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/StalkerMonster.prefab");
            var at = body.position + body.forward * 5.5f + body.right * .8f;
            if (Physics.Raycast(at + Vector3.up * 2, Vector3.down, out var hit, 6)) at = hit.point;
            monster = Object.Instantiate(prefab, at, Quaternion.LookRotation(-body.forward));
            // Posed only: no AI, so it neither moves nor attacks during the shot.
            foreach (var c in monster.GetComponentsInChildren<EchoSound.Combat.StalkerController>()) c.enabled = false;
            Debug.Log("WAVES monster at " + at);
        }

        private static void Save(Camera eye, int variant)
        {
            var effect = eye.GetComponent<EchoSound.VFX.EcholocationEffect>();
            var shader = Shader.Find("Hidden/EchoSound/EchoWaves");
            if (effect.echolocationShader != shader)
            {
                effect.echolocationShader = shader;
                var field = typeof(EchoSound.VFX.EcholocationEffect).GetField("material", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                Object.DestroyImmediate((Material)field.GetValue(effect));
                field.SetValue(effect, null);
            }
            Shader.SetGlobalFloat("_EchoWaveVariant", variant);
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
            File.WriteAllBytes(Path.Combine(dir, $"wave{scene}_{variant}.png"), image.EncodeToPNG());
            Debug.Log($"WAVES saved {scene}_{variant}");
        }

        private static void Finish(string message)
        {
            Debug.Log("WAVES end: " + message);
            Time.timeScale = 1;
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
