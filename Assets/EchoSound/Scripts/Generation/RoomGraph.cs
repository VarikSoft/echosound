using System.Collections.Generic;
using UnityEngine;
using EchoSound.Rooms;

namespace EchoSound.Generation
{
    /// <summary>
    /// Level layout on a square grid. Stores cells and connections, not scene objects.
    /// First grow a connected tree of rooms, then add optional alternate routes.
    /// </summary>
    public sealed class RoomGraph
    {
        public sealed class Node
        {
            public readonly Vector2Int Cell;
            public DoorMask Doors { get; internal set; }

            public Node(Vector2Int cell)
            {
                Cell = cell;
            }
        }

        // A possible expansion: the source room and the direction of the next room.
        private readonly struct AvailableConnection
        {
            public readonly int RoomIndex;
            public readonly int Direction;

            public AvailableConnection(int roomIndex, int direction)
            {
                RoomIndex = roomIndex;
                Direction = direction;
            }
        }

        public readonly List<Node> Nodes = new List<Node>();
        public readonly Dictionary<Vector2Int, int> Index = new Dictionary<Vector2Int, int>();

        /// <summary>Cells the layout leaves empty, so the plan has gaps between rooms, not only at its edges.</summary>
        public readonly HashSet<Vector2Int> Holes = new HashSet<Vector2Int>();

        public RoomGraph(int seed, int roomCount, float loopChance, bool singleExitSpawn = false, float holeChance = 0)
        {
            var random = new System.Random(seed);
            roomCount = Mathf.Clamp(roomCount, 2, 64);
            PickHoles(seed, roomCount, Mathf.Clamp(holeChance, 0, .5f));
            BuildConnectedRooms(roomCount, random, singleExitSpawn);
            AddExtraConnections(Mathf.Clamp01(loopChance), random, singleExitSpawn);
        }

        private RoomGraph() { }

        /// <summary>Rooms in a straight line going north, each connected to the next. Used for fixed test layouts.</summary>
        public static RoomGraph Chain(int roomCount)
        {
            var graph = new RoomGraph();
            // A chain never grows randomly, so the expansion list is not used.
            var unusedConnections = new List<AvailableConnection>();
            for (int index = 0; index < Mathf.Max(roomCount, 1); index++)
            {
                graph.AddRoom(new Vector2Int(0, index), unusedConnections);
                if (index > 0) graph.ConnectRooms(index - 1, index, (int)DoorSide.North);
            }
            return graph;
        }

        // Holes are scattered over the area the rooms will grow into, never next to the spawn. They have
        // their own random state so the growth below stays a pure function of the seed.
        private void PickHoles(int seed, int roomCount, float chance)
        {
            if (chance <= 0) return;
            var random = new System.Random(unchecked(seed * 31 + 0x2c1b));
            int reach = Mathf.CeilToInt(Mathf.Sqrt(roomCount)) + 2;
            for (int x = -reach; x <= reach; x++)
                for (int y = -reach; y <= reach; y++)
                {
                    if (Mathf.Abs(x) <= 1 && Mathf.Abs(y) <= 1) continue;
                    if (random.NextDouble() < chance) Holes.Add(new Vector2Int(x, y));
                }
        }

        private void BuildConnectedRooms(int roomCount, System.Random random, bool singleExitSpawn)
        {
            var availableConnections = new List<AvailableConnection>();
            // Ways into holes, kept in case the rooms cannot all be placed around them.
            var intoHoles = new List<AvailableConnection>();
            AddRoom(Vector2Int.zero, availableConnections);

            while (Nodes.Count < roomCount)
            {
                if (availableConnections.Count == 0)
                {
                    // Walled in by holes: give them up rather than build a short floor.
                    Holes.Clear();
                    availableConnections.AddRange(intoHoles);
                    intoHoles.Clear();
                    if (availableConnections.Count == 0) break;
                }
                int choice = random.Next(availableConnections.Count);
                AvailableConnection connection = availableConnections[choice];
                availableConnections.RemoveAt(choice);
                if (singleExitSpawn && connection.RoomIndex == 0 && Nodes.Count > 1) continue;

                Vector2Int sourceCell = Nodes[connection.RoomIndex].Cell;
                Vector2Int nextCell = sourceCell + DoorLayout.Steps[connection.Direction];
                if (Index.ContainsKey(nextCell)) continue;
                if (Holes.Contains(nextCell)) { intoHoles.Add(connection); continue; }

                int newRoomIndex = Nodes.Count;
                AddRoom(nextCell, availableConnections);
                ConnectRooms(connection.RoomIndex, newRoomIndex, connection.Direction);
            }
        }

        private void AddRoom(Vector2Int cell, List<AvailableConnection> availableConnections)
        {
            int roomIndex = Nodes.Count;
            Index.Add(cell, roomIndex);
            Nodes.Add(new Node(cell));

            for (int direction = 0; direction < 4; direction++)
            {
                availableConnections.Add(new AvailableConnection(roomIndex, direction));
            }
        }

        private void AddExtraConnections(float probability, System.Random random, bool singleExitSpawn)
        {
            for (int roomIndex = singleExitSpawn ? 1 : 0; roomIndex < Nodes.Count; roomIndex++)
            {
                for (int direction = 0; direction < 4; direction++)
                {
                    Vector2Int neighbourCell = Nodes[roomIndex].Cell + DoorLayout.Steps[direction];
                    if (!Index.TryGetValue(neighbourCell, out int neighbourIndex)) continue;
                    if (neighbourIndex <= roomIndex) continue; // Visit each pair only once.

                    if (random.NextDouble() < probability)
                    {
                        ConnectRooms(roomIndex, neighbourIndex, direction);
                    }
                }
            }
        }

        private void ConnectRooms(int firstIndex, int secondIndex, int direction)
        {
            Nodes[firstIndex].Doors |= DoorLayout.Bit(direction);
            Nodes[secondIndex].Doors |= DoorLayout.Bit(DoorLayout.Opposite(direction));
        }

        /// <summary>Breadth-first traversal. A distance of -1 means the room is unreachable.</summary>
        public int[] Distances()
        {
            var distances = new int[Nodes.Count];
            for (int index = 0; index < distances.Length; index++) distances[index] = -1;

            var roomsToVisit = new Queue<int>();
            roomsToVisit.Enqueue(0);
            distances[0] = 0;

            while (roomsToVisit.Count > 0)
            {
                int currentIndex = roomsToVisit.Dequeue();
                Node currentRoom = Nodes[currentIndex];

                for (int direction = 0; direction < 4; direction++)
                {
                    if ((currentRoom.Doors & DoorLayout.Bit(direction)) == 0) continue;

                    Vector2Int neighbourCell = currentRoom.Cell + DoorLayout.Steps[direction];
                    int neighbourIndex = Index[neighbourCell];
                    if (distances[neighbourIndex] >= 0) continue;

                    distances[neighbourIndex] = distances[currentIndex] + 1;
                    roomsToVisit.Enqueue(neighbourIndex);
                }
            }
            return distances;
        }
    }
}
