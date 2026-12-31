using System.Collections.Generic;
using UnityEngine;
using EchoSound.Rooms;

namespace EchoSound.Generation
{
    /// <summary>
    /// Builds plain rooms to any plan from boxes: a floor and a roof over one or more rectangles, and walls
    /// round their outline with doorways where they are asked for. Used for open halls, L-shaped halls and
    /// narrow hallways with bends, so rooms on a floor differ in size and outline. Materials come from the
    /// corridor prefab.
    /// </summary>
    public static class HallBuilder
    {
        public const float Height = 3.75f, Wall = .3f, Slab = .375f;
        public const float DoorWidth = 4.5f, DoorHeight = 3.25f;
        public static readonly string[] HallNames =
        {
            "Open Hall", "Cargo Floor", "Loading Bay", "Long Gallery", "Service Annex", "Staging Hall",
            "Ballast Store", "Crew Mess", "Pump Gallery", "Spare Parts Hall", "Dry Hold", "Storeroom"
        };
        public static readonly string[] HallwayNames =
        {
            "Service Hall", "Pipe Corridor", "Maintenance Hall", "Long Hall", "Back Corridor", "Crew Passage",
            "Cable Run", "Bulkhead Hall"
        };

        public sealed class Materials
        {
            public Material floor, wall, roof;
            public EchoSound.Sound.AcousticMaterial sound;

            /// <summary>Reads the corridor prefab's floor, wall and roof materials by name, and how it sounds.</summary>
            public static Materials From(GameObject corridor)
            {
                var result = new Materials();
                if (corridor)
                    foreach (var renderer in corridor.GetComponentsInChildren<Renderer>(true))
                    {
                        string name = renderer.name.ToLowerInvariant();
                        var material = renderer.sharedMaterial;
                        if (!material) continue;
                        if (name == "floor" || name == "tile") result.floor ??= material;
                        else if (name.Contains("wall") || name == "shell") result.wall ??= material;
                        else if (name.Contains("roof")) result.roof ??= material;
                    }
                if (corridor)
                    foreach (var surface in corridor.GetComponentsInChildren<EchoSound.Sound.AcousticSurface>(true))
                        if (surface.profile) { result.sound = surface.profile; break; }
                result.wall ??= result.floor;
                result.roof ??= result.wall;
                return result;
            }
        }

        /// <summary>
        /// A room around its root. parts: the floor as rectangles in local metres (x, z) that meet edge to edge.
        /// doors: a side and where along that side's outer wall the doorway's middle is (x for north and south,
        /// z for east and west). Open sides have no outer wall: the next part of a longer hall continues there.
        /// </summary>
        public static RoomTemplate Build(Transform parent, Vector3 position, Rect[] parts, IList<(int side, float offset)> doors,
            DoorMask open, Materials materials, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            root.localPosition = position;
            var room = root.gameObject.AddComponent<RoomTemplate>();
            room.displayName = name;
            Rect box = parts[0];
            Rect largest = parts[0];
            foreach (var part in parts)
            {
                box = Rect.MinMaxRect(Mathf.Min(box.xMin, part.xMin), Mathf.Min(box.yMin, part.yMin),
                    Mathf.Max(box.xMax, part.xMax), Mathf.Max(box.yMax, part.yMax));
                if (part.width * part.height > largest.width * largest.height) largest = part;
            }
            room.footprint = Mathf.Max(box.width, box.height);
            room.roomHeight = Height;
            room.area = box;
            room.parts = parts.Length > 1 ? parts : null;
            if (materials.sound) root.gameObject.AddComponent<EchoSound.Sound.AcousticSurface>().profile = materials.sound;

            var ceiling = new GameObject("Ceiling").transform;
            ceiling.SetParent(root, false);
            ceiling.gameObject.AddComponent<RoomCeiling>();
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                Vector3 centre = new Vector3(part.center.x, 0, part.center.y);
                string suffix = parts.Length > 1 ? " " + (i + 1) : "";
                Box(root, "Floor" + suffix, centre + Vector3.down * (Slab * .5f), new Vector3(part.width, Slab, part.height), materials.floor);
                Box(ceiling, "Roof" + suffix, centre + Vector3.up * (Height + Slab * .5f), new Vector3(part.width, Slab, part.height), materials.roof);
            }

