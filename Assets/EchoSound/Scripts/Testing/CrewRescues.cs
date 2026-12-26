using System;
using System.Linq;
using EchoSound.Combat;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    internal sealed partial class CrewCombatWorld
    {
        private const float RescueDuration = .72f;
        private const float RescueKeepAlive = .33f;
        private const float RescueReleaseBeat = .45f;

        [Serializable]
        private sealed class RescuePose
        {
            public int helper, victim, source;
            public float progress;
            public bool released;
        }

        private sealed class RescueWork
        {
            public RescuePose pose;
            public int serial;
            public float started, refreshed, celebrateUntil;
        }

        private readonly RescueWork[] rescues = new RescueWork[Networking.LanSession.Capacity];
        private DiverState[] observedDivers = Array.Empty<DiverState>();
        private RescuePose[] observedRescues = Array.Empty<RescuePose>();
        private VisualElement rescuePrompt, rescueFill;
        private Label rescueText;
        private float nextRescuePulse;
        private int requestedVictim = -1;
        private ThresholdTrap[] crewReleaseTraps;
        private float[] leverAmounts;

        private void BindRescues(ThresholdTrap[] thresholds)
        {
            var root = player.GetComponent<UIDocument>().rootVisualElement;
            rescuePrompt = root.Q("crew-rescue");
            rescueText = rescuePrompt.Q<Label>("crew-rescue-text");
            rescueFill = rescuePrompt.Q("crew-rescue-fill");
            crewReleaseTraps = thresholds.Where(trap => trap.CrewReleaseHandle).ToArray();
            leverAmounts = new float[crewReleaseTraps.Length];
        }

        private CrewGrip GripAt(int seat)
        {
            if (!session.IsHost)
                return Array.Find(observedDivers, diver => diver.seat == seat)?.grab;
            if (seat != session.LocalSeat)
                return hub.Replicas.GrabTarget(seat)?.Capture(sources);
            return new CrewGrip
            {
                owner = Array.IndexOf(sources, player.GrabOwner),
                serial = player.GrabSerial,
                held = player.IsCaptured,
                swallowed = player.IsInsideDrain,
                finishing = player.IsCaptured && !player.CanStruggle,
                position = player.transform.position,
                look = player.GrabFocus
            };
        }

        private bool TryRescuePoint(int victim, CrewGrip grip, out MonoBehaviour owner, out Vector3 point)
        {
            owner = null;
            point = default;
            if (grip == null || !grip.held || grip.finishing || grip.swallowed ||
                grip.owner < 0 || grip.owner >= sources.Length || session.Find(victim) == null) return false;
            owner = sources[grip.owner];
            if (!owner || owner is not IRescuableGrabber) return false;
            point = owner is ThresholdTrap trap && trap.CrewReleaseHandle
                ? trap.CrewReleaseHandle.position
                : grip.position + Vector3.up * 1.03f;
            return true;
        }

        private bool CanReachRescue(int rescuer, int victim, MonoBehaviour owner, Vector3 contact, bool local)
        {
            if (rescuer == victim || session.Find(rescuer) is not { arrived: true, positioned: true } member) return false;
            Vector3 position = local ? player.transform.position : member.position;
            Vector3 delta = contact - position;
            float radius = owner is ThresholdTrap trap && trap.CrewReleaseHandle ? 1.22f : 1.48f;
            if (Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude > radius * radius ||
                delta.y is < -.25f or > 2.25f) return false;
            if (local)
            {
                Vector3 look = contact - player.view.transform.position;
                if (Vector3.Dot(player.view.transform.forward, look.normalized) < .57f) return false;
            }
            Vector3 eye = position + Vector3.up * (member.crouched ? 1.02f : 1.4f);
            if (!Physics.Linecast(eye, contact, out var obstruction, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore)) return true;
            var target = hub.Replicas.Health(victim);
            var helper = hub.Replicas.Health(rescuer);
            Transform hit = obstruction.transform;
            return hit.IsChildOf(owner.transform) || (target && hit.IsChildOf(target.transform)) ||
                (helper && hit.IsChildOf(helper.transform));
        }

        private bool ValidateRescuer(int helper, int victim, int serial, out MonoBehaviour owner, out Vector3 point)
        {
            owner = null;
            point = default;
            var grip = GripAt(victim);
            return hub.Replicas.Health(helper)?.IsAlive == true && hub.Replicas.Health(victim)?.IsAlive == true &&
                GripAt(helper)?.held != true && !IsHelping(helper) && mission.Run.CrewHand(helper) < 0 &&
                grip != null && grip.serial == serial && TryRescuePoint(victim, grip, out owner, out point) &&
                CanReachRescue(helper, victim, owner, point, false);
        }

        private void RefreshRescue(int helper, int victim, int serial)
        {
            if (victim < 0)
            {
                if (rescues[helper]?.pose.released == false) rescues[helper] = null;
                return;
            }
            if (!ValidateRescuer(helper, victim, serial, out var owner, out _)) return;
            var current = rescues[helper];
            if (current?.pose.released == true) return;
            if (rescues.Any(work => work != null && !work.pose.released &&
                    work.pose.helper != helper && work.pose.victim == victim)) return;
            float now = Time.unscaledTime;
            if (current == null || current.serial != serial || current.pose.victim != victim ||
                now - current.refreshed > RescueKeepAlive)
            {
                rescues[helper] = new RescueWork
                {
                    serial = serial,
                    started = now,
                    refreshed = now,
                    pose = new RescuePose { helper = helper, victim = victim, source = Array.IndexOf(sources, owner) }
                };
            }
            else current.refreshed = now;
        }

        private void AdvanceRescues()
        {
            float now = Time.unscaledTime;
            for (int helper = 0; helper < rescues.Length; helper++)
            {
                var work = rescues[helper];
                if (work == null) continue;
                if (work.pose.released)
                {
                    if (now >= work.celebrateUntil) rescues[helper] = null;
                    continue;
                }
                int seat = work.pose.victim;
                if (now - work.refreshed > RescueKeepAlive ||
                    !ValidateRescuer(helper, seat, work.serial, out var owner, out _))
                {
                    rescues[helper] = null;
                    continue;
                }
                work.pose.progress = Mathf.Clamp01((now - work.started) / RescueDuration);
                if (work.pose.progress < 1f) continue;
                var proxy = seat == session.LocalSeat ? null : hub.Replicas.GrabTarget(seat);
                ICreatureGrabTarget victim = seat == session.LocalSeat ? player : proxy;
                if (!((IRescuableGrabber)owner).ReleaseForRescue(victim))
                {
                    rescues[helper] = null;
                    continue;
                }
                if (proxy) proxy.ProtectAfterRescue();
                else player.ProtectAfterRescue();
                work.pose.released = true;
                work.celebrateUntil = now + RescueReleaseBeat;
                PublishNow();
            }
        }

        private RescuePose[] RescueSnapshot() => rescues.Where(work => work != null).Select(work => work.pose).ToArray();

        private void TickRescues()
        {
            if (rescuePrompt == null || !session || !session.Connected || !hub.InBunker) return;
            bool playing = mission.Run != null && !mission.Run.Finished && session.EveryoneArrived;
            if (session.IsHost && playing) AdvanceRescues();
            var active = playing ? (session.IsHost ? RescueSnapshot() : observedRescues) : Array.Empty<RescuePose>();
            foreach (var member in session.Members)
            {
                var avatar = hub.Replicas.Avatar(member.seat);
                if (!avatar) continue;
                var grip = playing ? GripAt(member.seat) : null;
                if (grip != null && grip.held)
                    avatar.SetCrewGripPose(2, grip.look, 0);
                else avatar.SetCrewGripPose(0, default, 0);
            }
            for (int i = 0; i < crewReleaseTraps.Length; i++)
            {
                var trap = crewReleaseTraps[i];
                var work = Array.Find(active, pose => pose.source >= 0 && pose.source < sources.Length && sources[pose.source] == trap);
                leverAmounts[i] = Mathf.MoveTowards(leverAmounts[i], work?.progress ?? 0, Time.unscaledDeltaTime * 5f);
                trap.PoseCrewRelease(leverAmounts[i]);
            }
            foreach (var pose in active)
            {
                if (pose.source < 0 || pose.source >= sources.Length) continue;
                var helper = hub.Replicas.Avatar(pose.helper);
                var victim = hub.Replicas.Avatar(pose.victim);
                if (!helper || !victim) continue;
                var latch = (sources[pose.source] as ThresholdTrap)?.CrewReleaseHandle;
                Vector3 focus = latch ? latch.position : victim.transform.position + Vector3.up * 1.03f;
                helper.SetCrewGripPose(1, focus, pose.progress, latch);
                if (pose.released) victim.SetCrewGripPose(3, focus, pose.progress);
            }

            int local = session.LocalSeat;
            int candidate = -1, serial = 0;
            string label = null;
            float progress = 0;
            var receivedHelp = Array.Find(active, pose => pose.victim == local);
            bool playingWithInput = playing && Cursor.lockState == CursorLockMode.Locked;
            if (playingWithInput && !player.IsCaptured && !player.CrewDowned && !player.CrewHelping && !hasWoundFocus)
            {
                float bestDistance = float.PositiveInfinity;
                foreach (var member in session.Members)
                {
                    if (member.seat == local) continue;
                    var grip = GripAt(member.seat);
                    if (!TryRescuePoint(member.seat, grip, out var owner, out var point) ||
                        !CanReachRescue(local, member.seat, owner, point, true)) continue;
                    float distance = (point - player.view.transform.position).sqrMagnitude;
                    if (distance >= bestDistance) continue;
                    bestDistance = distance;
                    candidate = member.seat;
                    serial = grip.serial;
                    label = owner is ThresholdTrap trap && trap.CrewReleaseHandle
                        ? $"Hold E · {trap.CrewReleaseName}"
                        : $"Hold E · Free {member.name}";
                }
                if (candidate >= 0 && mission.Run.CrewHand(local) >= 0)
                {
                    candidate = -1;
                    label = "Drop your cargo to help";
                }
            }

            var givingHelp = Array.Find(active, pose => pose.helper == local);
            if (givingHelp != null && givingHelp.victim == candidate) progress = givingHelp.progress;
            if (receivedHelp != null && playingWithInput)
            {
                label = receivedHelp.released ? "Freed by your crew" : "Crew is freeing you";
                progress = receivedHelp.progress;
            }
            if (givingHelp?.released == true && playingWithInput)
            {
                label = "Teammate freed";
                progress = 1;
            }
            rescuePrompt.EnableInClassList("hidden", label == null);
            if (label != null) rescueText.text = label;
            rescueFill.style.width = Length.Percent(progress * 100f);

            int request = candidate >= 0 && Input.GetKey(KeyCode.E) ? candidate : -1;
            if (request != requestedVictim || (request >= 0 && Time.unscaledTime >= nextRescuePulse))
            {
                nextRescuePulse = Time.unscaledTime + .095f;
                requestedVictim = request;
                session.RequestAction("rescue", request, serial);
            }
        }
    }
}
