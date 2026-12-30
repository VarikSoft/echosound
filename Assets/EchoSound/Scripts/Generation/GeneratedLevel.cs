using System.Collections.Generic;
using UnityEngine;
using EchoSound.Rooms;

namespace EchoSound.Generation
{
    /// <summary>Generation result: layout, placed room instances, and a safe spawn point.</summary>
    public sealed class GeneratedLevel
    {
        public readonly RoomGraph Graph;
        public readonly IReadOnlyList<RoomTemplate> Rooms;
        public readonly IReadOnlyList<RoomTemplate> Corridors;
        /// <summary>For each corridor segment, the indices in Rooms of the two rooms it connects.</summary>
        public readonly IReadOnlyList<(int First, int Second)> CorridorRooms;
        public Vector3 Spawn => Rooms[0].AnchorPosition;
        /// <summary>Pairs of neighbouring rooms opened into one long hall: the wall between them is gone.</summary>
        public readonly List<(int First, int Second)> Halls = new List<(int First, int Second)>();

        /// <summary>The other half of the room's hall, or -1.</summary>
        public int HallPartner(int room)
        {
            foreach (var (first, second) in Halls)
            {
                if (first == room) return second;
                if (second == room) return first;
            }
            return -1;
        }

        public bool SameHall(int first, int second) => first != second && HallPartner(first) == second;

        public GeneratedLevel(RoomGraph graph, List<RoomTemplate> rooms, List<RoomTemplate> corridors = null,
            List<(int First, int Second)> corridorRooms = null)
        {
            Graph = graph;
            Rooms = rooms;
            Corridors = corridors ?? new List<RoomTemplate>();
            CorridorRooms = corridorRooms ?? new List<(int First, int Second)>();
        }
    }
}
