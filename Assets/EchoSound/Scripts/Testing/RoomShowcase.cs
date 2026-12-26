using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>Inspection camera for RoomShowcase. Arrows change room, drag to look, Space toggles a walking scan.</summary>
    [RequireComponent(typeof(Camera))]
    public sealed class RoomShowcase : MonoBehaviour
    {
        [System.Serializable]
        public struct View
        {
            public Transform room;
            public Vector3 eye;
            public Vector3 target;
        }

        public View[] views;
        private static readonly int Inspection = Shader.PropertyToID("_RoomInspection");
        private int index;
        private Vector2 angles;
        private EcholocationEffect effect;
        private EcholocationManager manager;
        private float nextStep;

        // Echo-only props need a diffuse preview while this camera is in inspection mode.
        private void OnPreRender() => Shader.SetGlobalFloat(Inspection, effect && !effect.enabled ? 1f : 0f);
        private void OnPostRender() => Shader.SetGlobalFloat(Inspection, 0f);
        private void OnDisable() => Shader.SetGlobalFloat(Inspection, 0f);

        private void Start()
        {
            if (views == null || views.Length == 0)
            {
                enabled = false;
                return;
            }

            manager = EcholocationManager.Instance;
            if (manager == null) manager = gameObject.AddComponent<EcholocationManager>();
            effect = gameObject.AddComponent<EcholocationEffect>();
            effect.enabled = false;
            Show(0);
        }

        private void Show(int roomIndex)
        {
            index = (roomIndex + views.Length) % views.Length;
            var view = views[index];
            var rotation = Quaternion.LookRotation(view.target - view.eye);
            angles = new Vector2(Mathf.DeltaAngle(0, rotation.eulerAngles.x), rotation.eulerAngles.y);
            transform.SetPositionAndRotation(view.room.TransformPoint(view.eye), view.room.rotation * rotation);
            manager.ClearAllPulses();
            nextStep = 0;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Show(index - 1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) Show(index + 1);
            if (Input.GetMouseButton(0))
            {
                angles.x = Mathf.Clamp(angles.x - Input.GetAxisRaw("Mouse Y") * 2, -85, 85);
                angles.y += Input.GetAxisRaw("Mouse X") * 2;
                transform.rotation = views[index].room.rotation * Quaternion.Euler(angles.x, angles.y, 0);
            }
            if (Input.GetKeyDown(KeyCode.Space))
            {
                effect.enabled = !effect.enabled;
                manager.ClearAllPulses();
                nextStep = 0;
            }

            // Preview only. Keep the showcase independent of gameplay hearing and AI.
            if (effect.enabled && Time.time >= nextStep)
            {
                manager.HandleSoundEmitted(new SoundEvent(transform.position - Vector3.up * 1.55f,
                    14, .65f, SoundType.FootstepWalk));
                nextStep = Time.time + .48f;
            }
        }
    }
}
