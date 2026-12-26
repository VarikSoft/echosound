using System;
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Steamworks;
using UnityEngine;
#endif

namespace EchoSound.Networking
{
    internal sealed class SteamCrewRoom : IDisposable
    {
        private readonly LanSession session;
        public ulong LobbyCode { get; private set; }

        internal SteamCrewRoom(LanSession session) => this.session = session;

        internal void Open(bool host, ulong code)
        {
            string problem = SteamCrewRuntime.OpenLobby(this, host, code);
            if (problem != null) session.SteamFailed(problem);
        }

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
        private const string ProtocolKey = "echosound_protocol";
        private const string HostKey = "echosound_host";
        private const int VirtualPort = 0;
        private CSteamID lobby, hostId;
        private HSteamListenSocket listener = HSteamListenSocket.Invalid;
        private Callback<SteamNetConnectionStatusChangedCallback_t> statusChanged;
        private readonly Dictionary<HSteamNetConnection, Link> links = new();
        private readonly IntPtr[] incoming = new IntPtr[32];
        private float nextMembershipCheck;
        private bool disposed;

        internal void LobbyReady(ulong lobbyCode, string failure)
        {
            if (lobbyCode == 0) { session.SteamFailed(failure); return; }
            lobby = new CSteamID(lobbyCode);
            LobbyCode = lobbyCode;
            hostId = SteamMatchmaking.GetLobbyOwner(lobby);
            statusChanged = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionStatus);
            if (session.IsHost)
            {
                if (hostId != SteamUser.GetSteamID())
                {
                    session.SteamFailed("Steam could not assign the crew host.");
                    return;
                }
                listener = SteamNetworkingSockets.CreateListenSocketP2P(VirtualPort, 0, null);
                if (listener == HSteamListenSocket.Invalid ||
                    !SteamMatchmaking.SetLobbyData(lobby, HostKey, hostId.m_SteamID.ToString()) ||
                    !SteamMatchmaking.SetLobbyData(lobby, ProtocolKey, LanSession.Protocol.ToString()))
                {
                    session.SteamFailed("Steam could not start the crew relay.");
                    return;
                }
                session.SteamHostReady();
                return;
            }
            if (!hostId.IsValid() || hostId == SteamUser.GetSteamID() ||
                SteamMatchmaking.GetLobbyData(lobby, ProtocolKey) != LanSession.Protocol.ToString() ||
                SteamMatchmaking.GetLobbyData(lobby, HostKey) != hostId.m_SteamID.ToString())
            {
                session.SteamFailed("This Steam lobby is no longer hosted or uses a different game version.");
                return;
            }

            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(hostId);
            var connection = SteamNetworkingSockets.ConnectP2P(ref identity, VirtualPort, 0, null);
            if (connection == HSteamNetConnection.Invalid)
            {
                session.SteamFailed("Steam could not connect to the host relay.");
                return;
            }
            links.Add(connection, new Link(this, connection, hostId));
        }

