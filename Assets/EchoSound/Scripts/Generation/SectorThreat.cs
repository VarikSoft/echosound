using System.Collections.Generic;
using UnityEngine;

namespace EchoSound.Generation
{
    /// <summary>One roster for the entire descent, including monsters waiting at doors.</summary>
    public readonly struct SectorThreat
    {
        public readonly int Monsters, MinimumDoors, Guards, Doorways;
        public readonly float MimicAttackChance;

        private SectorThreat(int monsters, int minimumDoors, int guards, int doorways, float mimicAttackChance)
        {
            Monsters = monsters;
            MinimumDoors = minimumDoors;
            Guards = guards;
            Doorways = doorways;
            MimicAttackChance = mimicAttackChance;
        }

        public static SectorThreat ForSector(int sector) => Mathf.Clamp(sector, 1, 6) switch
        {
            1 => new SectorThreat(1, 5, 0, 0, 0f),
            2 => new SectorThreat(2, 5, 0, 2, .45f),
            3 => new SectorThreat(3, 4, 1, 4, .55f),
            4 => new SectorThreat(4, 3, 1, 5, .65f),
            5 => new SectorThreat(5, 3, 2, 6, .75f),
            _ => new SectorThreat(6, 2, 2, 8, .85f)
        };

        public List<int> SpawnRooms(RoomGraph graph, CorridorLayout layout, float roomSize, int seed)
        {
            var distances = graph.Distances();
            var candidates = new List<int>();
            var origin = layout.Position(graph.Nodes[0].Cell);
            float separation = 4f * roomSize * roomSize;
            int farthest = 0;
            for (int i = 1; i < distances.Length; i++)
            {
                // A long route around a loop can end just across the lift wall.
                if (distances[i] < 2 || (layout.Position(graph.Nodes[i].Cell) - origin).sqrMagnitude < separation) continue;
                candidates.Add(i);
                farthest = Mathf.Max(farthest, distances[i]);
            }

            var selected = new List<int>();
            var random = new System.Random(seed ^ 0x5F3759DF);
            // On a small layout relax the preferred depth, never the safe first exit.
            int depth = Monsters == 1 ? farthest : Mathf.Min(MinimumDoors, farthest);
            for (; depth >= 2 && selected.Count < Monsters; depth--)
            {
                while (selected.Count < Monsters)
                {
                    int best = -1;
                    float bestGap = -1;
                    int ties = 0;
                    foreach (int i in candidates)
                    {
                        if (distances[i] < depth) continue;
                        Vector3 point = layout.Position(graph.Nodes[i].Cell);
                        float gap = Monsters == 1 ? (point - origin).sqrMagnitude : separation;
                        foreach (int other in selected)
                            gap = Mathf.Min(gap, (point - layout.Position(graph.Nodes[other].Cell)).sqrMagnitude);
                        if (gap < bestGap) continue;
                        if (gap > bestGap) ties = 0;
                        if (random.Next(++ties) != 0) continue;
                        best = i;
                        bestGap = gap;
                    }
                    if (best < 0) break;
                    selected.Add(best);
                    candidates.Remove(best);
                }
            }
            return selected;
        }
    }
}
