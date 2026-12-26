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
            public string signals, doors, phases;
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
        private string previous;

        internal CrewMechanisms(LanSession link, Transform root, ThresholdTrap[] traps)
        {
            session = link;
            this.traps = traps;
            controls = root.GetComponentsInChildren<Interactable>(true)
                .Where(item => item is Door or SignalSwitch or LaserMirror).ToArray();
            signals = root.GetComponentsInChildren<Signal>(true);
            doors = controls.OfType<Door>().ToArray();
            mirrors = controls.OfType<LaserMirror>().ToArray();
            parts = traps.SelectMany(trap => trap.movingParts).ToArray();
            arms = root.GetComponentsInChildren<TentacleVisual>(true);
            if (session.IsHost) return;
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

        internal void Publish()
        {
            var state = new State
            {
                signals = new string(signals.Select(signal => signal.IsOn ? '1' : '0').ToArray()),
                doors = new string(doors.Select(door => (char)('0' + (door.IsOpen ? 1 : 0) + (door.IsLocked ? 2 : 0))).ToArray()),
                phases = new string(traps.Select(trap => (char)('0' + (int)trap.State)).ToArray()),
                mirrors = mirrors.Select(mirror => mirror.transform.localRotation).ToArray(),
                parts = parts.Select(part => new PartPose { position = part.localPosition, rotation = part.localRotation }).ToArray(),
                arms = arms.Select(arm => arm.ReadPose()).ToArray()
            };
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
        }

        internal void Dispose()
        {
            if (session) session.MechanismsReceived -= Receive;
            foreach (var control in controls)
                if (control) control.ForwardUse = null;
        }
    }
}
