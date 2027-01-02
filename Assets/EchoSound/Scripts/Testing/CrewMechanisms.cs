using System;
using System.Linq;
using EchoSound.Interaction;
using EchoSound.Networking;
using EchoSound.Puzzles;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>Bind the generated hierarchy in the same order on every peer.</summary>
    internal sealed class CrewMechanisms
    {
        [Serializable]
        private struct PartPose
        {
            public Vector3 position;
            public Quaternion rotation;
        }

        [Serializable]
        private sealed class State
        {
            public string signals, doors, phases, vents;
            public float[] booths;
            public Quaternion[] mirrors;
            public PartPose[] parts;
            public TentacleVisual.DisplayPose[] arms;
        }

        private readonly LanSession session;
        private readonly Interactable[] controls;
        private readonly Signal[] signals;
        private readonly Door[] doors;
        private readonly LaserMirror[] mirrors;
        private readonly ThresholdTrap[] traps;
        private readonly Transform[] parts;
        private readonly TentacleVisual[] arms;
        private readonly SecurityRoom[] booths;
        private string previous;

        internal CrewMechanisms(LanSession link, Transform root, ThresholdTrap[] traps)
        {
            session = link;
            this.traps = traps;
            controls = root.GetComponentsInChildren<Interactable>(true)
                .Where(item => item is Door or SignalSwitch or LaserMirror or BoothLock).ToArray();
            signals = root.GetComponentsInChildren<Signal>(true);
            doors = controls.OfType<Door>().ToArray();
            mirrors = controls.OfType<LaserMirror>().ToArray();
            parts = traps.SelectMany(trap => trap.movingParts).ToArray();
            arms = root.GetComponentsInChildren<TentacleVisual>(true);
            booths = root.GetComponentsInChildren<SecurityRoom>(true);
            if (session.IsHost)
            {
                Ventilation.ForwardOpen = null;
                return;
            }
            foreach (var booth in booths) booth.IsReplica = true;
            // A grate pulled off by this diver comes off on the host, which tells everyone.
            Ventilation.ForwardOpen = exit => session.RequestAction("vent", exit);
            foreach (var signal in signals) signal.IsReplica = true;
            foreach (var door in doors) door.IsReplica = true;
            for (int i = 0; i < controls.Length; i++)
            {
                int index = i;
                controls[i].ForwardUse = action => session.RequestAction("mechanism", index, (int)action);
            }
            session.MechanismsReceived += Receive;
        }

        internal void TryUse(Interactor actor, int index, InteractionAction action)
        {
            if (!actor || index < 0 || index >= controls.Length) return;
            var item = controls[index];
            if (!item || !item.isActiveAndEnabled || !item.IsInReach(actor.transform.position)) return;
            Vector3 from = actor.transform.position + Vector3.up * 1.15f;
            Vector3 to = item.transform.position + Vector3.up * (item is Door ? .7f : 0f);
            if (Physics.Linecast(from, to, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                !hit.transform.IsChildOf(item.transform) && !hit.transform.IsChildOf(actor.transform)) return;
            if (item.TryUse(actor, action, out _)) Publish();
        }

        internal void TryOpenVent(Interactor actor, int index)
        {
            if (!actor || !Ventilation.TryExit(index, out var exit) || exit.open) return;
            if ((exit.Front - actor.transform.position).sqrMagnitude > 3.5f * 3.5f) return;
            Ventilation.Open(exit, actor.gameObject);
            Publish();
        }

        internal void Publish()
        {
            var state = new State
            {
                signals = new string(signals.Select(signal => signal.IsOn ? '1' : '0').ToArray()),
                doors = new string(doors.Select(door => (char)('0' + (door.IsOpen ? 1 : 0) + (door.IsLocked ? 2 : 0))).ToArray()),
                phases = new string(traps.Select(trap => (char)('0' + (int)trap.State)).ToArray()),
                mirrors = mirrors.Select(mirror => mirror.transform.localRotation).ToArray(),
                parts = parts.Select(part => new PartPose { position = part.localPosition, rotation = part.localRotation }).ToArray(),
                arms = arms.Select(arm => arm.ReadPose()).ToArray(),
                vents = Ventilation.OpenState(),
                // Each office as its charge, negative while locked.
                booths = booths.Select(booth => booth.Locked ? -Mathf.Max(.01f, booth.Charge) : booth.Charge).ToArray()
            };
            // Charge runs down every frame; send it rounded so the state changes only a few times a second.
            for (int i = 0; i < state.booths.Length; i++) state.booths[i] = Mathf.Round(state.booths[i] * 4) / 4;
            string json = JsonUtility.ToJson(state);
            if (json == previous) return;
            previous = json;
            session.PublishMechanisms(json);
        }

        private void Receive(LanMessage message)
        {
            State state;
            try { state = JsonUtility.FromJson<State>(message.text); }
            catch (ArgumentException) { return; }
            if (state == null || state.signals?.Length != signals.Length || state.doors?.Length != doors.Length ||
                state.phases?.Length != traps.Length || state.mirrors?.Length != mirrors.Length ||
                state.parts?.Length != parts.Length || state.arms?.Length != arms.Length) return;
            for (int i = 0; i < signals.Length; i++) signals[i].Apply(state.signals[i] == '1');
            for (int i = 0; i < doors.Length; i++)
            {
                int flags = state.doors[i] - '0';
                doors[i].ApplyCrewState((flags & 1) != 0, (flags & 2) != 0);
            }
            for (int i = 0; i < mirrors.Length; i++) mirrors[i].transform.localRotation = state.mirrors[i];
            for (int i = 0; i < traps.Length; i++) traps[i].ApplyReplicaPhase((ThresholdTrap.Phase)(state.phases[i] - '0'));
            for (int i = 0; i < parts.Length; i++)
                parts[i].SetLocalPositionAndRotation(state.parts[i].position, state.parts[i].rotation);
            for (int i = 0; i < arms.Length; i++) arms[i].ApplyPose(state.arms[i]);
            if (state.vents != null) Ventilation.ApplyOpenState(state.vents);
            if (state.booths != null && state.booths.Length == booths.Length)
                for (int i = 0; i < booths.Length; i++) booths[i].ApplyReplica(state.booths[i] < 0, Mathf.Abs(state.booths[i]));
        }

        internal void Dispose()
        {
            if (session) session.MechanismsReceived -= Receive;
            Ventilation.ForwardOpen = null;
            foreach (var control in controls)
                if (control) control.ForwardUse = null;
        }
    }
}
