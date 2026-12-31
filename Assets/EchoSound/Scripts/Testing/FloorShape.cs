using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Rooms;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>
    /// The floor as both maps draw it: every room and every link at its real size and place, in plan
    /// metres (x east, y south) relative to the generator. The facility map and the camera tablet read
    /// the same shape, each in its own style.
    /// </summary>
    public sealed class FloorShape
    {
        public const float CorridorWidth = 6.4f, DoorwayWidth = 4.5f;

        /// <summary>How a tile's side is drawn: a wall, open flush onto the next tile, or open and reaching over the next tile's wall.</summary>
        public const int Wall = 0, Flush = 1, Over = 2;

        /// <summary>One rectangle of a room's floor. Open: left, right, top, bottom, each Wall, Flush or Over.</summary>
        public sealed class Tile
        {
            public int Room;
            public Rect Rect;
            public Vector4 Open;
            public bool Main;
            public bool Overlaps => Open.x == Over || Open.y == Over || Open.z == Over || Open.w == Over;
        }

        /// <summary>Each room's floor area as one box.</summary>
        public Rect[] Rooms;
        /// <summary>Each room's hall: the lowest room index of the hall it is part of, or its own.</summary>
        public int[] Hall;
        /// <summary>Every floor rectangle; a room's first is its largest. Tiles that reach over others come last.</summary>
        public readonly List<Tile> Tiles = new();
        /// <summary>A link from one room's wall to the other's, as wide as the corridor; zero long where they touch.</summary>
        public readonly List<(int a, int b, Rect rect, bool vertical)> Links = new();
        public Rect Bounds;

        public static FloorShape Read(GeneratedLevel level, Transform frame)
        {
            var shape = new FloorShape();
            int count = level.Rooms.Count;
            shape.Rooms = new Rect[count];
            shape.Hall = new int[count];
            for (int i = 0; i < count; i++)
            {
                var room = level.Rooms[i];
                shape.Hall[i] = i;
                for (int k = 0; k < i; k++)
                    if (level.SameHall(i, k)) { shape.Hall[i] = shape.Hall[k]; break; }
                if (!room) continue;
                var parts = new List<Rect>();
                foreach (var part in room.Parts)
                {
                    Vector2 a = Plan(frame, room.transform.TransformPoint(new Vector3(part.xMin, 0, part.yMin)));
                    Vector2 b = Plan(frame, room.transform.TransformPoint(new Vector3(part.xMax, 0, part.yMax)));
                    parts.Add(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)));
                }
                parts.Sort((p, q) => (q.width * q.height).CompareTo(p.width * p.height));
                for (int p = 0; p < parts.Count; p++)
                {
                    shape.Tiles.Add(new Tile { Room = i, Rect = parts[p], Main = p == 0 });
                    shape.Rooms[i] = p == 0 ? parts[p] : Union(shape.Rooms[i], parts[p]);
                }
                shape.Bounds = i == 0 ? shape.Rooms[i] : Union(shape.Bounds, shape.Rooms[i]);
            }
            // Tiles of one hall meet without a wall: flush where the edges match, and where a smaller tile meets
            // part of a longer edge it reaches over that edge's wall line instead.
            foreach (var t in shape.Tiles)
                foreach (var u in shape.Tiles)
                {
                    if (t == u || shape.Hall[t.Room] != shape.Hall[u.Room]) continue;
                    Rect a = t.Rect, b = u.Rect;
                    float overlapY = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
                    float overlapX = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                    int Kind(float from, float to, float otherFrom, float otherTo)
                    {
                        if (Mathf.Abs(from - otherFrom) < .05f && Mathf.Abs(to - otherTo) < .05f) return Flush;
                        return from >= otherFrom - .05f && to <= otherTo + .05f ? Over : Wall;
                    }
                    if (overlapY > .05f && Mathf.Abs(a.xMin - b.xMax) < .05f) t.Open.x = Mathf.Max(t.Open.x, Kind(a.yMin, a.yMax, b.yMin, b.yMax));
                    if (overlapY > .05f && Mathf.Abs(a.xMax - b.xMin) < .05f) t.Open.y = Mathf.Max(t.Open.y, Kind(a.yMin, a.yMax, b.yMin, b.yMax));
                    if (overlapX > .05f && Mathf.Abs(a.yMin - b.yMax) < .05f) t.Open.z = Mathf.Max(t.Open.z, Kind(a.xMin, a.xMax, b.xMin, b.xMax));
                    if (overlapX > .05f && Mathf.Abs(a.yMax - b.yMin) < .05f) t.Open.w = Mathf.Max(t.Open.w, Kind(a.xMin, a.xMax, b.xMin, b.xMax));
                }
            var over = shape.Tiles.FindAll(t => t.Overlaps);
            shape.Tiles.RemoveAll(t => t.Overlaps);
            shape.Tiles.AddRange(over);

            for (int i = 0; i < count; i++)
                for (int side = 0; side < 4; side++)
                {
                    int other = LevelReachability.Neighbour(level.Graph, i, side);
                    if (other <= i || level.SameHall(i, other) || !level.Rooms[i] || !level.Rooms[other]) continue;
                    // From this room's doorway to the other's, along the doorways' line.
                    Vector2 from = Plan(frame, level.Doorway(i, side)), to = Plan(frame, level.Doorway(other, DoorLayout.Opposite(side)));
                    bool vertical = side == 0 || side == 2;
                    Rect link = vertical
                        ? Rect.MinMaxRect(from.x - CorridorWidth * .5f, Mathf.Min(from.y, to.y), from.x + CorridorWidth * .5f, Mathf.Max(from.y, to.y))
                        : Rect.MinMaxRect(Mathf.Min(from.x, to.x), from.y - CorridorWidth * .5f, Mathf.Max(from.x, to.x), from.y + CorridorWidth * .5f);
                    shape.Links.Add((i, other, link, vertical));
                    shape.Bounds = Union(shape.Bounds, link);
                }
            return shape;
        }

        /// <summary>The outline of the room's hall: all its parts in one box.</summary>
        public Rect Outline(int room)
        {
            var box = Rooms[room];
            for (int i = 0; i < Rooms.Length; i++)
                if (i != room && Hall[i] == Hall[room]) box = Union(box, Rooms[i]);
            return box;
        }

        /// <summary>The room's largest floor rectangle.</summary>
        public Rect Main(int room)
        {
            foreach (var tile in Tiles) if (tile.Room == room && tile.Main) return tile.Rect;
            return Rooms[room];
        }

        /// <summary>The room whose floor holds the point, or the nearest one.</summary>
        public int RoomAt(Vector2 point, out bool inside)
        {
            int best = 0;
            float nearest = float.MaxValue;
            foreach (var tile in Tiles)
            {
                var r = tile.Rect;
                float dx = Mathf.Max(0, Mathf.Max(r.xMin - point.x, point.x - r.xMax));
                float dy = Mathf.Max(0, Mathf.Max(r.yMin - point.y, point.y - r.yMax));
                float d = dx * dx + dy * dy;
                if (d < nearest) { nearest = d; best = tile.Room; }
            }
            inside = nearest <= 0;
            return best;
        }

        public static Vector2 Plan(Transform frame, Vector3 world)
        {
            var local = frame ? frame.InverseTransformPoint(world) : world;
            return new Vector2(local.x, -local.z);
        }

        public static Rect Union(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
            Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
    }
}
