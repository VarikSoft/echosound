using System.Collections.Generic;
using UnityEngine;
using EchoSound.Rooms;

namespace EchoSound.Generation
{
    /// <summary>
    /// Where the grid cells sit. A few grid boundaries are expanded into long links, and some rows and
    /// columns are wider than a room, so rooms differ in size and the links between them in length.
    /// Shared axis offsets keep adjacent rooms aligned and prevent overlaps.
    /// </summary>
    public sealed class CorridorLayout
    {
        private sealed class Boundary
        {
            public Vector2Int Key;
            public int Links;
        }
        private readonly HashSet<Vector2Int> expanded = new HashSet<Vector2Int>();
        // Extra width of a column (axis 0) or row (axis 1) beyond the room size.
        private readonly Dictionary<int, float>[] widened = { new Dictionary<int, float>(), new Dictionary<int, float>() };
        private readonly float roomSize, extraLength;
        private readonly Vector2Int low, high;
        public int ConnectionCount { get; private set; }
        public int LongConnectionCount { get; private set; }
        public float RoomSize => roomSize;
        /// <summary>Length of a long link: the corridor modules between two cell edges.</summary>
        public float LongLength => extraLength;

        public CorridorLayout(RoomGraph graph, int seed, float size, int modules, float fraction, float widen = 0)
        {
            roomSize = size;
            extraLength = size * Mathf.Clamp(modules, 0, 4);
            low = high = graph.Nodes.Count > 0 ? graph.Nodes[0].Cell : Vector2Int.zero;
            foreach (var node in graph.Nodes)
            {
                low = Vector2Int.Min(low, node.Cell);
                high = Vector2Int.Max(high, node.Cell);
            }
            Widen(seed, Mathf.Clamp01(widen));
            var boundaries = new List<Boundary>();
            var lookup = new Dictionary<Vector2Int, Boundary>();
            for (int index = 0; index < graph.Nodes.Count; index++)
            {
                var node = graph.Nodes[index];
                for (int side = 0; side < 4; side++)
                {
                    if ((node.Doors & DoorLayout.Bit(side)) == 0) continue;
                    if (graph.Index[node.Cell + DoorLayout.Steps[side]] <= index) continue;
                    ConnectionCount++;
                    var key = BoundaryKey(node.Cell, side);
                    if (!lookup.TryGetValue(key, out Boundary boundary))
                    {
                        boundary = new Boundary { Key = key };
                        lookup.Add(key, boundary);
                        boundaries.Add(boundary);
                    }
                    boundary.Links++;
                }
            }
            if (extraLength <= 0) return;
            int budget = Mathf.RoundToInt(ConnectionCount * Mathf.Clamp01(fraction));
            var random = new System.Random(unchecked(seed ^ 0x34ab19));
            for (int i = boundaries.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                var swap = boundaries[i]; boundaries[i] = boundaries[other]; boundaries[other] = swap;
            }
            foreach (Boundary boundary in boundaries)
            {
                if (boundary.Links > budget - LongConnectionCount) continue;
                expanded.Add(boundary.Key);
                LongConnectionCount += boundary.Links;
            }
        }

        // Rows and columns grow by a quarter of a room up to a whole one. Own random state, so the long links
        // stay what they were for the seed.
        private void Widen(int seed, float chance)
        {
            if (chance <= 0) return;
            var random = new System.Random(unchecked(seed * 613 + 0x51d7));
            for (int axis = 0; axis < 2; axis++)
                for (int i = (axis == 0 ? low.x : low.y); i <= (axis == 0 ? high.x : high.y); i++)
                {
                    double roll = random.NextDouble(), size = random.NextDouble();
                    if (roll < chance) widened[axis][i] = roomSize * (size < .4 ? .25f : size < .7 ? .5f : size < .9 ? .75f : 1f);
                }
        }

        private static Vector2Int BoundaryKey(Vector2Int cell, int side)
        {
            Vector2Int neighbour = cell + DoorLayout.Steps[side];
            return side == 1 || side == 3
                ? new Vector2Int(Mathf.Min(cell.x, neighbour.x), 0)
                : new Vector2Int(Mathf.Min(cell.y, neighbour.y), 1);
        }

        public bool HasCorridor(Vector2Int cell, int side) => expanded.Contains(BoundaryKey(cell, side));
        public Vector3 Position(Vector2Int cell) => new Vector3(AxisPosition(cell.x, 0), 0, AxisPosition(cell.y, 1));

        /// <summary>The cell's width (x) and depth (z) in metres: a room, or more in a widened row or column.</summary>
        public Vector2 CellSize(Vector2Int cell) => new Vector2(Width(cell.x, 0), Width(cell.y, 1));

        private float Width(int index, int axis) => roomSize + (widened[axis].TryGetValue(index, out float extra) ? extra : 0);

        /// <summary>Metres between the cell's edge and the neighbour's edge on that side: a long link or none.</summary>
        public float Gap(Vector2Int cell, int side) => HasCorridor(cell, side) ? extraLength : 0;

        /// <summary>The grid cell whose centre is nearest, per axis, to a point in the generator's space.</summary>
        public Vector2Int CellOf(Vector3 local) => new Vector2Int(Nearest(local.x, 0), Nearest(local.z, 1));

        private int Nearest(float value, int axis)
        {
            int from = (axis == 0 ? low.x : low.y) - 2, to = (axis == 0 ? high.x : high.y) + 2;
            int best = from;
            float distance = float.MaxValue;
            for (int i = from; i <= to; i++)
            {
                float d = Mathf.Abs(AxisPosition(i, axis) - value);
                if (d < distance) { distance = d; best = i; }
            }
            return best;
        }

        // Cell 0 is centred on the origin; each step adds half of both widths and any long link between.
        private float AxisPosition(int cell, int axis)
        {
            float result = 0;
            for (int i = 0; i < cell; i++)
                result += (Width(i, axis) + Width(i + 1, axis)) * .5f + (expanded.Contains(new Vector2Int(i, axis)) ? extraLength : 0);
            for (int i = 0; i > cell; i--)
                result -= (Width(i, axis) + Width(i - 1, axis)) * .5f + (expanded.Contains(new Vector2Int(i - 1, axis)) ? extraLength : 0);
            return result;
        }
    }
}
