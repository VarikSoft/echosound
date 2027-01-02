using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EchoSound.Editor
{
    /// <summary>The Windows build of the game: main menu, the level and Monster Lab.</summary>
    public static class WindowsBuild
    {
        [MenuItem("EchoSound/Build/Windows bunker")]
        public static void BuildWindowsBunker()
        {
            MenuSceneSetup.EnsureMainMenuAndBuildSettings();
            string[] scenes = { MenuSceneSetup.MainMenuScenePath, MenuSceneSetup.LevelScenePath, MenuSceneSetup.MonsterLabScenePath };
            const string output = "Builds/Bunker/EchoSound.exe";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = output,
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("Windows build failed: " + output);
            Debug.Log("Windows build ready: " + report.summary.outputPath);
        }
    }
}
