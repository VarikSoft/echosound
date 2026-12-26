using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoSound.Editor
{
    internal static class FoleyClips
    {
        public static AudioClip[] Load(string folder, string action)
        {
            string path = $"Assets/EchoSound/Audio/Foley/{folder}";
            var clips = Directory.GetFiles(path, action + "_*.wav")
                .OrderBy(file => file, StringComparer.Ordinal)
                .Select(file => AssetDatabase.LoadAssetAtPath<AudioClip>(file.Replace('\\', '/')))
                .ToArray();
            if (clips.Length == 0 || clips.Any(clip => clip == null))
                throw new InvalidOperationException($"Missing or unimported recordings for {path}/{action}.");
            return clips;
        }
    }
}
