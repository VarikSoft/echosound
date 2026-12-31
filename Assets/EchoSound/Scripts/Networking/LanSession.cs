using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoSound.Networking
{
    /// <summary>Crew session shared by LAN and Steam. The host owns seats and transitions.</summary>
    public sealed class LanSession : MonoBehaviour
    {
        public const int Capacity = 6;
        public const int DefaultPort = 7777;
        internal const int Protocol = 7;
        private const float PeerTimeout = 25f;
        public static LanSession Instance { get; private set; }
        public static string LastError { get; private set; }
        public bool IsHost { get; private set; }
        public bool Connected { get; private set; }
        public bool Connecting { get; private set; }
        public int LocalSeat { get; private set; } = -1;
        public int Port { get; private set; }
        public bool InPractice { get; private set; }
        public int Sector { get; private set; }
        public bool InCombat => InPractice && Sector > 0;
        public int Epoch { get; private set; }
        public bool CanDepart => IsHost && Connected && !InPractice && Members.Count >= 2 && Members.All(m => m.ready && m.positioned);
        public bool EveryoneArrived => InPractice && Members.Count > 0 && Members.All(m => m.arrived && m.positioned);
        public IReadOnlyList<LanMember> Members => members;
        public string Status { get; private set; }
        public string HostAddresses { get; private set; }
        public bool UsesSteam => steamRoom != null;
        public ulong SteamLobbyCode => steamRoom?.LobbyCode ?? 0;
        public bool OpenSteamInvite() => steamRoom?.OpenInvite() == true;
        public event Action RosterChanged;
        public event Action<int, int> DiveStarted;
        public event Action ReturnedToDock;
        public event Action<int, LanMessage> ActionRequested;
        public event Action<LanMessage> SnapshotReceived;
        public event Action<LanMessage> PulseReceived;
        public event Action<LanMessage> WorldReceived;
        public event Action<LanMessage> MechanismsReceived;
        public event Action<LanMessage> EnemyPulseReceived;
        /// <summary>Seat, PCM packet, and whether it came over the crew radio.</summary>
        public event Action<int, string, bool> VoiceReceived;
        public event Action<int> VoiceMuteChanged;
        public Func<int, Vector3?> CombatPosition { get; set; }

        private sealed class Peer
        {
            public ICrewTransport transport;
            public int seat = -1;
            public float seen;
            public float lastPulse = -1;
            public float voiceTokens = 12;
            public float lastVoiceTime;
        }

        private readonly List<LanMember> members = new();
        private readonly List<Peer> peers = new();
        private readonly HashSet<int> muted = new();
        private readonly ConcurrentQueue<Action> pending = new();
        private readonly ConcurrentDictionary<LanTransport, byte> transports = new();
        private TcpListener listener;
        private SteamCrewRoom steamRoom;
        private ICrewTransport server;
        private TcpClient connectingSocket;
        private volatile bool stopping;
        private bool previousRunInBackground;
        private string localName;
        private float nextPing, serverSeen, connectDeadline;
        private int pendingCount;

        public static LanSession Host(string name, int port)
        {
            var session = Create(name, port);
            session.IsHost = true;
            try
            {
                session.listener = new TcpListener(IPAddress.Any, port);
                session.listener.Start(Capacity);
                session.LocalSeat = 0;
                session.members.Add(new LanMember { seat = 0, name = session.localName, ready = true });
                session.Connected = true;
                session.Status = $"Hosting on port {port}";
                session.HostAddresses = LocalAddresses();
                Task.Run(session.AcceptLoop);
            }
            catch (Exception exception)
            {
                session.Fail("Cannot host: " + exception.Message, false);
            }
            return session;
        }

        public static LanSession Join(string name, string address, int port)
        {
            var session = Create(name, port);
            session.Connecting = true;
            session.Status = $"Connecting to {address}:{port}...";
            session.connectDeadline = Time.realtimeSinceStartup + 10f;
            Task.Run(() => session.Connect(address));
            return session;
        }

        public static LanSession OpenSteam(string name, bool host, ulong lobbyCode = 0)
        {
            var session = Create(name, 0);
            session.IsHost = host;
            session.Connecting = true;
            session.Status = host ? "Creating Steam crew..." : "Connecting through Steam...";
            session.connectDeadline = Time.realtimeSinceStartup + 35f;
            session.steamRoom = new SteamCrewRoom(session);
            session.steamRoom.Open(host, lobbyCode);
            return session;
        }

        internal void SteamHostReady()
        {
            LocalSeat = 0;
            members.Add(new LanMember { seat = 0, name = localName, ready = true });
            Connecting = false;
            Connected = true;
            Status = "Steam crew ready";
        }

        internal void SteamFailed(string problem) => Fail(problem, Connected);
        internal void QueueTransportClosed(ICrewTransport link) => Post(() => RemoveLink(link));

        internal void AcceptPeer(ICrewTransport link)
        {
            if (InPractice || peers.Count >= Capacity - 1)
            {
                Send(link, new LanMessage { type = "reject", text = InPractice ? "Crew already diving." : "Lobby is full." });
                link.Start();
                StartCoroutine(CloseRejected(link));
                return;
            }
            peers.Add(new Peer { transport = link, seen = Time.realtimeSinceStartup });
            link.Start();
        }

        internal void ConnectPeer(ICrewTransport link)
        {
            server = link;
            serverSeen = Time.realtimeSinceStartup;
            link.Start();
            Send(link, new LanMessage { type = "hello", version = Protocol, text = localName });
        }

        private static LanSession Create(string name, int port)
        {
            End();
            LastError = null;
            var root = new GameObject("LAN session");
            DontDestroyOnLoad(root);
            var session = root.AddComponent<LanSession>();
            Instance = session;
            session.localName = CleanName(name);
            session.Port = port;
            session.previousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            return session;
        }

        public static void End()
        {
            LastError = null;
            if (!Instance) return;
            var session = Instance;
            Instance = null;
            session.Close();
            Destroy(session.gameObject);
        }

        private static string CleanName(string name)
        {
            string clean = new string((name ?? "").Where(c => !char.IsControl(c) && c != '<' && c != '>').Take(24).ToArray()).Trim();
            return string.IsNullOrEmpty(clean) ? "Diver" : clean;
        }

        private static string LocalAddresses()
        {
            try
            {
                var addresses = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(nic => nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                    .Where(entry => entry.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(entry.Address))
                    .Select(entry => entry.Address.ToString()).Distinct().ToArray();
                return addresses.Length == 0 ? "127.0.0.1" : string.Join(" / ", addresses);
            }
            catch (NetworkInformationException) { return "Check your LAN IP"; }
        }

        private void Post(Action action, LanTransport source = null)
        {
            if (stopping) { source?.Dispose(); return; }
            if (Interlocked.Increment(ref pendingCount) > 1024)
            {
                Interlocked.Decrement(ref pendingCount);
                source?.Dispose();
                return;
            }
            pending.Enqueue(action);
        }

        private LanTransport Wrap(TcpClient socket)
        {
            var transport = new LanTransport(socket, (link, json) => Post(() => Receive(link, json), link),
                link =>
                {
                    transports.TryRemove(link, out _);
                    Post(() => RemoveLink(link));
                });
            transports.TryAdd(transport, 0);
            if (stopping) transport.Dispose();
            return transport;
        }

        private void AcceptLoop()
        {
            try
            {
                while (!stopping)
                {
                    var link = Wrap(listener.AcceptTcpClient());
                    Post(() => AcceptPeer(link), link);
                }
            }
            catch (SocketException) { if (!stopping) Post(() => Fail("The LAN listener stopped.", true)); }
            catch (ObjectDisposedException) { }
        }

        private static System.Collections.IEnumerator CloseRejected(ICrewTransport link)
        {
            yield return new WaitForSecondsRealtime(.25f);
            link.Dispose();
        }

        private void Connect(string address)
        {
            try
            {
                var socket = new TcpClient();
                connectingSocket = socket;
                if (stopping) { socket.Close(); return; }
                if (!socket.ConnectAsync(address, Port).Wait(TimeSpan.FromSeconds(8)))
                {
                    socket.Close();
                    throw new TimeoutException("Connection timed out.");
                }
                var link = Wrap(socket);
                connectingSocket = null;
                Post(() => ConnectPeer(link), link);
            }
            catch (Exception exception)
            {
                connectingSocket?.Close();
                Post(() => Fail("Cannot join: " + exception.GetBaseException().Message, false));
            }
        }

        private void Update()
        {
            for (int i = 0; i < 256 && pending.TryDequeue(out var action); i++)
            {
                Interlocked.Decrement(ref pendingCount);
                if (!stopping) action();
            }
            if (stopping) return;
            steamRoom?.Pump();
            if (stopping) return;
            float now = Time.realtimeSinceStartup;
            if (Connecting && now > connectDeadline) { Fail("Connection timed out.", false); return; }
            if (IsHost)
            {
                foreach (var peer in peers.ToArray())
                    if (now - peer.seen > PeerTimeout) RemoveLink(peer.transport);
            }
            else if (Connected && now - serverSeen > PeerTimeout)
            {
                Fail("Connection to host timed out.", true);
                return;
            }
            if (Connected && now >= nextPing)
            {
                nextPing = now + 2f;
                var ping = new LanMessage { type = "ping", epoch = Epoch };
                if (IsHost) Broadcast(ping);
                else Send(server, ping);
            }
        }

        public LanMember Find(int seat) => members.Find(m => m.seat == seat);

        private static void Send(ICrewTransport link, LanMessage message) => link?.Send(JsonUtility.ToJson(message), message.type == "voice");

        private void Broadcast(LanMessage message, int except = -1)
        {
            var json = JsonUtility.ToJson(message);
            foreach (var peer in peers)
                if (peer.seat >= 0 && peer.seat != except) peer.transport.Send(json);
        }

        internal void Receive(ICrewTransport link, string json)
        {
            LanMessage message;
            try { message = JsonUtility.FromJson<LanMessage>(json); }
            catch (Exception) { link.Dispose(); return; }
            if (message == null) { link.Dispose(); return; }
            if (IsHost)
            {
                var peer = peers.Find(item => item.transport == link);
                if (peer == null) return;
                peer.seen = Time.realtimeSinceStartup;
                ReceiveFromClient(peer, message);
            }
            else if (link == server)
            {
                serverSeen = Time.realtimeSinceStartup;
                ReceiveFromHost(message);
            }
        }

        private void ReceiveFromClient(Peer peer, LanMessage message)
        {
            if (peer.seat < 0)
            {
                if (message.type != "hello" || message.version != Protocol || InPractice || members.Count >= Capacity)
                {
                    Send(peer.transport, new LanMessage { type = "reject", text = "Lobby unavailable or incompatible version." });
                    StartCoroutine(CloseRejected(peer.transport));
                    return;
                }
                int seat = Enumerable.Range(1, Capacity - 1).First(i => Find(i) == null);
                peer.seat = seat;
                members.Add(new LanMember { seat = seat, name = CleanName(message.text), ready = false });
                Send(peer.transport, new LanMessage { type = "welcome", seat = seat, epoch = Epoch, members = members.ToArray() });
                PublishRoster();
                return;
            }
            if (message.type == "ping") return;
            if (message.epoch != Epoch) return;
            var member = Find(peer.seat);
            switch (message.type)
            {
                case "ready":
                    if (!InPractice) { member.ready = message.flag; PublishRoster(); }
                    break;
                case "pose":
                    SetPose(member, message.member);
                    break;
                case "arrived":
                    if (InPractice) { member.arrived = true; PublishRoster(); }
                    break;
                case "action":
                    if (InPractice && member.arrived) ActionRequested?.Invoke(peer.seat, message);
                    break;
                case "pulse":
                    if (InPractice && member.arrived && Time.realtimeSinceStartup - peer.lastPulse > .10f)
                    {
                        peer.lastPulse = Time.realtimeSinceStartup;
                        RelayPulse(peer.seat, message);
                    }
                    break;
                case "voice":
                    if (member.positioned && (!InPractice || member.arrived))
                    {
                        float now = Time.realtimeSinceStartup;
                        peer.voiceTokens = Mathf.Min(12, peer.voiceTokens + (now - peer.lastVoiceTime) * 60);
                        peer.lastVoiceTime = now;
                        if (peer.voiceTokens >= 1)
                        {
                            peer.voiceTokens--;
                            RelayVoice(peer.seat, message.text, message.flag);
                        }
                    }
                    break;
            }
        }

        private void ReceiveFromHost(LanMessage message)
        {
            if (message.type == "reject") { Fail(message.text ?? "Lobby unavailable.", false); return; }
            if (!Connected)
            {
                if (message.type != "welcome" || message.seat <= 0 || message.seat >= Capacity) return;
                LocalSeat = message.seat;
                Epoch = message.epoch;
                Connected = true;
                Connecting = false;
                Status = "Connected to crew";
                ReadRoster(message.members);
                return;
            }
            if (message.type == "depart" && !InPractice && message.epoch > Epoch)
            {
                if (message.sector < 0 || message.sector > 6) return;
                Epoch = message.epoch;
                InPractice = true;
                Sector = message.sector;
                ClearPositions();
                Debug.Log($"[LAN] Crew departure received (sector {Sector}, seed {message.number}).");
                DiveStarted?.Invoke(message.number, Sector);
                return;
            }
            if (message.type == "return" && InPractice && message.epoch > Epoch)
            {
                Epoch = message.epoch;
                InPractice = false;
                ClearPositions();
                ReturnedToDock?.Invoke();
                return;
            }
            if (message.epoch != Epoch) return;
            switch (message.type)
            {
                case "roster": ReadRoster(message.members); break;
                case "pose": ApplyPose(Find(message.seat), message.member); break;
                case "snapshot": if (InPractice) SnapshotReceived?.Invoke(message); break;
                case "pulse": if (InPractice && message.seat != LocalSeat) PulseReceived?.Invoke(message); break;
                case "world": if (InCombat) WorldReceived?.Invoke(message); break;
                case "mechanisms": if (InCombat) MechanismsReceived?.Invoke(message); break;
                case "enemy-pulse": if (InCombat) EnemyPulseReceived?.Invoke(message); break;
                case "voice":
                    if (message.seat != LocalSeat && Find(message.seat) != null && !IsMuted(message.seat))
                        VoiceReceived?.Invoke(message.seat, message.text, message.flag);
                    break;
            }
        }

        private void ReadRoster(LanMember[] roster)
        {
            if (roster == null || roster.Length > Capacity) return;
            members.Clear();
            foreach (var member in roster)
                if (member != null && member.seat >= 0 && member.seat < Capacity && Find(member.seat) == null)
                    members.Add(member);
            muted.RemoveWhere(seat => Find(seat) == null);
            RosterChanged?.Invoke();
        }

        private void PublishRoster()
        {
            Broadcast(new LanMessage { type = "roster", epoch = Epoch, members = members.ToArray() });
            RosterChanged?.Invoke();
        }

        public void SetReady(bool ready)
        {
            if (!Connected || InPractice) return;
            if (IsHost)
            {
                Find(LocalSeat).ready = ready;
                PublishRoster();
            }
            else Send(server, new LanMessage { type = "ready", epoch = Epoch, flag = ready });
        }

        public void StartPractice(int seed) => StartDive(seed, 0);

        public void StartDive(int seed, int sector)
        {
            if (!CanDepart || sector < 0 || sector > 6) return;
            Epoch++;
            InPractice = true;
            steamRoom?.SetJoinable(false);
            Sector = sector;
            ClearPositions();
            Debug.Log($"[LAN] Starting crew dive (sector {sector}, seed {seed}, {members.Count} divers).");
            Broadcast(new LanMessage { type = "depart", epoch = Epoch, number = seed, sector = sector });
            PublishRoster();
            DiveStarted?.Invoke(seed, sector);
        }

        public void Arrive()
        {
            if (!Connected || !InPractice) return;
            Debug.Log($"[LAN] Diver {LocalSeat + 1} arrived in practice.");
            if (IsHost) { Find(LocalSeat).arrived = true; PublishRoster(); }
            else Send(server, new LanMessage { type = "arrived", epoch = Epoch });
        }

        public void ReturnToDock()
        {
            if (!IsHost || !InPractice) return;
            Epoch++;
            InPractice = false;
            steamRoom?.SetJoinable(true);
            ClearPositions();
            foreach (var member in members) member.ready = member.seat == 0;
            Broadcast(new LanMessage { type = "return", epoch = Epoch });
            PublishRoster();
            ReturnedToDock?.Invoke();
        }

        private void ClearPositions()
        {
            foreach (var member in members)
            {
                member.arrived = false;
                member.positioned = false;
            }
        }

        public void PublishPose(LanMember pose)
        {
            if (!Connected) return;
            if (IsHost) SetPose(Find(LocalSeat), pose);
            else if (ApplyPose(Find(LocalSeat), pose))
                Send(server, new LanMessage { type = "pose", epoch = Epoch, member = pose });
        }

        private void SetPose(LanMember member, LanMember pose)
        {
            if (!ApplyPose(member, pose)) return;
            if (InCombat && CombatPosition?.Invoke(member.seat) is Vector3 position) member.position = position;
            Broadcast(new LanMessage { type = "pose", seat = member.seat, epoch = Epoch, member = member }, member.seat);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool ApplyPose(LanMember member, LanMember pose)
        {
            if (member == null || pose == null || !Finite(pose.position.x) || !Finite(pose.position.y) ||
                !Finite(pose.position.z) || pose.position.sqrMagnitude > 16000000f || !Finite(pose.yaw) || !Finite(pose.pitch))
                return false;
            member.position = pose.position;
            member.positioned = true;
            member.yaw = pose.yaw % 360;
            member.pitch = Mathf.Clamp(pose.pitch, -85, 85);
            member.crouched = pose.crouched;
            member.emote = Mathf.Clamp(pose.emote, 0, 7);
            member.tablet = pose.tablet;
            member.fabric = SafeColor(pose.fabric);
            member.trim = SafeColor(pose.trim);
            return true;
        }

        private static Color SafeColor(Color color) => new(
            Finite(color.r) ? Mathf.Clamp01(color.r) : .6f,
            Finite(color.g) ? Mathf.Clamp01(color.g) : .6f,
            Finite(color.b) ? Mathf.Clamp01(color.b) : .6f, 1);

        public void RequestAction(string action, int item = -1, int argument = 0)
        {
            if (!Connected || !InPractice) return;
            var message = new LanMessage { type = "action", epoch = Epoch, text = action, number = item, argument = argument };
            if (IsHost) ActionRequested?.Invoke(LocalSeat, message);
            else Send(server, message);
        }

        public void PublishSnapshot(string json)
        {
            if (IsHost && InPractice) Broadcast(new LanMessage { type = "snapshot", epoch = Epoch, text = json });
        }

        public void PublishPulse(int type, float radius, float intensity, bool crouch, Vector3 position)
        {
            if (!Connected || !InPractice) return;
            var message = new LanMessage { type = "pulse", epoch = Epoch, number = type, radius = radius, intensity = intensity, flag = crouch, position = position };
            if (IsHost) RelayPulse(LocalSeat, message);
            else Send(server, message);
        }

        public bool IsMuted(int seat) => muted.Contains(seat);

        public void SetMuted(int seat, bool value)
        {
            if (seat == LocalSeat || Find(seat) == null) return;
            if (value) muted.Add(seat);
            else muted.Remove(seat);
            VoiceMuteChanged?.Invoke(seat);
        }

        /// <summary>A radio frame reaches every diver at any range; plain speech only those within 25 m.</summary>
        public void PublishVoice(string packet, bool radio = false)
        {
            if (!Connected || packet == null || packet.Length != VoiceFrameCodec.EncodedLength) return;
            if (IsHost) RelayVoice(LocalSeat, packet, radio);
            else Send(server, new LanMessage { type = "voice", epoch = Epoch, text = packet, flag = radio });
        }

        private void RelayVoice(int seat, string packet, bool radio)
        {
            var sender = Find(seat);
            if (sender == null || !sender.positioned || (InPractice && !sender.arrived) ||
                !VoiceFrameCodec.TryDecode(packet, out _)) return;
            var message = new LanMessage { type = "voice", epoch = Epoch, seat = seat, text = packet, flag = radio };
            foreach (var peer in peers)
            {
                var receiver = Find(peer.seat);
                if (receiver == null || receiver.seat == seat || !receiver.positioned ||
                    (InPractice && !receiver.arrived) || !radio && Vector3.Distance(receiver.position, sender.position) > 25f) continue;
                Send(peer.transport, message);
            }
            var local = Find(LocalSeat);
            if (seat != LocalSeat && local != null && local.positioned && !IsMuted(seat) &&
                (radio || Vector3.Distance(local.position, sender.position) <= 25f))
                VoiceReceived?.Invoke(seat, packet, radio);
        }

        private void RelayPulse(int seat, LanMessage message)
        {
            if (!Finite(message.radius) || !Finite(message.intensity) ||
                !(message.number is 1 or 2 or 3 or 4 or 7 or 8)) return;
            var member = Find(seat);
            if (member == null || !member.positioned || !Finite(message.position.x) || !Finite(message.position.y) ||
                !Finite(message.position.z) || Vector3.Distance(member.position, message.position) > (message.number == 8 ? 38f : 5f)) return;
            message.seat = seat;
            message.epoch = Epoch;
            message.radius = Mathf.Clamp(message.radius, .1f, 30f);
            message.intensity = Mathf.Clamp(message.intensity, 0, 1.5f);
            Broadcast(message, seat);
            if (seat != LocalSeat) PulseReceived?.Invoke(message);
        }

        public void PublishWorld(string json)
        {
            if (IsHost && InCombat) Broadcast(new LanMessage { type = "world", epoch = Epoch, text = json });
        }

        public void PublishMechanisms(string json)
        {
            if (IsHost && InCombat) Broadcast(new LanMessage { type = "mechanisms", epoch = Epoch, text = json });
        }

        public void PublishEnemyPulse(int index, Vector3 position, float radius, float intensity, bool listening,
            int soundType, int cue)
        {
            if (IsHost && InCombat)
                Broadcast(new LanMessage { type = "enemy-pulse", epoch = Epoch, number = index,
                    position = position, radius = radius, intensity = intensity, flag = listening,
                    argument = soundType, seat = cue });
        }

        internal void RemoveLink(ICrewTransport link)
        {
            if (IsHost)
            {
                var peer = peers.Find(item => item.transport == link);
                if (peer == null) return;
                peers.Remove(peer);
                if (peer.seat >= 0) members.RemoveAll(member => member.seat == peer.seat);
                muted.Remove(peer.seat);
                link.Dispose();
                PublishRoster();
            }
            else if (link == server) Fail("Disconnected from host.", Connected);
        }

        private void Fail(string reason, bool returnToMenu)
        {
            Status = LastError = reason;
            Connected = Connecting = false;
            Close();
            if (returnToMenu && SceneManager.GetActiveScene().name != "MainMenu")
            {
                Time.timeScale = 1f;
                SceneManager.LoadScene("MainMenu");
            }
        }

        private void Close()
        {
            if (stopping) return;
            stopping = true;
            Application.runInBackground = previousRunInBackground;
            listener?.Stop();
            connectingSocket?.Close();
            steamRoom?.Dispose();
            foreach (var transport in transports.Keys) transport.Dispose();
            peers.Clear();
            server?.Dispose();
            Connected = Connecting = false;
        }

        private void OnDestroy()
        {
            Close();
            if (Instance == this) Instance = null;
        }
    }
}
