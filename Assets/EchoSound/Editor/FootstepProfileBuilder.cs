using System.IO;
using UnityEditor;
using UnityEngine;
using EchoSound.Sound;

namespace EchoSound.Editor
{
    /// <summary>
    /// Automatically builds SoundCue assets from imported footstep audio clips,
    /// configures a SurfaceAudioProfile for Metal, Concrete, Wood, and Soft materials,
    /// and assigns the profile to the FirstPersonPlayer prefab.
    /// </summary>
    public static class FootstepProfileBuilder
    {
        private const string AudioSettingsDir = "Assets/EchoSound/Settings/Audio";
        private const string CuesDir = "Assets/EchoSound/Settings/Audio/SoundCues/Footsteps";
        private const string ProfilePath = AudioSettingsDir + "/PlayerFootstepProfile.asset";
        private const string PlayerPrefabPath = "Assets/EchoSound/Prefabs/Player/FirstPersonPlayer.prefab";

        [InitializeOnLoadMethod]
        private static void AutoInit()
        {
            EditorApplication.delayCall += () =>
            {
                var existing = AssetDatabase.LoadAssetAtPath<SurfaceAudioProfile>(ProfilePath);
                if (existing == null || existing.defaultWalkCue == null)
                {
                    BuildAndWireFootsteps();
                }
            };
        }

        [MenuItem("EchoSound/Audio/Setup Footsteps and Wire Player")]
        public static void BuildAndWireFootsteps()
        {
            EnsureDirectory("Assets/EchoSound/Settings");
            EnsureDirectory(AudioSettingsDir);
            EnsureDirectory("Assets/EchoSound/Settings/Audio/SoundCues");
            EnsureDirectory(CuesDir);

            var metal = BuildSurface(AcousticMaterialKind.Metal);
            var concrete = BuildSurface(AcousticMaterialKind.Concrete);
            var wood = BuildSurface(AcousticMaterialKind.Wood);
            var soft = BuildSurface(AcousticMaterialKind.Soft);
            var profile = AssetDatabase.LoadAssetAtPath<SurfaceAudioProfile>(ProfilePath);
            bool isNewProfile = profile == null;
            if (isNewProfile) profile = ScriptableObject.CreateInstance<SurfaceAudioProfile>();

            profile.surfaceSets = new[] { metal, concrete, wood, soft };
            profile.clothingCue = GetOrCreateCue(CuesDir + "/Clothing.asset",
                FoleyClips.Load("Player", "Cloth"), 0.28f, 0.92f, 1.08f, 0.85f, 0f);
            profile.defaultWalkCue = concrete.walkCue;
            profile.defaultCrouchCue = concrete.crouchCue;
            profile.defaultRunCue = concrete.runCue;
            profile.defaultJumpCue = concrete.jumpCue;
            profile.defaultLandCue = concrete.landCue;
            profile.defaultImpactCue = concrete.impactCue;

            if (isNewProfile)
            {
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            else
            {
                EditorUtility.SetDirty(profile);
            }

            WirePlayerPrefab(profile);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[FootstepProfileBuilder] Successfully built footstep sound cues and wired SurfaceAudioProfile to Player prefab at {ProfilePath}");
        }

        private static void WirePlayerPrefab(SurfaceAudioProfile profile)
        {
            if (!File.Exists(PlayerPrefabPath))
            {
                Debug.LogWarning($"[FootstepProfileBuilder] Player prefab not found at {PlayerPrefabPath}");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            try
            {
                var emitter = root.GetComponent<PlayerSoundEmitter>();
                if (emitter == null)
                {
                    emitter = root.AddComponent<PlayerSoundEmitter>();
                }

                if (emitter.surfaceAudio == profile) return;
                emitter.surfaceAudio = profile;
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                Debug.Log("[FootstepProfileBuilder] PlayerSoundEmitter.surfaceAudio wired to " + profile.name);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static SurfaceAudioProfile.SurfaceSoundSet BuildSurface(AcousticMaterialKind kind)
        {
            SoundCue Movement(string action, float volume) =>
                GetOrCreateCue($"{CuesDir}/Footstep_{kind}_{action}.asset", FoleyClips.Load(kind.ToString(), action),
                    volume, 0.97f, 1.03f, 0.9f, 0f);

            // Stride timing belongs to each character, so a shared cue must not throttle another player.
            return new SurfaceAudioProfile.SurfaceSoundSet
            {
                material = kind,
                walkCue = Movement("Walk", 0.78f),
                crouchCue = Movement("Crouch", 0.92f),
                runCue = Movement("Run", 0.86f),
                jumpCue = Movement("Jump", 0.81f),
                landCue = Movement("Land", 0.88f),
                impactCue = GetOrCreateCue($"{CuesDir}/Impact_{kind}.asset", FoleyClips.Load(kind.ToString(), "Impact"),
                    0.88f, 0.92f, 1.07f, 1f, 0.1f)
            };
        }

        private static SoundCue GetOrCreateCue(
            string assetPath,
            AudioClip[] clips,
            float baseVolume,
            float minPitch,
            float maxPitch,
            float spatialBlend,
            float cooldown)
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
            cue.volumeVariation = new Vector2(0.94f, 1.05f);
            cue.basePitch = 1.0f;
            cue.pitchVariation = new Vector2(minPitch, maxPitch);
            cue.spatialBlend = spatialBlend;
            cue.rolloffMode = AudioRolloffMode.Logarithmic;
            cue.minDistance = 1.5f;
            cue.maxDistance = 25f;
            cue.cooldown = cooldown;
            cue.emitToSoundBus = false;

            if (isNew)
            {
                AssetDatabase.CreateAsset(cue, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(cue);
            }
            return cue;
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
