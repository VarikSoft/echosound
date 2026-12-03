using EchoSound.Generation;
using EchoSound.Puzzles;
using EchoSound.Rooms;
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
        public Transform mimicStart;
        public GameObject mimicPrefab;
        public RoomTemplate mimicHall;
        public Signal drainCutoff;
        public TentacleTrap[] traps;

        private Transform start;
        private GameObject mimic;
        private bool caught;
        private bool demoAmbush = true;
        private readonly LevelNavigation navigation = new LevelNavigation();
        private GUIStyle title, line;

        private void Start() => RestartAt(corridorStart);

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) RestartAt(corridorStart);
            if (Input.GetKeyDown(KeyCode.Alpha2)) RestartAt(drainRoomStart);
            if (mimicStart != null && Input.GetKeyDown(KeyCode.Alpha3)) RestartAt(mimicStart);
            if (Input.GetKeyDown(KeyCode.Alpha4))
            {
                demoAmbush = !demoAmbush;
                RestartAt(start);
            }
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
            if (mimic != null)
            {
                mimic.SetActive(false);
                Destroy(mimic);
                mimic = null;
            }
            drainCutoff.Set(false);
            foreach (TentacleTrap trap in traps)
            {
                trap.DemonstrationMode = demoAmbush;
                trap.ResetTrap();
            }
            SoundBus.ClearPending();
            EcholocationManager.Instance.ClearAllPulses();
            player.Teleport(location.position);
            player.transform.rotation = location.rotation;
            player.Health.SetHealth(player.Health.MaxHealth);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (location == mimicStart && mimicPrefab != null)
            {
                if (mimicHall != null) navigation.Bake(new[] { mimicHall }, .32f);
                mimic = Instantiate(mimicPrefab, location.position + location.forward * 5.8f,
                    Quaternion.LookRotation(-location.forward));
            }
            else
            {
                navigation.Dispose();
                SoundBus.Emit(location.position, 10f, .8f, SoundType.Interaction);
            }
        }

        private void OnDestroy() => navigation.Dispose();

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || Time.timeScale <= 0f) return;
            title ??= new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            line ??= new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            Rect panel = new Rect(24, 21, Mathf.Min(560, Screen.width - 48), 104);
            GUI.Box(panel, GUIContent.none);
            string instruction = start == mimicStart ? "Move or hold V to draw the mimic's attention."
                : !demoAmbush ? "Live encounter rules. Keep moving and listen."
                : start == corridorStart ? "Walk down the middle of the hall to rehearse an attack."
                : "Cross toward the drain. The CUTOFF lever can stop an attack.";
            string heading = start == mimicStart ? "MIMIC VOICE TEST" : "TENTACLE TEST";
            GUI.Label(new Rect(panel.x + 14, panel.y + 8, panel.width - 28, 25),
                caught ? "CAUGHT" : heading, title);
            GUI.Label(new Rect(panel.x + 14, panel.y + 36, panel.width - 28, 30),
                caught ? "Press T to try again." : instruction, line);
            GUI.Label(new Rect(panel.x + 14, panel.y + 74, panel.width - 28, 21),
                $"1  Corridor    2  Drain    3  Mimic    4  {(demoAmbush ? "Live odds" : "Rehearsal")}    T  Restart", line);
        }
    }
}
