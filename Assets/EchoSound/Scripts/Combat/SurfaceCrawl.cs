using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>Keeps the crawler on solid faces, carrying its heading across edges.</summary>
    internal sealed class SurfaceCrawl
    {
        private readonly Transform root;
        private readonly SphereCollider hull;
        private readonly RaycastHit[] hits = new RaycastHit[16];
        private readonly float radius;
        private Vector3 center, heading, airVelocity;
        private float canAttachAt;

        public Vector3 Normal { get; private set; } = Vector3.up;
        public bool Attached { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 Heading => heading;

        public SurfaceCrawl(CharacterController oldBody)
        {
            root = oldBody.transform;
            radius = oldBody.radius;
            oldBody.enabled = false;
            hull = root.gameObject.AddComponent<SphereCollider>();
            hull.radius = radius;
            hull.center = Vector3.up * radius;
            Normal = root.up;
            center = root.position + Normal * radius;
            heading = root.forward;
            if (Cast(center + Normal * .1f, -Normal, radius + .28f, out RaycastHit support) &&
                Vector3.Dot(support.normal, Normal) > .6f)
            {
                Attach(support);
            }
            else
            {
                Normal = Vector3.up;
                center = root.position + Normal * radius;
                heading = Vector3.ProjectOnPlane(root.forward, Normal).normalized;
                if (heading.sqrMagnitude < .01f) heading = Vector3.forward;
            }
        }

        public void Step(Vector3 direction, float speed)
        {
            Vector3 before = center;
            if (!Attached)
            {
                Fall();
                ApplyPose(before);
                return;
            }

            Face(direction, speed > 0f ? 8f : 13f);
            if (speed > 0f) FollowFace(speed * Time.deltaTime);
            else if (Cast(center + Normal * .10f, -Normal, radius + .46f, out RaycastHit support))
                Attach(support);
            else Attached = false;
            ApplyPose(before);
        }

        public void Drop(Vector3 direction, float speed)
        {
            Vector3 planar = Vector3.ProjectOnPlane(direction, Vector3.up);
            heading = planar.sqrMagnitude > .001f ? planar.normalized : Vector3.forward;
            Normal = Vector3.up;
            Attached = false;
            canAttachAt = Time.time + .12f;
            airVelocity = heading * speed + Vector3.down * 1.8f;
        }

        private void FollowFace(float step)
        {
            if (Cast(center, heading, radius + step, out RaycastHit front) &&
                Vector3.Dot(front.normal, heading) < -.22f && Vector3.Dot(front.normal, Normal) < .82f)
            {
                Attach(front);
                return;
            }

            Vector3 ahead = center + heading * step;
            if (Cast(ahead + Normal * .12f, -Normal, radius + .40f, out RaycastHit next))
            {
                Attach(next);
                return;
            }

            // On an outside edge, look back for the side of the solid we just crossed.
            Vector3 beyondEdge = ahead + heading * radius - Normal * (radius + .08f);
            if (Cast(beyondEdge, -heading, radius * 2f + step, out RaycastHit side) &&
                Vector3.Dot(side.normal, Normal) < .82f)
            {
                Attach(side);
                return;
            }

            Attached = false;
            airVelocity = heading * 1.2f;
        }

        private void Fall()
        {
            float dt = Time.deltaTime;
            if (Time.time >= canAttachAt && airVelocity.y <= 0f &&
                Cast(center, Vector3.down, radius + Mathf.Max(.10f, -airVelocity.y * dt), out RaycastHit floor) &&
                floor.normal.y > .48f)
            {
                Attach(floor);
                airVelocity = Vector3.zero;
                return;
            }

            airVelocity += Physics.gravity * dt;
            Vector3 travel = airVelocity * dt;
            if (Sweep(center, travel.normalized, travel.magnitude, out RaycastHit wall))
            {
                center += travel.normalized * Mathf.Max(0f, wall.distance - .015f);
                if (wall.normal.y > .48f && airVelocity.y <= 0f)
                {
                    Attach(wall);
                    airVelocity = Vector3.zero;
                }
                else airVelocity = Vector3.ProjectOnPlane(airVelocity, wall.normal);
            }
            else center += travel;
        }

        private void Attach(RaycastHit hit)
        {
            Vector3 normal = hit.normal;
            heading = Vector3.ProjectOnPlane(Quaternion.FromToRotation(Normal, normal) * heading, normal).normalized;
            Normal = normal;
            center = hit.point + normal * radius;
            Attached = true;
        }

        private void Face(Vector3 direction, float speed)
        {
            Vector3 tangent = Vector3.ProjectOnPlane(direction, Normal);
            if (tangent.sqrMagnitude < .001f) return;
            heading = Vector3.RotateTowards(heading, tangent.normalized, Time.deltaTime * speed, 0f);
        }

        private void ApplyPose(Vector3 before)
        {
            Quaternion desired = Quaternion.LookRotation(heading, Normal);
            Quaternion rotation = Quaternion.Slerp(root.rotation, desired, 1f - Mathf.Exp(-Time.deltaTime * 15f));
            root.SetPositionAndRotation(center - rotation * Vector3.up * radius, rotation);
            Velocity = Time.deltaTime > 0f ? (center - before) / Time.deltaTime : Vector3.zero;
        }

        private bool Cast(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            return FindSolid(count, out nearest);
        }

        private bool Sweep(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            if (distance <= .0001f) return false;
            int count = Physics.SphereCastNonAlloc(origin, radius * .77f, direction, hits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            return FindSolid(count, out nearest);
        }

        private bool FindSolid(int count, out RaycastHit nearest)
        {
            nearest = default;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                Collider collider = hit.collider;
                if (hit.distance >= distance || collider == hull || collider is CharacterController ||
                    collider.transform.IsChildOf(root) || collider.attachedRigidbody is { isKinematic: false }) continue;
                if (collider.GetComponentInParent<MonsterStats>() != null) continue;
                nearest = hit;
                distance = hit.distance;
            }
            return nearest.collider != null;
        }
    }
}
