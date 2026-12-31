using EchoSound.VFX;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Move the load as a rigid body, then fit the suit's arms to the grip points.</summary>
    public sealed class ExplorerCarry
    {
        private Renderer held;
        private EcholocationEffect echo;
        private Transform eye;
        // A raised screen in the holder's own view: centred, close to the face.
        private static readonly Vector3 ScreenHold = new(0, 0, .19f);
        private Vector3 centre, grip;
        private Quaternion roll;
        private float weight, start, tilt;
        private bool screen;
        public bool TwoHanded { get; private set; }
        public bool Holding => held;
        public GameObject Held => held ? held.gameObject : null;

        /// <summary>A screen is raised in front of the face, square to the line of sight, instead of carried at the chest.</summary>
        public void Hold(GameObject model, Camera owner, int kg, Vector3 contact, float angle, bool screen)
        {
            Hold(model, owner, kg, contact, angle);
            this.screen = screen;
        }

        public void Hold(GameObject model, Camera owner, int kg, Vector3 contact, float angle)
        {
            screen = false;
            held = model.GetComponent<Renderer>();
            var bounds = model.GetComponent<MeshFilter>().sharedMesh.bounds;
            centre = bounds.center;
            grip = contact;
            roll = Quaternion.AngleAxis(angle, Vector3.forward);
            float height = Mathf.Abs((roll * Vector3.up).y) * bounds.size.y +
                Mathf.Abs((roll * Vector3.right).y) * bounds.size.x;
            tilt = 23 + 26 * Mathf.InverseLerp(.37f, .52f, height) -
                17 * Mathf.InverseLerp(.24f, .4f, bounds.size.z);
            TwoHanded = kg >= 5;
            weight = Mathf.InverseLerp(2, 8, kg);
            start = Time.time;
            echo = owner ? owner.GetComponent<EcholocationEffect>() : null;
            eye = owner ? owner.transform : null;
            if (echo) echo.HeldItem = held;
        }

        public void Clear()
        {
            if (echo && echo.HeldItem == held) echo.HeldItem = null;
            held = null;
            screen = false;
            TwoHanded = false;
        }

        internal void Pose(Transform root, Transform[] bones, float pitch, float drop, float motion, bool attached)
        {
            if (!held) return;
            // Hide equipment with the suit when a grab or lift sequence takes over the camera.
            held.enabled = attached;
            if (!attached) return;

            float lift = Application.isPlaying ? Mathf.Clamp01((Time.time - start) / (.21f + .2f * weight)) : 1;
            float low = 1 - Mathf.SmoothStep(0, 1, lift);
            float breath = Mathf.Sin(Time.time * 2.1f) * .004f;
            float stride = Mathf.Clamp(Mathf.DeltaAngle(0, bones[10].localEulerAngles.x) / 35f, -1, 1);
            float sway = motion * stride * (.022f - weight * .012f);
            float down = Mathf.Clamp(pitch, -18, 83);
            float dip = down * .96f;
            float aside = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(31, 67, down));
            // The load follows the chest, with less swing and a slower lift for heavy equipment.
            var pivot = new Vector3(TwoHanded ? 0 : .19f, -.221f - weight * .059f, .457f);
            pivot = Quaternion.Euler(dip, 0, 0) * pivot;
            // Tuck the load to the right hip when looking at the ground, leaving the aim ray clear.
            pivot.z = Mathf.Max(.07f, pivot.z);
            pivot = Vector3.Lerp(pivot, new Vector3(.38f, -.419f, .16f), aside);
            pivot += new Vector3(sway, 1.6f - drop + breath - Mathf.Abs(sway) - .18f * low, -.085f * low);
            var position = root.TransformPoint(pivot);
            var face = root.rotation * Quaternion.Euler(Mathf.Lerp(tilt + dip, 18, aside) - 14 * low,
                TwoHanded ? 0 : 20, (TwoHanded ? 0 : -6) + sway * 65);
            if (screen)
            {
                // Held up to the eyes along the line of sight, rising from the chest as it is lifted.
                var look = root.rotation * Quaternion.Euler(Mathf.Clamp(pitch, -30, 60), 0, 0);
                position = root.TransformPoint(new Vector3(0, 1.62f - drop + breath, .06f)) + look * new Vector3(0, -.03f, .155f)
                    - root.up * (.32f * low);
                face = look * Quaternion.Euler(-28 * low, 0, 0);
            }
            bool steady = screen && eye;
            if (steady)
            {
                // The holder's own view: fixed to the eye, so neither breath nor the idle sway moves the picture.
                // It rises from below while it is lifted.
                position = eye.TransformPoint(ScreenHold) - eye.up * (.3f * low) - eye.forward * (.05f * low);
                face = eye.rotation * Quaternion.Euler(-28 * low, 0, 0);
            }
            var rotation = face * roll;

            // Both contacts share one translation. If the animated shoulder moves back,
            // bring the object closer instead of stretching or detaching either wrist.
            var right = WristOffset(face, 1, out var rightRotation);
            var left = WristOffset(face, -1, out var leftRotation);
            if (!steady)
            {
                position += ReachCorrection(bones, 7, position + right);
                if (TwoHanded) position += ReachCorrection(bones, 4, position + left);
            }
            held.transform.SetPositionAndRotation(position - rotation * centre, rotation);
            PlaceArm(root, bones, 7, 1, position + right, rightRotation);
            if (TwoHanded) PlaceArm(root, bones, 4, -1, position + left, leftRotation);
        }

        private Vector3 WristOffset(Quaternion face, int side, out Quaternion glove)
        {
            glove = face * Quaternion.Euler(-90, -side * 18, 0);
            var palm = new Vector3(-side * .045f, -.086f, 0);
            return face * new Vector3(side * grip.x, grip.y, grip.z) - glove * palm;
        }

        private static Vector3 ReachCorrection(Transform[] bones, int arm, Vector3 wrist)
        {
            float reach = bones[arm+1].localPosition.magnitude + bones[arm+2].localPosition.magnitude - .012f;
            var delta = wrist - bones[arm].position;
            return Vector3.ClampMagnitude(delta, reach) - delta;
        }

        internal static void PlaceArm(Transform root, Transform[] bones, int arm, int side,
            Vector3 wrist, Quaternion glove)
        {
            Transform shoulder = bones[arm], elbow = bones[arm+1], hand = bones[arm+2];
            float upper = elbow.localPosition.magnitude, lower = hand.localPosition.magnitude;
            Vector3 delta = wrist - shoulder.position;
            float distance = Mathf.Max(.001f, delta.magnitude);
            Vector3 axis = delta / distance;
            Vector3 pole = root.TransformDirection(side * .75f, -1, -.4f);
            Vector3 bend = Vector3.ProjectOnPlane(pole, axis).normalized;
            float along = (upper * upper - lower * lower + distance * distance) / (2 * distance);
            float height = Mathf.Sqrt(Mathf.Max(0, upper * upper - along * along));
            Vector3 upperArm = axis * along + bend * height;
            // This rig's bone lengths point down local Y. Keep the sleeve seam facing out.
            shoulder.rotation = Quaternion.LookRotation(Vector3.Cross(upperArm, root.right), -upperArm);
            Vector3 forearm = wrist - elbow.position;
            elbow.rotation = Quaternion.LookRotation(Vector3.Cross(forearm, root.right), -forearm);
            hand.rotation = glove;
        }
    }
}
