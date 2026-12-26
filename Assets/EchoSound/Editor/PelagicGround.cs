using System.Linq;
using UnityEditor;
using UnityEngine;
using EchoSound.Puzzles;
using EchoSound.Rooms;

namespace EchoSound.Editor
{
    // Floor shadows are baked in the tile's local coordinates so quarter-turns
    // and repeated instances share one texture. Moving pieces cast no imprint.
    internal static class PelagicGround
    {
        private const string Materials = "Assets/EchoSound/Materials/Pelagic/";
        private const int Size = 192;

        [MenuItem("EchoSound/Refresh Pelagic floor shadows")]
        public static void Refresh()
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(Materials + "Marine terrazzo.mat");
            foreach (var id in AssetDatabase.FindAssets("t:Prefab", new[] {"Assets/EchoSound/Prefabs/Pelagic"}))
            {
                string path = AssetDatabase.GUIDToAssetPath(id);
                using var scope = new PrefabUtility.EditPrefabContentsScope(path);
                var room = scope.prefabContentsRoot;
                if (room.GetComponent<RoomTemplate>() != null && room.transform.Find("Tile") != null)
                    Bake(room.transform, template);
            }
            AssetDatabase.SaveAssets();
        }

        public static void Bake(Transform room, Material template)
        {
            var tile = room.Find("Tile");
            string path = Materials + room.name + " floor.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(template);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.CopyPropertiesFromMaterial(template);
            var map = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().FirstOrDefault();
            if (!map)
            {
                map = new Texture2D(Size, Size, TextureFormat.R8, false, true)
                {
                    name = "Contact shading", wrapMode = TextureWrapMode.Clamp
                };
                AssetDatabase.AddObjectToAsset(map, mat);
            }
            var occlusion = Enumerable.Repeat((byte)255, Size * Size).ToArray();
            foreach (var box in room.GetComponentsInChildren<BoxCollider>())
            {
                if (box.isTrigger || box.transform == tile || box.GetComponentInParent<SignalMover>() ||
                    box.GetComponentInParent<Interaction.Door>()) continue;
                var t = box.transform;
                var extents = Vector3.Scale(box.size, t.lossyScale) * .5f;
                var centre = t.TransformPoint(box.center);
                if (centre.y - extents.y > .18f || centre.y + extents.y < .08f) continue;
                var uv = tile.InverseTransformPoint(centre);
                int ix = Mathf.RoundToInt((uv.x + .5f) * Size);
                int iz = Mathf.RoundToInt((uv.z + .5f) * Size);
                float r = new Vector2(extents.x, extents.z).magnitude + 1.65f;
                int dx = Mathf.CeilToInt(Size * r / tile.localScale.x);
                int dz = Mathf.CeilToInt(Size * r / tile.localScale.z);
                for (int z = Mathf.Max(0, iz - dz); z < Mathf.Min(Size, iz + dz + 1); z++)
                for (int x = Mathf.Max(0, ix - dx); x < Mathf.Min(Size, ix + dx + 1); x++)
                {
                    var p = tile.TransformPoint(new Vector3((x + .5f) / Size - .5f, .5f, (z + .5f) / Size - .5f));
                    var v = Quaternion.Inverse(t.rotation) * (p - centre);
                    float u = Mathf.Max(0, Mathf.Abs(v.x) - extents.x + .18f);
                    float w = Mathf.Max(0, Mathf.Abs(v.z) - extents.z + .18f);
                    float dist = Mathf.Max(0, Mathf.Sqrt(u * u + w * w) - .18f);
                    var shade = (byte)(255 - 145 * Mathf.Exp(-dist * 4.3f) - 48 * Mathf.Exp(-dist * 1.52f));
                    int index = z * Size + x;
                    occlusion[index] = System.Math.Min(occlusion[index], shade);
                }
            }
            map.SetPixelData(occlusion, 0);
            map.Apply();
            mat.SetTexture("_Contact", map);
            tile.GetComponent<Renderer>().sharedMaterial = mat;
            EditorUtility.SetDirty(map);
            EditorUtility.SetDirty(mat);
        }
    }
}