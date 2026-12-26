using EchoSound.Combat;
using EchoSound.Puzzles;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>One replicated rigid load. The host resolves its route against bunker geometry.</summary>
    internal sealed class HeavyCargo
    {
        internal const string Label = "Pressure case";
        internal const float RestHeight = .30f;
        private const float HandleDepth = .70f;
        private const float HoldHeight = .92f;
        private static readonly Vector3 clearance = new(.39f, .255f, .68f);
        private static readonly RaycastHit[] groundHits = new RaycastHit[16];
        private readonly RaycastHit[] sweepHits = new RaycastHit[24];
        private readonly Collider[] overlaps = new Collider[24];
        private readonly HeavyCargoHandle[] handles = new HeavyCargoHandle[2];
        private readonly BoxCollider shell;
        private readonly SoundCue impact;
        private Vector3 safeFloor;
        private float strainingSince = -1;
        private int impactSerial;

        internal Transform Root { get; }
        internal Renderer Body { get; }
        internal Vector3 Position { get; private set; }
        internal Quaternion Rotation { get; private set; }
        internal bool Straining { get; private set; }

        internal HeavyCargo(ExtractionMission mission, Transform parent, Vector3 floor, Quaternion rotation, Material material)
        {
            Root = new GameObject(Label).transform;
            Root.SetParent(parent, true);
            safeFloor = floor;
            Position = floor + Vector3.up * RestHeight;
            Rotation = rotation;
            Root.SetPositionAndRotation(Position, Rotation);

            Body = Part("Pressure vessel", Vector3.zero, new Vector3(.69f, .49f, 1.16f), material, new Color(.26f, .42f, .45f));
            Part("Sealed cover", new Vector3(0, .243f, 0), new Vector3(.735f, .08f, 1.18f), material, new Color(.35f, .57f, .57f));
            for (int end = 0; end < handles.Length; end++)
            {
                float side = EndSign(end);
                Part("Rib", new Vector3(0, .015f, .42f * side), new Vector3(.75f, .55f, .09f), material, new Color(.18f, .22f, .24f));
                Part("Load handle", new Vector3(0, .115f, HandleDepth * side), new Vector3(.53f, .088f, .09f), material,
                    new Color(.87f, .57f, .19f));
                for (int edge = -1; edge <= 1; edge += 2)
                    Part("Handle hinge", new Vector3(edge * .255f, .115f, .625f * side), new Vector3(.08f, .10f, .21f),
                        material, new Color(.30f, .38f, .40f));
                var grip = new GameObject(end == 0 ? "Front grip" : "Rear grip", typeof(BoxCollider));
                grip.transform.SetParent(Root, false);
                grip.transform.localPosition = new Vector3(0, .115f, HandleDepth * side);
                var trigger = grip.GetComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(.58f, .44f, .32f);
                handles[end] = grip.AddComponent<HeavyCargoHandle>();
                handles[end].Initialize(mission, end);
            }
            shell = Root.gameObject.AddComponent<BoxCollider>();
            shell.size = new Vector3(.72f, .50f, 1.16f);
            impact = Resources.Load<SoundCue>("Audio/Doors/Door_Metal_Blocked");
        }

        private Renderer Part(string name, Vector3 position, Vector3 scale, Material material, Color tint)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(Root, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            Object.Destroy(collider);
            var renderer = part.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_Color", tint);
            renderer.SetPropertyBlock(properties);
            return renderer;
        }

        internal static float EndSign(int end) => end == 0 ? 1f : -1f;
        internal Vector3 Contact(int end) => Root.TransformPoint(0, .115f, HandleDepth * EndSign(end));
        internal Vector3 StandPoint(int end) => Position + Rotation * (Vector3.forward * (.99f * EndSign(end)));

        internal static bool FindFloor(Vector3 around, out Vector3 floor, Transform exclude = null)
        {
            int count = Physics.RaycastNonAlloc(around + Vector3.up * .32f, Vector3.down, groundHits, 2.45f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float closest = float.PositiveInfinity;
            floor = default;
            for (int i = 0; i < count; i++)
            {
                var hit = groundHits[i];
                if (hit.distance >= closest || hit.normal.y < .8f || (exclude && hit.transform.IsChildOf(exclude)) ||
                    hit.collider.GetComponentInParent<FirstPersonPlayer>() ||
                    hit.collider.GetComponentInParent<ExplorerAvatar>() ||
                    hit.collider.GetComponentInParent<MonsterStats>() ||
                    hit.collider.GetComponentInParent<SalvageBin>() ||
                    hit.collider.GetComponentInParent<SignalMover>()) continue;
                closest = hit.distance;
                floor = hit.point;
            }
            return closest < float.PositiveInfinity;
        }

        internal bool CanGrip(Vector3 feet, Transform diver, int end)
        {
            Vector3 local = Quaternion.Inverse(Rotation) * (feet - Position);
            if (Mathf.Abs(local.y) > 1.12f || Mathf.Abs(local.x) > .71f ||
                local.z * EndSign(end) is < .68f or > 1.57f) return false;
            if (!Physics.Linecast(feet + Vector3.up * 1.05f, Contact(end), out var hit,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return true;
            return hit.transform.IsChildOf(Root) || (diver && hit.transform.IsChildOf(diver));
        }

        internal bool CloseToHandle(Vector3 feet, int end)
        {
            Vector3 delta = feet - StandPoint(end);
            return Mathf.Abs(delta.y) <= 1.42f && Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude <= .96f * .96f;
        }

        /// <summary>Return false once a diver moves too far from the last reachable pose.</summary>
        internal bool MovePair(Vector3 front, Vector3 rear, float dt)
        {
            Vector3 heading = Vector3.ProjectOnPlane(front - rear, Vector3.up);
            float separation = heading.magnitude;
            Vector3 middle = (front + rear) * .5f;
            bool validFormation = separation is > 1.25f and < 2.65f && Mathf.Abs(front.y - rear.y) < .64f;
            if (validFormation)
            {
                var rotation = Quaternion.RotateTowards(Rotation, Quaternion.LookRotation(heading), 145 * dt);
                var target = middle + Vector3.up * HoldHeight;
                var proposed = Vector3.MoveTowards(Position, target, 3.2f * dt);
                if (FindFloor(proposed, out var floor, Root) && Mathf.Abs(floor.y - middle.y) < .68f && Fits(proposed, rotation))
                {
                    Position = proposed;
                    Rotation = rotation;
                    safeFloor = floor;
                }
            }

            Straining = !validFormation || !CloseToHandle(front, 0) || !CloseToHandle(rear, 1);
            if (!Straining)
            {
                strainingSince = -1;
                return true;
            }
            if (strainingSince < 0) strainingSince = Time.unscaledTime;
            return Time.unscaledTime - strainingSince < .42f;
        }

        private bool Fits(Vector3 position, Quaternion rotation)
        {
            Vector3 move = position - Position;
            if (move.sqrMagnitude > .00001f)
            {
                int count = Physics.BoxCastNonAlloc(Position, clearance, move.normalized, sweepHits, Rotation,
                    move.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (count == sweepHits.Length) return false;
                for (int i = 0; i < count; i++)
                    if (Obstructs(sweepHits[i].collider)) return false;
            }
            int contacts = Physics.OverlapBoxNonAlloc(position, clearance, overlaps, rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (contacts == overlaps.Length) return false;
            for (int i = 0; i < contacts; i++)
                if (Obstructs(overlaps[i])) return false;
            return true;
        }

        private bool Obstructs(Collider collider) => collider && !collider.transform.IsChildOf(Root) &&
            !collider.GetComponentInParent<FirstPersonPlayer>() && !collider.GetComponentInParent<ExplorerAvatar>();

        internal void Rest(bool dropped)
        {
            Position = safeFloor + Vector3.up * RestHeight;
            strainingSince = -1;
            Straining = false;
            if (dropped) PlayImpact(++impactSerial);
        }

        internal bool NearBin(Transform bin)
        {
            Vector3 delta = Position - bin.position;
            return Mathf.Abs(delta.y) < 1.6f && Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude < 1.85f * 1.85f;
        }

        internal void Stow(Transform bin)
        {
            Position = bin.TransformPoint(-.92f, RestHeight, .36f);
            Rotation = bin.rotation * Quaternion.Euler(0, 90, 0);
            Straining = false;
        }

        internal void TickDisplay(ExtractionRun run)
        {
            float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 15);
            Vector3 pose = Vector3.Lerp(Root.position, Position, blend);
            Root.SetPositionAndRotation(pose, Quaternion.Slerp(Root.rotation, Rotation, blend));
            bool stowed = run.IsDelivered(run.HeavyRoom);
            shell.enabled = !stowed && !run.HeavyLifted && (Root.position - Position).sqrMagnitude < .04f;
            handles[0].enabled = !stowed && run.FrontCarrier < 0;
            handles[1].enabled = !stowed && run.RearCarrier < 0;
        }

        internal void Write(ExtractionRun.CrewState state)
        {
            state.heavyPosition = Position;
            state.heavyRotation = Rotation;
            state.heavyImpact = impactSerial;
            state.heavyStrain = Straining;
        }

        internal void Read(ExtractionRun.CrewState state)
        {
            Position = state.heavyPosition;
            Rotation = state.heavyRotation;
            Straining = state.heavyStrain;
            if (state.heavyImpact > impactSerial)
            {
                impactSerial = state.heavyImpact;
                PlayImpact(impactSerial);
            }
        }

        private void PlayImpact(int serial)
        {
            float pitch = serial % 2 == 0 ? .93f : .85f;
            if (impact)
            {
                var source = AudioManager.Instance.Play(impact, Position);
                if (source) source.pitch *= pitch;
            }
            SoundBus.Emit(Position, 19, .98f, SoundType.Impact, Root.gameObject);
        }
    }
}
