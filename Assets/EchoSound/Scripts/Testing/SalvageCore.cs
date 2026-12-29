using System.Collections.Generic;
using EchoSound.Interaction;
using EchoSound.Puzzles;
using UnityEngine;

namespace EchoSound.Testing
{
    public sealed class SalvageCore : Interactable, EchoSound.UI.IVisorFind
    {
        public SalvageCatalog catalog;
        private static readonly InteractionAction[] actions = { InteractionAction.Take };
        private ExtractionMission mission;
        private SalvageCatalog.Item item;
        private Signal release;
        private int room;
        private string price, lockedDescription, fullDescription;

        public bool Rare { get; private set; }
        public bool ContractTarget => mission != null && mission.Run.ContractRoom == room;
        public string Hint => release ? release.coreHint : null;
        public string Description { get; private set; }
        public override string Kind => item?.label ?? "salvage";
        public override string State => mission && mission.Run.IsLocked(room) ? lockedDescription :
            mission && mission.Run.Full ? fullDescription : price;
        public override IReadOnlyList<InteractionAction> Actions => actions;
        public int Value => mission ? mission.Run.ValueOf(room) : 0;
        public Transform Root => transform;

        // Night vision swaps the renderer's material; the carried copy and restore use this one.
        private Material ownMaterial;
        internal Material OwnMaterial => ownMaterial ? ownMaterial : ownMaterial = GetComponent<Renderer>().sharedMaterial;

        protected override void OnEnable() { base.OnEnable(); _ = OwnMaterial; EchoSound.UI.VisorHUD.Finds.Add(this); }
        protected override void OnDisable() { base.OnDisable(); EchoSound.UI.VisorHUD.Finds.Remove(this); }
        public float HalfHeight { get; private set; }
        public Vector3 Centre => transform.position + Vector3.up * HalfHeight;

        // Only the mesh follows the suit. The trigger and beacon stay with the generated level.
        internal GameObject CarryModel(Transform socket, GameObject model = null)
        {
            if (!model)
            {
                model = new GameObject("Carried salvage", typeof(MeshFilter), typeof(MeshRenderer));
                model.GetComponent<MeshRenderer>().sharedMaterial = OwnMaterial;
                model.transform.SetParent(socket, false);
            }
            model.GetComponent<MeshFilter>().sharedMesh = item.mesh;
            model.SetActive(true);
            return model;
        }

        internal void Place(ExtractionMission owner, int index, string location, Signal solution)
        {
            mission = owner;
            room = index;
            id = $"core_{index + 1:00}";
            locationHint = location;
            item = mission.Run.ItemAt(index);
            name = item.label;
            GetComponent<MeshFilter>().sharedMesh = item.mesh;
            HalfHeight = item.mesh.bounds.extents.y;
            var trigger = GetComponent<BoxCollider>();
            trigger.size = Vector3.Max(new Vector3(.68f, .78f, .68f), item.mesh.bounds.size);
            trigger.center = Vector3.up * (trigger.size.y * .5f);
            price = $"{mission.Run.ValueOf(room)} cr   /   {item.kg} kg" + (ContractTarget ? "   /   Contract" : "");
            Description = $"{Kind}   {price}";
            fullDescription = $"{price}   /   Hands full";
            Rare = solution != null;
            if (!Rare) return;
            lockedDescription = $"{price}   /   {solution.coreHint}";
            release = solution;
            release.Changed += OnSolution;
            OnSolution(release.IsOn);
        }

        private void OnSolution(bool solved)
        {
            if (!solved) return;
            release.Changed -= OnSolution;
            mission.Release(room);
        }

        private void OnDestroy()
        {
            if (release) release.Changed -= OnSolution;
        }

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            if (!isActiveAndEnabled || !mission || !mission.CanCollect) problem = "item unavailable";
            else if (mission.Run.IsLocked(room)) problem = "solve the room first";
            else if (mission.Run.Full) problem = "hands full";
            else problem = null;
            return problem == null;
        }

        protected override void OnUseDenied(InteractionAction action)
        {
            if (isActiveAndEnabled && mission && mission.CanCollect) mission.ExplainPickup(room);
        }

        protected override void Perform(Interactor user, InteractionAction action)
        {
            mission.Collect(room, user);
        }
    }
}
