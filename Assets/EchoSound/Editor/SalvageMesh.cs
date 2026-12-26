using System.Collections.Generic;
using UnityEngine;
using V = UnityEngine.Vector3;

namespace EchoSound.Editor
{
    // One opaque, vertex-painted mesh per find. Coordinates in the drawings are local
    // to the prop, +Y up, with the instrument face looking down -Z.
    internal sealed class SalvageMesh
    {
        private readonly List<V> positions = new();
        private readonly List<int> indices = new();
        private readonly List<Color32> colors = new();

        private void Face(Color32 color, params V[] points)
        {
            int first = positions.Count;
            foreach (V point in points)
            {
                positions.Add(point);
                colors.Add(color);
            }
            for (int i = 2; i < points.Length; i++)
            {
                indices.Add(first);
                indices.Add(first + i - 1);
                indices.Add(first + i);
            }
        }

        // Convex outline, counterclockwise in the drawing plane.
        public void Plate(V centre, float depth, Color32 color, float angle, params Vector2[] outline)
        {
            var rotation = Quaternion.AngleAxis(angle, V.forward);
            var front = new V[outline.Length];
            var back = new V[outline.Length];
            int n = outline.Length;
            for (int i = 0; i < n; i++)
            {
                V point = centre + rotation * (V)outline[i];
                front[n - 1 - i] = point - V.forward * (depth * .5f);
                back[i] = point + V.forward * (depth * .5f);
            }
            Face(color, front);
            Face(color, back);
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                Face(color, front[n - 1 - i], front[n - 1 - next], back[next], back[i]);
            }
        }

        public void Box(V centre, V size, Color32 color, float bevel = 0, float angle = 0)
        {
            float x = size.x / 2, y = size.y / 2;
            float b = Mathf.Min(bevel, Mathf.Min(x, y) * .9f);
            if (b == 0)
            {
                Plate(centre, size.z, color, angle, new(-x,-y), new(x,-y), new(x,y), new(-x,y));
                return;
            }
            Plate(centre, size.z, color, angle, new(-x+b,-y), new(x-b,-y), new(x,-y+b), new(x,y-b),
                new(x-b,y), new(-x+b,y), new(-x,y-b), new(-x,-y+b));
        }

        public void Rod(V a, V b, float radius, Color32 color, int sides = 10, float tip = -1)
        {
            var rotation = Quaternion.FromToRotation(V.up, b - a);
            var bottom = new V[sides];
            var top = new V[sides];
            for (int i = 0; i < sides; i++)
            {
                float t = i * (2 * Mathf.PI / sides);
                V r = rotation * new V(Mathf.Cos(t), 0, Mathf.Sin(t));
                bottom[i] = a + r * radius;
                top[sides - i - 1] = b + r * (tip < 0 ? radius : tip);
            }
            Face(color, bottom);
            Face(color, top);
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                Face(color, bottom[i], top[sides - i - 1], top[sides - j - 1], bottom[j]);
            }
        }

        public void Disc(V centre, float radius, float depth, Color32 color, int sides = 28)
        {
            var half = V.forward * (depth / 2);
            Rod(centre - half, centre + half, radius, color, sides);
        }

        public static V Radial(float angle, float radius)
        {
            float t = angle * Mathf.Deg2Rad;
            return new V(Mathf.Cos(t) * radius, Mathf.Sin(t) * radius, 0);
        }

        public void Arc(V centre, float radius, float tube, Color32 color, float start = 0, float span = 360,
            bool horizontal = false)
        {
            int steps = Mathf.CeilToInt(Mathf.Abs(span) / 10f);
            V Point(int i, int j)
            {
                V section = Radial(45 * j, tube);
                V point = Radial(start + span * i / steps, radius + section.x);
                return centre + (horizontal ? new V(point.x, -section.y, point.y) : new V(point.x, point.y, section.y));
            }
            for (int i = 0; i < steps; i++)
                for (int j = 0; j < 8; j++)
                    Face(color, Point(i,j), Point(i+1,j), Point(i+1,j+1), Point(i,j+1));
        }

        public Mesh Finish(string label, float metres)
        {
            Bounds bounds = new(positions[0], V.zero);
            foreach (var p in positions) bounds.Encapsulate(p);
            V pivot = new(bounds.center.x, bounds.min.y, bounds.center.z);
            float scale = metres / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            var uv = new List<Vector2>(positions.Count);
            for (int i = 0; i < positions.Count; i++)
            {
                positions[i] = (positions[i] - pivot) * scale;
                // Pelagic uses UV.y for cavity shading and UV.x as an enamel mask.
                uv.Add(new Vector2(0, Mathf.Lerp(.78f, 1.14f, positions[i].y / metres)));
            }
            var mesh = new Mesh { name = label };
            mesh.SetVertices(positions);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
