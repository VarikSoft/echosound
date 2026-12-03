using System;
using UnityEngine;

namespace EchoSound.UI
{
    /// <summary>
    /// Visual vertical bunker level map for selecting difficulty/depth tiers on the Main Menu.
    /// Tiers progress top-to-bottom from small/easy (green) to massive/extreme (black).
    /// Selection-only UI; level generation scaling will hook into SelectedLevelIndex later.
    /// </summary>
    public static class BunkerLevelMapUI
    {
        public const string SelectedLevelPrefsKey = "EchoSound_SelectedBunkerLevel";

        public readonly struct BunkerTier
        {
            public readonly string Code;
            public readonly string Name;
            public readonly string Depth;
            public readonly string Difficulty;
            public readonly Color Color;
            public readonly Color TextColor;
            public readonly float Width;
            public readonly float Height;

            public BunkerTier(string code, string name, string depth, string difficulty, Color color, Color textColor, float width, float height)
            {
                Code = code;
                Name = name;
                Depth = depth;
                Difficulty = difficulty;
                Color = color;
                TextColor = textColor;
                Width = width;
                Height = height;
            }
        }

        public static readonly BunkerTier[] Tiers =
        {
            new BunkerTier("B1", "Surface Access",    "-10m",  "Small  |  Easy",      new Color(0.18f, 0.72f, 0.34f), Color.white,                  230f, 34f),
            new BunkerTier("B2", "Storage Wing",      "-25m",  "Small+  |  Guarded",  new Color(0.88f, 0.76f, 0.16f), new Color(0.1f, 0.1f, 0.1f), 270f, 38f),
            new BunkerTier("B3", "Generator Deck",    "-45m",  "Medium  |  Tense",    new Color(0.92f, 0.46f, 0.12f), Color.white,                  310f, 42f),
            new BunkerTier("B4", "Containment Block", "-70m",  "Large  |  Dangerous", new Color(0.82f, 0.18f, 0.18f), Color.white,                  350f, 46f),
            new BunkerTier("B5", "Deep Shaft",        "-95m",  "Huge  |  Nightmare",  new Color(0.50f, 0.18f, 0.72f), Color.white,                  390f, 50f),
            new BunkerTier("B6", "The Abyss",         "-120m", "Massive  |  Extreme", new Color(0.06f, 0.06f, 0.08f), new Color(0.95f, 0.3f, 0.3f), 430f, 56f)
        };

        private static Texture2D shaftLineTex;
        private static Texture2D selectedBorderTex;
        private static Texture2D[] tierTextures;
        private static GUIStyle tierButtonStyle;
        private static GUIStyle subtitleStyle;

        public static int SelectedLevelIndex
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(SelectedLevelPrefsKey, 0), 0, Tiers.Length - 1);
            set
            {
                PlayerPrefs.SetInt(SelectedLevelPrefsKey, Mathf.Clamp(value, 0, Tiers.Length - 1));
                PlayerPrefs.Save();
            }
        }

        public static BunkerTier SelectedTier => Tiers[SelectedLevelIndex];

        private static void EnsureAssets()
        {
            if (shaftLineTex == null) shaftLineTex = CreateSolidTexture(new Color(0.32f, 0.38f, 0.46f, 0.85f));
            if (selectedBorderTex == null) selectedBorderTex = CreateSolidTexture(new Color(0.85f, 0.96f, 1f, 0.95f));

            if (tierTextures == null || tierTextures.Length != Tiers.Length)
            {
                tierTextures = new Texture2D[Tiers.Length];
                for (int i = 0; i < Tiers.Length; i++)
                {
                    tierTextures[i] = CreateSolidTexture(Tiers[i].Color);
                }
            }

            if (tierButtonStyle == null)
            {
                tierButtonStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }

            if (subtitleStyle == null)
            {
                subtitleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter
                };
                subtitleStyle.normal.textColor = new Color(0.72f, 0.78f, 0.86f);
            }
        }

        public static void DrawBunkerMapPanel(Rect panelRect, Action onStartSelected, Action onBack)
        {
            SettingsMenuUI.EnsureStyles();
            EnsureAssets();

            GUI.DrawTexture(panelRect, SettingsMenuUI.PanelBg);

            float centerX = panelRect.x + panelRect.width * 0.5f;
            GUI.Label(new Rect(panelRect.x, panelRect.y + 14f, panelRect.width, 34f), "BUNKER LEVEL MAP", SettingsMenuUI.TitleStyle);
            GUI.Label(new Rect(panelRect.x, panelRect.y + 46f, panelRect.width, 20f), "Select depth & difficulty tier", subtitleStyle);

            float startY = panelRect.y + 78f;
            float gap = 12f;

            // Compute total height of shaft to draw connecting vertical shaft line behind buttons
            float totalLevelsHeight = 0f;
            for (int i = 0; i < Tiers.Length; i++)
            {
                totalLevelsHeight += Tiers[i].Height + (i < Tiers.Length - 1 ? gap : 0f);
            }
            GUI.DrawTexture(new Rect(centerX - 3f, startY + 10f, 6f, totalLevelsHeight - 20f), shaftLineTex);

            int selected = SelectedLevelIndex;
            float y = startY;
            for (int i = 0; i < Tiers.Length; i++)
            {
                BunkerTier tier = Tiers[i];
                Rect btnRect = new Rect(centerX - tier.Width * 0.5f, y, tier.Width, tier.Height);

                if (i == selected)
                {
                    Rect borderRect = new Rect(btnRect.x - 3f, btnRect.y - 3f, btnRect.width + 6f, btnRect.height + 6f);
                    GUI.DrawTexture(borderRect, selectedBorderTex);
                }

                GUI.DrawTexture(btnRect, tierTextures[i]);
                if (GUI.Button(btnRect, GUIContent.none, GUIStyle.none))
                {
                    SelectedLevelIndex = i;
                    selected = i;
                }

                tierButtonStyle.normal.textColor = tier.TextColor;
                string label = $"{tier.Code}  •  {tier.Name}  ({tier.Depth})  —  {tier.Difficulty}";
                GUI.Label(btnRect, label, tierButtonStyle);

                y += tier.Height + gap;
            }

            // Bottom action buttons
            float footerY = panelRect.yMax - 54f;
            float btnW = 180f;
            if (GUI.Button(new Rect(centerX - btnW - 10f, footerY, btnW, 38f), "Enter Bunker", SettingsMenuUI.ButtonStyle))
            {
                onStartSelected?.Invoke();
            }

            if (GUI.Button(new Rect(centerX + 10f, footerY, btnW, 38f), "Back", SettingsMenuUI.ButtonStyle))
            {
                onBack?.Invoke();
            }
        }

        private static Texture2D CreateSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
