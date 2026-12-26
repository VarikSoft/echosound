using System;
using UnityEngine;

namespace EchoSound.Testing
{
    [CreateAssetMenu(menuName = "EchoSound/Salvage catalog")]
    public sealed class SalvageCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class Item
        {
            public string label;
            [Min(1)] public int kg;
            [Tooltip("Right palm contact in metres from the centre after rolling the item. Mirrored for two hands.")]
            public Vector3 grip;
            [Tooltip("Rotation about the item's face, e.g. 90 degrees to cradle cylinders across both arms.")]
            public float roll;
            public Mesh mesh;
            public bool puzzle;
            [Tooltip("Room display names. Puzzle rooms always use their matching reward.")]
            public string[] rooms;
        }

        public Item[] items;

        // First reserve matching finds. Then fill the gaps (room == null) from
        // the least used items. Repeated puzzles keep their signature reward.
        internal Item Pick(string room, bool puzzle, int[] uses, System.Random random)
        {
            int best = -1, ties = 0;
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                if (item.puzzle != puzzle) continue;
                if (room != null && ((!puzzle && uses[i] > 0) || Array.IndexOf(item.rooms, room) < 0)) continue;
                if (best >= 0 && uses[i] > uses[best]) continue;
                if (best < 0 || uses[i] < uses[best]) ties = 0;
                if (random.Next(++ties) != 0) continue;
                best = i;
            }
            if (best < 0 && room != null) return null;
            if (best < 0) throw new InvalidOperationException($"Missing {(puzzle ? "puzzle" : "ordinary")} salvage.");
            uses[best]++;
            return items[best];
        }
    }
}
