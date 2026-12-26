using EchoSound.Generation;
using EchoSound.Puzzles;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>Repeatable creature and doorway encounters using the live prefabs.</summary>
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
        public GameObject doorwayRoom;
        public GameObject stalkerPrefab;
        public ThresholdTrap[] doorwayTraps;

        private Transform start;
        private GameObject encounter;
        private int doorIndex = -1;
        private static readonly KeyCode[] DoorKeys = {
            KeyCode.Alpha5, KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0
        };
        private static readonly string[] Names = {
            "STALKER", "CEILING MAW", "IRON BLOOM", "COUNTERWEIGHT", "TWIN COILS", "RESONATOR"
        };
        private static readonly string[] Tips = {
            "Walk through the arch. Crouch to sneak past, or throw a decoy.",
            "Watch the ceiling. Duck at the hiss. Tap Space if caught.",
            "Jump across the metal petals or walk around the rim.",
            "Stay low until the counterweight has swung back.",
            "Duck under the coils or back away. Tap Space to break free.",
            "Sprint to wake the speakers. Walk quietly to pass."
        };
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
            for (int i = 0; i < DoorKeys.Length; i++)
                if (Input.GetKeyDown(DoorKeys[i])) RestartAt(null, i);
            if (doorIndex < 0 && Input.GetKeyDown(KeyCode.Alpha4))
            {
                demoAmbush = !demoAmbush;
                RestartAt(start);
            }
            if (Input.GetKeyDown(KeyCode.T) || player.transform.position.y < -3f) RestartAt(start, doorIndex);

            if (!caught && !player.Health.IsAlive)
            {
                caught = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void RestartAt(Transform location, int door = -1)
        {
            caught = false;
            start = location;
            doorIndex = door;
            navigation.Dispose();
            if (encounter != null)
            {
                encounter.SetActive(false);
                Destroy(encounter);
                encounter = null;
            }
            drainCutoff.Set(false);
            foreach (TentacleTrap trap in traps)
            {
                trap.DemonstrationMode = demoAmbush;
                trap.ResetTrap();
            }
            SoundBus.ClearPending();
            EcholocationManager.Instance.ClearAllPulses();
            player.Health.SetHealth(player.Health.MaxHealth);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (doorIndex >= 0)
            {
                var opening = Vector3.right * 45;
                encounter = new GameObject("Doorway rehearsal");
                var rooms = new RoomTemplate[2];
                for (int i = 0; i < rooms.Length; i++)
                    rooms[i] = Instantiate(doorwayRoom, opening + Vector3.forward * (18 * i - 9),
                        Quaternion.identity, encounter.transform).GetComponent<RoomTemplate>();
                Vector3 point = opening + Vector3.forward * 1.34f;
                if (doorIndex == 0)
                {
                    navigation.Bake(rooms, .32f);
                    DoorwayEncounters.PlaceStalker(stalkerPrefab, encounter.transform, point, Quaternion.identity, 1);
                }
                else Instantiate(doorwayTraps[doorIndex - 1], point, Quaternion.identity, encounter.transform);
                player.Teleport(opening + new Vector3(0, .08f, -4.7f), Quaternion.identity);
                SoundBus.Emit(opening + Vector3.up, 12, 1, SoundType.Interaction);
                return;
            }
            player.Teleport(location.position, location.rotation);
            if (location == mimicStart && mimicPrefab != null)
            {
                if (mimicHall != null) navigation.Bake(new[] { mimicHall }, .32f);
                encounter = Instantiate(mimicPrefab, location.position + location.forward * 5.8f,
                    Quaternion.LookRotation(-location.forward));
            }
            else
            {
                SoundBus.Emit(location.position, 10f, .8f, SoundType.Interaction);
            }
        }

        private void OnDestroy() => navigation.Dispose();

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || Time.timeScale <= 0f) return;
            title ??= new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            line ??= new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            Rect panel = new Rect(24, 21, Mathf.Min(580, Screen.width - 48), 130);
            GUI.Box(panel, GUIContent.none);
            string instruction = doorIndex >= 0 ? Tips[doorIndex]
                : start == mimicStart ? "Hold V to speak, then release it. Listen for a reply and look away."
                : !demoAmbush ? "Live encounter rules. Keep moving and listen."
                : start == corridorStart ? "Walk down the middle of the hall to rehearse an attack."
                : "Cross toward the drain. The CUTOFF lever can stop an attack.";
            string heading = doorIndex >= 0 ? Names[doorIndex] : start == mimicStart ? "MIMIC VOICE TEST" : "TENTACLE TEST";
            GUI.Label(new Rect(panel.x + 14, panel.y + 8, panel.width - 28, 25),
                caught ? "CAUGHT" : heading, title);
            GUI.Label(new Rect(panel.x + 14, panel.y + 36, panel.width - 28, 30),
                caught ? "Press T to try again." : instruction, line);
            GUI.Label(new Rect(panel.x + 14, panel.y + 74, panel.width - 28, 21),
                $"1  Corridor    2  Drain    3  Mimic    {(doorIndex < 0 ? demoAmbush ? "4  Live odds" : "4  Rehearsal" : "")}    T  Restart", line);
            GUI.Label(new Rect(panel.x + 14, panel.y + 98, panel.width - 28, 28),
                "5  Stalker    6  Maw    7  Bloom    8  Pendulum    9  Coils    0  Resonator", line);
        }
    }
}
