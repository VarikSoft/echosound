using System;
using UnityEditor;
using UnityEngine;

namespace EchoSound.Editor.Tests
{
    /// <summary>Batch entry: the layout, sector spawn and corridor checks. Logs LAYOUT_BATCH_SUCCESS.</summary>
    public static class LayoutBatch
    {
        public static void Run()
        {
            try
            {
                GenerationChecks.ValidateLayouts();
                GenerationChecks.ValidateSectorSpawns();
                CorridorChecks.Validate();
                Debug.Log("LAYOUT_BATCH_SUCCESS");
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }
    }
}
