using UnityEngine;

namespace EchoSound.Testing
{
    // Room 01 is rotated by the generator. All gate and cabin bounds are in station space.
    [RequireComponent(typeof(Rooms.RoomTemplate))]
    public sealed class LiftLanding : MonoBehaviour
    {
        [SerializeField] private Transform left, right;
        [SerializeField] private BoxCollider gate;
        [SerializeField] private Renderer station;
        private float opening;
        private MaterialPropertyBlock lamps;

        public bool IsOpen => !gate.enabled;

        public bool Inside(Vector3 position)
        {
            Vector3 p = transform.InverseTransformPoint(position);
            return IsOpen && Mathf.Abs(p.x) < 1.48f && Mathf.Abs(p.y) < .75f && p.z > 4.26f && p.z < 6.48f;
        }

        internal bool FacingGate(Transform diver)
        {
            Vector3 p = transform.InverseTransformPoint(diver.position);
            return Mathf.Abs(p.x) < 2.4f && Mathf.Abs(p.y) < 2f && p.z > -1f && p.z < 3.65f &&
                Vector3.Dot(diver.forward, transform.forward) > .25f;
        }

        public void SetAperture(float fraction)
        {
            opening = Mathf.Clamp01(fraction);
            // Recess both leaves into the side pockets behind the illuminated room numbers.
            float slide = Mathf.SmoothStep(0, 1.57f, opening);
            float recess = Mathf.SmoothStep(0, .46f, Mathf.InverseLerp(.3f, .8f, opening));
            right.localPosition = new Vector3(slide, 0, recess);
            left.localPosition = new Vector3(-slide, 0, recess);
            gate.enabled = opening < 1f;
            lamps ??= new MaterialPropertyBlock();
            lamps.SetFloat("_Locked", 1f - opening);
            station.SetPropertyBlock(lamps);
        }

        internal void Unlock(float dt)
        {
            if (!IsOpen) SetAperture(opening + dt / .95f);
        }

        private void Awake() => SetAperture(0);
    }
}