        private bool IsLobbyMember(CSteamID steamId)
        {
            int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
            for (int i = 0; i < count; i++)
                if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, i) == steamId) return true;
            return false;
        }

        private void OnConnectionStatus(SteamNetConnectionStatusChangedCallback_t change)
        {
            if (disposed) return;
            var connection = change.m_hConn;
            links.TryGetValue(connection, out var link);
            switch (change.m_info.m_eState)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
                    if (listener == HSteamListenSocket.Invalid || change.m_info.m_hListenSocket != listener || link != null) return;
                    var identity = change.m_info.m_identityRemote;
                    CSteamID steamId = identity.GetSteamID();
                    if (session.InPractice || links.Count >= LanSession.Capacity - 1 || !steamId.IsValid() ||
                        !IsLobbyMember(steamId) || links.Values.Any(other => other.Remote == steamId) ||
                        SteamNetworkingSockets.AcceptConnection(connection) != EResult.k_EResultOK)
                    {
                        SteamNetworkingSockets.CloseConnection(connection, 0, "Crew unavailable", false);
                        return;
                    }
                    links.Add(connection, new Link(this, connection, steamId));
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    if (link == null || link.Active) return;
                    if (session.IsHost) session.AcceptPeer(link);
                    else session.ConnectPeer(link);
                    break;

                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    if (link != null) Lost(link);
                    break;
            }
        }

        internal void Pump()
        {
            if (disposed || LobbyCode == 0) return;
            bool checkMembership = Time.unscaledTime >= nextMembershipCheck;
            if (checkMembership)
            {
                nextMembershipCheck = Time.unscaledTime + 2f;
                if (SteamMatchmaking.GetLobbyOwner(lobby) != hostId)
                {
                    session.SteamFailed("The Steam crew host left the lobby.");
                    return;
                }
            }

            foreach (var link in links.Values.ToArray())
            {
                if (disposed || !link.Active || link.Closed) continue;
                if (link.FailedSend || (checkMembership && session.IsHost && !IsLobbyMember(link.Remote)))
                {
                    Lost(link);
                    continue;
                }
                int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(link.Handle, incoming, incoming.Length);
                if (count < 0) { Lost(link); continue; }
                for (int i = 0; i < count; i++)
                {
                    IntPtr message = incoming[i];
                    try
                    {
                        if (link.Closed) continue;
                        var packet = SteamNetworkingMessage_t.FromIntPtr(message);
                        if (packet.m_cbSize <= 0 || packet.m_cbSize > LanTransport.MaxFrame)
                        {
                            Lost(link);
                            continue;
                        }
                        Marshal.Copy(packet.m_pData, link.Buffer, 0, packet.m_cbSize);
                        session.Receive(link, Encoding.UTF8.GetString(link.Buffer, 0, packet.m_cbSize));
                    }
                    finally { SteamNetworkingMessage_t.Release(message); }
                }
            }
        }

        private void Lost(Link link)
        {
            bool connected = link.Active;
            link.Dispose();
            if (!session.IsHost && !connected) session.SteamFailed("The host relay did not accept the connection. Check that the crew is in the dock.");
        }

        internal bool OpenInvite()
        {
            if (disposed || LobbyCode == 0 || session.InPractice || !SteamUtils.IsOverlayEnabled()) return false;
            SteamFriends.ActivateGameOverlayInviteDialog(lobby);
            return true;
        }

        internal void SetJoinable(bool joinable)
        {
            if (!disposed && session.IsHost && LobbyCode != 0) SteamMatchmaking.SetLobbyJoinable(lobby, joinable);
        }

        public void Dispose()
        {
            if (disposed) return;
            SetJoinable(false);
            disposed = true;
            SteamCrewRuntime.Abandon(this);
            statusChanged?.Dispose();
            foreach (var link in links.Values.ToArray()) link.Dispose();
            if (listener != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(listener);
            if (LobbyCode != 0) SteamMatchmaking.LeaveLobby(lobby);
            LobbyCode = 0;
        }

        private sealed class Link : ICrewTransport
        {
            private readonly SteamCrewRoom room;
            public readonly HSteamNetConnection Handle;
            public readonly CSteamID Remote;
            public readonly byte[] Buffer = new byte[LanTransport.MaxFrame];
            public bool Active { get; private set; }
            public bool Closed { get; private set; }
            private bool failedSend;

            internal Link(SteamCrewRoom room, HSteamNetConnection handle, CSteamID remote)
            {
                this.room = room;
                Handle = handle;
                Remote = remote;
            }

            public void Start() => Active = true;

            public void Send(string json, bool transient = false)
            {
                if (Closed || failedSend) return;
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                if (bytes.Length == 0 || bytes.Length > LanTransport.MaxFrame) return;
                var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                EResult result;
                try
                {
                    int flags = transient ? Constants.k_nSteamNetworkingSend_UnreliableNoDelay
                        : Constants.k_nSteamNetworkingSend_ReliableNoNagle;
                    result = SteamNetworkingSockets.SendMessageToConnection(Handle, pinned.AddrOfPinnedObject(),
                        (uint)bytes.Length, flags, out _);
                }
                finally { pinned.Free(); }
                if (result == EResult.k_EResultOK || transient &&
                    (result == EResult.k_EResultIgnored || result == EResult.k_EResultLimitExceeded)) return;
                // Wait for Pump so a disconnect cannot mutate the session roster during a broadcast.
                failedSend = true;
            }

            internal bool FailedSend => failedSend;

            public void Dispose()
            {
                if (Closed) return;
                Closed = true;
                room.links.Remove(Handle);
                SteamNetworkingSockets.CloseConnection(Handle, 0, null, false);
                room.session.QueueTransportClosed(this);
            }
        }
#else
        internal void Pump() { }
        internal bool OpenInvite() => false;
        internal void SetJoinable(bool joinable) { }
        public void Dispose() => SteamCrewRuntime.Abandon(this);
#endif
    }
}
