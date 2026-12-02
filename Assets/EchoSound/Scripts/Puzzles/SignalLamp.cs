using UnityEngine;

namespace EchoSound.Puzzles
{
    /// <summary>Shows a signal by colour, for example a light over a solved door.</summary>
    public sealed class SignalLamp : SignalReceiver
    {
        [Tooltip("Empty means the renderer on this object.")]
        public Renderer lamp;
        public Color offColor = new Color(0.35f, 0.05f, 0.05f);
        public Color onColor = new Color(0.2f, 1f, 0.3f);

        private static readonly int ColorProperty = Shader.PropertyToID("_Color");
        private MaterialPropertyBlock properties;

        protected override void OnSignal(bool on)
        {
            if (lamp == null) lamp = GetComponent<Renderer>();
            if (lamp == null) return;
            properties ??= new MaterialPropertyBlock();
            lamp.GetPropertyBlock(properties);
            properties.SetColor(ColorProperty, on ? onColor : offColor);
            lamp.SetPropertyBlock(properties);
        }
    }
}
