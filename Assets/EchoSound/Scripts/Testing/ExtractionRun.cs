using System;
using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Networking;

namespace EchoSound.Testing
{
    /// <summary>One layout's salvage and the single, non-renewable window for getting it out.</summary>
    public sealed class ExtractionRun
    {
        public enum Phase { Searching, Returning, Extracted, TimedOut, Killed }

        // Each item keeps its source room as its identity, even after being put down elsewhere.
        private enum Location { None, Locked, Floor, Carried, Bin }
        private readonly Location[] locations;
        private readonly int[] values;
        private readonly SalvageCatalog.Item[] items;
        private readonly int[] crewHands;
        private readonly int[] crewShares;
        private readonly int localSeat;
        public bool CrewMode => crewHands != null;
        public Phase Status { get; private set; }
        public int Quota { get; }
        public bool HasPack { get; }
        public int Hand { get; private set; } = -1;
        public int Back { get; private set; } = -1;
        public bool Full => HasPack ? Back >= 0 : Hand >= 0;
        public int Carried => Hand >= 0 && Hand == HeavyRoom && !HeavyLifted ? 0 : ValueOf(Hand) + ValueOf(Back);
        public int LoadKg => WeightOf(Hand) + WeightOf(Back);
        public int Revision { get; private set; }
        // Only deliveries count towards the lift interlock and payout.
        public int Cargo { get; private set; }
        public int Count { get; private set; }
        public bool QuotaMet => Cargo >= Quota && Quota > 0;
        public float Remaining { get; private set; }
        public float Elapsed { get; private set; }
        public bool Finished => Status is Phase.Extracted or Phase.TimedOut or Phase.Killed;
        public int ContractRoom { get; } = -1;
        public int ContractBonus { get; }
        public bool ContractDelivered => ContractRoom >= 0 && locations[ContractRoom] == Location.Bin;
        public int EarnedContractBonus => Status == Phase.Extracted && ContractDelivered ? ContractBonus : 0;
        public int Payout => Status == Phase.Extracted ? Cargo + EarnedContractBonus : 0;
        public int LocalCrewPayout => CrewMode ? crewShares[localSeat] : 0;
        public const int HeavyWeight = 36;
        public int HeavyRoom { get; private set; } = -1;
        public int FrontCarrier { get; private set; } = -1;
        public int RearCarrier { get; private set; } = -1;
        public bool HeavyLifted => FrontCarrier >= 0 && RearCarrier >= 0;
        public int ValueAt(int room) => locations[room] is Location.Floor or Location.Locked ? values[room] : 0;
        public int ValueOf(int core) => core < 0 ? 0 : values[core];
        public SalvageCatalog.Item ItemAt(int room) => items[room];
        public int WeightOf(int core) => core < 0 ? 0 : core == HeavyRoom ? HeavyWeight : items[core]?.kg ?? 0;
        public bool IsLocked(int core) => locations[core] == Location.Locked;
        public bool IsDelivered(int core) => locations[core] == Location.Bin;
        public int CrewHand(int seat) => CrewMode && seat >= 0 && seat < crewHands.Length ? crewHands[seat] : -1;
        public static int DeepRecoveryBonus(int sector) => 50 + 25 * (Math.Clamp(sector, 1, 6) - 1);

