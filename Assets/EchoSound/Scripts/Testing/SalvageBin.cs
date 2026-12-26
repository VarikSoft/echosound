using System.Collections;
using System.Collections.Generic;
using EchoSound.Interaction;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    public sealed class SalvageBin : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Unload };
        internal ExtractionMission Mission { get; set; }
        private int lastAmount = -1;
        private string label;

        public override string Kind => "cargo";
        public override string State
        {
            get
            {
                if (Mission && Mission.Run.Hand >= 0 && Mission.Run.Hand == Mission.Run.HeavyRoom && !Mission.CanUnloadCarried)
                    return "Bring the case to the bin together";
                int amount = Mission ? Mission.Run.Carried : 0;
                if (amount == lastAmount) return label;
                lastAmount = amount;
                label = amount > 0 ? $"+{amount} cr" : "Empty hands";
                return label;
            }
        }
        public override IReadOnlyList<InteractionAction> Actions => actions;

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            bool ready = Mission && Mission.CanCollect && Mission.CanUnloadCarried;
            problem = ready ? null : Mission && Mission.Run.Hand >= 0 ? "bring the case to the bin together" : "no cargo to unload";
            return ready;
        }

        protected override void Perform(Interactor user, InteractionAction action) => Mission.Unload(user);

        // The transfer is already committed. These meshes have no pickup scripts or colliders.
        private float nextX = -.4f, rowZ = .24f, rowDepth;

        internal void Receive(SalvageCore core, Transform diver, Transform held, bool fromPack = false)
        {
            var bounds = core.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 start = held ? held.TransformPoint(bounds.center) :
                diver.TransformPoint(fromPack ? -.25f : .25f, 1.18f, .4f);
            StartCoroutine(Toss(core, bounds, start, held ? held.rotation : diver.rotation, fromPack ? .32f : 0f));
        }

        private IEnumerator Toss(SalvageCore core, Bounds bounds, Vector3 start, Quaternion rotation, float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            // Pack the grate in rows using each item's actual footprint.
            if (nextX + bounds.size.x > .4f)
            {
                nextX = -.4f;
                rowZ -= rowDepth + .015f;
                rowDepth = 0;
            }
            bool fits = rowZ - bounds.size.z >= -.24f;
            Vector3 rest = fits ? new Vector3(nextX + bounds.extents.x, .59f, rowZ - bounds.extents.z) :
                new Vector3(0, .59f, 0);
            if (fits)
            {
                nextX += bounds.size.x + .015f;
                rowDepth = Mathf.Max(rowDepth, bounds.size.z);
            }
            var model = core.CarryModel(transform);
            var end = transform.TransformPoint(rest + bounds.center);
            float duration = .56f + Vector3.Distance(start, end) * .09f;
            for (float time = 0; time < duration; time += Time.deltaTime)
            {
                float t = time / duration;
                var turn = Quaternion.Slerp(rotation, transform.rotation, t);
                var centre = Vector3.Lerp(start, end, t) -
                    Physics.gravity * (.5f * time * (duration - time));
                model.transform.SetPositionAndRotation(centre - turn * bounds.center, turn);
                yield return null;
            }
            model.transform.SetLocalPositionAndRotation(rest, Quaternion.identity);
            SoundBus.Emit(transform.position + Vector3.up * .8f, 5f, .65f, SoundType.Interaction, gameObject);
            if (!fits) Destroy(model);
        }
    }
}
