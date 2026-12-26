using System;
using UnityEngine;
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
using Steamworks;
#endif

namespace EchoSound.Networking
{
    [DefaultExecutionOrder(-500)]
    public sealed class SteamCrewRuntime : MonoBehaviour
    {
        private static SteamCrewRuntime instance;
        private ulong requestedLobby;
        private string unavailable = "Launch EchoSound from Steam to play online.";
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
        private bool initialized;
        private Callback<GameLobbyJoinRequested_t> invite;
        private CallResult<LobbyCreated_t> creating;
        private CallResult<LobbyEnter_t> entering;
        private SteamCrewRoom requester;
        private bool lobbyRequestPending;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            var runtime = GetOrCreate();
            runtime.TryInitialize();
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out ulong lobby) && lobby != 0)
                    runtime.requestedLobby = lobby;
        }

        private static SteamCrewRuntime GetOrCreate()
        {
            if (instance) return instance;
            var root = new GameObject("Steam crew");
            DontDestroyOnLoad(root);
            instance = root.AddComponent<SteamCrewRuntime>();
            return instance;
        }

        public static bool TakeLobbyRequest(out ulong lobby)
        {
            lobby = instance ? instance.requestedLobby : 0;
            if (lobby == 0) return false;
            instance.requestedLobby = 0;
            return true;
        }

        private bool TryInitialize()
        {
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
            if (initialized) return true;
            try
            {
                var result = SteamAPI.InitEx(out string detail);
                if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
                {
                    if (!string.IsNullOrEmpty(detail)) Debug.Log($"Steam unavailable: {detail}");
                    return false;
                }
                invite = Callback<GameLobbyJoinRequested_t>.Create(request => requestedLobby = request.m_steamIDLobby.m_SteamID);
                creating = CallResult<LobbyCreated_t>.Create(OnCreated);
                entering = CallResult<LobbyEnter_t>.Create(OnEntered);
                SteamNetworkingUtils.InitRelayNetworkAccess();
                initialized = true;
                return true;
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                unavailable = "Steamworks runtime is missing or incompatible with this build.";
                Debug.LogWarning(exception.Message);
            }
#endif
            return false;
        }

        internal static string OpenLobby(SteamCrewRoom room, bool host, ulong code)
        {
            var runtime = GetOrCreate();
            if (!runtime.TryInitialize()) return runtime.unavailable;
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
            if (!SteamUser.BLoggedOn()) return "Steam is offline. Sign in to join a crew.";
            if (runtime.lobbyRequestPending) return "Wait for the previous Steam room request to finish.";
            var lobby = new CSteamID(code);
            if (!host && (!lobby.IsValid() || !lobby.IsLobby())) return "Enter a valid Steam lobby code.";
            var call = host
                ? SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, LanSession.Capacity)
                : SteamMatchmaking.JoinLobby(lobby);
            if (call == SteamAPICall_t.Invalid) return "Steam could not start the lobby request.";
            runtime.requester = room;
            runtime.lobbyRequestPending = true;
            if (host) runtime.creating.Set(call);
            else runtime.entering.Set(call);
            return null;
#else
            return runtime.unavailable;
#endif
        }

        internal static void Abandon(SteamCrewRoom room)
        {
#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
            if (instance && instance.requester == room) instance.requester = null;
#endif
        }

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
        private void OnCreated(LobbyCreated_t result, bool ioFailure)
        {
            bool success = !ioFailure && result.m_eResult == EResult.k_EResultOK;
            FinishRequest(success ? result.m_ulSteamIDLobby : 0,
                ioFailure ? "Steam did not respond." : $"Steam could not create the lobby ({result.m_eResult}).");
        }

        private void OnEntered(LobbyEnter_t result, bool ioFailure)
        {
            var response = (EChatRoomEnterResponse)result.m_EChatRoomEnterResponse;
            bool success = !ioFailure && response == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
            FinishRequest(success ? result.m_ulSteamIDLobby : 0,
                ioFailure ? "Steam did not respond." : $"Steam could not join the lobby ({response}).");
        }

        private void FinishRequest(ulong lobby, string problem)
        {
            var room = requester;
            requester = null;
            lobbyRequestPending = false;
            if (room != null) room.LobbyReady(lobby, problem);
            else if (lobby != 0) SteamMatchmaking.LeaveLobby(new CSteamID(lobby));
        }

        private void Update()
        {
            if (initialized) SteamAPI.RunCallbacks();
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            LanSession.End();
            if (initialized)
            {
                invite.Dispose();
                creating.Dispose();
                entering.Dispose();
                SteamAPI.Shutdown();
            }
            instance = null;
        }
#endif
    }
}
