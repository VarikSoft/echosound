using System.Collections.Generic;
using UnityEngine;

namespace EchoSound
{
    /// <summary>A flexible arm with two rows of hollow suckers and a tip that coils around its focus.</summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class TentacleVisual : MonoBehaviour
    {
        [SerializeField] private Material suckerMaterial;
        [SerializeField] private bool showSuckers = true;

        private const int Rings = 43;
        private const int Sides = 22;
        private const int ArmRings = 27;
        private const int CupPairs = 14;
        private const int CupSides = 12;
        private const int CupBands = 5;

        private static readonly float[] CupRadii = { .64f, 1f, .87f, .55f, .04f };
        private static readonly float[] CupHeights = { -.06f, .26f, .54f, .36f, .19f };

        private Mesh mesh;
        private Mesh lining;
        private MeshRenderer skin;
        private Vector3[] vertices;
        private readonly Vector3[] centres = new Vector3[Rings];
        private readonly Vector3[] undersides = new Vector3[Rings];
        private readonly float[] radii = new float[Rings];

        public Vector3 Focus { get; private set; }
        public float Extension { get; private set; }
        public float Curl { get; private set; }
        private float bend = 1f;

        [System.Serializable]
        public struct DisplayPose
        {
            public Vector3 focus;
            public float extension, curl, bend;
        }

        public DisplayPose ReadPose() => new() { focus = Focus, extension = Extension, curl = Curl, bend = bend };
        public void ApplyPose(DisplayPose pose) => Reach(pose.focus, pose.extension, pose.curl, pose.bend);

        public void Reach(Vector3 focus, float extension, float curl, float bend)
        {
            Focus = focus;
            Extension = extension;
            Curl = curl;
            this.bend = bend;
            if (skin == null) skin = GetComponent<MeshRenderer>();
            skin.enabled = extension > .025f;
        }

        private void LateUpdate()
        {
            if (Extension <= .025f) return;
            if (mesh == null) CreateMesh();
            PoseArm(transform.InverseTransformPoint(Focus), Time.time);
            if (showSuckers) PoseSuckers();
            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private void PoseArm(Vector3 focus, float time)
        {
            Vector3 forward = Vector3.ProjectOnPlane(focus, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.left;
            Vector3 side = Vector3.Cross(Vector3.up, forward) * bend;
            Vector3 radial = Quaternion.AngleAxis(34f + Mathf.Sin(time * 10f) * 10f, forward) * -side;
            float coilRadius = Mathf.Lerp(.10f, .44f, Extension);
            float sweep = Mathf.Lerp(.42f, 5.3f, Curl);
            Vector3 join = focus + radial * coilRadius - forward * (.18f * (1f - Curl));
            Vector3 shoulder = join * .28f + Vector3.up * (.63f * Extension) - side * (.48f * Extension);
            Vector3 elbow = join - forward * Mathf.Max(.12f, join.magnitude * .30f);

            for (int ring = 0; ring < ArmRings; ring++)
            {
                float t = ring / (ArmRings - 1f);
                float back = 1f - t;
                float envelope = Mathf.Sin(t * Mathf.PI);
                float wave = Mathf.Sin(time * 11f - t * 10f) * envelope * .17f * Extension;
                float flex = Mathf.Sin(time * 7f - t * 15f) * envelope * .09f * Extension;
                centres[ring] = 3f * back * back * t * shoulder + 3f * back * t * t * elbow + t * t * t * join +
                    side * wave + Vector3.up * flex;
            }

            for (int ring = ArmRings; ring < Rings; ring++)
            {
                float t = (ring - ArmRings + 1f) / (Rings - ArmRings);
                float angle = t * sweep;
                float taperedCoil = coilRadius * Mathf.Lerp(1f, .65f, t * Curl);
                Vector3 onCoil = radial * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                centres[ring] = join - radial * coilRadius + onCoil * taperedCoil + side * (.19f * t * t * Curl);
            }

            Vector3 under = Vector3.down;
            Vector3 previousTangent = Vector3.zero;
            for (int ring = 0; ring < Rings; ring++)
            {
                float t = ring / (Rings - 1f);
                Vector3 tangent = TangentAt(ring);
                if (ring > 0) under = Quaternion.FromToRotation(previousTangent, tangent) * under;
                under = Vector3.ProjectOnPlane(under, tangent).normalized;
                if (under.sqrMagnitude < .01f) under = Vector3.Cross(tangent, side).normalized;
                previousTangent = tangent;

                Vector3 coilCentre = join - radial * coilRadius;
                Vector3 inward = Vector3.ProjectOnPlane(coilCentre - centres[ring], tangent).normalized;
                float turn = Mathf.SmoothStep(0f, .92f, Mathf.InverseLerp(.56f, .88f, t)) * Curl;
                Vector3 belly = inward.sqrMagnitude > .01f ? Vector3.Slerp(under, inward, turn).normalized : under;
                float roll = Mathf.SmoothStep(0f, 132f, Mathf.InverseLerp(.35f, .86f, t)) * (1f - Curl) * Extension;
                belly = Quaternion.AngleAxis(roll, tangent) * belly;
                Vector3 across = Vector3.Cross(tangent, belly);
                float radius = Mathf.Lerp(.009f, .28f, Mathf.Pow(1f - t, .74f));
                radius *= Mathf.Lerp(.68f, 1f, Extension);
                radii[ring] = radius;
                undersides[ring] = belly;
                for (int sideIndex = 0; sideIndex < Sides; sideIndex++)
                {
                    float angle = sideIndex * Mathf.PI * 2f / Sides;
                    float ridge = 1f + Mathf.Cos(angle * 4f + t * 9f) * .045f + Mathf.Sin(t * 48f - time * 5f) * .035f;
                    vertices[ring * Sides + sideIndex] = centres[ring] + radius * ridge *
                        (Mathf.Cos(angle) * .86f * belly + Mathf.Sin(angle) * across);
                }
            }
        }

        private void PoseSuckers()
        {
            for (int pair = 0; pair < CupPairs; pair++)
            {
                int ring = 4 + pair * 2 + pair / 3;
                Vector3 tangent = TangentAt(ring);
                Vector3 belly = undersides[ring];
                float bodyRadius = radii[ring];
                for (int row = 0; row < 2; row++)
                {
                    float offset = row == 0 ? -31f : 31f;
                    Vector3 outward = Quaternion.AngleAxis(offset, tangent) * belly;
                    Vector3 across = Vector3.Cross(outward, tangent);
                    Vector3 basePosition = centres[ring] + outward * bodyRadius * .80f;
                    float cupRadius = bodyRadius * (.53f + (pair % 3) * .035f);
                    int start = Rings * Sides + (pair * 2 + row) * CupBands * CupSides;
                    for (int band = 0; band < CupBands; band++)
                    for (int side = 0; side < CupSides; side++)
                    {
                        float angle = side * Mathf.PI * 2f / CupSides;
                        Vector3 ringOffset = Mathf.Cos(angle) * tangent + Mathf.Sin(angle) * across;
                        vertices[start + band * CupSides + side] = basePosition + cupRadius *
                            (CupRadii[band] * ringOffset + CupHeights[band] * outward);
                    }
                }
            }
        }

        private Vector3 TangentAt(int ring) =>
            (centres[Mathf.Min(ring + 1, Rings - 1)] - centres[Mathf.Max(ring - 1, 0)]).normalized;

        private void CreateMesh()
        {
            int cups = showSuckers ? CupPairs * 2 : 0;
            vertices = new Vector3[Rings * Sides + cups * CupBands * CupSides];
            var flesh = new List<int>();
            var rims = new List<int>();
            for (int ring = 0; ring < Rings - 1; ring++) StitchRing(flesh, ring * Sides, Sides);
            for (int cup = 0; cup < cups; cup++)
            {
                int start = Rings * Sides + cup * CupBands * CupSides;
                for (int band = 0; band < CupBands - 1; band++)
                    StitchRing(band < 3 ? rims : flesh, start + band * CupSides, CupSides);
            }

            mesh = new Mesh { name = "Tentacle skin", subMeshCount = showSuckers ? 2 : 1 };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            var pigment = new Color[vertices.Length];
            for (int ring = 0; ring < Rings; ring++)
            for (int side = 0; side < Sides; side++)
                pigment[ring * Sides + side] = new Color(.5f + .5f * Mathf.Cos(side * Mathf.PI * 2f / Sides), 0f, 0f);
            for (int cup = 0; cup < cups; cup++)
            for (int band = 0; band < CupBands; band++)
            for (int side = 0; side < CupSides; side++)
                pigment[Rings * Sides + (cup * CupBands + band) * CupSides + side] = new Color(band < 3 ? 1f : .26f, 0f, 0f);
            mesh.colors = pigment;
            mesh.SetTriangles(flesh, 0);
            if (showSuckers)
            {
                mesh.SetTriangles(rims, 1);
                skin.sharedMaterials = new[] { skin.sharedMaterial, suckerMaterial };
            }
            GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        private static void StitchRing(List<int> triangles, int start, int sides)
        {
            for (int side = 0; side < sides; side++)
            {
                int current = start + side;
                int next = start + (side + 1) % sides;
                triangles.Add(current);
                triangles.Add(next);
                triangles.Add(current + sides);
                triangles.Add(next);
                triangles.Add(next + sides);
                triangles.Add(current + sides);
            }
        }

        // The vent is a closed exterior shell. Only the captured camera travels
        // through it, so the lining must not protrude into the room for observers.
        internal void DrawLining(Transform drain, Camera view)
        {
            if (lining == null) lining = CreateLining();
            var draw = new RenderParams(skin.sharedMaterial)
            {
                camera = view, layer = gameObject.layer,
                worldBounds = new Bounds(drain.position + drain.right, Vector3.one * 2.6f)
            };
            Graphics.RenderMesh(draw, lining, 0, drain.localToWorldMatrix);
        }

        private static Mesh CreateLining()
        {
            const int rings = 73, sides = 48;
            var points = new Vector3[rings * sides + 1];
            var colors = new Color[points.Length];
            var faces = new List<int>(rings * sides * 6);
            for (int ring = 0; ring < rings; ring++)
            {
                float t = ring / (rings - 1f);
                float depth = Mathf.Lerp(-.04f, 1.94f, t);
                float taper = 1f - .86f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.78f, 1f, t));
                for (int side = 0; side < sides; side++)
                {
                    float angle = 2f * Mathf.PI * side / sides;
                    float fold = Mathf.Sin(7f * angle + 4f * t);
                    float ridge = .5f + .5f * Mathf.Cos(12f * Mathf.PI * t + fold * .64f + Mathf.Sin(3f * angle));
                    float radius = (.51f + .036f * fold - .095f * ridge * ridge) * taper;
                    int i = ring * sides + side;
                    // Wind toward the axis so the walls also face the depth pass.
                    points[i] = new Vector3(depth, radius * Mathf.Cos(angle), -radius * Mathf.Sin(angle));
                    colors[i] = new Color(ridge * taper, 0f, 0f);
                }
                if (ring > 0) StitchRing(faces, (ring - 1) * sides, sides);
            }
            int last = (rings - 1) * sides;
            points[^1] = Vector3.right * 1.98f;
            for (int side = 0; side < sides; side++)
            {
                faces.Add(last + side);
                faces.Add(last + (side + 1) % sides);
                faces.Add(points.Length - 1);
            }
            var result = new Mesh { name = "Intake lining", vertices = points, colors = colors };
            result.SetTriangles(faces, 0);
            result.RecalculateNormals();
            result.UploadMeshData(true);
            return result;
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (lining != null) Destroy(lining);
        }
    }
}
