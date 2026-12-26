using System;

namespace EchoSound.Testing
{
    /// <summary>Seats stay fixed when a diver leaves. No transport or platform identity is assumed.</summary>
    public sealed class CrewManifest
    {
        public const int Capacity = 10;
        private readonly string[] members = new string[Capacity];
        private readonly bool[] ready = new bool[Capacity];
        public int Count { get; private set; }
        public string Member(int seat) => members[seat];
        public bool IsReady(int seat) => ready[seat];
        public event Action Changed;

        public bool CanDepart
        {
            get
            {
                for (int i = 0; i < Capacity; i++)
                    if (members[i] != null && !ready[i]) return false;
                return Count > 0;
            }
        }

        public int Join(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || Array.IndexOf(members, id) >= 0) return -1;
            int seat = Array.IndexOf(members, null);
            if (seat < 0) return -1;
            members[seat] = id;
            Count++;
            Changed?.Invoke();
            return seat;
        }

        public void SetReady(string id, bool value)
        {
            int seat = Array.IndexOf(members, id);
            if (id == null || seat < 0 || ready[seat] == value) return;
            ready[seat] = value;
            Changed?.Invoke();
        }

        public void Leave(string id)
        {
            int seat = Array.IndexOf(members, id);
            if (id == null || seat < 0) return;
            members[seat] = null;
            ready[seat] = false;
            Count--;
            Changed?.Invoke();
        }

        internal void Sync(System.Collections.Generic.IReadOnlyList<Networking.LanMember> roster)
        {
            Array.Clear(members, 0, members.Length);
            Array.Clear(ready, 0, ready.Length);
            Count = 0;
            foreach (var member in roster)
            {
                members[member.seat] = member.name;
                ready[member.seat] = member.ready;
                Count++;
            }
            Changed?.Invoke();
        }
    }
}
