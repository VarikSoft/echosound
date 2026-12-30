using UnityEngine;
using UnityEngine.AI;

namespace EchoSound.Combat
{
    /// <summary>Follows walkable routes with the creature's existing physical controller.</summary>
    internal sealed class CreatureLocomotion
    {
        private readonly CharacterController body;
        private readonly Transform root;
        private readonly NavMeshPath path = new NavMeshPath();
        private Vector3[] corners = System.Array.Empty<Vector3>();
        private Vector3 previousGoal;
        private float refreshAt, blockedFor;
        private int corner;
        private bool hasSurface;

        public CreatureLocomotion(CharacterController body)
        {
            this.body = body;
            root = body.transform;
        }

        public Vector3 PickRoamPoint(float roamRadius)
        {
            bool onMesh = NavMesh.SamplePosition(root.position, out NavMeshHit origin, .85f, NavMesh.AllAreas);
            for (int attempt = 0; attempt < 16; attempt++)
            {
                float dist = Random.Range(Mathf.Min(12f, roamRadius * 0.25f), roamRadius);
                Vector2 dir2D = Random.insideUnitCircle.normalized;
                Vector3 target = root.position + new Vector3(dir2D.x, 0f, dir2D.y) * dist;

                if (!onMesh)
                {
                    if (GroundAhead(Flat(target - root.position).normalized, 1f)) return target;
                    continue;
                }

                if (!NavMesh.SamplePosition(target, out NavMeshHit end, 8f, NavMesh.AllAreas) ||
                    !NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                    path.status != NavMeshPathStatus.PathComplete ||
                    Flat(end.position - root.position).sqrMagnitude < 16f) continue;
                return end.position;
            }
            return PickPatrolPoint(root.position, Mathf.Max(15f, roamRadius * 0.25f));
        }

        public Vector3 PickPatrolPoint(Vector3 home, float radius)
        {
            bool onMesh = NavMesh.SamplePosition(root.position, out NavMeshHit origin, .85f, NavMesh.AllAreas);
            for (int attempt = 0; attempt < 12; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * radius;
                Vector3 target = Vector3.Lerp(root.position, home, .55f) + new Vector3(offset.x, 0, offset.y);
                if (Flat(target - root.position).sqrMagnitude < 3.2f) continue;
                if (!onMesh)
                {
                    if (GroundAhead(Flat(target - root.position).normalized, 1f)) return target;
                    continue;
                }

                if (!NavMesh.SamplePosition(target, out NavMeshHit end, 2f, NavMesh.AllAreas) ||
                    !NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                    path.status != NavMeshPathStatus.PathComplete ||
                    Flat(end.position - root.position).sqrMagnitude < 2.2f) continue;
                return end.position;
            }
            return root.position;
        }

        /// <summary>A walkable spot near <paramref name="spot"/> that a complete route leads to.</summary>
        public bool TryReach(Vector3 spot, out Vector3 reached)
        {
            reached = spot;
            if (!NavMesh.SamplePosition(root.position, out NavMeshHit origin, .85f, NavMesh.AllAreas))
                return GroundAhead(Flat(spot - root.position).normalized, 1f);
            if (!NavMesh.SamplePosition(spot, out NavMeshHit end, 1.6f, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
            // A spot just behind a wall is not "nearby" when the route goes around the block.
            float length = 0f;
            for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            if (length > Flat(end.position - origin.position).magnitude * 1.8f + 3f) return false;
            reached = end.position;
            return true;
        }

        /// <returns>True while advancing toward the destination or the nearest reachable point.</returns>
        public bool Travel(Vector3 goal, float stop, float speed, float turnSpeed)
        {
            if (Time.time >= refreshAt || Flat(goal - previousGoal).sqrMagnitude > .45f)
                BuildPath(goal);
            if (blockedFor > .55f)
            {
                blockedFor = 0f;
                refreshAt = 0f;
                Ground();
                return false;
            }

            if (hasSurface && corners.Length == 0)
            {
                Ground();
                return false;
            }

            while (corner < corners.Length - 1 && Flat(corners[corner] - root.position).sqrMagnitude < .09f)
                corner++;
            Vector3 next = corners.Length > 0 ? corners[corner] : goal;
            Vector3 delta = Flat(next - root.position);
            float range = corner < corners.Length - 1 ? .14f : stop;
            if (delta.sqrMagnitude <= range * range)
            {
                Ground();
                return false;
            }

            Vector3 direction = delta.normalized;
            if (!hasSurface)
            {
                if (!GroundAhead(direction, .62f))
                {
                    Ground();
                    return false;
                }
            }
            Face(direction, turnSpeed);
            return Move(direction, speed);
        }

        public void Face(Vector3 direction, float turnSpeed)
        {
            direction = Flat(direction);
            if (direction.sqrMagnitude < .001f) return;
            root.rotation = Quaternion.Slerp(root.rotation, Quaternion.LookRotation(direction), turnSpeed * Time.deltaTime);
        }

        public bool Move(Vector3 direction, float speed)
        {
            if (!body.enabled) return false;
            Vector3 before = root.position;
            body.Move((Flat(direction).normalized * speed + Vector3.down * 4f) * Time.deltaTime);
            bool moving = Flat(root.position - before).sqrMagnitude > Mathf.Pow(speed * Time.deltaTime * .15f, 2f);
            blockedFor = moving ? 0f : blockedFor + Time.deltaTime;
            return moving || blockedFor <= .55f;
        }

        public bool CanAdvance(Vector3 direction) => GroundAhead(direction, .62f);

        public void Ground()
        {
            if (body.enabled) body.Move(Vector3.down * 4f * Time.deltaTime);
        }

        public void ResetPath()
        {
            refreshAt = 0f;
            blockedFor = 0f;
        }

        private void BuildPath(Vector3 goal)
        {
            refreshAt = Time.time + .38f;
            previousGoal = goal;
            corners = System.Array.Empty<Vector3>();
            corner = 0;
            hasSurface = NavMesh.SamplePosition(root.position, out NavMeshHit origin, .85f, NavMesh.AllAreas);
            if (!hasSurface || !NavMesh.SamplePosition(goal, out NavMeshHit end, 2.25f, NavMesh.AllAreas)) return;
            if (!NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                path.status == NavMeshPathStatus.PathInvalid) return;
            corners = path.corners;
            corner = corners.Length > 1 ? 1 : 0;
            // Do not skip the sampled edge while recovering from a collision just off the mesh.
            if (Flat(origin.position - root.position).sqrMagnitude > .12f) corner = 0;
        }

        private bool GroundAhead(Vector3 direction, float distance) =>
            Physics.Raycast(root.position + direction * distance + Vector3.up * .32f, Vector3.down,
                .94f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        private static Vector3 Flat(Vector3 vector) => Vector3.ProjectOnPlane(vector, Vector3.up);
    }
}
