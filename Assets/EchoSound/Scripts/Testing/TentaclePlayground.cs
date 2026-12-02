using EchoSound.Puzzles;
using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>A short, repeatable demonstration of the two kinds of floor trigger.</summary>
    public sealed class TentaclePlayground : MonoBehaviour
    {
        public FirstPersonPlayer player;
        public Transform corridorStart;
        public Transform drainRoomStart;
        public Signal drainCutoff;
        public TentacleTrap[] traps;

        private Transform start;
        private bool caught;
        private GUIStyle title, line;

        private void Start() => RestartAt(corridorStart);

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) RestartAt(corridorStart);
            if (Input.GetKeyDown(KeyCode.Alpha2)) RestartAt(drainRoomStart);
            if (Input.GetKeyDown(KeyCode.T) || player.transform.position.y < -3f) RestartAt(start);

            if (!caught && !player.Health.IsAlive)
            {
                caught = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void RestartAt(Transform location)
        {
            caught = false;
            start = location;
            drainCutoff.Set(false);
            foreach (TentacleTrap trap in traps) trap.ResetTrap();
            SoundBus.ClearPending();
            EcholocationManager.Instance.ClearAllPulses();
            player.Teleport(location.position);
            player.transform.rotation = location.rotation;
            player.Health.SetHealth(player.Health.MaxHealth);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            SoundBus.Emit(location.position, 10f, .8f, SoundType.Interaction);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || Time.timeScale <= 0f) return;
            title ??= new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            line ??= new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            Rect panel = new Rect(24, 21, Mathf.Min(510, Screen.width - 48), 104);
            GUI.Box(panel, GUIContent.none);
            string instruction = start == corridorStart
                ? "Walk straight onto the striped grate. The left edge is a safe bypass."
                : "Step onto the raised plate. The CUTOFF lever makes it safe.";
            GUI.Label(new Rect(panel.x + 14, panel.y + 8, panel.width - 28, 25),
                caught ? "CAUGHT BY THE TENTACLE" : "TENTACLE TEST", title);
            GUI.Label(new Rect(panel.x + 14, panel.y + 36, panel.width - 28, 30),
                caught ? "Press T to try again." : instruction, line);
            GUI.Label(new Rect(panel.x + 14, panel.y + 74, panel.width - 28, 21),
                "1   Corridor     2   Drain room     T   Restart", line);
        }
    }
}
