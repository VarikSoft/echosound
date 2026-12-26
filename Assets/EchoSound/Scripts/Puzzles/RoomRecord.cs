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
        public string Entry => entry;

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

        private void OnGUI()
        {
            if (openRecord != this || Event.current.type != EventType.Repaint) return;
            heading ??= new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold };
            body ??= new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            footer ??= new GUIStyle(GUI.skin.label) { fontSize = 12 };

            float width = Mathf.Min(478, Screen.width - 36);
            float textWidth = width - 36;
            string shown = ShownEntry;
            float bodyHeight = body.CalcHeight(new GUIContent(shown), textWidth);
            float height = 87 + bodyHeight;
            var panel = new Rect((Screen.width - width) * .5f, Screen.height - height - 34, width, height);
            Color previous = GUI.color;
            GUI.color = new Color(.028f, .042f, .05f, .97f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = new Color(.53f, .81f, .78f);
            GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 2), Texture2D.whiteTexture);
            GUI.Label(new Rect(panel.x + 18, panel.y + 13, textWidth, 27), title, heading);
            GUI.color = Color.white;
            GUI.Label(new Rect(panel.x + 18, panel.y + 47, textWidth, bodyHeight), shown, body);
            GUI.color = new Color(.70f, .76f, .76f);
            GUI.Label(new Rect(panel.x + 18, panel.y + 57 + bodyHeight, textWidth, 22), "Use again or step away to close", footer);
            GUI.color = previous;
        }
    }
}
