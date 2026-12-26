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
        private Interactor reader;
        public static RoomRecord OpenRecord => openRecord;
        public string Entry => entry;

        public override string Kind => "record";
        public override string State => title;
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
