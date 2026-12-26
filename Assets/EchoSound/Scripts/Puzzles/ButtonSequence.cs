using System.Collections.Generic;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Puzzles
{
    /// <summary>
    /// A keypad: the buttons must be pressed in a code order. The code is new for every level and after
    /// every wrong press, so it cannot be guessed by trying. The code is shown on a RoomRecord display,
    /// which can sit far away and need power: one player reads, the other types.
    /// </summary>
    [RequireComponent(typeof(Signal))]
    public sealed class ButtonSequence : MonoBehaviour
    {
        [Tooltip("The keypad buttons. A button's number in the code is its place in this list, from 1.")]
        [SerializeField] private List<Signal> buttons = new List<Signal>();
        [Min(1)] public int codeLength = 4;
        [Tooltip("Optional. Shows the current code.")]
        [SerializeField] private RoomRecord display;
        [SerializeField] private SoundCue acceptCue;
        [SerializeField] private SoundCue rejectCue;

        private readonly List<int> code = new List<int>();
        private readonly List<System.Action<bool>> handlers = new List<System.Action<bool>>();
        private Signal unlocked;
        private int entered;

        public string CodeText => string.Join(" - ", code.ConvertAll(index => (index + 1).ToString()));

        private void Awake()
        {
            unlocked = GetComponent<Signal>();
            NewCode();
        }

        private void OnEnable()
        {
            handlers.Clear();
            for (int index = 0; index < buttons.Count; index++)
            {
                int number = index;
                System.Action<bool> handler = pressed => OnButton(number, pressed);
                handlers.Add(handler);
                if (buttons[index] != null) buttons[index].Changed += handler;
            }
        }

        private void OnDisable()
        {
            for (int index = 0; index < handlers.Count; index++)
                if (buttons[index] != null) buttons[index].Changed -= handlers[index];
            handlers.Clear();
        }

        private void OnButton(int index, bool pressed)
        {
            if (!pressed || unlocked.IsOn) return;
            if (index != code[entered])
            {
                Respond(rejectCue, 7f, .6f);
                NewCode();
                return;
            }

            entered++;
            if (entered < code.Count)
            {
                Respond(acceptCue, 4f, .35f);
                return;
            }

            unlocked.Set(true);
            Respond(acceptCue, 12f, .9f);
            if (display != null) display.SetEntry("ACCESS GRANTED. The keypad is unlocked.");
        }

        private void NewCode()
        {
            entered = 0;
            code.Clear();
            for (int step = 0; step < codeLength; step++) code.Add(Random.Range(0, buttons.Count));
            if (display != null)
                display.SetEntry($"Keypad code: {CodeText}.\nPress the buttons in this order. A wrong button makes a new code.");
        }

        private void Respond(SoundCue cue, float radius, float intensity)
        {
            if (cue != null) AudioManager.Instance.Play(cue, transform.position);
            if (cue == null || !cue.emitToSoundBus)
                SoundBus.Emit(transform.position, radius, intensity, SoundType.Interaction, gameObject);
        }
    }
}
