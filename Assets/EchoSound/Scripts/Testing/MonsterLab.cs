using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.UI;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>A repeatable encounter using the same monsters and player as the bunker.</summary>
    public sealed class MonsterLab : MonoBehaviour
    {
        private enum Encounter { Stalker = 1, FloorMimic, CeilingMimic, Both }

        [SerializeField] private GameObject playerPrefab;
        [SerializeField] private RoomTemplate arena;
        [SerializeField] private Transform playerStart, stalkerStart, floorStart, ceilingStart;
        [SerializeField] private StalkerController stalkerPrefab;
        [SerializeField] private MimicController mimicPrefab;

        private const float StepInterval = .22f;
        private readonly LevelNavigation navigation = new LevelNavigation();
        private Encounter encounter = Encounter.Both;
        private CreatureFinisher finisher;
        private bool slamGrab;
        private bool inspection = true;
        private int remainingNoise;
        private float nextNoise, nextInspection;
        private FirstPersonPlayer player;
        private HealthComponent health;
        private StalkerController stalker;
        private MimicController mimic;

        private void Start()
        {
            if (playerPrefab == null || arena == null || playerStart == null || stalkerStart == null ||
                floorStart == null || ceilingStart == null || stalkerPrefab == null || mimicPrefab == null)
            {
                Debug.LogError("Monster Lab needs its arena, spawn points, and player and monster prefabs.", this);
                enabled = false;
                return;
            }

            var playerObject = Instantiate(playerPrefab, playerStart.position, playerStart.rotation, transform);
            if (!playerObject.TryGetComponent(out player) || player.view == null || (health = player.Health) == null)
            {
                Debug.LogError("Monster Lab requires a player prefab with a first-person camera and HealthComponent.", this);
                Destroy(playerObject);
                enabled = false;
                return;
            }

            var statsHud = playerObject.GetComponentInChildren<PlayerStatsHUD>(true);
            if (statsHud != null) statsHud.redirectOnDeath = false;

            Physics.SyncTransforms();
            navigation.Bake(new[] { arena }, .32f);
            ResetTrial();
        }

        private void OnDestroy() => navigation.Dispose();

        private void Update()
        {
            if (Time.timeScale <= 0f || player == null || health == null) return;
            if (Input.GetKeyDown(KeyCode.Alpha1)) SelectTrial(Encounter.Stalker);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) SelectTrial(Encounter.FloorMimic);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) SelectTrial(Encounter.CeilingMimic);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) SelectTrial(Encounter.Both);
            else if (Input.GetKeyDown(KeyCode.T)) ResetTrial();

            if (stalker != null && Input.GetKeyDown(KeyCode.C))
            {
                finisher = (CreatureFinisher)(((int)finisher + 1) % 3);
                ResetTrial();
            }
            if (stalker != null && Input.GetKeyDown(KeyCode.X))
            {
                slamGrab = !slamGrab;
                ResetTrial();
            }
            if (Input.GetKeyDown(KeyCode.F))
            {
                inspection = !inspection;
                nextInspection = 0f;
            }
            if (inspection && player.view != null && Time.time >= nextInspection)
            {
                nextInspection = Time.time + .34f;
                EcholocationManager.Instance?.HandleSoundEmitted(
                    new SoundEvent(player.view.transform.position, 27f, .85f, SoundType.CameraPing));
            }
            if (!health.IsAlive) return;
            if (Input.GetKeyDown(KeyCode.H)) StartNoise();
            if (remainingNoise > 0 && Time.time >= nextNoise)
            {
                remainingNoise--;
                nextNoise = Time.time + StepInterval;
                SoundBus.Emit(player.transform.position, 24f, 1f, SoundType.FootstepRun, player.gameObject);
            }
        }

        private void StartNoise()
        {
            remainingNoise = 8;
            nextNoise = Time.time;
        }

        private void SelectTrial(Encounter choice)
        {
            encounter = choice;
            ResetTrial();
        }

        private void ResetTrial()
        {
            Despawn(stalker);
            Despawn(mimic);
            stalker = null;
            mimic = null;
            remainingNoise = 0;
            nextInspection = 0f;
            AudioManager.Instance.StopAll();
            SoundBus.ClearPending();
            EcholocationManager.Instance?.ClearAllPulses();

            health.SetHealth(health.MaxHealth);
            player.Teleport(playerStart.position, playerStart.rotation);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            Physics.SyncTransforms();

            if (encounter is Encounter.Stalker or Encounter.Both)
            {
                stalker = Instantiate(stalkerPrefab, stalkerStart.position, stalkerStart.rotation, transform);
                stalker.SetNextCapture(finisher, slamGrab);
            }
            if (encounter != Encounter.Stalker)
            {
                Transform spawn = encounter == Encounter.CeilingMimic ? ceilingStart : floorStart;
                mimic = Instantiate(mimicPrefab, spawn.position, spawn.rotation, transform);
            }
        }

        private static void Despawn(Component creature)
        {
            if (creature == null) return;
            creature.gameObject.SetActive(false);
            Destroy(creature.gameObject);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || Time.timeScale <= 0f || health == null) return;
            string active = encounter switch
            {
                Encounter.Stalker => "Stalker",
                Encounter.FloorMimic => "Floor mimic",
                Encounter.CeilingMimic => "Ceiling mimic",
                _ => "Both monsters"
            };
            string ending = finisher switch
            {
                CreatureFinisher.SideTear => "Side tear",
                CreatureFinisher.GroundFeed => "Ground feed",
                _ => "Face bite"
            };
            float width = Mathf.Min(542, Screen.width - 30);
            GUI.Box(new Rect(15, 15, width, 107), GUIContent.none);
            GUI.Label(new Rect(27, 21, width - 24, 21), health.IsAlive ? active : "YOU DIED  ·  T  Retry");
            GUI.Label(new Rect(27, 43, width - 24, 21), "1  Stalker    2  Floor mimic    3  Ceiling mimic    4  Both");
            GUI.Label(new Rect(27, 65, width - 24, 21),
                $"H  Draw attention    F  Inspection {(inspection ? "on" : "off")}    T  Reset");
            if (stalker != null)
                GUI.Label(new Rect(27, 87, width - 24, 21), $"C  Finisher: {ending}    X  Grab: {(slamGrab ? "Slam" : "Claw")}");
        }
    }
}
