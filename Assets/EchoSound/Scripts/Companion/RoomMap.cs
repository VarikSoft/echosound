using System;
using System.Collections.Generic;
using UnityEngine;
using EchoSound.Interaction;

namespace EchoSound.Companion
{
    /// <summary>Where a body is: a numbered room, a corridor between two rooms, or somewhere the map does not cover.</summary>
    public readonly struct Place
    {
        public readonly int Room, From, To;

        public Place(int room, int from = 0, int to = 0)
        {
            Room = room;
            From = from;
            To = to;
        }

        public bool InRoom => Room > 0;
        public bool InCorridor => Room == 0 && From > 0;
        public bool Known => InRoom || InCorridor;

        /// <summary>The rooms this place belongs to: one room, or both ends of a corridor.</summary>
        public int[] Rooms => InRoom ? new[] { Room } : InCorridor ? new[] { From, To } : Array.Empty<int>();

        public override string ToString() => InRoom ? $"room {Room}"
            : InCorridor ? $"the corridor between room {From} and room {To}" : "an unmapped area";
    }

    /// <summary>
    /// The level's layout as the companion knows it: the numbered rooms of the facility map (01, 02, ...),
    /// the corridors between them, the rooms each object belongs to and the doors that connect rooms.
    /// It holds only geometry and level data, no words; the level setup fills it after generation.
    /// </summary>
    public sealed class RoomMap
    {
        private struct Area
        {
            public Transform Frame;
            public float HalfSize;
            public Vector3 Anchor;
            public int From, To;
        }

        private readonly List<Area> rooms = new List<Area>();
        private readonly List<Area> corridors = new List<Area>();
        private readonly Dictionary<Interactable, int[]> members = new Dictionary<Interactable, int[]>();

        public int Count => rooms.Count;

        public bool Exists(int room) => room >= 1 && room <= rooms.Count;

        /// <summary>Adds the next room. Its number is its position, counted from 1 as on the facility map.</summary>
        /// <param name="frame">The room's pivot, at the centre of its square footprint.</param>
        /// <param name="anchor">A safe floor point inside the room.</param>
        public int AddRoom(Transform frame, float footprint, Vector3 anchor)
        {
            rooms.Add(new Area { Frame = frame, HalfSize = footprint * 0.5f, Anchor = anchor });
            return rooms.Count;
        }

        /// <summary>Adds a corridor segment between two numbered rooms.</summary>
        public void AddCorridor(Transform frame, float footprint, int from, int to)
        {
            corridors.Add(new Area { Frame = frame, HalfSize = footprint * 0.5f, From = from, To = to });
        }

        /// <summary>Records the rooms an object belongs to. A door belongs to both rooms it connects.</summary>
        public void Assign(Interactable item, params int[] numbers)
        {
            if (item != null) members[item] = (int[])numbers.Clone();
        }

        /// <summary>The room or corridor whose footprint contains the point. Height is ignored, so pits belong to their room.</summary>
        public Place Locate(Vector3 point)
        {
            for (int index = 0; index < rooms.Count; index++)
                if (Contains(rooms[index], point)) return new Place(index + 1);
            foreach (Area corridor in corridors)
                if (Contains(corridor, point)) return new Place(0, corridor.From, corridor.To);
            return default;
        }

        public Vector3 Anchor(int room) => rooms[room - 1].Anchor;

        /// <summary>The rooms an object belongs to; empty when the map does not know it.</summary>
        public IReadOnlyList<int> RoomsOf(Interactable item)
            => item != null && members.TryGetValue(item, out int[] numbers) ? numbers : Array.Empty<int>();

        /// <summary>Active objects that belong to at least one of the rooms.</summary>
        public List<Interactable> ObjectsIn(IEnumerable<int> numbers)
        {
            var wanted = new HashSet<int>(numbers);
            var result = new List<Interactable>();
            foreach (Interactable item in Interactable.Active)
            {
                if (!members.TryGetValue(item, out int[] own)) continue;
                foreach (int number in own)
                {
                    if (!wanted.Contains(number)) continue;
                    result.Add(item);
                    break;
                }
            }
            return result;
        }

        /// <summary>The active door that connects two rooms, or null.</summary>
        public Door DoorBetween(int first, int second)
        {
            foreach (Interactable item in Interactable.Active)
                if (item is Door door && Touches(door, first) && Touches(door, second)) return door;
            return null;
        }

        /// <summary>Rooms that share a door with the room, in number order.</summary>
        public List<int> Neighbours(int room)
        {
            var result = new List<int>();
            foreach (Interactable item in Interactable.Active)
            {
                if (!(item is Door) || !Touches(item, room)) continue;
                foreach (int other in RoomsOf(item))
                    if (other != room && !result.Contains(other)) result.Add(other);
            }
            result.Sort();
            return result;
        }

        /// <summary>
        /// The rooms to pass through from one room to another, both included, through the fewest doors.
        /// Only doors the filter accepts are used; null when no such route exists.
        /// </summary>
        public List<int> Route(int from, int to, Func<Door, bool> passable = null)
        {
            if (!Exists(from) || !Exists(to)) return null;
            var previous = new Dictionary<int, int> { [from] = 0 };
            var queue = new Queue<int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                int room = queue.Dequeue();
                if (room == to) break;
                foreach (int next in Neighbours(room))
                {
                    if (previous.ContainsKey(next)) continue;
                    Door door = DoorBetween(room, next);
                    if (door == null || passable != null && !passable(door)) continue;
                    previous[next] = room;
                    queue.Enqueue(next);
                }
            }
            if (!previous.ContainsKey(to)) return null;
            var route = new List<int>();
            for (int room = to; room != 0; room = previous[room]) route.Add(room);
            route.Reverse();
            return route;
        }

        private bool Touches(Interactable item, int room)
            => item != null && members.TryGetValue(item, out int[] own) && Array.IndexOf(own, room) >= 0;

        private static bool Contains(Area area, Vector3 point)
        {
            if (area.Frame == null) return false;
            Vector3 local = area.Frame.InverseTransformPoint(point);
            return Mathf.Abs(local.x) <= area.HalfSize && Mathf.Abs(local.z) <= area.HalfSize;
        }
    }
}
