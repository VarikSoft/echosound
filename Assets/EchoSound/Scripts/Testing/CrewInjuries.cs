using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using EchoSound.Combat;
using EchoSound.Networking;
using EchoSound.Sound;
using EchoSound.UI;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    internal sealed partial class CrewCombatWorld
    {
        private const float BleedSeconds = 25f;
        private const float ReviveSeconds = 2.45f;
        private const float AidKeepAlive = .33f;
        private enum Aid { None, Drag, Revive }

        [Serializable]
        private sealed class WoundPose
        {
            public int serial, helper = -1;
            public Aid aid;
            public float remaining, progress;
            public bool expired;
            public Vector3 position, facing;
        }

        private sealed class Wound
        {
            public readonly WoundPose pose = new();
            public float expires, refreshed, started;
            public Vector3 helperStart;
        }

        private readonly Wound[] wounds = new Wound[LanSession.Capacity];
        private readonly int[] woundSerials = new int[LanSession.Capacity];
        private readonly int[] presentedWounds = new int[LanSession.Capacity];
        private readonly RaycastHit[] groundHits = new RaycastHit[12];
        private VisualElement aidPanel, aidFill;
        private Label aidText;
        private Aid sentAid;
        private int sentWound = -1;
        private float nextAidPulse;
        private bool hasWoundFocus;
        private int lastInjuryFrame = -1;

        internal bool CanContinue => !session.Members.Any(member => wounds[member.seat]?.pose.expired == true) &&
            session.Members.Any(member => hub.Replicas.Health(member.seat)?.IsAlive == true);

        internal bool CanEvacuate => AllFree && session.Members.All(member => hub.Replicas.Health(member.seat)?.IsAlive == true);

        internal bool IsHelping(int seat)
        {
            foreach (var member in session.Members)
            {
                var wound = WoundAt(member.seat);
                if (wound != null && !wound.expired && wound.helper == seat) return true;
            }
            return false;
        }

        private void BindInjuries()
        {
            var root = player.GetComponent<UIDocument>().rootVisualElement;
            aidPanel = root.Q("crew-aid");
            aidText = aidPanel.Q<Label>("crew-aid-text");
            aidFill = aidPanel.Q("crew-aid-fill");
            player.GetComponent<PlayerStatsHUD>().MissionOwnsDefeat = true;
            player.Health.DeferDeath = true;
            if (session.IsHost)
                foreach (var member in session.Members)
                {
                    var health = hub.Replicas.Health(member.seat);
                    if (health) health.DeferDeath = true;
                }
        }

        private WoundPose WoundAt(int seat)
        {
            if (session.IsHost) return wounds[seat]?.pose;
            var pose = Array.Find(observedDivers, diver => diver.seat == seat)?.wound;
            // JsonUtility can materialize an absent nested object with default fields.
            return pose is { serial: > 0 } ? pose : null;
        }

        internal Vector3? InjuryPosition(int seat)
        {
            var wound = WoundAt(seat);
            return wound != null ? wound.position : null;
        }

        private Vector3? LockedCrewPosition(int seat)
        {
            if (wounds[seat] != null && hub.Replicas.Health(seat) is HealthComponent body) return body.transform.position;
            return hub.Replicas.GrabTarget(seat)?.LockedPosition;
        }

        private void FlagInjury(int seat, HealthComponent health)
        {
            var proxy = hub.Replicas.GrabTarget(seat);
            if (seat == session.LocalSeat) player.SetCrewDowned(true);
            else if (proxy) proxy.SetDowned(true);

            wounds[seat] = new Wound { expires = Time.unscaledTime + BleedSeconds };
            var pose = wounds[seat].pose;
            pose.serial = ++woundSerials[seat];
            pose.remaining = BleedSeconds;
            pose.position = health.transform.position;
            pose.facing = health.transform.forward;
            mission.ReleaseCargoForWound(seat);
        }

        private void ClearAid(Wound wound)
        {
            wound.pose.helper = -1;
            wound.pose.aid = Aid.None;
            wound.pose.progress = 0;
        }

        private bool AidReach(int helper, int patient, Vector3 position, float distance, bool aim)
        {
            if (helper == patient || session.Find(helper) is not { arrived: true, positioned: true } member ||
                session.Find(patient) == null) return false;
            Vector3 foot = helper == session.LocalSeat ? player.transform.position : member.position;
            Vector3 offset = position - foot;
            if (Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude > distance * distance ||
                Mathf.Abs(offset.y) > 1f) return false;
            Vector3 target = position + Vector3.up * .32f;
            Vector3 eye = aim ? player.view.transform.position : foot + Vector3.up * (member.crouched ? 1f : 1.33f);
            if (aim && Vector3.Dot(player.view.transform.forward, (target - eye).normalized) < .44f) return false;
            if (!Physics.Linecast(eye, target, out var obstruction, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return true;
            Transform hit = obstruction.transform;
            var patientAvatar = hub.Replicas.Avatar(patient);
            var helperAvatar = hub.Replicas.Avatar(helper);
            return (patient == session.LocalSeat && hit.IsChildOf(player.transform)) ||
                (helper == session.LocalSeat && hit.IsChildOf(player.transform)) ||
                (patientAvatar && hit.IsChildOf(patientAvatar.transform)) ||
                (helperAvatar && hit.IsChildOf(helperAvatar.transform));
        }

        private bool EligibleHelper(int seat) => hub.Replicas.Health(seat)?.IsAlive == true &&
            GripAt(seat)?.held != true && mission.Run.CrewHand(seat) < 0 &&
            rescues[seat]?.pose.released != false;

        private void RequestAid(int helper, int patient, int serial, Aid action)
        {
            if (patient < 0)
            {
                foreach (var injury in wounds)
                    if (injury?.pose.helper == helper) ClearAid(injury);
                return;
            }
            if (patient >= wounds.Length || action == Aid.None) return;
            var wound = wounds[patient];
            if (wound == null || wound.pose.serial != serial || wound.pose.expired ||
                (wound.pose.helper >= 0 && wound.pose.helper != helper) ||
                !EligibleHelper(helper) || !AidReach(helper, patient, wound.pose.position, 1.68f, false)) return;
            foreach (var other in wounds)
                if (other != null && other != wound && other.pose.helper == helper) ClearAid(other);
            float now = Time.unscaledTime;
            if (wound.pose.helper != helper || wound.pose.aid != action || now - wound.refreshed > AidKeepAlive)
            {
                wound.started = now;
                wound.helperStart = session.Find(helper).position;
                wound.pose.progress = 0;
            }
            wound.pose.helper = helper;
            wound.pose.aid = action;
            wound.refreshed = now;
        }

        internal void AdvanceInjuries()
        {
            if (!session.IsHost || lastInjuryFrame == Time.frameCount) return;
            lastInjuryFrame = Time.frameCount;
            float now = Time.unscaledTime;
            for (int seat = 0; seat < wounds.Length; seat++)
            {
                var member = session.Find(seat);
                if (member == null) { wounds[seat] = null; continue; }
                var health = hub.Replicas.Health(seat);
                if (!health) continue;
                if (wounds[seat] == null && !health.IsAlive) FlagInjury(seat, health);
                var wound = wounds[seat];
                if (wound == null || wound.pose.expired) continue;
                var pose = wound.pose;
                pose.remaining = Mathf.Max(0, wound.expires - now);
                if (pose.remaining <= 0f)
                {
                    pose.expired = true;
                    ClearAid(wound);
                    health.ResolveDeferredDeath();
                    continue;
                }

                int helper = pose.helper;
                Vector3 move = Vector3.down * Mathf.Min(.15f, Time.deltaTime * 6f);
                if (helper >= 0)
                {
                    bool dragging = pose.aid == Aid.Drag;
                    if (now - wound.refreshed > AidKeepAlive || !EligibleHelper(helper) ||
                        !AidReach(helper, seat, pose.position, dragging ? 1.9f : 1.68f, false))
                        ClearAid(wound);
                    else
                    {
                        Vector3 feet = session.Find(helper).position;
                        if (dragging)
                        {
                            Vector3 toward = Vector3.ProjectOnPlane(feet - health.transform.position, Vector3.up);
                            float step = Mathf.Min(Mathf.Max(0, toward.magnitude - .91f), Time.deltaTime * 2.55f);
                            Vector3 pull = toward.normalized * step;
                            if (toward.sqrMagnitude > .02f) pose.facing = toward.normalized;
                            if (GroundWithinReach(health.transform.position + pull)) move += pull;
                        }
                        else if ((feet - wound.helperStart).sqrMagnitude > .41f * .41f)
                            ClearAid(wound);
                        else
                        {
                            pose.progress = Mathf.Clamp01((now - wound.started) / ReviveSeconds);
                            if (pose.progress >= 1)
                            {
                                if (seat == session.LocalSeat) player.SetCrewDowned(false);
                                else hub.Replicas.GrabTarget(seat)?.SetDowned(false);
                                health.Revive(.40f);
                                wounds[seat] = null;
                                continue;
                            }
                        }
                    }
                }
                if (seat == session.LocalSeat) player.MoveDownedDiver(move);
                else hub.Replicas.GrabTarget(seat)?.MoveDowned(move);
                pose.position = health.transform.position;
            }
        }

        private bool GroundWithinReach(Vector3 position)
        {
            int count = Physics.RaycastNonAlloc(position + Vector3.up * .28f, Vector3.down, groundHits, .77f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = groundHits[i];
                if (hit.normal.y > .72f && !hit.collider.GetComponentInParent<HealthComponent>()) return true;
            }
            return false;
        }

        private void TickCrewAid()
        {
            bool playing = mission.Run != null && !mission.Run.Finished && session.EveryoneArrived;
            if (playing && session.IsHost) AdvanceInjuries();
            int local = session.LocalSeat;
            var self = WoundAt(local);
            if (!session.IsHost && self != null && player.CrewDowned &&
                (player.transform.position - self.position).sqrMagnitude > .0004f)
            {
                float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 16);
                player.PlaceDuringCrewGrab(Vector3.Lerp(player.transform.position, self.position, blend));
            }
            foreach (var member in session.Members)
                hub.Replicas.Avatar(member.seat)?.SetAidPose(ExplorerAvatar.AidPose.None, default, default, 0);

            int current = -1;
            WoundPose currentWound = null;
            foreach (var member in session.Members)
            {
                var injury = WoundAt(member.seat);
                if (injury == null) continue;
                var patient = hub.Replicas.Avatar(member.seat);
                if (patient) patient.SetAidPose(ExplorerAvatar.AidPose.Downed, default, injury.facing, 0);
                if (injury.serial > presentedWounds[member.seat])
                {
                    presentedWounds[member.seat] = injury.serial;
                    SoundBus.Emit(injury.position + Vector3.up * .28f, 9.5f, .72f, SoundType.Impact,
                        patient ? patient.gameObject : null);
                }
                if (injury.helper == local) { current = member.seat; currentWound = injury; }
                if (!playing || injury.helper < 0 || !patient) continue;
                Vector3 point = patient.transform.position + injury.facing * (injury.aid == Aid.Drag ? .52f : .19f)
                    + Vector3.up * .34f;
                hub.Replicas.Avatar(injury.helper)?.SetAidPose(
                    injury.aid == Aid.Drag ? ExplorerAvatar.AidPose.Dragging : ExplorerAvatar.AidPose.Reviving,
                    point, default, injury.progress);
            }

            player.CrewDragging = playing && currentWound?.aid == Aid.Drag;
            player.CrewReviving = playing && currentWound?.aid == Aid.Revive;
            string label = null;
            float fill = 0;
            int candidate = -1;
            WoundPose selected = null;
            bool input = playing && Cursor.lockState == CursorLockMode.Locked;
            if (input && self != null)
            {
                label = self.expired ? "Crew lost" : $"Injured · {Mathf.CeilToInt(self.remaining)} s";
                if (self.aid == Aid.Revive) label += " · Being revived";
                if (self.aid == Aid.Drag) label += " · Being dragged";
                fill = self.aid == Aid.Revive ? self.progress : self.remaining / BleedSeconds;
            }
            else if (input && player.Health.IsAlive && !player.IsCaptured)
            {
                float nearest = float.PositiveInfinity;
                foreach (var member in session.Members)
                {
                    var wound = WoundAt(member.seat);
                    if (wound == null || wound.expired || !AidReach(local, member.seat, wound.position, 1.68f, true)) continue;
                    float distance = (wound.position - player.transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    candidate = member.seat;
                    selected = wound;
                }
                if (currentWound != null && (Input.GetKey(KeyCode.F) || Input.GetKey(KeyCode.E)))
                {
                    candidate = current;
                    selected = currentWound;
                }
                if (selected != null)
                {
                    label = mission.Run.Hand >= 0 ? "Drop your cargo to help" :
                        currentWound?.aid == Aid.Revive ? $"Reviving {session.Find(candidate)?.name}" :
                        currentWound?.aid == Aid.Drag ? "Dragging · Release F to stop" :
                        $"Hold F to drag · Hold E to revive";
                    fill = currentWound?.progress ?? 0;
                }
            }
            hasWoundFocus = candidate >= 0;
            aidPanel.EnableInClassList("hidden", label == null);
            if (label != null) aidText.text = label;
            aidFill.style.width = Length.Percent(Mathf.Clamp01(fill) * 100f);

            Aid request = candidate >= 0 && mission.Run.Hand < 0 ?
                (Input.GetKey(KeyCode.E) ? Aid.Revive : Input.GetKey(KeyCode.F) ? Aid.Drag : Aid.None) : Aid.None;
            if (request != sentAid || (request != Aid.None &&
                (candidate != sentWound || Time.unscaledTime >= nextAidPulse)))
            {
                sentAid = request;
                sentWound = candidate;
                nextAidPulse = Time.unscaledTime + .095f;
                session.RequestAction(request == Aid.Revive ? "aid-revive" : "aid-drag",
                    request == Aid.None ? -1 : candidate, selected?.serial ?? 0);
            }
        }
    }
}
