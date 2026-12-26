using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.UI
{
    /// <summary>Sector names and descriptions live on the editable buttons in BunkerMap.uxml.</summary>
    public sealed class BunkerLevelMapUI
    {
        private const string PrefsKey = "EchoSound_SelectedBunkerLevel";
        private readonly List<Button> tiers;
        private readonly VisualElement map;
        private readonly VisualElement home;
        private Button selected;
        public event Action SelectionChanged;
        public int SectorIndex => tiers.IndexOf(selected);
        public string Code => selected.Q<Label>(className: "code").text;
        public string Sector => selected.Q<Label>(className: "sector-title").text;
        public int Depth => int.TryParse(selected.Q<Label>(className: "depth").text.Split(' ')[0], out int metres)
            ? metres : -10;

        public BunkerLevelMapUI(VisualElement map, VisualElement home)
        {
            this.home = home;
            this.map = map;
            tiers = map.Query<Button>(className: "tier").ToList();
            SectorProgress.Initialize();
            for (int i = 0; i < tiers.Count; i++)
            {
                var button = tiers[i];
                int sector = i + 1;
                bool unlocked = SectorProgress.IsUnlocked(sector);
                button.EnableInClassList("locked", !unlocked);
                button.SetEnabled(unlocked);
                if (!unlocked) button.Q<Label>(className: "size").text = $"Clear B{sector - 1}";
                else if (SectorProgress.IsCompleted(sector)) button.Q<Label>(className: "size").text = "Cleared";
                void Choose()
                {
                    if (!SectorProgress.IsUnlocked(sector)) return;
                    Select(button);
                    PlayerPrefs.SetInt(PrefsKey, SectorIndex);
                    PlayerPrefs.Save();
                    button.Focus();
                }
                button.clicked += Choose;
                var deck = map.Q<Button>("deck-" + button.name);
                if (deck != null)
                {
                    deck.SetEnabled(unlocked);
                    deck.EnableInClassList("locked", !unlocked);
                    deck.clicked += Choose;
                }
            }
            int lastAvailable = Mathf.Min(tiers.Count, SectorProgress.HighestUnlocked) - 1;
            Select(tiers[Mathf.Clamp(PlayerPrefs.GetInt(PrefsKey, 0), 0, lastAvailable)]);
        }

        public void FocusSelection() => selected.Focus();

        private void Select(Button button)
        {
            if (selected != null)
            {
                selected.RemoveFromClassList("selected");
                map.Q("deck-" + selected.name)?.RemoveFromClassList("selected");
            }
            selected = button;
            selected.AddToClassList("selected");
            map.Q("deck-" + button.name)?.AddToClassList("selected");
            map.Q<Label>("plot-depth").text = button.Q<Label>(className: "depth").text;
            map.Q<Label>("plot-sector").text = $"{Code}   /   {Sector.ToUpperInvariant()}";
            home.Q<Label>("sector-code").text = Code;
            home.Q<Label>("sector-name").text = button.Q<Label>(className: "sector-title").text;
            home.Q<Label>("sector-depth").text = button.Q<Label>(className: "depth").text;
            home.Q<Label>("sector-risk").text = button.Q<Label>(className: "threat").text;
            SelectionChanged?.Invoke();
        }
    }
}
