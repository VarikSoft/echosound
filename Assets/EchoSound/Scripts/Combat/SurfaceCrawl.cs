using EchoSound.Rooms;
using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>One swept sphere for crawling, rounding interior corners and falling.</summary>
    internal sealed class SurfaceCrawl
    {
        private const float Skin = .012f;
        private const float MaxStep = .10f;
        private readonly Transform root;
        private readonly SphereCollider hull;
        private readonly float radius;
        private readonly RoomTemplate[] rooms;
        private readonly RoomDoor[] doors;
        private RaycastHit[] hits = new RaycastHit[24];
        private Collider[] neighbours = new Collider[32];
        private Vector3 center, heading, airVelocity;
        private Vector3 safeCenter, safeNormal, safeHeading;
        private bool hasSafePose;

        public Vector3 Normal { get; private set; }
        public bool Attached { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 Heading => heading;
        public Vector3 Center => center;

        public SurfaceCrawl(CharacterController oldBody)
        {
            root = oldBody.transform;
            radius = oldBody.radius;
            oldBody.enabled = false;
            hull = root.gameObject.AddComponent<SphereCollider>();
            hull.radius = radius;
            hull.center = Vector3.up * radius;
            Normal = root.up;
            heading = root.forward;
            center = root.position + Normal * (radius + Skin);
            // Generation parents all modules and enemies to the same level. The lab
            // also has a RoomTemplate, but the arena can be a sibling of its spawns.
            rooms = root.parent != null ? root.parent.GetComponentsInChildren<RoomTemplate>() : null;
            if (rooms == null || rooms.Length == 0)
                rooms = Object.FindObjectsByType<RoomTemplate>();
            doors = root.parent != null ? root.parent.GetComponentsInChildren<RoomDoor>() : null;
            if (doors == null || doors.Length == 0)
                doors = Object.FindObjectsByType<RoomDoor>();
            ResolveOverlaps();
            Attached = Support(center, .36f, out var support) && Settle(support);
            if (Attached) Remember();
            ApplyPose(center);
        }

        /// <summary>Stands the body on the floor at a new place, such as the far end of a vent.</summary>
        public void Teleport(Vector3 feet, Vector3 forward)
        {
            Normal = Vector3.up;
            heading = Vector3.ProjectOnPlane(forward, Vector3.up).sqrMagnitude > .001f ? Vector3.ProjectOnPlane(forward, Vector3.up).normalized : root.forward;
            center = feet + Normal * (radius + Skin);
            airVelocity = Vector3.zero;
            root.SetPositionAndRotation(feet, Quaternion.LookRotation(heading, Normal));
            ResolveOverlaps();
            Attached = Support(center, .36f, out var support) && Settle(support);
            if (Attached) Remember();
            ApplyPose(center);
        }

        public void Step(Vector3 direction, float speed, bool stayOnFloor = false)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 before = center;
            // A door or lift can move into an otherwise valid starting pose.
            ResolveOverlaps();
            if (Attached)
            {
                Vector3 tangent = Vector3.ProjectOnPlane(direction, Normal);
                if (tangent.sqrMagnitude > .001f)
                {
                    float angle = Vector3.SignedAngle(heading, tangent, Normal);
                    heading = Quaternion.AngleAxis(Mathf.Clamp(angle, -dt * 510f, dt * 510f), Normal) * heading;
                }
                if (!Support(center, .15f, out var floor) || !Settle(floor))
                {
                    Attached = false;
                    airVelocity = Vector3.zero;
                }
                else
                {
                    bool grounded = stayOnFloor && Normal.y > .7f;
                    // The body can turn more slowly than a path corner. Steer the hull
                    // along the route instead of running the old heading into a jamb.
                    Vector3 stride = tangent.normalized;
                    float travel = speed * dt;
                    while (travel > .0001f)
                    {
                        float step = Mathf.Min(travel, MaxStep);
                        bool advanced = grounded ? Glide(stride, step) : FollowFace(step);
                        if (!advanced) break;
                        travel -= step;
                    }
                    Remember();
                }
            }
            if (!Attached) Fall(dt);
            ApplyPose(before);
        }

        private bool Glide(Vector3 direction, float step)
        {
            if (direction == Vector3.zero) return false;
            if (Sweep(direction, step + Skin, out var hit))
            {
                // The shared NavMesh is baked for a smaller capsule. Slide along a
                // corner when the sphere meets it before the waypoint.
                Vector3 wall = Vector3.ProjectOnPlane(hit.normal, Normal).normalized;
                Vector3 slide = Vector3.ProjectOnPlane(direction, wall);
                if (slide.sqrMagnitude < .001f) return false;
                step *= slide.magnitude;
                direction = slide.normalized;
                if (Sweep(direction, step + Skin, out _)) return false;
            }
            return Advance(direction * step);
        }

        public void Drop(Vector3 direction, float speed)
        {
            Vector3 planar = Vector3.ProjectOnPlane(direction, Vector3.up);
            heading = planar.sqrMagnitude > .001f ? planar.normalized : Vector3.forward;
            Normal = Vector3.up;
            Attached = false;
            airVelocity = heading * speed + Vector3.down * 1.8f;
        }

        private bool FollowFace(float step)
        {
            if (Sweep(heading, step + Skin, out var front))
            {
                Vector3 stop = center + heading * Mathf.Max(0f, front.distance - Skin);
                // Sweep already found the first contact. Never teleport the centre
                // to the ray hit on the opposite side of a bevel or thin panel.
                if (InLevel(stop)) center = stop;
                if (Vector3.Dot(front.normal, heading) < -.12f &&
                    Mathf.Abs(Vector3.Dot(front.normal, Normal)) < .88f &&
                    Support(center, .09f, out var side, front.normal))
                {
                    TurnOnto(side.normal);
                    return true;
                }
                return TurnBack();
            }

            if (!Advance(heading * step)) return TurnBack();
            return true;
        }

        private bool Advance(Vector3 motion)
        {
            Vector3 next = center + motion;
            // An unsupported lip is not an invitation to wrap around the outside
            // of a room. Only follow a small change in height on this same face.
            if (!InLevel(next) || !Support(next, .15f, out var surface)) return false;
            Vector3 previous = center;
            center = next;
            if (Settle(surface)) return true;
            center = previous;
            return false;
        }

        private bool TurnBack()
        {
            heading = Quaternion.AngleAxis(149f, Normal) * heading;
            return false;
        }

        private bool Support(Vector3 at, float extra, out RaycastHit support, Vector3 normal = default)
        {
            if (normal == Vector3.zero) normal = Normal;
            return Cast(at, -normal, radius + Skin + extra, 0f, out support) &&
                   Vector3.Dot(support.normal, normal) > .72f;
        }

        private bool Settle(RaycastHit support)
        {
            // Correct only along the contact normal. The correction itself must
            // fit through the gap, even if a different surface is very close.
            Vector3 normal = support.normal;
            float offset = radius + Skin - Vector3.Dot(center - support.point, normal);
            Vector3 goal = center + normal * offset;
            if (!InLevel(goal)) return false;
            if (Mathf.Abs(offset) > .001f && Sweep(normal * Mathf.Sign(offset), Mathf.Abs(offset), out _))
                return false;
            center = goal;
            TurnOnto(normal);
            return true;
        }

        private void TurnOnto(Vector3 normal)
        {
            Vector3 rotated = Quaternion.FromToRotation(Normal, normal) * heading;
            heading = Vector3.ProjectOnPlane(rotated, normal).normalized;
            Normal = normal;
        }

        private void Fall(float dt)
        {
            airVelocity += Physics.gravity * dt;
            Vector3 travel = airVelocity * dt;
            float distance = travel.magnitude;
            if (distance < .0001f) return;
            Vector3 direction = travel / distance;
            bool blocked = Sweep(direction, distance + Skin, out var hit);
            Vector3 next = center + (blocked ? direction * Mathf.Max(0f, hit.distance - Skin) : travel);
            if (!InLevel(next) || hasSafePose && next.y < safeCenter.y - 7f)
            {
                Restore();
                return;
            }
            center = next;
            if (!blocked) return;
            if (hit.normal.y > .55f && airVelocity.y <= 0f)
            {
                TurnOnto(hit.normal);
                Attached = true;
                airVelocity = Vector3.zero;
                Remember();
            }
            else airVelocity = Vector3.ProjectOnPlane(airVelocity, hit.normal);
        }

        private void Remember()
        {
            safeCenter = center;
            safeNormal = Normal;
            safeHeading = heading;
            hasSafePose = true;
        }

        private void Restore()
        {
            airVelocity = Vector3.zero;
            if (!hasSafePose) return;
            center = safeCenter;
            Normal = safeNormal;
            heading = -safeHeading;
            Attached = true;
        }

        private bool InLevel(Vector3 point)
        {
            if (rooms.Length == 0) return true;
            foreach (RoomTemplate room in rooms)
            {
                if (room == null || !room.isActiveAndEnabled) continue;
                Vector3 p = room.transform.InverseTransformPoint(point);
                float edge = room.footprint * .5f + .005f;
                if (Mathf.Abs(p.x) <= edge && Mathf.Abs(p.z) <= edge &&
                    p.y >= radius - .08f && p.y <= room.roomHeight - radius + .08f) return true;
            }
            return false;
        }

        private void ApplyPose(Vector3 before)
        {
            Quaternion desired = Quaternion.LookRotation(heading, Normal);
            Quaternion rotation = Quaternion.Slerp(root.rotation, desired, 1f - Mathf.Exp(-Time.deltaTime * 15f));
            root.SetPositionAndRotation(center - rotation * Vector3.up * radius, rotation);
            Velocity = Time.deltaTime > 0f ? (center - before) / Time.deltaTime : Vector3.zero;
        }

        private bool Sweep(Vector3 direction, float distance, out RaycastHit hit) =>
            Cast(center, direction, distance, radius, out hit);

        public bool ClearOnFloor(Vector3 delta)
        {
            Vector3 flat = Vector3.ProjectOnPlane(delta, Vector3.up);
            return flat.sqrMagnitude < .001f || !Sweep(flat.normalized, flat.magnitude, out _);
        }

        public bool NearDoorway()
        {
            foreach (var door in doors)
            {
                if (door == null || !door.isActiveAndEnabled) continue;
                Vector3 offset = center - door.transform.position;
                if (Mathf.Abs(Vector3.Dot(offset, door.transform.forward)) < 2f &&
                    Mathf.Abs(Vector3.Dot(offset, door.transform.right)) < door.WorldWidth * .5f + 1f)
                    return true;
            }
            return false;
        }

        public bool FloorBelow() => Sweep(Vector3.down, 5f, out var hit) &&
            hit.normal.y > .7f && InLevel(center + Vector3.down * hit.distance);

        // Check a continuous wall at two heights, so boxes and door sills do
        // not look like a route onto the ceiling. Step still sweeps every move.
        public bool CanClimb(Vector3 side)
        {
            if (!Cast(center, side, 2.8f, 0f, out var low) || Vector3.Dot(low.normal, side) > -.86f)
                return false;
            Vector3 above = center + Vector3.up * 2f;
            return Cast(above, side, 2.8f, 0f, out var high) &&
                Vector3.Dot(high.normal, low.normal) > .98f && Mathf.Abs(high.distance - low.distance) < .16f &&
                Sweep(Vector3.up, 4.8f, out var roof) && roof.distance > 1.85f && roof.normal.y < -.9f;
        }

        public bool ClearTo(Vector3 point, Transform target)
        {
            Vector3 path = point - center;
            return !Cast(center, path.normalized, path.magnitude, .065f, out var hit) ||
                   hit.transform.IsChildOf(target);
        }

        private bool Cast(Vector3 origin, Vector3 direction, float distance, float width, out RaycastHit nearest)
        {
            int count;
            while (true)
            {
                count = width > 0f
                    ? Physics.SphereCastNonAlloc(origin, width, direction, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    : Physics.RaycastNonAlloc(origin, direction, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (count < hits.Length) break;
                System.Array.Resize(ref hits, hits.Length * 2);
            }
            nearest = default;
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.distance >= best || !Solid(hit.collider)) continue;
                nearest = hit;
                best = hit.distance;
            }
            return nearest.collider != null;
        }

        private bool Solid(Collider other) => other != hull && !(other is CharacterController) &&
            !other.transform.IsChildOf(root) && !(other.attachedRigidbody is { isKinematic: false }) &&
            other.GetComponentInParent<MonsterStats>() == null;

        private int Around(float range)
        {
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(center, range, neighbours, Physics.DefaultRaycastLayers,
                       QueryTriggerInteraction.Ignore)) == neighbours.Length)
                System.Array.Resize(ref neighbours, neighbours.Length * 2);
            return count;
        }

        private void ResolveOverlaps()
        {
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                int count = Around(radius);
                for (int i = 0; i < count; i++)
                {
                    Collider other = neighbours[i];
                    if (!Solid(other) || !Physics.ComputePenetration(hull, center - Vector3.up * radius,
                        Quaternion.identity, other, other.transform.position, other.transform.rotation,
                        out Vector3 axis, out float depth)) continue;
                    Vector3 correction = center + axis * (depth + Skin);
                    if (!InLevel(correction)) continue;
                    center = correction;
                    moved = true;
                }
                if (!moved) break;
            }
        }

        // Local half-spaces for deforming the mantle and tendrils against nearby solids.
        public int ContactPlanes(Plane[] planes, float range)
        {
            int count = Around(range);
            int used = 0;
            for (int i = 0; i < count && used < planes.Length; i++)
            {
                Collider other = neighbours[i];
                if (!Solid(other)) continue;
                Vector3 point;
                if (other is MeshCollider mesh && !mesh.convex)
                {
                    Vector3 dir = other.bounds.center - center;
                    if (!other.Raycast(new Ray(center, dir), out var hit, range)) continue;
                    point = hit.point;
                }
                else point = other.ClosestPoint(center);
                Vector3 normal = center - point;
                if (normal.sqrMagnitude < .00001f) continue;
                Plane plane = new Plane(root.InverseTransformDirection(normal.normalized), root.InverseTransformPoint(point));
                bool duplicate = false;
                for (int k = 0; k < used; k++)
                {
                    if (Vector3.Dot(planes[k].normal, plane.normal) < .999f) continue;
                    if (planes[k].distance > plane.distance) planes[k] = plane;
                    duplicate = true;
                    break;
                }
                if (!duplicate) planes[used++] = plane;
            }
            return used;
        }
    }
}
