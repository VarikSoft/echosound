using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    /// <summary>A repeatable encounter using the same monsters and player as the bunker.</summary>
    public sealed class MonsterLab : MonoBehaviour
    {
        private enum Encounter { Stalker = 1, FloorMimic, CeilingMimic, Both, DarkHunt, WallMimic }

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
        private bool previousInspection;
        private int remainingNoise;
        private float nextNoise, nextInspection;
        private VisualElement controls;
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

            controls = player.GetComponent<UIDocument>().rootVisualElement.Q("lab");
            controls.RemoveFromClassList("hidden");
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
            else if (Input.GetKeyDown(KeyCode.Alpha5)) SelectTrial(Encounter.DarkHunt);
            else if (Input.GetKeyDown(KeyCode.Alpha6)) SelectTrial(Encounter.WallMimic);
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
                RefreshControls();
            }
            if (inspection && player.view != null && Time.time >= nextInspection)
            {
                nextInspection = Time.time + .34f;
                if (EcholocationManager.Instance) EcholocationManager.Instance.HandleSoundEmitted(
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
            if (encounter == Encounter.DarkHunt) inspection = previousInspection;
            if (choice == Encounter.DarkHunt)
            {
                previousInspection = inspection;
                inspection = false;
            }
            encounter = choice;
            ResetTrial();
        }

        private void ResetTrial()
        {
            RefreshControls();
            Despawn(stalker);
            Despawn(mimic);
            stalker = null;
            mimic = null;
            remainingNoise = 0;
            nextInspection = 0f;
            AudioManager.Instance.StopAll();
            SoundBus.ClearPending();
            if (EcholocationManager.Instance) EcholocationManager.Instance.ClearAllPulses();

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
            if (encounter == Encounter.DarkHunt)
            {
                // Leave room to hear the borrowed footsteps before the reveal.
                Vector3 forward = Vector3.ProjectOnPlane(playerStart.forward, Vector3.up).normalized;
                mimic = Instantiate(mimicPrefab, playerStart.position + forward * 11f,
                    Quaternion.LookRotation(-forward), transform);
            }
            else if (encounter == Encounter.WallMimic)
            {
                Vector3 back = -playerStart.forward;
                if (!Physics.Raycast(playerStart.position + Vector3.up * 2.67f, back, out var wall,
                        6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    Debug.LogError("Monster Lab needs a wall behind the player start.", this);
                    return;
                }
                player.Teleport(playerStart.position + back * .5f, Quaternion.LookRotation(back));
                mimic = Instantiate(mimicPrefab, wall.point + wall.normal * .03f,
                    Quaternion.LookRotation(Vector3.down, wall.normal), transform);
            }
            else if (encounter != Encounter.Stalker)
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

        private void RefreshControls()
        {
            string active = encounter switch
            {
                Encounter.Stalker => "Stalker",
                Encounter.FloorMimic => "Floor mimic",
                Encounter.CeilingMimic => "Ceiling mimic",
                Encounter.WallMimic => "Wall mimic",
                Encounter.DarkHunt => "Mimic in darkness",
                _ => "Both monsters"
            };
            string ending = finisher switch
            {
                CreatureFinisher.SideTear => "Side tear",
                CreatureFinisher.GroundFeed => "Ground feed",
                _ => "Face bite"
            };
            bool hasStalker = encounter is Encounter.Stalker or Encounter.Both;
            controls.Q<Label>("trial").text = active;
            controls.Q("attention").EnableInClassList("hidden", !hasStalker);
            controls.Q("stalker-actions").EnableInClassList("hidden", !hasStalker);
            controls.Q("mimic-actions").EnableInClassList("hidden", hasStalker);
            controls.Q<Label>("inspection").text = inspection ? "Inspection on" : "Inspection off";
            controls.Q<Label>("finisher").text = ending;
            controls.Q<Label>("grab").text = slamGrab ? "Slam" : "Claw";
            controls.Q<Label>("attack").text = encounter switch
            {
                Encounter.CeilingMimic => "Listen overhead",
                Encounter.WallMimic => "Watch the wall",
                _ => "Try looking away after the call"
            };
            for (int i = 1; i <= 6; i++)
                controls.Q("trial-" + i).EnableInClassList("active", i == (int)encounter);
        }
    }
}
