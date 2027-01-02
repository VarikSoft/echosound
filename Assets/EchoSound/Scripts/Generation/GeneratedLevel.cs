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

        /// <summary>True when both rooms are parts of one hall, joined directly or through other parts.</summary>
        public bool SameHall(int first, int second)
        {
            if (first == second) return false;
            var seen = new HashSet<int> { first };
            var next = new Queue<int>();
            next.Enqueue(first);
            while (next.Count > 0)
            {
                int room = next.Dequeue();
                foreach (var (a, b) in Halls)
                {
                    int other = a == room ? b : b == room ? a : -1;
                    if (other < 0 || !seen.Add(other)) continue;
                    if (other == second) return true;
                    next.Enqueue(other);
                }
            }
            return false;
        }

        /// <summary>Where the grid cells sit, for systems that need a room's cell or its neighbours.</summary>
        public CorridorLayout Layout { get; internal set; }

        /// <summary>The security office's index in Rooms, or -1 when the floor has none.</summary>
        public int SecurityRoom { get; internal set; } = -1;

        /// <summary>Rooms built as open halls instead of prefabs.</summary>
        public bool[] OpenHalls { get; internal set; }

        /// <summary>Rooms built as narrow hallways: open halls a corridor wide, with a bend where their doors turn.</summary>
        public bool[] Hallways { get; internal set; }

        // Per room and side: metres along the wall from the grid cell's middle line to the doorway's middle.
        internal float[,] doorShift;

        /// <summary>Where along the wall the room's doorway on that side is, in metres from its grid line.</summary>
        public float DoorShift(int room, int side) => doorShift != null ? doorShift[room, side] : 0;

        /// <summary>The middle of the room's doorway on that side, where it crosses the room's outer edge, in world space.</summary>
        public Vector3 Doorway(int room, int side)
        {
            var template = Rooms[room];
            var frame = template.transform.parent;
            Vector2Int step = DoorLayout.Steps[side];
            var axis = new Vector3(step.x, 0, step.y);
            var across = new Vector3(Mathf.Abs(step.y), 0, Mathf.Abs(step.x));
            Vector3 root = template.transform.localPosition;
            Vector3 cell = Layout != null ? Layout.Position(Graph.Nodes[room].Cell) : root;
            float reach = template.Reach(frame ? frame.TransformDirection(axis) : axis);
            Vector3 local = across * (Vector3.Dot(cell, across) + DoorShift(room, side)) +
                            axis * (Vector3.Dot(root, axis) + reach) + Vector3.up * root.y;
            return frame ? frame.TransformPoint(local) : local;
        }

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
