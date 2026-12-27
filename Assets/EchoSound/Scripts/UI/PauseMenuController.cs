using EchoSound.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.UI
{
    [RequireComponent(typeof(UIDocument))]
    [AddComponentMenu("EchoSound/UI/Pause Menu Controller")]
    public sealed class PauseMenuController : MonoBehaviour
    {
        public string mainMenuSceneName = "MainMenu";
        [SerializeField] private AudioSource buttonSound;
        public HealthComponent health;
        public bool IsPaused { get; private set; }

        private VisualElement pause, menu, options, confirm, page;
        private SettingsMenuUI settings;
        private Button resume, preferences, leave;
        private FirstPersonPlayer player;

        private void Awake()
        {
            if (health == null) health = GetComponentInParent<HealthComponent>();
            player = GetComponentInParent<FirstPersonPlayer>();
        }

        private void OnEnable()
        {
            var panel = GetComponent<UIDocument>().rootVisualElement.Q("pause");
            if (panel == pause) return;
            pause = panel;
            if (buttonSound != null)
                pause.Query<Button>().ForEach(button => button.clicked += buttonSound.Play);
            menu = pause.Q("paused");
            options = pause.Q("options");
            confirm = pause.Q("confirm");
            resume = menu.Q<Button>("resume");
            preferences = menu.Q<Button>("settings");
            leave = menu.Q<Button>("leave");
            resume.clicked += () => SetPaused(false);
            preferences.clicked += () =>
            {
                settings ??= new SettingsMenuUI(options, Back, value => { if (player) player.SetSensitivity(value); });
                Show(options);
                settings.Open();
            };
            leave.clicked += () =>
            {
                Show(confirm);
                confirm.Q<Button>("cancel").Focus();
            };
            confirm.Q<Button>("cancel").clicked += Back;
            confirm.Q<Button>("accept").clicked += LeaveToMainMenu;
            settings = null;
        }

        private void Update()
        {
            if (health != null && !health.IsAlive)
            {
                if (IsPaused) SetPaused(false);
                return;
            }
            if (!Input.GetKeyDown(KeyCode.Escape)) return;
            if (IsPaused && page != menu) Back();
            else SetPaused(!IsPaused);
        }

        private void Show(VisualElement next)
        {
            if (page == options) PlayerPrefs.Save();
            page?.AddToClassList("hidden");
            page = next;
            page.RemoveFromClassList("hidden");
        }

        private void Back()
        {
            Button focus = page == options ? preferences : leave;
            Show(menu);
            focus.Focus();
        }

        public void SetPaused(bool paused)
        {
            IsPaused = paused;
            Time.timeScale = paused && !(EchoSound.Networking.LanSession.Instance && EchoSound.Networking.LanSession.Instance.Connected) ? 0f : 1f;
            Cursor.lockState = paused ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = paused;
            pause.EnableInClassList("hidden", !paused);
            Show(menu);
            if (paused) resume.Focus();
            else resume.Blur();
        }

        public void LeaveToMainMenu()
        {
            EchoSound.Networking.LanSession.End();
            IsPaused = false;
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(mainMenuSceneName);
        }

        private void OnDisable()
        {
            if (!IsPaused) return;
            if (page == options) PlayerPrefs.Save();
            pause?.AddToClassList("hidden");
            Time.timeScale = 1f;
            IsPaused = false;
        }
    }
}