        public ExtractionRun(RoomGraph graph, int seed, int quota, float seconds, SalvageCatalog catalog,
            bool hasPack = false, ISet<int> puzzles = null, IReadOnlyList<RoomTemplate> rooms = null,
            int contractBonus = 0, int crewSeat = -1)
        {
            localSeat = crewSeat;
            if (crewSeat >= 0 && crewSeat < LanSession.Capacity)
            {
                crewHands = new int[LanSession.Capacity];
                crewShares = new int[LanSession.Capacity];
                Array.Fill(crewHands, -1);
            }
            HasPack = !CrewMode && hasPack;
            Remaining = Math.Max(1f, seconds);
            var distances = graph.Distances();
            values = new int[distances.Length];
            items = new SalvageCatalog.Item[distances.Length];
            var uses = new int[catalog.items.Length];
            locations = new Location[distances.Length];
            var random = new Random(seed ^ 0x7AC59);
            var candidates = new List<int>();
            for (int i = 1; i < distances.Length; i++)
                if (distances[i] > 0) candidates.Insert(random.Next(candidates.Count + 1), i);

            if (contractBonus > 0)
            {
                // Prefer a far room even when the ordinary salvage distribution would skip it.
                // The seeded ordering provides stable variety among equally distant rooms.
                foreach (int candidate in candidates)
                    if (ContractRoom < 0 || distances[candidate] > distances[ContractRoom])
                        ContractRoom = candidate;
                if (ContractRoom >= 0) ContractBonus = contractBonus;
            }

            // Guarantee early leads, then scatter spare items. Even a two-room test level is winnable.
            int total = 0;
            int target = Math.Max(4, (int)Math.Ceiling(candidates.Count * .4));
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i < 3)
                {
                    int next = candidates.FindIndex(i, room => distances[room] == i + 1);
                    if (next >= 0) (candidates[i], candidates[next]) = (candidates[next], candidates[i]);
                }
                int room = candidates[i];
                bool puzzle = puzzles != null && puzzles.Contains(room);
                if (room != ContractRoom && !puzzle && i >= target && total >= quota) continue;
                locations[room] = puzzle ? Location.Locked : Location.Floor;
                values[room] = 15 + Math.Min(4, distances[room]) * 10 + (puzzle ? 40 : 0);
                if (rooms != null) items[room] = catalog.Pick(rooms[room].displayName, puzzle, uses, random);
                total += values[room];
            }
            foreach (int room in candidates)
                if (values[room] > 0 && items[room] == null)
                    items[room] = catalog.Pick(null, IsLocked(room), uses, random);
            Quota = Math.Min(Math.Max(1, quota), total);
        }

        public bool TryRelease(int room)
        {
            if (Finished || !IsLocked(room)) return false;
            locations[room] = Location.Floor;
            Revision++;
            return true;
        }

        public bool TryCollect(int room)
        {
            if (CrewMode) return TryCrewCollect(localSeat, room);
            if (Finished || Full || locations[room] != Location.Floor) return false;
            Back = Hand;
            Hand = room;
            locations[room] = Location.Carried;
            // The final trip starts the alarm. Dropping or delivering cannot buy more time.
            if (Cargo + Carried >= Quota) Status = Phase.Returning;
            Revision++;
            return true;
        }

        public bool TryDrop(out int room)
        {
            if (CrewMode) return TryCrewDrop(localSeat, out room);
            room = Hand;
            if (Finished || room < 0) return false;
            locations[room] = Location.Floor;
            Hand = Back;
            Back = -1;
            Revision++;
            return true;
        }

        public bool TryUnload()
        {
            if (CrewMode) return TryCrewUnload(localSeat);
            if (Finished || Hand < 0) return false;
            Cargo += Carried;
            Count += Back < 0 ? 1 : 2;
            locations[Hand] = Location.Bin;
            if (Back >= 0) locations[Back] = Location.Bin;
            Hand = Back = -1;
            Revision++;
            return true;
        }

        private bool ValidSeat(int seat) => CrewMode && seat >= 0 && seat < crewHands.Length;

        public bool DesignateHeavyCargo(int room)
        {
            if (!CrewMode || HeavyRoom >= 0 || Finished || room <= 0 || room >= locations.Length ||
                room == ContractRoom || locations[room] != Location.Floor) return false;
            HeavyRoom = room;
            values[room] = 85;
            return true;
        }

        public int HeavyEnd(int seat) => seat < 0 ? -1 : seat == FrontCarrier ? 0 : seat == RearCarrier ? 1 : -1;

        public bool TryCrewGrip(int seat, int end)
        {
            if (!ValidSeat(seat) || Finished || HeavyRoom < 0 || locations[HeavyRoom] != Location.Floor ||
                crewHands[seat] >= 0 || end is < 0 or > 1 || (end == 0 ? FrontCarrier : RearCarrier) >= 0)
                return false;
            if (end == 0) FrontCarrier = seat;
            else RearCarrier = seat;
            crewHands[seat] = HeavyRoom;
            if (HeavyLifted) locations[HeavyRoom] = Location.Carried;
            CrewLoadChanged();
            return true;
        }

        public void AssignCrewPayout(IReadOnlyList<int> seats)
        {
            if (!CrewMode || Status != Phase.Extracted || seats.Count == 0) return;
            Array.Clear(crewShares, 0, crewShares.Length);
            int share = Payout / seats.Count;
            int remainder = Payout % seats.Count;
            for (int i = 0; i < seats.Count; i++)
                if (ValidSeat(seats[i])) crewShares[seats[i]] = share + (i < remainder ? 1 : 0);
        }

        public bool TryCrewCollect(int seat, int room)
        {
            if (!ValidSeat(seat) || Finished || room <= 0 || room >= locations.Length || room == HeavyRoom ||
                crewHands[seat] >= 0 || locations[room] != Location.Floor) return false;
            crewHands[seat] = room;
            locations[room] = Location.Carried;
            CrewLoadChanged();
            return true;
        }

        private void CrewLoadChanged()
        {
            int teamCarried = Cargo;
            foreach (int item in crewHands)
                if (item != HeavyRoom) teamCarried += ValueOf(item);
            if (HeavyLifted) teamCarried += ValueOf(HeavyRoom);
            if (teamCarried >= Quota) Status = Phase.Returning;
            Hand = crewHands[localSeat];
            Revision++;
        }

        public bool TryCrewDrop(int seat, out int room)
        {
            room = ValidSeat(seat) ? crewHands[seat] : -1;
            if (Finished || room < 0) return false;
            locations[room] = Location.Floor;
            if (room == HeavyRoom) ClearHeavyGrip();
            else crewHands[seat] = -1;
            Hand = crewHands[localSeat];
            Revision++;
            return true;
        }

        public bool TryCrewUnload(int seat)
        {
            if (!ValidSeat(seat) || Finished || crewHands[seat] < 0) return false;
            int room = crewHands[seat];
            if (room == HeavyRoom && !HeavyLifted) return false;
            Cargo += ValueOf(room);
            Count++;
            locations[room] = Location.Bin;
            if (room == HeavyRoom) ClearHeavyGrip();
            else crewHands[seat] = -1;
            Hand = crewHands[localSeat];
            Revision++;
            return true;
        }

        private void ClearHeavyGrip()
        {
            if (FrontCarrier >= 0) crewHands[FrontCarrier] = -1;
            if (RearCarrier >= 0) crewHands[RearCarrier] = -1;
            FrontCarrier = RearCarrier = -1;
        }

        [Serializable]
        internal sealed class CrewState
        {
            public int[] locations;
            public int[] hands;
            public int[] shares;
            public int cargo, count, revision, phase;
            public int heavyRoom, frontCarrier, rearCarrier, heavyImpact;
            public bool heavyStrain;
            public float remaining, elapsed;
            public UnityEngine.Vector3 heavyPosition;
            public UnityEngine.Quaternion heavyRotation;
        }

        internal CrewState CaptureCrewState()
        {
            var state = new CrewState
            {
                locations = new int[locations.Length],
                hands = (int[])crewHands.Clone(),
                shares = (int[])crewShares.Clone(),
                cargo = Cargo,
                count = Count,
                revision = Revision,
                phase = (int)Status,
                heavyRoom = HeavyRoom,
                frontCarrier = FrontCarrier,
                rearCarrier = RearCarrier,
                remaining = Remaining,
                elapsed = Elapsed
            };
            for (int i = 0; i < locations.Length; i++) state.locations[i] = (int)locations[i];
            return state;
        }

        internal bool ApplyCrewState(CrewState state)
        {
            if (!CrewMode || state == null || state.locations?.Length != locations.Length ||
                state.hands?.Length != crewHands.Length || state.shares?.Length != crewShares.Length || state.revision < Revision ||
                state.phase < 0 || state.phase > (int)Phase.Killed || state.heavyRoom != HeavyRoom ||
                !ValidCrewGrip(state)) return false;
            foreach (int item in state.hands) if (item < -1 || item >= locations.Length) return false;
            foreach (int location in state.locations) if (location < 0 || location > (int)Location.Bin) return false;
            for (int i = 0; i < locations.Length; i++) locations[i] = (Location)state.locations[i];
            Array.Copy(state.hands, crewHands, crewHands.Length);
            Array.Copy(state.shares, crewShares, crewShares.Length);
            Hand = crewHands[localSeat];
            FrontCarrier = state.frontCarrier;
            RearCarrier = state.rearCarrier;
            Cargo = state.cargo;
            Count = state.count;
            Revision = state.revision;
            Status = (Phase)state.phase;
            Remaining = state.remaining;
            Elapsed = state.elapsed;
            return true;
        }

        private bool ValidCrewGrip(CrewState state)
        {
            int front = state.frontCarrier, rear = state.rearCarrier;
            if (front < -1 || rear < -1 || front >= crewHands.Length || rear >= crewHands.Length) return false;
            if (HeavyRoom < 0) return front < 0 && rear < 0;
            if (front >= 0 && front == rear) return false;
            for (int seat = 0; seat < crewHands.Length; seat++)
                if ((state.hands[seat] == HeavyRoom) != (seat == front || seat == rear)) return false;
            return true;
        }

        public void Advance(float seconds, bool alive, bool atExit)
        {
            if (Finished) return;
            if (!alive)
            {
                Status = Phase.Killed;
                return;
            }
            if (seconds <= 0f) return;
            Elapsed += seconds;
            if (Status != Phase.Returning) return;
            Remaining = Math.Max(0f, Remaining - seconds);
            if (Remaining == 0f) Status = Phase.TimedOut;
            else if (atExit && QuotaMet && (CrewMode ? Array.TrueForAll(crewHands, item => item < 0) : Hand < 0))
                Status = Phase.Extracted;
        }
    }
}