            var walls = new GameObject("Walls").transform;
            walls.SetParent(root, false);
            var markers = new GameObject("Door connectors").transform;
            markers.SetParent(root, false);
            var placed = new bool[doors.Count];
            for (int p = 0; p < parts.Length; p++)
                for (int side = 0; side < 4; side++)
                {
                    var part = parts[p];
                    bool northSouth = side == 0 || side == 2;
                    float edge = Edge(part, side);
                    bool outer = Mathf.Abs(edge - Edge(box, side)) < .01f;
                    if (outer && (open & DoorLayout.Bit(side)) != 0) continue;
                    float from = northSouth ? part.xMin : part.yMin, to = northSouth ? part.xMax : part.yMax;
                    // Take away what another part covers across this edge: there the floor goes on.
                    var segments = new List<(float a, float b)> { (from, to) };
                    for (int q = 0; q < parts.Length; q++)
                    {
                        var other = parts[q];
                        if (q == p || Mathf.Abs(Edge(other, DoorLayout.Opposite(side)) - edge) > .01f) continue;
                        float oa = northSouth ? other.xMin : other.yMin, ob = northSouth ? other.xMax : other.yMax;
                        var left = new List<(float a, float b)>();
                        foreach (var (a, b) in segments)
                        {
                            if (ob <= a || oa >= b) { left.Add((a, b)); continue; }
                            if (oa > a) left.Add((a, oa));
                            if (ob < b) left.Add((ob, b));
                        }
                        segments = left;
                    }
                    float inward = side == 0 || side == 1 ? -1 : 1;
                    float across = edge + inward * Wall * .5f;
                    void Piece(string label, float a, float b, float bottom, float top)
                    {
                        if (b - a < .05f) return;
                        float mid = (a + b) * .5f, length = b - a;
                        Vector3 at = northSouth ? new Vector3(mid, (bottom + top) * .5f, across) : new Vector3(across, (bottom + top) * .5f, mid);
                        Vector3 size = northSouth ? new Vector3(length, top - bottom, Wall) : new Vector3(Wall, top - bottom, length);
                        if (bottom > 0 || length < 2.5f) { Box(walls, label, at, size, materials.wall); return; }
                        // A whole wall piece sits in a side group as on the prefabs: x along the wall, z into the
                        // room, the wall box its Shell. A vent can cut its opening there.
                        var group = new GameObject("Wall side").transform;
                        group.SetParent(walls, false);
                        group.localPosition = new Vector3(at.x, 0, at.z);
                        group.localRotation = Quaternion.Euler(0, side switch { 0 => 180, 1 => -90, 2 => 0, _ => 90 }, 0);
                        var shell = Box(group, "Shell", new Vector3(0, (bottom + top) * .5f, 0), new Vector3(length, top - bottom, Wall), materials.wall);
                        shell.localRotation = Quaternion.identity;
                    }
                    string wallName = ((DoorSide)side) + " wall";
                    foreach (var (s0, s1) in segments)
                    {
                        // Where another part was cut away the corner turns inward: run on so it stays closed.
                        float a = s0 > from + .01f ? s0 - Wall : s0, b = s1 < to - .01f ? s1 + Wall : s1;
                        int door = -1;
                        for (int d = 0; d < doors.Count && outer; d++)
                            if (doors[d].side == side && !placed[d] &&
                                doors[d].offset - DoorWidth * .5f >= s0 - .01f && doors[d].offset + DoorWidth * .5f <= s1 + .01f) door = d;
                        if (door < 0) { Piece(wallName, a, b, 0, Height); continue; }
                        placed[door] = true;
                        float o = doors[door].offset;
                        Piece(wallName, a, o - DoorWidth * .5f, 0, Height);
                        Piece(wallName, o + DoorWidth * .5f, b, 0, Height);
                        Piece(wallName + " lintel", o - DoorWidth * .5f, o + DoorWidth * .5f, DoorHeight, Height);
                        Marker(markers, side, northSouth ? new Vector3(o, 0, edge) : new Vector3(edge, 0, o));
                    }
                }
            for (int d = 0; d < doors.Count; d++)
                if (!placed[d]) Debug.LogWarning($"{name}: no outer wall for the {(DoorSide)doors[d].side} doorway at {doors[d].offset:0.##}.");

            var anchor = new GameObject("GameplayAnchor").transform;
            anchor.SetParent(root, false);
            anchor.localPosition = new Vector3(largest.center.x, 0, largest.center.y);
            room.anchor = anchor;
            return room;
        }

        /// <summary>The coordinate of a rectangle's side: z for north and south, x for east and west.</summary>
        public static float Edge(Rect rect, int side) => side switch { 0 => rect.yMax, 1 => rect.xMax, 2 => rect.yMin, _ => rect.xMin };

        private static void Marker(Transform parent, int side, Vector3 position)
        {
            var marker = new GameObject("Door_" + (DoorSide)side).transform;
            marker.SetParent(parent, false);
            marker.localPosition = position;
            marker.localRotation = Quaternion.Euler(0, side * 90, 0);
            var roomDoor = marker.gameObject.AddComponent<RoomDoor>();
            roomDoor.side = (DoorSide)side;
            roomDoor.width = DoorWidth;
            roomDoor.height = DoorHeight;
        }

        private static Transform Box(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            var renderer = box.GetComponent<MeshRenderer>();
            if (material) renderer.sharedMaterial = material;
            return box.transform;
        }
    }
}
