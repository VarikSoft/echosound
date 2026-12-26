using System.IO;
using UnityEditor;
using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Editor
{
    /// <summary>
    /// Builds SoundCue assets for doors (open, close, blocked/locked)
    /// from the mastered door variations into Resources and Settings.
    /// </summary>
    public static class DoorAudioProfileBuilder
    {
        private const string ResourcesDoorsDir = "Assets/EchoSound/Resources/Audio/Doors";
        private const string SettingsDoorsDir = "Assets/EchoSound/Settings/Audio/SoundCues/Doors";

        private const string DefaultOpenPath = ResourcesDoorsDir + "/Door_Open_Default.asset";

        [InitializeOnLoadMethod]
        private static void AutoInit()
        {
            EditorApplication.delayCall += () =>
            {
                var existing = AssetDatabase.LoadAssetAtPath<SoundCue>(DefaultOpenPath);
                if (existing == null || existing.clips == null || existing.clips.Length == 0)
                {
                    BuildDoorSoundCues();
                }
            };
        }

        [MenuItem("EchoSound/Audio/Setup Door Sound Cues")]
        public static void BuildDoorSoundCues()
        {
            EnsureDirectory("Assets/EchoSound/Resources");
            EnsureDirectory("Assets/EchoSound/Resources/Audio");
            EnsureDirectory(ResourcesDoorsDir);

            EnsureDirectory("Assets/EchoSound/Settings/Audio/SoundCues");
            EnsureDirectory(SettingsDoorsDir);

            foreach (string material in new[] { "Metal", "Wood" })
            {
                foreach (string action in new[] { "Open", "Close", "Blocked" })
                {
                    string name = $"{material}_{action}";
                    var clips = FoleyClips.Load("Doors", name);
                    float volume = action == "Blocked" ? 0.8f : 0.88f;
                    CreateOrUpdateCue($"{ResourcesDoorsDir}/Door_{name}.asset", clips, volume);
                    if (material == "Metal")
                        CreateOrUpdateCue($"{ResourcesDoorsDir}/Door_{action}_Default.asset", clips, volume);
                    if (action != "Blocked")
                        CreateOrUpdateCue($"{SettingsDoorsDir}/Door_{name}.asset", clips, volume);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[DoorAudioProfileBuilder] Successfully built and registered door SoundCues in Resources/Audio/Doors and Settings/Audio/SoundCues/Doors.");
        }

        private static void CreateOrUpdateCue(string assetPath, AudioClip[] clips, float baseVolume)
        {
            var cue = AssetDatabase.LoadAssetAtPath<SoundCue>(assetPath);
            bool isNew = (cue == null);
            if (isNew)
            {
                cue = ScriptableObject.CreateInstance<SoundCue>();
            }

            cue.clips = clips;
            cue.selectionMode = ClipSelectionMode.RandomNoRepeat;
            cue.baseVolume = baseVolume;
            cue.volumeVariation = new Vector2(0.95f, 1.05f);
            cue.basePitch = 1.0f;
            cue.pitchVariation = new Vector2(0.98f, 1.02f);
            cue.spatialBlend = 1f;
            cue.rolloffMode = AudioRolloffMode.Logarithmic;
            cue.minDistance = 2.0f;
            cue.maxDistance = 28f;
            cue.cooldown = 0.15f;
            cue.emitToSoundBus = false;

            if (isNew)
            {
                AssetDatabase.CreateAsset(cue, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(cue);
            }
        }

        private static void EnsureDirectory(string relativePath)
        {
            if (!AssetDatabase.IsValidFolder(relativePath))
            {
                string parent = Path.GetDirectoryName(relativePath).Replace('\\', '/');
                string leaf = Path.GetFileName(relativePath);
                if (!AssetDatabase.IsValidFolder(parent))
                {
                    EnsureDirectory(parent);
                }
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }
    }
}
