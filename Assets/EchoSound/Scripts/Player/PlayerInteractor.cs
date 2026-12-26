using System.Collections.Generic;
using UnityEngine;
using EchoSound.Interaction;

namespace EchoSound
{
    /// <summary>
    /// The player's hands: the use key acts on the object under the crosshair,
    /// through the same Interactable.TryUse rules the companion follows.
    /// </summary>
    [RequireComponent(typeof(Interactor))]
    public sealed class PlayerInteractor : MonoBehaviour
    {
        public Camera view;
        public KeyCode useKey = KeyCode.Mouse0;
        [Tooltip("How far the crosshair looks for objects. The object's own use distance still applies.")]
        [Min(0.5f)] public float rayLength = 4f;

        private Interactor interactor;
        private FirstPersonPlayer player;

        private void Awake()
        {
            interactor = GetComponent<Interactor>();
            player = GetComponent<FirstPersonPlayer>();
            if (view == null) view = GetComponentInChildren<Camera>();
        }

        // The object under the crosshair this frame, or null.
        public Interactable Aimed { get; private set; }

        private void Update()
        {
            // An unlocked cursor means the player is typing or using UI.
            bool handsFree = !player || (!player.CrewDowned && !player.CrewHelping);
            Aimed = handsFree && view != null && Cursor.lockState == CursorLockMode.Locked ? FindAimed() : null;
            if (Aimed == null || !Input.GetKeyDown(useKey)) return;

            InteractionAction action = Aimed.PrimaryAction;
            if (!Aimed.TryUse(interactor, action, out string problem))
            {
                Debug.Log($"Cannot {action.Verb()} {Aimed.id}: {problem}.", Aimed);
            }
        }

        private Interactable FindAimed()
        {
            Transform eye = view.transform;
            // Triggers count, so an object can have a generous invisible use zone around its small parts.
            int count = Physics.RaycastNonAlloc(eye.position, eye.forward, hits, rayLength, ~0, QueryTriggerInteraction.Collide);
            System.Array.Sort(hits, 0, count, HitDistance);
            for (int index = 0; index < count; index++)
            {
                Collider hit = hits[index].collider;
                if (hit.transform.IsChildOf(transform)) continue; // Our own body.
                Interactable item = hit.GetComponentInParent<Interactable>();
                if (item != null) return item;
                // Other trigger volumes do not block the view; walls and floors do.
                if (!hit.isTrigger) return null;
            }
            return null;
        }

        private static readonly RaycastHit[] hits = new RaycastHit[16];
        private static readonly IComparer<RaycastHit> HitDistance =
            Comparer<RaycastHit>.Create((first, second) => first.distance.CompareTo(second.distance));
    }
}
