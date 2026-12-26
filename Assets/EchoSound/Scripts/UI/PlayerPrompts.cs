using EchoSound.Interaction;
using EchoSound.Puzzles;
using EchoSound.Sound;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.UI
{
    /// <summary>Contextual hints share the player's HUD. The gameplay components only expose state.</summary>
    internal sealed class PlayerPrompts
    {
        private readonly GameObject owner;
        private readonly FirstPersonPlayer player;
        private readonly ExplorerAvatar diver;
        private readonly EmoteMenu emotes;
        private readonly PlayerInteractor hands;
        private readonly AcousticMaterialReadout readout;
        private PushToTalkVoice voice;
        private readonly VisualElement aim, prompt, range, record, struggle, timer, progress, blackout;
        private readonly Label key, material, verb, kind, state, title, entry;
        private readonly VisualElement mic, meter, level;
        private readonly Label talkKey, error;
        private VisualElement activeState;
        private PushToTalkVoice.CaptureState? lastState;
        private RoomRecord previous;
        private InteractionAction? action;

        public PlayerPrompts(VisualElement root, GameObject owner)
        {
            this.owner = owner;
            player = owner.GetComponent<FirstPersonPlayer>();
            diver = owner.GetComponentInChildren<ExplorerAvatar>();
            emotes = new EmoteMenu(root);
            hands = owner.GetComponent<PlayerInteractor>();
            readout = owner.GetComponentInChildren<AcousticMaterialReadout>();
            aim = root.Q("aim");
            prompt = aim.Q("prompt");
            key = prompt.Q<Label>("use-key");
            if (hands != null && hands.useKey != KeyCode.Mouse0) key.text = hands.useKey.ToString();
            range = prompt.Q("range");
            verb = prompt.Q<Label>("verb");
            kind = prompt.Q<Label>("kind");
            state = prompt.Q<Label>("state");
            material = aim.Q<Label>("material");

            record = root.Q("record");
            title = record.Q<Label>("record-title");
            entry = record.Q<Label>("entry");
            struggle = root.Q("struggle");
            timer = struggle.Q("grip-time");
            progress = struggle.Q("effort");
            if (player != null) struggle.Q<Label>("escape-key").text = player.EscapeGrabKey.ToString().ToUpperInvariant();
            blackout = root.Q("blackout");

            mic = root.Q("mic");
            meter = mic.Q("mic-level");
            level = meter.Q("level");
            talkKey = mic.Q<Label>("talk-key");
            error = mic.Q<Label>("mic-error");
            activeState = mic.Q("Idle");
        }

        public void Refresh()
        {
            RefreshVoice();
            var note = RoomRecord.OpenRecord;
            bool captured = player != null && player.IsCaptured;
            bool escaping = player != null && player.CanStruggle;
            blackout.style.opacity = player != null ? player.Blackout : 0f;
            struggle.EnableInClassList("hidden", !escaping);
            if (escaping)
            {
                timer.style.width = Length.Percent(100f * player.GripRemaining);
                progress.style.width = Length.Percent(100f * player.EscapeProgress);
            }

            record.EnableInClassList("hidden", captured || note == null);
            if (note != previous)
            {
                previous = note;
                if (note != null)
                {
                    title.text = note.State;
                    entry.text = note.Entry;
                }
            }

            bool canAim = !captured && note == null && Cursor.lockState == CursorLockMode.Locked;
            emotes.Refresh(canAim && diver && diver.Emotes.CanChoose ? diver.Emotes : null);
            aim.EnableInClassList("hidden", !canAim);
            if (!canAim) return;
            string surface = readout != null ? readout.CurrentLabel : null;
            material.EnableInClassList("hidden", string.IsNullOrEmpty(surface));
            material.text = surface;
            var target = hands != null && hands.isActiveAndEnabled ? hands.Aimed : null;
            prompt.EnableInClassList("hidden", target == null);
            if (target == null) return;
            bool reachable = target.IsInReach(owner.transform.position);
            bool cargo = target.PrimaryAction is InteractionAction.Take or InteractionAction.Unload;
            bool usable = reachable && (!cargo || target.CanUse(target.PrimaryAction, out _));
            key.EnableInClassList("hidden", !usable);
            verb.EnableInClassList("hidden", !usable);
            state.EnableInClassList("hidden", !reachable);
            range.EnableInClassList("hidden", reachable);
            kind.text = target.Kind;
            if (!reachable) return;
            if (action != target.PrimaryAction)
            {
                action = target.PrimaryAction;
                verb.text = action.Value.ToString();
            }
            state.text = target.State;
        }

        private void RefreshVoice()
        {
            // FirstPersonPlayer also supports adding voice in Awake after this document is enabled.
            if (voice == null && owner.TryGetComponent(out voice)) talkKey.text = voice.talkKey.ToString();
            bool visible = voice != null && voice.isActiveAndEnabled && voice.showIndicator;
            mic.EnableInClassList("hidden", !visible);
            if (!visible) return;
            if (lastState != voice.State)
            {
                lastState = voice.State;
                activeState.AddToClassList("hidden");
                activeState = mic.Q(voice.State.ToString());
                activeState.RemoveFromClassList("hidden");
                bool unavailable = voice.State == PushToTalkVoice.CaptureState.Unavailable;
                mic.EnableInClassList("unavailable", unavailable);
                mic.EnableInClassList("transmitting", voice.IsRecording);
                error.EnableInClassList("hidden", !unavailable);
                meter.EnableInClassList("hidden", !voice.IsRecording);
            }
            if (voice.State == PushToTalkVoice.CaptureState.Unavailable) error.text = voice.Error;
            if (voice.IsRecording) level.style.width = Length.Percent(100f * voice.Level);
        }
    }
}
