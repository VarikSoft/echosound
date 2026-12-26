using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using EchoSound.Combat;
using EchoSound.Sound;
using EchoSound.UI;

namespace EchoSound.Editor.Tests
{
    /// <summary>
    /// Verification checks for HealthComponent, StaminaComponent, MonsterStats, StalkerController, and prefab wiring.
    /// Accessible via EchoSound/Checks/Validate combat and stats.
    /// </summary>
    public static class CombatChecks
    {
        [MenuItem("EchoSound/Checks/Validate combat and stats")]
        public static void ValidateCombatAndStats()
        {
            ValidateHealth();
            ValidateStamina();
            ValidateMonsterStats();
            ValidateStalkerAcousticHunting();
            ValidateImmediateHunt(SoundType.FootstepWalk, 3f);
            ValidateImmediateHunt(SoundType.FootstepRun, 12f);
            ValidateMimicPrefab();
            ValidatePlayerPrefab();
            Debug.Log("[CombatChecks] All combat and stat checks passed.");
        }

        private static void ValidateHealth()
        {
            var go = new GameObject("TestHealth");
            try
            {
                var health = go.AddComponent<HealthComponent>();
                health.maxHealth = 100f;
                health.currentHealth = 100f;
                health.invulnerabilityDuration = 0f;

                bool died = false;
                health.OnDeath += () => died = true;

                health.TakeDamage(new DamageInfo(30f, DamageType.MonsterBite));
                Require(Mathf.Approximately(health.CurrentHealth, 70f), "Health should be 70 after 30 damage.");
                Require(health.IsAlive, "Entity should still be alive at 70 HP.");

                health.Heal(15f);
                Require(Mathf.Approximately(health.CurrentHealth, 85f), "Health should be 85 after 15 heal.");

                health.TakeDamage(new DamageInfo(200f, DamageType.Generic));
                Require(Mathf.Approximately(health.CurrentHealth, 0f), "Health should clamp at 0.");
                Require(!health.IsAlive, "Entity should be dead at 0 HP.");
                Require(died, "OnDeath event should fire when health reaches 0.");

                int resolvedDeaths = 0;
                health.OnDeath += () => resolvedDeaths++;
                health.SetHealth(100f);
                health.DeferDeath = true;
                health.TakeDamage(new DamageInfo(200f, DamageType.MonsterBite));
                Require(!health.IsAlive && resolvedDeaths == 0, "A downed diver must not die before bleed-out.");
                health.Revive(.40f);
                Require(Mathf.Approximately(health.CurrentHealth, 40f) && resolvedDeaths == 0,
                    "Reviving must restore 40% health.");
                health.SetHealth(0f);
                health.ResolveDeferredDeath();
                health.ResolveDeferredDeath();
                Require(resolvedDeaths == 1, "Resolving a wound must emit death once.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void ValidateStamina()
        {
            var go = new GameObject("TestStamina");
            try
            {
                var stamina = go.AddComponent<StaminaComponent>();
                stamina.maxStamina = 100f;
                stamina.currentStamina = 100f;
                stamina.sprintDrainRate = 50f;
                stamina.jumpCost = 20f;

                Require(stamina.CanSprint, "Should be able to sprint at full stamina.");
                Require(stamina.TryConsumeJump(), "Should be able to jump at full stamina.");
                Require(Mathf.Approximately(stamina.CurrentStamina, 80f), "Stamina should be 80 after jump.");

                stamina.ConsumeSprint(2f); // 100 drain -> clamps to 0 and triggers exhaustion
                Require(Mathf.Approximately(stamina.CurrentStamina, 0f), "Stamina should clamp at 0.");
                Require(stamina.IsExhausted, "Stamina should enter exhausted state at 0.");
                Require(!stamina.CanSprint, "Cannot sprint while exhausted.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void InitializeMonster(MonsterStats stats)
        {
            // These edit-mode fixtures need the same health and locomotion setup as live monsters.
            if (!Application.isPlaying)
                foreach (var component in stats.GetComponents<MonoBehaviour>())
                    component.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?.Invoke(component, null);
            stats.attackCue = null;
            stats.alertCue = null;
        }

        private static void ValidateMonsterStats()
        {
            var monsterGo = new GameObject("TestMonster");
            var playerGo = new GameObject("TestPlayer");
            try
            {
                monsterGo.AddComponent<HealthComponent>();
                var stats = monsterGo.AddComponent<MonsterStats>();
                InitializeMonster(stats);
                stats.attackDamage = 25f;
                stats.attackRange = 2.5f;
                stats.attackCooldown = 1.0f;
                monsterGo.transform.position = Vector3.zero;

                var playerHealth = playerGo.AddComponent<HealthComponent>();
                playerHealth.maxHealth = 100f;
                playerHealth.currentHealth = 100f;
                playerHealth.invulnerabilityDuration = 0f;
                playerGo.transform.position = new Vector3(1.5f, 0f, 0f);

                bool hit = stats.TryAttack(playerHealth);
                Require(hit, "Monster within range should successfully attack player.");
                Require(Mathf.Approximately(playerHealth.CurrentHealth, 75f), "Player health should drop to 75 after 25 damage.");

                bool hitOnCooldown = stats.TryAttack(playerHealth);
                Require(!hitOnCooldown, "Monster should not attack again while on cooldown.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(monsterGo);
                UnityEngine.Object.DestroyImmediate(playerGo);
            }
        }

        private static void ValidateStalkerAcousticHunting()
        {
            var monsterGo = new GameObject("TestStalker");
            var playerGo = new GameObject("TestSilentPlayer");
            try
            {
                monsterGo.AddComponent<HealthComponent>();
                var stats = monsterGo.AddComponent<MonsterStats>();
                var stalker = monsterGo.AddComponent<StalkerController>();
                InitializeMonster(stats);
                stalker.hitsToLocatePlayer = 4;

                var playerHealth = playerGo.AddComponent<HealthComponent>();
                playerHealth.maxHealth = 100f;
                playerHealth.currentHealth = 100f;

                Require(stalker.CurrentState == StalkerController.State.Patrol, "Stalker should start in Patrol.");
                Require(stalker.SoundHitCount == 0, "Stalker should start with 0 sound hits.");

                // Enemy's own red waves should be ignored
                stalker.OnSoundHeard(new SoundEvent(Vector3.one, 10f, 1f, SoundType.Enemy, monsterGo), 1f);
                Require(stalker.SoundHitCount == 0, "Stalker must ignore SoundType.Enemy waves.");
                stalker.OnSoundHeard(new SoundEvent(Vector3.one, 13f, .72f, SoundType.Voice, monsterGo), 1f);
                Require(stalker.SoundHitCount == 0, "A monster's own voice must not start a hunt.");

                // Only distant walks accumulate. Nearby footsteps and running are clear bearings.
                for (int i = 0; i < 3; i++)
                {
                    Vector3 position = new Vector3(9f + i, 0f, 0f);
                    stalker.OnSoundHeard(new SoundEvent(position, 14f, 0.6f, SoundType.FootstepWalk, playerGo), position.magnitude);
                }
                Require(stalker.SoundHitCount == 3, "Stalker should have 3 sound hits.");
                Require(stalker.CurrentState == StalkerController.State.Investigate, "Stalker should be in Investigate after 3 hits.");

                // 4th hit -> locks onto last wave position and enters Hunt
                Vector3 finalWavePos = new Vector3(11f, 0f, -3f);
                stalker.OnSoundHeard(new SoundEvent(finalWavePos, 14f, 0.6f, SoundType.FootstepWalk, playerGo), finalWavePos.magnitude);
                Require(stalker.SoundHitCount == 4, "Stalker should have 4 sound hits.");
                Require(stalker.CurrentState == StalkerController.State.Hunt, "Stalker should enter Hunt after 4 hits.");
                Require(stalker.LastHeardPosition == finalWavePos, "Stalker must go to the exact position of the last wave.");

                // Decoy lure -> redirects LastHeardPosition to decoy spot
                var decoyGo = new GameObject("TestDecoy");
                try
                {
                    Vector3 decoyPos = new Vector3(-12f, 0f, 8f);
                    stalker.OnSoundHeard(new SoundEvent(decoyPos, 24f, 1f, SoundType.Impact, decoyGo), 6f);
                    Require(stalker.LastHeardPosition == decoyPos, "Stalker should be lured to decoy impact position.");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(decoyGo);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(monsterGo);
                UnityEngine.Object.DestroyImmediate(playerGo);
            }
        }

        private static void ValidateImmediateHunt(SoundType type, float distance)
        {
            var monster = new GameObject("TestStalker");
            var player = new GameObject("TestPlayer");
            try
            {
                var stalker = monster.AddComponent<StalkerController>();
                InitializeMonster(monster.GetComponent<MonsterStats>());
                player.AddComponent<HealthComponent>().currentHealth = 100f;
                player.transform.position = Vector3.forward * distance;
                stalker.OnSoundHeard(new SoundEvent(player.transform.position, 24f, 1f, type, player), distance);
                Require(stalker.CurrentState == StalkerController.State.Hunt && stalker.SoundHitCount == 1,
                    $"A single {type} at {distance}m must trigger a hunt.");
                Require(stalker.IsListening && !stalker.IsStriking, "The first bearing needs a listening beat before the rush.");
                Vector3 bearing = player.transform.position;
                player.transform.position += Vector3.right * 2f;
                Require(stalker.LastHeardPosition == bearing, "Looking towards a sound must not track a silent diver.");
                Vector3 keys = Vector3.left * 3f;
                stalker.OnSoundHeard(new SoundEvent(keys, 14f, 1f, SoundType.Impact), 3f);
                Require(stalker.IsListening && stalker.LastHeardPosition == keys, "Keys must redirect the pending rush.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(monster);
                UnityEngine.Object.DestroyImmediate(player);
            }
        }

        private static void ValidateMimicPrefab()
        {
            var monster = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Monsters/MimicMonster.prefab");
            Require(monster && monster.GetComponent<MimicController>() && monster.GetComponent<MimicBody>(),
                "The mimic needs its controller and gel body.");
            var brain = new SerializedObject(monster.GetComponent<MimicController>());
            float chance = brain.FindProperty("ambushChance").floatValue;
            float chase = brain.FindProperty("chaseDuration").floatValue;
            Require(chance > 0f && chance < 1f, "The lab mimic needs both peaceful and hostile encounters.");
            Require(chase > 0f && brain.FindProperty("encounterCooldown").floatValue > chase,
                "The mimic needs a longer break than its pursuit.");
            var mouth = brain.FindProperty("mouth").objectReferenceValue as AudioSource;
            Require(mouth && !mouth.playOnAwake && mouth.spatialBlend > .9f, "Lures must be spatial and silent at spawn.");
            foreach (var language in new[] { "english", "russian" })
            foreach (var line in new[] { "steps", "impact", "mechanism", "voice" })
            {
                string path = $"lure.{language}.{line}";
                var clip = brain.FindProperty(path)?.objectReferenceValue as AudioClip;
                Require(clip && clip.length > .1f, $"Missing mimic line {path}.");
            }
            var body = new SerializedObject(monster.GetComponent<MimicBody>());
            var rig = body.FindProperty("disguisePrefab").objectReferenceValue as ExplorerAvatar;
            Require(rig && rig.driveFromPlayer && !rig.ownerCamera && !rig.GetComponentInChildren<Camera>() &&
                !rig.GetComponentInChildren<Collider>() && !rig.GetComponentInChildren<FirstPersonPlayer>() &&
                !rig.GetComponentInChildren<PushToTalkVoice>(), "The disguise needs a standalone visual diver only.");
        }

        private static void ValidatePlayerPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Player/FirstPersonPlayer.prefab");
            Require(prefab != null, "FirstPersonPlayer.prefab must exist.");
            Require(prefab.GetComponent<HealthComponent>() != null, "FirstPersonPlayer.prefab missing HealthComponent.");
            Require(prefab.GetComponent<StaminaComponent>() != null, "FirstPersonPlayer.prefab missing StaminaComponent.");
            Require(prefab.GetComponent<PlayerStatsHUD>() != null, "FirstPersonPlayer.prefab missing PlayerStatsHUD.");
            Require(prefab.GetComponent<PauseMenuController>() != null, "FirstPersonPlayer.prefab missing PauseMenuController.");
            Require(prefab.GetComponent<PlayerDecoyThrower>() != null, "FirstPersonPlayer.prefab missing PlayerDecoyThrower.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("[CombatChecks] Assertion failed: " + message);
            }
        }
    }
}
