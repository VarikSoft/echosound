using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>
    /// The camera tablet as a physical prop in a diver's hands. Everyone sees the same dark slab;
    /// only its holder sees the feed, drawn over the screen as a window by CameraTablet.
    /// </summary>
    internal static class TabletProp
    {
        public const float Width = .34f, Height = .23f, Depth = .022f;
        public const float ScreenWidth = .30f, ScreenHeight = .185f;
        private static readonly Vector3 Grip = new(.165f, -.02f, .004f);
        private static Mesh mesh;
        private static Material body, glass;

        /// <summary>Raises a tablet in the avatar's hands. The model is created once and reused.</summary>
        public static GameObject Raise(ExplorerAvatar avatar, Camera owner, GameObject model)
        {
            if (!model) model = Build(avatar.transform);
            model.SetActive(true);
            avatar.Carry.Hold(model, owner, 5, Grip, 0, true);
            return model;
        }

        public static void Lower(ExplorerAvatar avatar, GameObject model)
        {
            if (avatar && model && avatar.Carry.Held == model) avatar.Carry.Clear();
            if (model) model.SetActive(false);
        }

        /// <summary>The screen's corners in world space, for the holder's window.</summary>
        public static void ScreenCorners(Transform model, Vector3[] corners)
        {
            float x = ScreenWidth * .5f, y = ScreenHeight * .5f, z = -Depth * .5f - .001f;
            corners[0] = model.TransformPoint(-x, y, z);
            corners[1] = model.TransformPoint(x, y, z);
            corners[2] = model.TransformPoint(x, -y, z);
            corners[3] = model.TransformPoint(-x, -y, z);
        }

        private static GameObject Build(Transform parent)
        {
            if (!mesh) mesh = Slab();
            if (!body)
            {
                var shader = Shader.Find("Standard");
                body = new Material(shader) { name = "Tablet body", color = new Color(.32f, .35f, .35f) };
                glass = new Material(shader) { name = "Tablet screen", color = new Color(.03f, .05f, .05f) };
                glass.SetFloat("_Glossiness", .9f);
            }
            var model = new GameObject("Camera tablet", typeof(MeshFilter), typeof(MeshRenderer));
            model.transform.SetParent(parent, false);
            model.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = model.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { body, glass };
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return model;
        }

        // A rounded-off slab with a slightly raised bezel; the screen faces -Z, towards the holder.
        private static Mesh Slab()
        {
            var m = new Mesh { name = "Camera tablet" };
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var shell = new System.Collections.Generic.List<int>();
            var face = new System.Collections.Generic.List<int>();
            void Quad(System.Collections.Generic.List<int> list, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
            {
                int i = vertices.Count;
                vertices.AddRange(new[] { a, b, c, d });
                normals.AddRange(new[] { n, n, n, n });
                list.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            float x = Width * .5f, y = Height * .5f, z = Depth * .5f;
            float sx = ScreenWidth * .5f, sy = ScreenHeight * .5f;
            // Front: bezel ring around the screen, then the screen itself.
            Quad(shell, new(-x, y, -z), new(x, y, -z), new(x, sy, -z), new(-x, sy, -z), Vector3.back);
            Quad(shell, new(-x, -sy, -z), new(x, -sy, -z), new(x, -y, -z), new(-x, -y, -z), Vector3.back);
            Quad(shell, new(-x, sy, -z), new(-sx, sy, -z), new(-sx, -sy, -z), new(-x, -sy, -z), Vector3.back);
            Quad(shell, new(sx, sy, -z), new(x, sy, -z), new(x, -sy, -z), new(sx, -sy, -z), Vector3.back);
            Quad(face, new(-sx, sy, -z - .001f), new(sx, sy, -z - .001f), new(sx, -sy, -z - .001f), new(-sx, -sy, -z - .001f), Vector3.back);
            // Back and edges.
            Quad(shell, new(x, y, z), new(-x, y, z), new(-x, -y, z), new(x, -y, z), Vector3.forward);
            Quad(shell, new(-x, y, z), new(x, y, z), new(x, y, -z), new(-x, y, -z), Vector3.up);
            Quad(shell, new(-x, -y, -z), new(x, -y, -z), new(x, -y, z), new(-x, -y, z), Vector3.down);
            Quad(shell, new(-x, y, z), new(-x, y, -z), new(-x, -y, -z), new(-x, -y, z), Vector3.left);
            Quad(shell, new(x, y, -z), new(x, y, z), new(x, -y, z), new(x, -y, -z), Vector3.right);
            // Two grips on the back, so the hands have something to hold.
            for (int s = -1; s <= 1; s += 2)
            {
                float g = s * (x - .03f);
                Quad(shell, new(g - .018f, .06f, z + .014f), new(g + .018f, .06f, z + .014f), new(g + .018f, -.06f, z + .014f), new(g - .018f, -.06f, z + .014f), Vector3.forward);
            }
            m.SetVertices(vertices);
            m.SetNormals(normals);
            m.subMeshCount = 2;
            m.SetTriangles(shell, 0);
            m.SetTriangles(face, 1);
            m.RecalculateBounds();
            return m;
        }
    }
}
