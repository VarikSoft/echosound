using UnityEngine;

namespace EchoSound.VFX
{
    /// <summary>
    /// Hides a creature from echo cameras until a pulse reaches it. Unlit, it would be drawn black.
    /// Not for creatures with parts that show without a pulse, such as the Mimic's eye.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("EchoSound/VFX/Echo Revealed")]
    public sealed class EchoRevealed : MonoBehaviour
    {
        private Renderer[] parts = System.Array.Empty<Renderer>();
        private bool hidden;

        private void OnEnable()
        {
            parts = GetComponentsInChildren<Renderer>(true);
            EchoCulling.Add(this);
        }

        private void OnDisable()
        {
            EchoCulling.Remove(this);
            Hide(false);
        }

        // Called before each camera culls. Without a manager the camera does not show the echo.
        internal void Refresh(EcholocationManager manager, Vector4 grip)
        {
            bool hide = false;
            if (manager != null)
            {
                bool found = false;
                Bounds bounds = default;
                foreach (var part in parts)
                {
                    if (!part || !part.enabled) continue;
                    if (found) bounds.Encapsulate(part.bounds);
                    else bounds = part.bounds;
                    found = true;
                }
                // A hold lights the creature's tissue without a pulse.
                bool holding = grip.w > 0 && bounds.SqrDistance(grip) < 4;
                hide = found && !holding && !manager.Lights(bounds, EchoCulling.Lead);
            }
            Hide(hide);
        }

        private void Hide(bool value)
        {
            if (hidden == value) return;
            hidden = value;
            foreach (var part in parts)
                if (part) part.forceRenderingOff = value;
        }
    }
}
