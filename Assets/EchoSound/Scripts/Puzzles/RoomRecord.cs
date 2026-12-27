using System.Collections.Generic;
using EchoSound.Interaction;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Puzzles
{
    /// <summary>A physical note or instrument readout that a nearby player can inspect.</summary>
    public sealed class RoomRecord : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Press };
        private static RoomRecord openRecord;

        [SerializeField] private string title;
        [SerializeField, TextArea(3, 8)] private string entry;
        [Tooltip("Optional. A screen that shows the entry only while this signal is on.")]
        [SerializeField] private Signal power;
        [SerializeField, TextArea(2, 4)] private string unpoweredEntry = "The screen is dark. It has no power.";
        private Interactor reader;
        public static RoomRecord OpenRecord => openRecord;
        /// <summary>The text to show: the entry, or the dark-screen line while the record has no power.</summary>
        public string Entry => ShownEntry;

        public override string Kind => "record";
        public override string State => IsPowered ? title : $"{title}, screen dark";

        private bool IsPowered => power == null || power.IsOn;
        private string ShownEntry => IsPowered ? entry : unpoweredEntry;

        /// <summary>Replaces the text, for example a code that changes every level.</summary>
        public void SetEntry(string text) => entry = text;
        public override IReadOnlyList<InteractionAction> Actions => actions;

        protected override void Perform(Interactor user, InteractionAction action)
        {
            if (user.GetComponentInChildren<Camera>() == null) return;
            if (openRecord == this)
            {
                Close();
                return;
            }

            if (openRecord != null) openRecord.Close();
            openRecord = this;
            reader = user;
            SoundBus.Emit(transform.position, 6f, .38f, SoundType.Interaction, gameObject);
        }

        private void Update()
        {
            if (openRecord != this) return;
            if (reader == null || !reader.isActiveAndEnabled || !IsInReach(reader.transform.position) ||
                Cursor.lockState != CursorLockMode.Locked || Input.GetKeyDown(KeyCode.Escape)) Close();
        }

        protected override void OnDisable()
        {
            Close();
            base.OnDisable();
        }

        private void Close()
        {
            if (openRecord == this) openRecord = null;
            reader = null;
        }
    }
}
