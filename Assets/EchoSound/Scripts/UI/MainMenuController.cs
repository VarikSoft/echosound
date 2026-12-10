using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoSound.UI
{
    /// <summary>
    /// Simple Main Menu controller allowing the player to start/restart the level,
    /// adjust audio and mouse settings, or quit the application.
    /// </summary>
    [AddComponentMenu("EchoSound/UI/Main Menu Controller")]
    public sealed class MainMenuController : MonoBehaviour
    {
        [Header("Scene Navigation")]
        [Tooltip("Name of the gameplay level scene to load when Start Level is clicked.")]
        public string levelSceneName = "GenerationTest";
        [SerializeField] private string monsterLabSceneName = "MonsterLab";

        private enum MenuView
        {
            Main,
            BunkerMap,
            Settings
        }

        private MenuView currentView = MenuView.Main;
        private GUIStyle selectedBadgeStyle;

        private void Start()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void OnGUI()
        {
            SettingsMenuUI.EnsureStyles();
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), SettingsMenuUI.BackdropTex);

            if (currentView == MenuView.BunkerMap)
            {
                float mapW = 500f;
                float mapH = 470f;
                Rect mapRect = new Rect((Screen.width - mapW) * 0.5f, (Screen.height - mapH) * 0.5f, mapW, mapH);
                BunkerLevelMapUI.DrawBunkerMapPanel(mapRect, LoadSelectedLevel, () => currentView = MenuView.Main);
                return;
            }

            if (currentView == MenuView.Settings)
            {
                float setW = 420f;
                float setH = 340f;
                Rect setRect = new Rect((Screen.width - setW) * 0.5f, (Screen.height - setH) * 0.5f, setW, setH);
                SettingsMenuUI.DrawSettingsPanel(setRect, () => currentView = MenuView.Main);
                return;
            }

            float width = 360f;
            bool hasMonsterLab = Application.CanStreamedLevelBeLoaded(monsterLabSceneName);
            float height = hasMonsterLab ? 390f : 340f;
            Rect panelRect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

            GUI.DrawTexture(panelRect, SettingsMenuUI.PanelBg);
            GUILayout.BeginArea(new Rect(panelRect.x + 28f, panelRect.y + 22f, panelRect.width - 56f, panelRect.height - 44f));

            GUILayout.Label("ECHOSOUND", SettingsMenuUI.TitleStyle, GUILayout.Height(42f));

            if (selectedBadgeStyle == null)
            {
                selectedBadgeStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter
                };
                selectedBadgeStyle.normal.textColor = new Color(0.75f, 0.85f, 0.95f);
            }
            var tier = BunkerLevelMapUI.SelectedTier;
            GUILayout.Label($"Sector: {tier.Code} — {tier.Name} ({tier.Difficulty})", selectedBadgeStyle, GUILayout.Height(22f));
            GUILayout.Space(12f);

            if (GUILayout.Button("Start Level", SettingsMenuUI.ButtonStyle, GUILayout.Height(42f)))
            {
                LoadSelectedLevel();
            }

            GUILayout.Space(10f);
            if (GUILayout.Button("Bunker Map", SettingsMenuUI.ButtonStyle, GUILayout.Height(40f)))
            {
                currentView = MenuView.BunkerMap;
            }

            if (hasMonsterLab)
            {
                GUILayout.Space(10f);
                if (GUILayout.Button("Monster Lab", SettingsMenuUI.ButtonStyle, GUILayout.Height(40f)))
                    LoadMonsterLab();
            }

            GUILayout.Space(10f);
            if (GUILayout.Button("Settings", SettingsMenuUI.ButtonStyle, GUILayout.Height(40f)))
            {
                currentView = MenuView.Settings;
            }

            GUILayout.Space(10f);
            if (GUILayout.Button("Quit", SettingsMenuUI.ButtonStyle, GUILayout.Height(40f)))
            {
                QuitApplication();
            }

            GUILayout.EndArea();
        }

        private void LoadSelectedLevel()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(levelSceneName);
        }

        private void LoadMonsterLab()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(monsterLabSceneName);
        }

        private static void QuitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
