using UnityEngine;
using EchoSound.Combat;
using EchoSound.Generation;

namespace EchoSound.Testing
{
    /// <summary>
    /// Test-scene wiring: initial generation, the R shortcut, and recovery after falling.
    /// Layout generation and player movement live in separate classes.
    /// </summary>
    public sealed class GenerationPlayground : MonoBehaviour
    {
        public LevelGenerator generator;
        public FirstPersonPlayer player;
        [Tooltip("Falling this far below the level returns the player to the spawn point.")]
        public float fallDepth = 24f;
        [Header("Doorway encounters")]
        [Range(0, 16)] public int doorwayBudget;
        public ThresholdTrap[] doorwayTraps;
        private DiveHub hub;

        private void OnEnable()
        {
            if (generator != null) generator.Generated += OnGenerated;
        }

        private void OnDisable()
        {
            if (generator != null) generator.Generated -= OnGenerated;
        }

        private void OnGenerated(GeneratedLevel level)
        {
            PlacePlayerAtStart(level);
            if (hub && hub.IsTraining) return;
            int budget = doorwayBudget;
            if (generator.bunkerSector > 0)
            {
                var root = level.Rooms[0].transform.parent;
                var threat = generator.Threat;
                if (generator.bunkerSector <= 2)
                    foreach (var stalker in root.GetComponentsInChildren<StalkerController>())
                        stalker.PatrolLocally();
                foreach (var mimic in root.GetComponentsInChildren<MimicController>())
                    mimic.ambushChance = threat.MimicAttackChance;
                budget = Mathf.Min(budget, threat.Doorways);
            }
            DoorwayEncounters.Populate(generator, level, doorwayTraps, budget, hub && hub.IsCrewCombat);
        }

        private void Start()
        {
            if (generator.TryGetComponent(out hub) && hub.enabled) hub.Open(player);
            else generator.Generate(generator.seed);
        }

        private void Update()
        {
            if (hub != null && hub.enabled && !hub.InBunker) return;
            if (generator.Current == null || Time.timeScale <= 0f || player.Health != null && !player.Health.IsAlive) return;

            if ((hub == null || (!hub.IsTraining && !hub.IsCrewDive)) && Cursor.lockState == CursorLockMode.Locked && Input.GetKeyDown(KeyCode.R))
            {
                generator.Generate(unchecked(generator.seed + 1));
            }

            bool fellIntoPit = player.transform.position.y < generator.transform.position.y - fallDepth;
            // An unlocked cursor means the player is typing or using UI, so letters are not shortcuts.
            bool respawnPressed = (hub == null || !hub.IsCrewCombat) &&
                Cursor.lockState == CursorLockMode.Locked && Input.GetKeyDown(KeyCode.T);
            if (!player.IsCaptured && (fellIntoPit || respawnPressed))
            {
                // Teleporting home must never count as a successful extraction.
                if (generator.TryGetComponent(out ExtractionMission mission)) mission.DropCargo();
                PlacePlayerAtStart(generator.Current);
            }
        }

        private void PlacePlayerAtStart(GeneratedLevel level)
        {
            if (player.TryGetComponent(out Sound.MimicVoiceMemory memory))
            {
                player.GetComponent<Sound.PushToTalkVoice>().StopCapture();
                memory.Forget();
            }
            Sound.SoundBus.ClearPending();
            if (VFX.EcholocationManager.Instance != null) VFX.EcholocationManager.Instance.ClearAllPulses();
            player.Teleport(level.Spawn + Vector3.up * 0.1f);
        }
    }
}
