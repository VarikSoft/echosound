using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Editor.Tests
{
    /// <summary>Catch renamed controls and broken template references after editing in UI Builder.</summary>
    public static class UserInterfaceChecks
    {
        private const string Folder = "Assets/EchoSound/UI/";

        [MenuItem("EchoSound/Checks/Validate interface")]
        public static void Validate()
        {
            var panel = Load<PanelSettings>("EchoSound.asset");
            if (panel.themeStyleSheet == null || panel.scaleMode != PanelScaleMode.ScaleWithScreenSize)
                throw new InvalidOperationException("The EchoSound panel needs a runtime theme and screen scaling.");

            var menu = Load<VisualTreeAsset>("MainMenu.uxml").Instantiate();
            Require<Button>(menu.Q("home"), "play", "lan", "map", "lab", "settings", "quit");
            Require<Button>(menu.Q("lan-page"), "lan-host", "lan-join", "lan-back", "steam-mode", "lan-mode");
            Require<TextField>(menu.Q("lan-page"), "lan-name", "lan-address", "lan-port", "steam-code");
            Require<Label>(menu, "sector-code", "sector-name", "sector-depth", "sector-risk", "balance");
            var sectors = menu.Q("sectors");
            Require<Button>(sectors, "enter", "back");
            Require<Label>(sectors, "plot-depth", "plot-sector");
            var tiers = sectors.Query<Button>(className: "tier").ToList();
            if (tiers.Count == 0) throw new InvalidOperationException("BunkerMap has no sectors.");
            foreach (var tier in tiers)
            {
                Require<Button>(sectors, "deck-" + tier.name);
                foreach (string field in new[] { "code", "sector-title", "depth", "threat" })
                    if (tier.Q<Label>(className: field) == null)
                        throw new InvalidOperationException($"{tier.name} needs a label with class {field}.");
            }

            var studio = Load<VisualTreeAsset>("DanceStudio.uxml").Instantiate().Q("studio");
            Require<VisualElement>(studio, "routines", "angles", "motion");
            Require<Button>(studio, "play", "speed");
            Require<Slider>(studio, "timeline");
            if (studio.Q("angles").Query<Button>().ToList().Count != 4 ||
                studio.Q("motion").Query<Button>().ToList().Count != 3)
                throw new InvalidOperationException("The dance studio needs four views and three movement modes.");

            var game = Load<VisualTreeAsset>("Game.uxml");
            foreach (string file in new[] { "Player/FirstPersonPlayer", "Player/MonsterLabPlayer", "Characters/Player" })
            {
                var player = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/EchoSound/Prefabs/{file}.prefab");
                var doc = player.GetComponent<UIDocument>();
                if (!doc || doc.visualTreeAsset != game || doc.panelSettings != panel)
                    throw new InvalidOperationException($"Check the UI Document on {file}.");
            }

            var view = game.Instantiate();
            Require<VisualElement>(view, "live", "death", "struggle", "pause", "record", "lab", "hud", "floor-plan");
            Require<Button>(view.Q("paused"), "resume", "settings", "leave");
            Require<Label>(view, "health-amount", "stamina-amount", "count", "talk-key", "verb", "use-key");
            Require<Label>(view.Q("emote"), "emote-name");
            Require<VisualElement>(view.Q("hud"), "sound-monitor", "sound-history");
            Require<Label>(view.Q("hud"), "sound-level");
            Require<VisualElement>(view.Q("dock"), "needle", "lift-bearing");
            Require<Label>(view.Q("charts"), "plot-depth", "plot-sector");
            Require<Button>(view.Q("charts"), "training", "contract-option");
            Require<Button>(view.Q("crew-practice"), "crew-practice-ready", "crew-practice-start", "crew-combat-start", "crew-practice-back");
            Require<DropdownField>(view.Q("crew-practice"), "crew-sector");
            Require<Label>(view.Q("crew-practice"), "crew-practice-status", "crew-practice-address");
            Require<Label>(view.Q("objective"), "training-title", "training-instruction");
            Require<Label>(view.Q("objective"), "bonus-title", "bonus-instruction");
            Require<VisualElement>(view.Q("floor-plan"), "contract-legend");
            Require<Label>(view.Q("debrief"), "report-contract", "report-progression");
            var emotes = view.Q("live").Q("emote-menu");
            Require<VisualElement>(emotes, "emote-list");
            Require<Label>(emotes, "emote-index");
            if (view.Q("hud").Q("emote-menu") != null)
                throw new InvalidOperationException("The emote picker must stay visible when the dock hides the HUD.");
            Require<VisualElement>(view, "hp", "energy", "level", "effort", "grip-time", "aim");
            Require<VisualElement>(view.Q("floor-plan"), "plan", "geometry", "locator", "marker", "links", "rooms", "coverage");
            Require<Label>(view.Q("floor-plan"), "location", "address", "visited", "total", "seed", "magnification");
            var tile = Load<VisualTreeAsset>("Room.uxml").Instantiate();
            Require<Label>(tile, "room");
            Require<VisualElement>(tile, "salvage");
            Require<VisualElement>(view, "core-marker", "cargo-bar", "salvage-legend");
            Require<Label>(view, "map-cargo", "cargo-notice", "bin-marker");
            Require<Label>(view.Q("lift-lock"), "lift-requirement", "lift-tally");
            Require<Label>(view.Q("objective"), "objective-title", "cargo", "instruction", "countdown", "hand-cargo", "pack-cargo");
            Require<Label>(view.Q("debrief"), "report-status", "report-title", "report-credit", "report-count", "report-time", "report-bank");
            Require<Button>(view.Q("debrief"), "replay", "return-menu");
            Require<VisualElement>(Load<VisualTreeAsset>("Link.uxml").Instantiate(), "link");

            foreach (var parent in new[] { menu.Q("options"), view.Q("options") })
            {
                Require<Button>(parent, "back", "defaults");
                Require<Slider>(parent, "master", "effects", "voice", "ambience", "sensitivity");
                Require<DropdownField>(parent, "microphone");
                parent.Query<Slider>().ForEach(slider => Require<Label>(parent, slider.name + "-value"));
            }
            Require<Button>(menu.Q("confirm"), "cancel", "accept");
            Require<Button>(view.Q("confirm"), "cancel", "accept");
            Debug.Log("[UI] Screen bindings and player documents passed.");
        }

        private static T Load<T>(string file) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Folder + file);
            if (!asset) throw new InvalidOperationException($"Cannot load {Folder}{file}.");
            return asset;
        }

        private static void Require<T>(VisualElement root, params string[] names) where T : VisualElement
        {
            foreach (string name in names)
                if (root == null || root.Q<T>(name) == null)
                    throw new InvalidOperationException($"Missing {typeof(T).Name} '{name}' in '{root?.name}'.");
        }
    }
}
