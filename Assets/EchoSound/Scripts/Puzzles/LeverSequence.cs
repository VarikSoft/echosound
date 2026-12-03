using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Puzzles
{
    /// <summary>A two-step interlock. Momentary levers can be reached at any pace.</summary>
    [RequireComponent(typeof(Signal))]
    public sealed class LeverSequence : MonoBehaviour
    {
        [SerializeField] private Signal firstLever;
        [SerializeField] private Signal secondLever;
        [SerializeField] private Signal armed;
        [SerializeField] private SoundCue acceptCue;
        [SerializeField] private SoundCue rejectCue;
        [SerializeField] private SoundCue releaseCue;

        private Signal unlocked;

        private void Awake() => unlocked = GetComponent<Signal>();

        private void OnEnable()
        {
            if (firstLever != null) firstLever.Changed += OnFirst;
            if (secondLever != null) secondLever.Changed += OnSecond;
        }

        private void OnDisable()
        {
            if (firstLever != null) firstLever.Changed -= OnFirst;
            if (secondLever != null) secondLever.Changed -= OnSecond;
        }

        private void OnFirst(bool pulled)
        {
            if (!pulled || unlocked.IsOn || armed.IsOn) return;
            armed.Set(true);
            Respond(firstLever.transform.position, acceptCue, 5f, .52f);
        }

        private void OnSecond(bool pulled)
        {
            if (!pulled || unlocked.IsOn) return;
            if (!armed.IsOn)
            {
                Respond(secondLever.transform.position, rejectCue, 6f, .63f);
                return;
            }

            armed.Set(false);
            unlocked.Set(true);
            Respond(transform.position, releaseCue, 13f, .96f);
        }

        private void Respond(Vector3 position, SoundCue cue, float radius, float intensity)
        {
            if (cue != null) AudioManager.Instance.Play(cue, position);
            if (cue == null || !cue.emitToSoundBus)
                SoundBus.Emit(position, radius, intensity, SoundType.Interaction, gameObject);
        }
    }
}
