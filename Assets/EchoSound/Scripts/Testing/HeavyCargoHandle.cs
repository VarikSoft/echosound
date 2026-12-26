using System.Collections.Generic;
using EchoSound.Interaction;
using UnityEngine;

namespace EchoSound.Testing
{
    internal sealed class HeavyCargoHandle : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Take };
        private ExtractionMission mission;
        private int end;
        private BoxCollider trigger;

        public override string Kind => HeavyCargo.Label;
        public override string State => mission ? mission.HeavyHandleLabel(end) : "";
        public override IReadOnlyList<InteractionAction> Actions => actions;

        internal void Initialize(ExtractionMission owner, int gripEnd)
        {
            mission = owner;
            end = gripEnd;
            id = end == 0 ? "pressure_case_front" : "pressure_case_rear";
            useDistance = 1.36f;
            trigger = GetComponent<BoxCollider>();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (trigger) trigger.enabled = true;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (trigger) trigger.enabled = false;
        }

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            problem = mission ? mission.HeavyHandleProblem(end) : "case unavailable";
            return problem == null;
        }

        protected override void Perform(Interactor user, InteractionAction action) => mission.GripHeavy(end, user);
    }
}
