using System.Collections.Generic;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Rooms;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EchoSound.Testing
{
    /// <summary>Pick inward-facing thresholds after the level has baked its navigation.</summary>
    internal static class DoorwayEncounters
    {
        private const float JambOffset = 2.67f;
        private const float Inset = 1.34f;
        private const int Mask = Physics.DefaultRaycastLayers;

        public static GameObject PlaceStalker(GameObject prefab, Transform parent, Vector3 point, Quaternion rotation, int side)
        {
            var actor = Object.Instantiate(prefab, point, rotation, parent);
            PostGuard(actor.GetComponent<StalkerController>(), point, rotation, side);
            return actor;
        }

        private static void PostGuard(StalkerController actor, Vector3 point, Quaternion rotation, int side)
        {
            Vector3 across = rotation * Vector3.right * side;
            var capsule = actor.GetComponent<CharacterController>();
            capsule.enabled = false;
            actor.transform.SetPositionAndRotation(point + across * JambOffset + Vector3.up * .05f,
                Quaternion.LookRotation(-across));
            capsule.enabled = true;
            actor.name = "Stalker at doorway";
            actor.GuardDoor(point, rotation * Vector3.forward);
        }

        public static void Populate(LevelGenerator generator, GeneratedLevel level, ThresholdTrap[] traps, int budget,
            bool crew = false)
        {
            if (budget <= 0 || traps == null || traps.Length == 0) return;
            var random = new System.Random(generator.seed ^ 0x49C216);
            var options = new List<ThresholdTrap>();
            foreach (var trap in traps)
                if (trap != null) options.Insert(random.Next(options.Count + 1), trap);
            if (options.Count == 0) return;

            var graph = level.Graph;
            var distance = graph.Distances();
            var candidates = new List<(int room, int previous, int side)>();
            var root = level.Rooms[0].transform.parent;
            var monsters = root.GetComponentsInChildren<MonsterStats>();
            for (int i = 1; i < graph.Nodes.Count; i++)
            {
                var room = level.Rooms[i];
                if (distance[i] < 2 || room.GetComponentInChildren<TentacleTrap>() != null) continue;
                bool occupied = false;
                foreach (var monster in monsters)
                    if ((monster.transform.position - room.transform.position).sqrMagnitude < 81) occupied = true;
                if (occupied) continue;
                var node = graph.Nodes[i];
                for (int s = 0; s < 4; s++)
                {
                    if ((node.Doors & DoorLayout.Bit(s)) == 0 || generator.Layout.HasCorridor(node.Cell, s)) continue;
                    int other = graph.Index[node.Cell + DoorLayout.Steps[s]];
                    if (distance[other] >= distance[i] || level.SameHall(i, other)) continue;
                    candidates.Insert(random.Next(candidates.Count + 1), (i, other, s));
                }
            }

            // Spread encounters out. A threshold has one owner even if the player doubles back.
            int limit = Mathf.Min(budget, (level.Rooms.Count - 1) / 3);
            int placed = 0, devices = 0, guards = 0;
            // Reassign patrols from this floor's roster. A missing safe jamb just
            // leaves that stalker on patrol and never changes the monster count.
            var patrols = root.GetComponentsInChildren<StalkerController>();
            int guardLimit = Mathf.Min(patrols.Length, generator.bunkerSector > 0 ? generator.Threat.Guards : 2);
            var used = new HashSet<int>();
            foreach (var (index, previous, doorSide) in candidates)
            {
                if (placed >= limit) break;
                if (used.Contains(index) || used.Contains(previous)) continue;
                var room = level.Rooms[index];
                // Just inside the doorway, which may sit anywhere along the wall.
                Vector2Int step = DoorLayout.Steps[doorSide];
                var inward = -root.TransformDirection(new Vector3(step.x, 0, step.y)).normalized;
                Quaternion rotation = Quaternion.LookRotation(inward);
                Vector3 right = rotation * Vector3.right;
                Vector3 point = level.Doorway(index, doorSide) + inward * Inset;
                if (!Clear(point, rotation)) continue;
                if (guards < guardLimit && devices >= guards * options.Count &&
                    (generator.bunkerSector == 0 || distance[index] >= generator.Threat.MinimumDoors) &&
                    (room.transform.position - level.Rooms[0].transform.position).sqrMagnitude >= 4f * room.footprint * room.footprint)
                {
                    int side = random.Next(2) == 0 ? 1 : -1;
                    if (!SafeJamb(point, right * side)) side = -side;
                    if (!SafeJamb(point, right * side)) continue;
                    PostGuard(patrols[guards], point, rotation, side);
                    guards++;
                }
                else
                {
                    var trap = options[devices % options.Count];
                    bool crewVariant = crew && devices < 2;
                    if (crewVariant)
                    {
                        var kind = devices == 0 ? ThresholdTrap.Kind.IronBloom : ThresholdTrap.Kind.TwinCoils;
                        var variant = options.Find(option => option.kind == kind);
                        if (variant) trap = variant;
                    }
                    var device = Object.Instantiate(trap, point, rotation, room.transform);
                    if (crewVariant) device.AddCrewRelease();
                    devices++;
                }
                used.Add(index);
                used.Add(previous);
                placed++;
            }
        }

        private static bool Floor(Vector3 p) => Physics.Raycast(p + Vector3.up * .28f, Vector3.down, .48f,
            Mask, QueryTriggerInteraction.Ignore);

        private static bool Clear(Vector3 point, Quaternion rotation)
        {
            if (Physics.CheckBox(point + Vector3.up * 1.3f, new Vector3(1.86f, 1.14f, 1.25f),
                rotation, Mask, QueryTriggerInteraction.Ignore)) return false;
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
                if (!Floor(point + rotation * new Vector3(x * 1.35f, 0, z * 1.23f))) return false;
            return true;
        }

        private static bool SafeJamb(Vector3 point, Vector3 right)
        {
            Vector3 start = point + right * JambOffset;
            return Floor(start) && Floor(point + right * 2.12f) &&
                !Physics.CheckCapsule(start + Vector3.up * .52f, start + Vector3.up * 1.68f, .43f,
                    Mask, QueryTriggerInteraction.Ignore);
        }
    }
}
