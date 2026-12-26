using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using EchoSound.Networking;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.UI
{
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("EchoSound/UI/Main Menu Controller")]
    public sealed class MainMenuController : MonoBehaviour
    {
        public string levelSceneName = "GenerationTest";
        [SerializeField] private string monsterLabSceneName = "MonsterLab";
        [SerializeField] private AudioSource buttonSound;

        private VisualElement root, home, sectors, options, confirm, loading, current, progress;
        private Button returnTo;
        private AsyncOperation sceneLoad;
        private SettingsMenuUI settings;
        private BunkerLevelMapUI map;
        private VisualElement lan;
        private TextField lanName, lanAddress, lanPort, steamCode;
        private Label lanStatus;
        private Button lanHost, lanJoin, steamMode, lanMode;
        private bool useSteam = true;

        private void OnEnable()
        {
            RuntimePanelInput.Ensure(gameObject);
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            var document = GetComponent<UIDocument>().rootVisualElement;
            if (document != root)
            {
                root = document;
                if (buttonSound != null)
                    root.Query<Button>().ForEach(button => button.clicked += buttonSound.Play);
                home = root.Q("home");
                sectors = root.Q("sectors");
                options = root.Q("options");
                confirm = root.Q("confirm");
                loading = root.Q("loading");
                progress = loading.Q("load-progress");
                map = new BunkerLevelMapUI(sectors, home);
                settings = new SettingsMenuUI(options, Back);
                lan = root.Q("lan-page");
                lanName = lan.Q<TextField>("lan-name");
                lanAddress = lan.Q<TextField>("lan-address");
                lanPort = lan.Q<TextField>("lan-port");
                lanStatus = lan.Q<Label>("lan-status");
                lanHost = lan.Q<Button>("lan-host");
                lanJoin = lan.Q<Button>("lan-join");
                steamCode = lan.Q<TextField>("steam-code");
                steamMode = lan.Q<Button>("steam-mode");
                lanMode = lan.Q<Button>("lan-mode");
                steamMode.clicked += () => SelectConnection(true);
                lanMode.clicked += () => SelectConnection(false);
                lanName.value = PlayerPrefs.GetString("EchoSound_DiverName", "Diver");
                lanAddress.value = "127.0.0.1";
                lanPort.value = LanSession.DefaultPort.ToString();
                lanHost.clicked += () => Connect(true);
                lanJoin.clicked += () => Connect(false);
                lan.Q<Button>("lan-back").clicked += Back;

                home.Q<Button>("play").clicked += Enter;
                home.Q<Button>("lan").clicked += () => Open(lan, "lan");
                home.Q<Button>("map").clicked += () => Open(sectors, "map");
                home.Q<Button>("settings").clicked += () => Open(options, "settings");
                home.Q<Button>("quit").clicked += () => Open(confirm, "quit");
                var lab = home.Q<Button>("lab");
                lab.EnableInClassList("hidden", !Application.CanStreamedLevelBeLoaded(monsterLabSceneName));
                lab.clicked += () => Load(monsterLabSceneName);
                sectors.Q<Button>("back").clicked += Back;
                sectors.Q<Button>("enter").clicked += Enter;
                confirm.Q<Button>("cancel").clicked += Back;
                confirm.Q<Button>("accept").clicked += Quit;
            }
            returnTo = home.Q<Button>("play");
            home.Q<Label>("balance").text = $"{SalvageAccount.Balance:N0} cr";
            Back();
            if (!string.IsNullOrEmpty(LanSession.LastError))
            {
                SelectConnection(LanSession.Instance && LanSession.Instance.UsesSteam);
                Open(lan, "lan");
                lanStatus.text = LanSession.LastError;
            }
        }

        private void Update()
        {
            if (sceneLoad != null)
            {
                progress.style.width = Length.Percent(sceneLoad.progress * 100f);
                return;
            }
            if (SteamCrewRuntime.TakeLobbyRequest(out ulong lobbyCode))
            {
                SelectConnection(true);
                if (current != lan)
                {
                    current?.AddToClassList("hidden");
                    Open(lan, "lan");
                }
                steamCode.value = lobbyCode.ToString();
                Connect(false);
            }
            if (current == lan && LanSession.Instance)
            {
                var session = LanSession.Instance;
                lanStatus.text = session.Status;
                lanHost.SetEnabled(!session.Connecting);
                lanJoin.SetEnabled(!session.Connecting);
                steamMode.SetEnabled(!session.Connecting && !useSteam);
                lanMode.SetEnabled(!session.Connecting && useSteam);
                if (session.Connected) { Load(levelSceneName); return; }
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (current == home) Open(confirm, "quit");
                else Back();
            }
        }

        private void Open(VisualElement page, string source)
        {
            returnTo = home.Q<Button>(source);
            home.AddToClassList("hidden");
            current = page;
            page.RemoveFromClassList("hidden");
            if (page == sectors) map.FocusSelection();
            else if (page == options) settings.Open();
            else if (page == lan) lanName.Focus();
            else confirm.Q<Button>("cancel").Focus();
        }

        private void Back()
        {
            if (current == options) PlayerPrefs.Save();
            if (current == lan && sceneLoad == null)
            {
                LanSession.End();
                lanHost.SetEnabled(true);
                lanJoin.SetEnabled(true);
                SelectConnection(useSteam);
            }
            current?.AddToClassList("hidden");
            current = home;
            home.RemoveFromClassList("hidden");
            returnTo.Focus();
        }

        private void Enter()
        {
            LanSession.End();
            Load(levelSceneName);
        }

        private void Connect(bool host)
        {
            LanSession.End();
            if (useSteam)
            {
                ulong lobby = 0;
                if (!host && (!ulong.TryParse(steamCode.value.Trim(), out lobby) || lobby == 0))
                {
                    lanStatus.text = "Enter the Steam lobby code or accept a Steam invitation.";
                    return;
                }
                SaveDiverName();
                lanStatus.text = LanSession.OpenSteam(lanName.value, host, lobby).Status;
                return;
            }
            if (!int.TryParse(lanPort.value, out int port) || port < 1024 || port > 65535)
            {
                lanStatus.text = "Enter a port from 1024 to 65535.";
                return;
            }
            string address = lanAddress.value.Trim();
            if (!host && string.IsNullOrWhiteSpace(address))
            {
                lanStatus.text = "Enter the host's IP address.";
                return;
            }
            SaveDiverName();
            var session = host ? LanSession.Host(lanName.value, port) : LanSession.Join(lanName.value, address, port);
            lanStatus.text = session.Status;
        }

        private void SaveDiverName()
        {
            PlayerPrefs.SetString("EchoSound_DiverName", lanName.value);
            PlayerPrefs.Save();
        }

        private void SelectConnection(bool steam)
        {
            useSteam = steam;
            lan.Q("steam-fields").EnableInClassList("hidden", !steam);
            lan.Q("lan-fields").EnableInClassList("hidden", steam);
            steamMode.SetEnabled(!steam);
            lanMode.SetEnabled(steam);
            lanStatus.text = "";
            if (current == lan && LanSession.Instance && !LanSession.Instance.Connected && !LanSession.Instance.Connecting)
                LanSession.End();
        }

        private void Load(string scene)
        {
            if (sceneLoad != null) return;
            current.AddToClassList("hidden");
            loading.RemoveFromClassList("hidden");
            progress.style.width = Length.Percent(0);
            sceneLoad = SceneManager.LoadSceneAsync(scene);
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
