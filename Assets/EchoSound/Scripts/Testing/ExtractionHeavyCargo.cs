using System.Linq;
using EchoSound.Generation;
using EchoSound.Interaction;
using EchoSound.Networking;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    public sealed partial class ExtractionMission
    {
        private HeavyCargo heavyCargo;
        internal Vector3 HeavyMarkerPosition => heavyCargo?.Position ?? default;

        private void PlaceHeavyCargo(GeneratedLevel level)
        {
            heavyCargo = null;
            if (!hub || !hub.IsCrewCombat) return;
            var distances = level.Graph.Distances();
            var rooms = Enumerable.Range(1, distances.Length - 1)
                .Where(index => distances[index] >= 3 && Run.ValueAt(index) > 0 &&
                    !Run.IsLocked(index) && Run.ContractRoom != index)
                .OrderByDescending(index => distances[index]);
            foreach (int index in rooms)
            {
                var room = level.Rooms[index];
                // Use both authored room axes so a shelf or walkway can dictate the approach.
                foreach (float yaw in new[] { 0f, 90f })
                {
                    Quaternion rotation = room.transform.rotation * Quaternion.Euler(0, yaw, 0);
                    if (!HeavyCargo.FindFloor(room.AnchorPosition, out var floor) || !CrateBayClear(floor, rotation)) continue;
                    if (!Run.DesignateHeavyCargo(index)) return;
                    heavyCargo = new HeavyCargo(this, room.transform, floor, rotation, corePrefab.GetComponent<Renderer>().sharedMaterial);
                    return;
                }
            }
        }

        private static bool CrateBayClear(Vector3 floor, Quaternion rotation)
        {
            var hits = Physics.OverlapBox(floor + Vector3.up * .74f, new Vector3(.43f, .65f, 1.24f), rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits.Any(hit => !hit.GetComponentInParent<Combat.MonsterStats>() && !hit.GetComponentInParent<FirstPersonPlayer>()))
                return false;
            foreach (float end in new[] { -1f, 1f })
                if (!HeavyCargo.FindFloor(floor + rotation * new Vector3(0, 0, end * 1.02f), out var endFloor) ||
                    Mathf.Abs(endFloor.y - floor.y) > .20f) return false;
            return true;
        }

        internal string HeavyHandleLabel(int end)
        {
            string handle = end == 0 ? "Front handle" : "Rear handle";
            bool one = Run.FrontCarrier >= 0 || Run.RearCarrier >= 0;
            return $"{handle}   /   {(one ? "Teammate ready" : "Two divers")}   /   {Run.ValueOf(Run.HeavyRoom)} cr";
        }

        internal string HeavyHandleProblem(int end)
        {
            if (heavyCargo == null || !CanCollect || Run.IsDelivered(Run.HeavyRoom)) return "case unavailable";
            if (Run.Hand >= 0) return "your hands are full";
            if ((end == 0 ? Run.FrontCarrier : Run.RearCarrier) >= 0) return "this handle is taken";
            return heavyCargo.CanGrip(player.transform.position, player.transform, end) ? null : "stand at this end of the case";
        }

        internal void GripHeavy(int end, Interactor user)
        {
            if (user.gameObject == player.gameObject && HeavyHandleProblem(end) == null)
                crewSession.RequestAction("grip-case", end);
        }

        private Transform Carrier(int seat) => hub.Replicas.Health(seat)?.transform;

        private bool AvailableCarrier(LanMember member)
        {
            if (member == null || !member.arrived || !member.positioned || hub.Replicas.Health(member.seat)?.IsAlive != true)
                return false;
            return member.seat == crewSession.LocalSeat ? !player.IsCaptured :
                hub.Replicas.GrabTarget(member.seat)?.IsCaptured != true;
        }

        private bool ClaimHeavy(LanMember member, int end)
        {
            return heavyCargo != null && end is 0 or 1 && AvailableCarrier(member) &&
                heavyCargo.CanGrip(member.position, Carrier(member.seat), end) && Run.TryCrewGrip(member.seat, end);
        }

        private bool ReleaseCrewCargo(int seat)
        {
            bool lifted = Run.HeavyLifted;
            if (!Run.TryCrewDrop(seat, out int room)) return false;
            if (room == Run.HeavyRoom) heavyCargo?.Rest(lifted);
            return true;
        }

        private bool UnloadCrewCargo(LanMember member)
        {
            bool heavy = Run.HeavyEnd(member.seat) >= 0;
            if (heavy && (!Run.HeavyLifted || !heavyCargo.NearBin(bin.transform) ||
                !AvailableCarrier(crewSession.Find(Run.FrontCarrier)) || !AvailableCarrier(crewSession.Find(Run.RearCarrier)))) return false;
            if (!Run.TryCrewUnload(member.seat)) return false;
            if (heavy) heavyCargo.Stow(bin.transform);
            return true;
        }

        internal bool CanUnloadCarried => Run != null && Run.Hand >= 0 &&
            (Run.Hand != Run.HeavyRoom || (Run.HeavyLifted && heavyCargo != null && heavyCargo.NearBin(bin.transform)));

        private void AdvanceHeavyCargo()
        {
            if (heavyCargo == null || (Run.FrontCarrier < 0 && Run.RearCarrier < 0)) return;
            var front = crewSession.Find(Run.FrontCarrier);
            var rear = crewSession.Find(Run.RearCarrier);
            bool retain;
            if (Run.HeavyLifted)
            {
                retain = AvailableCarrier(front) && AvailableCarrier(rear) &&
                    heavyCargo.MovePair(front.position, rear.position, Time.deltaTime);
            }
            else
            {
                var holder = front ?? rear;
                retain = AvailableCarrier(holder) && heavyCargo.CloseToHandle(holder.position, front != null ? 0 : 1);
            }
            if (retain) return;
            int seat = Run.FrontCarrier >= 0 ? Run.FrontCarrier : Run.RearCarrier;
            if (ReleaseCrewCargo(seat))
            {
                RefreshCrewVisuals();
                PublishCrewState();
            }
        }

        private void ShowHeavyCargo()
        {
            if (heavyCargo == null) return;
            heavyCargo.TickDisplay(Run);
            bool moving = !Run.Finished;
            int localEnd = Run.HeavyEnd(crewSession.LocalSeat);
            player.CarryingPressureCase = moving && localEnd >= 0 && !player.IsCaptured;
            var echo = player.view.GetComponent<EcholocationEffect>();
            if (echo && player.CarryingPressureCase) echo.HeldItem = heavyCargo.Body;
            else if (echo && echo.HeldItem == heavyCargo.Body) echo.HeldItem = null;
            foreach (var member in crewSession.Members)
            {
                var diver = hub.Replicas.Avatar(member.seat);
                if (!diver) continue;
                int end = Run.HeavyEnd(member.seat);
                bool attached = moving && end >= 0 && (member.seat == crewSession.LocalSeat ? !player.IsCaptured : true);
                if (attached)
                {
                    Vector3 side = heavyCargo.Root.right;
                    if (Vector3.Dot(side, diver.transform.right) < 0) side = -side;
                    diver.SetTeamLift(true, heavyCargo.Contact(end), side);
                }
                else diver.SetTeamLift(false, default, default);
            }
        }

        private string HeavyCargoInstruction()
        {
            if (heavyCargo == null || Run.IsDelivered(Run.HeavyRoom)) return null;
            if (Run.Hand == Run.HeavyRoom)
            {
                if (!Run.HeavyLifted) return "Hold this end. A teammate takes the opposite handle. Q lets go.";
                if (heavyCargo.Straining) return "Grip slipping. Stay close to your handle.";
                return "Walk together to bin 01. Either diver can unload. Q lets go.";
            }
            if (Run.Hand < 0 && (Run.FrontCarrier >= 0 || Run.RearCarrier >= 0))
                return $"Teammate needs help with the pressure case in room {Run.HeavyRoom + 1:00}.";
            return null;
        }
    }
}
