using UnityEngine;

namespace EchoSound.Rooms
{
    /// <summary>
    /// Metadata attached to a room prefab. Geometry remains ordinary editable scene objects.
    /// Door markers describe connections; the anchor defines a safe place to spawn.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RoomTemplate : MonoBehaviour
    {
        public string displayName = "Room";
        [Min(4)] public float footprint = 18;
        [Min(2)] public float roomHeight = 3.75f;
        [Tooltip("Place this on a safe walking surface, not above a pit.")]
        public Transform anchor;

        [Tooltip("For a puzzle that can only be solved from one side: the door the player must come in by. " +
                 "The generator guarantees every room stays reachable when such rooms open only after being entered here.")]
        public bool hasEntrance;
        public DoorSide entrance;

        public Vector3 AnchorPosition => anchor != null ? anchor.position : transform.position;

        [Tooltip("Floor area in local metres (x, z) when it is not the square footprint, as for generated halls " +
                 "and corridor pieces. Empty means the footprint square around the root.")]
        public Rect area;

        [Tooltip("Floor pieces in local metres (x, z) when the floor is not one rectangle, as for an L-shaped hall " +
                 "or a hallway with a bend. Empty means the area alone.")]
        public Rect[] parts;

        /// <summary>The floor as rectangles in local metres: its pieces, or the area as one.</summary>
        public Rect[] Parts => parts != null && parts.Length > 0 ? parts : new[] { LocalArea };

        /// <summary>The floor area in local metres (x, z), before the root's scale.</summary>
        public Rect LocalArea => area.width > 0 && area.height > 0 ? area
            : new Rect(-footprint * .5f, -footprint * .5f, footprint, footprint);

        /// <summary>The floor area as an axis-aligned box in world space, from floor to roof.</summary>
        public Bounds WorldArea
        {
            get
            {
                var rect = LocalArea;
                var bounds = new Bounds(transform.TransformPoint(new Vector3(rect.xMin, 0, rect.yMin)), Vector3.zero);
                bounds.Encapsulate(transform.TransformPoint(new Vector3(rect.xMax, 0, rect.yMin)));
                bounds.Encapsulate(transform.TransformPoint(new Vector3(rect.xMin, 0, rect.yMax)));
                bounds.Encapsulate(transform.TransformPoint(new Vector3(rect.xMax, roomHeight, rect.yMax)));
                return bounds;
            }
        }

        /// <summary>True when the point is over the floor area, widened by margin metres.</summary>
        public bool Covers(Vector3 world, float margin = 0)
        {
            var local = transform.InverseTransformPoint(world);
            foreach (var rect in Parts)
                if (local.x >= rect.xMin - margin && local.x <= rect.xMax + margin &&
                    local.z >= rect.yMin - margin && local.z <= rect.yMax + margin) return true;
            return false;
        }

        /// <summary>World distance from the root to the room's edge along a horizontal direction.</summary>
        public float Reach(Vector3 direction)
        {
            var bounds = WorldArea;
            direction.y = 0;
            direction.Normalize();
            Vector3 p = transform.position;
            float x = direction.x > .01f ? (bounds.max.x - p.x) / direction.x : direction.x < -.01f ? (bounds.min.x - p.x) / direction.x : float.MaxValue;
            float z = direction.z > .01f ? (bounds.max.z - p.z) / direction.z : direction.z < -.01f ? (bounds.min.z - p.z) / direction.z : float.MaxValue;
            return Mathf.Min(x, z);
        }

        /// <summary>The entrance side after turning the room by quarter turns, or -1 for a room without an entrance.</summary>
        public int EntranceSide(int quarterTurns) => hasEntrance ? ((int)entrance + quarterTurns) % 4 : -1;

        public DoorMask Doors
        {
            get
            {
                DoorMask result = DoorMask.None;
                foreach (RoomDoor door in GetComponentsInChildren<RoomDoor>())
                {
                    result |= DoorLayout.Bit((int)door.side);
                }
                return result;
            }
        }

        public bool Validate(float expectedSize, out string error)
        {
            error = null;
            if (Mathf.Abs(footprint - expectedSize) > 0.01f || transform.localScale != Vector3.one)
            {
                error = "Footprint must match the catalog and root scale must be (1,1,1).";
                return false;
            }

            DoorMask foundDoors = DoorMask.None;
            foreach (RoomDoor door in GetComponentsInChildren<RoomDoor>())
            {
                int direction = (int)door.side;
                if (direction < 0 || direction > 3)
                {
                    error = "Invalid door direction.";
                    return false;
                }

                DoorMask doorBit = DoorLayout.Bit(direction);
                if ((foundDoors & doorBit) != 0)
                {
                    error = "Only one door per side is supported.";
                    return false;
                }
                foundDoors |= doorBit;

                Vector3 localPosition = transform.InverseTransformPoint(door.transform.position);
                Vector3 expectedPosition = DoorLayout.Position(door.side, footprint);
                if (Vector3.Distance(localPosition, expectedPosition) > 0.05f)
                {
                    error = "Door markers must sit at side centres, at floor height.";
                    return false;
                }
                if (door.width < 1.2f || door.height < 2)
                {
                    error = "Door clearance must be at least 1.2 m wide and 2 m high.";
                    return false;
                }
            }

            if (foundDoors == DoorMask.None)
            {
                error = "Add at least one RoomDoor marker.";
                return false;
            }
            if (hasEntrance && (foundDoors & DoorLayout.Bit((int)entrance)) == 0)
            {
                error = "The entrance must be one of the room's doors.";
                return false;
            }
            return true;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.2f, 0.8f, 1);
            foreach (var rect in Parts)
                Gizmos.DrawWireCube(new Vector3(rect.center.x, roomHeight * 0.5f, rect.center.y), new Vector3(rect.width, roomHeight, rect.height));
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.DrawWireSphere(AnchorPosition + Vector3.up * 0.2f, 0.3f);
        }
    }
}
