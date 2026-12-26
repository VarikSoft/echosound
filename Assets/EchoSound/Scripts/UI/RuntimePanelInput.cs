using UnityEngine;
using UnityEngine.EventSystems;

namespace EchoSound.UI
{
    internal static class RuntimePanelInput
    {
        public static void Ensure(GameObject owner)
        {
            // Unity 6000.6.7's InputForUI reads five mouse buttons but UI Toolkit only maps
            // the first three. Route panels through the Input Manager's three-button module.
            // Its required EventSystem follows the lifetime of this scene's UI document.
            if (!Application.isPlaying || EventSystem.current || owner.TryGetComponent<EventSystem>(out _)) return;
            owner.AddComponent<StandaloneInputModule>();
        }
    }
}
