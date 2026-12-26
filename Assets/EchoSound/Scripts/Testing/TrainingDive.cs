using System;
using System.Collections.Generic;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>A repeatable, isolated practice dive using the real movement, sound and salvage systems.</summary>
    internal sealed class TrainingDive : IDisposable
    {
        private const string CompletionKey = "EchoSound_TrainingCompleted";
        public const int Depth = -5;
        public const int Quota = 25;
        public const float EscapeSeconds = 120f;
        public static bool Completed => PlayerPrefs.GetInt(CompletionKey, 0) == 1;

        private readonly FirstPersonPlayer player;
        private readonly DiveHub hub;
        private bool walked, crouched, threwDecoy, openedMap;

        public TrainingDive(FirstPersonPlayer player, DiveHub hub)
        {
            this.player = player;
            this.hub = hub;
            SoundBus.OnSoundEmitted += OnSound;
        }

        public static void Configure(LevelGenerator generator, GameObject room, GameObject middle = null)
        {
            // These settings belong to the practice scene instance. Returning to the dock
            // reloads the authored generator for the next expedition.
            generator.fixedRooms = new List<GameObject> { generator.spawnRoom };
            if (middle) generator.fixedRooms.Add(middle);
            generator.fixedRooms.Add(room);
            generator.corridorPrefab = null;
            generator.corridorAmbushPrefab = null;
            generator.bunkerSector = 0;
            generator.monsterCount = 0;
            generator.mimicPrefab = null;
        }

        public static void Complete()
        {
            PlayerPrefs.SetInt(CompletionKey, 1);
            PlayerPrefs.Save();
        }

        private void OnSound(SoundEvent sound)
        {
            if (!hub.InBunker || !sound.Source || sound.IsReflection) return;
            if (sound.Type == SoundType.Impact && sound.Source.TryGetComponent<DecoyProjectile>(out _))
                threwDecoy = true;
            if (!sound.Source.transform.IsChildOf(player.transform)) return;
            if (sound.Type == SoundType.FootstepWalk && Equals(sound.Tag, "Crouch"))
                crouched = true;
            else if (sound.Type is SoundType.FootstepWalk or SoundType.FootstepRun)
                walked = true;
        }

        public string Instruction(ExtractionRun run)
        {
            openedMap |= player.MapOpen;
            if (run.QuotaMet && run.Hand < 0)
                return "The lift is unlocked. Enter the cabin in room 01 to finish the training dive.";
            if (run.Hand >= 0)
                return "The alarm started on pickup. Open M for the route, return to room 01 and left-click the cargo bin. The practice timer gives you 120 seconds.";
            if (!walked)
                return "This chamber is safe. Move with WASD. Footsteps briefly reveal the room, then the darkness returns.";
            if (!crouched)
                return "Hold Ctrl while moving. Quiet footsteps reveal less because they also travel a shorter distance to enemies.";
            if (!threwDecoy)
                return "Aim away and press G or right-click. The keys create an echo at impact and can distract monsters. Speaking with V also creates noise.";
            if (!openedMap)
                return "Press M to open the map. Find the salvage diamond in room 02, then press M again to close it.";
            return "Follow the chime into room 02. Aim at the salvage and left-click to pick it up. Q puts it down on clear ground.";
        }

        public void Dispose() => SoundBus.OnSoundEmitted -= OnSound;
    }
}
