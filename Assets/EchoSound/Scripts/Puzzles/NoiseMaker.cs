using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Puzzles
{
    /// <summary>
    /// Makes a loud rattle again and again while its signal is on, for example a loose grate someone stands on.
    /// The noise lures creatures; the same signal can keep a trap busy elsewhere.
    /// </summary>
    public sealed class NoiseMaker : SignalReceiver
    {
        [Min(0.2f)] public float interval = 1.2f;
        [Min(1)] public float radius = 16;
        [Range(0, 1)] public float intensity = .75f;
        public SoundCue cue;

        private bool on;
        private float nextNoise;

        protected override void OnSignal(bool isOn)
        {
            if (isOn && !on) nextNoise = 0;
            on = isOn;
        }

        private void Update()
        {
            if (!on || Time.time < nextNoise) return;
            nextNoise = Time.time + interval;
            if (cue != null) AudioManager.Instance.Play(cue, transform.position);
            if (cue == null || !cue.emitToSoundBus)
                SoundBus.Emit(transform.position, radius, intensity, SoundType.Impact, gameObject);
        }
    }
}
