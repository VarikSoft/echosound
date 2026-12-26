using System.Linq;
using System.Collections.Generic;
using EchoSound.UI;
using EchoSound.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Testing
{
    internal sealed class DockView
    {
        private readonly VisualElement root, hud, prompt, crew, store, charts, shaft, progress, iris;
        private readonly Label action, depth, direction, destination, contract;
        private readonly int quota;
        private string bearing;
        private int metres;
        private readonly VisualElement needle;
        private readonly BunkerLevelMapUI map;
        private readonly DockOutfitter outfitter;
        private readonly Button training;
        private readonly Button contractOption;
        private readonly LanSession session;
        private readonly CrewManifest seats;
        private readonly VisualElement crewPractice;
        private readonly Button practiceStart, combatStart, practiceReady;
        private readonly DropdownField crewSector;
        private static readonly string[] SectorNames = { "Surface Access", "Storage Wing", "Generator Deck", "Containment Block", "Deep Shaft", "The Abyss" };
        private static readonly int[] SectorDepths = { -10, -25, -45, -70, -95, -120 };
        private readonly Label practiceStatus;
        private readonly VisualElement voiceControls;
        private readonly Button[] muteButtons = new Button[LanSession.Capacity];
        private int depthMetres;
        public int SectorIndex => map.SectorIndex;
        public int CrewCombatSector => crewSector.index + 1;
        public bool DeepRecovery { get; private set; }
        public bool Visible { set => root.EnableInClassList("hidden", !value); }
        public float Fade { set => iris.style.opacity = Mathf.Clamp01(value); }

        public DockView(UIDocument doc, Transform deck, CrewManifest seats, int quota,
            System.Action<DiveHub.Station> open, System.Action close, System.Action confirmDive,
            System.Action confirmTraining, bool trainingAvailable, LanSession session = null)
        {
            this.session = session;
            this.seats = seats;
            root = doc.rootVisualElement.Q("dock");
            hud = root.Q("deck-hud");
            prompt = hud.Q("station-prompt");
            action = prompt.Q<Label>("station-action");
            crew = root.Q("crew");
            voiceControls = crew.Q("crew-voice-controls");
            voiceControls.EnableInClassList("hidden", session == null);
            if (session)
            {
                string connection = session.UsesSteam ? "Steam" : "LAN";
                crew.Q<Label>("crew-mode-label").text = $"{connection} crew   /   {LanSession.Capacity} berths";
                for (int i = 0; i < muteButtons.Length; i++)
                {
                    int seat = i;
                    var button = new Button(() =>
                    {
                        session.SetMuted(seat, !session.IsMuted(seat));
                        RefreshVoiceButtons();
                    });
                    button.AddToClassList("secondary");
                    voiceControls.Add(button);
                    muteButtons[i] = button;
                }
            }
            store = root.Q("store");
            charts = root.Q("charts");
            crewPractice = root.Q("crew-practice");
            practiceStart = crewPractice.Q<Button>("crew-practice-start");
            combatStart = crewPractice.Q<Button>("crew-combat-start");
            crewSector = crewPractice.Q<DropdownField>("crew-sector");
            practiceReady = crewPractice.Q<Button>("crew-practice-ready");
            practiceStatus = crewPractice.Q<Label>("crew-practice-status");
            practiceStart.clicked += confirmTraining;
            combatStart.clicked += confirmDive;
            practiceReady.clicked += ToggleReady;
            crewPractice.Q<Button>("crew-practice-back").clicked += close;
            var lanStatus = hud.Q<Label>("lan-dock-status");
            lanStatus.EnableInClassList("hidden", session == null);
            if (session)
            {
                var address = crewPractice.Q<Label>("crew-practice-address");
                lanStatus.text = session.UsesSteam ? (session.IsHost ? "STEAM HOST" : "STEAM CREW")
                    : session.IsHost ? $"LAN HOST · PORT {session.Port}" : "LAN CREW";
                if (session.UsesSteam)
                {
                    crewPractice.Q<Label>("crew-network-label").text = "STEAM CREW";
                    address.text = $"Steam lobby code · {session.SteamLobbyCode}";
                    crewPractice.Q("steam-invitations").RemoveFromClassList("hidden");
                    crewPractice.Q<Button>("crew-steam-invite").clicked += () =>
                    {
                        if (!session.OpenSteamInvite()) address.text = $"Steam overlay unavailable · Lobby {session.SteamLobbyCode}";
                    };
                    crewPractice.Q<Button>("crew-steam-copy").clicked += () =>
                    {
                        GUIUtility.systemCopyBuffer = session.SteamLobbyCode.ToString();
                        address.text = $"Lobby code copied · {session.SteamLobbyCode}";
                    };
                }
                else address.text = session.IsHost ? $"Invite using {session.HostAddresses} · Port {session.Port}" : "Connected to the host";
                if (session.IsHost)
                {
                    var choices = new List<string>();
                    for (int i = 0; i < SectorProgress.HighestUnlocked; i++)
                        choices.Add($"B{i + 1}  /  {SectorNames[i]}");
                    crewSector.choices = choices;
                    crewSector.index = Mathf.Clamp(PlayerPrefs.GetInt("EchoSound_SelectedBunkerLevel", 0), 0, choices.Count - 1);
                }
            }
            shaft = root.Q("shaft");
            depth = shaft.Q<Label>("lift-depth");
            direction = shaft.Q<Label>("lift-direction");
            destination = shaft.Q<Label>("lift-destination");
            progress = shaft.Q("lift-progress");
            iris = root.Q("iris");
            map = new BunkerLevelMapUI(charts, hud);
            charts.Q<Button>("enter").clicked += confirmDive;
            training = charts.Q<Button>("training");
            training.EnableInClassList("hidden", !trainingAvailable);
            training.text = TrainingDive.Completed ? "Repeat training dive  /  Safe practice" : "Training dive  /  Recommended";
            training.clicked += confirmTraining;
            contractOption = charts.Q<Button>("contract-option");
            contractOption.RemoveFromClassList("hidden");
            contractOption.clicked += () =>
            {
                DeepRecovery = !DeepRecovery;
                RefreshContract();
            };
            map.SelectionChanged += RefreshContract;
            RefreshContract();
            charts.Q<Button>("back").clicked += close;
            crew.Q<Button>("close-crew").clicked += close;
            store.Q<Button>("close-store").clicked += close;
            store.Q<Button>("browse-suits").clicked += () => open(DiveHub.Station.Crew);
            crew.Q<Button>("browse-supplies").clicked += () => open(DiveHub.Station.Supply);
            outfitter = new DockOutfitter(root, doc.GetComponentInChildren<ExplorerAvatar>(), deck);
            crew.Q<Button>("ready").clicked += ToggleReady;
            contract = hud.Q<Label>("contract");
            this.quota = quota;
            needle = hud.Q("needle");
            seats.Changed += RefreshSeats;
            RefreshSeats();
            Show(DiveHub.Station.None);
        }

        private void RefreshSeats()
        {
            int capacity = session ? LanSession.Capacity : CrewManifest.Capacity;
            int localSeat = session ? session.LocalSeat : 0;
            hud.Q<Label>("roster-count").text = $"Crew {seats.Count:00} / {capacity:00}";
            crew.Q<Button>("ready").text = seats.IsReady(localSeat) ? "Stand down" : "Ready up";
            for (int i = 0; i < CrewManifest.Capacity; i++)
            {
                var slot = crew.Q<Label>($"berth-{i + 1}");
                slot.EnableInClassList("hidden", i >= capacity);
                var id = seats.Member(i);
                slot.EnableInClassList("assigned", id != null);
                string status = seats.IsReady(i) ? "Ready" : "Preparing";
                string display = session && i == localSeat && id != null ? $"{id} (You)" : id;
                slot.text = display == null ? $"{i + 1:00}     Open berth" : $"{i + 1:00}     {display}   /   {status}";
            }
            RefreshNetworkPanel();
            RefreshVoiceButtons();
        }

        private void RefreshVoiceButtons()
        {
            if (!session) return;
            for (int seat = 0; seat < muteButtons.Length; seat++)
            {
                var member = session.Find(seat);
                var button = muteButtons[seat];
                button.EnableInClassList("hidden", member == null || seat == session.LocalSeat);
                if (member != null) button.text = (session.IsMuted(seat) ? "Unmute " : "Mute ") + member.name;
            }
        }

        private void ToggleReady()
        {
            if (session) session.SetReady(!seats.IsReady(session.LocalSeat));
            else seats.SetReady("You", !seats.IsReady(0));
        }

        public void RefreshNetworkPanel()
        {
            if (!session) return;
            practiceReady.text = seats.IsReady(session.LocalSeat) ? "Stand down" : "Ready up";
            practiceStart.EnableInClassList("hidden", !session.IsHost);
            combatStart.EnableInClassList("hidden", !session.IsHost);
            crewSector.EnableInClassList("hidden", !session.IsHost);
            practiceStart.SetEnabled(session.CanDepart);
            combatStart.SetEnabled(session.CanDepart && SectorProgress.IsUnlocked(CrewCombatSector));
            practiceStatus.text = session.Members.Count < 2 ? "WAITING FOR ANOTHER DIVER" :
                session.Members.All(member => member.ready) ? "CREW READY  /  AWAITING HOST" : "WAITING FOR CREW READINESS";
        }

        public void Guide(Vector3 local, bool aboard, bool atWindow)
        {
            hud.EnableInClassList("observing", atWindow);
            local.y = 0;
            int distance = Mathf.RoundToInt(local.magnitude);
            float angle = aboard ? 0 : Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            needle.style.rotate = new Rotate(Angle.Degrees(angle));
            string hint = aboard ? "In lift" :
                Mathf.Abs(local.x) > Mathf.Abs(local.z) ? (local.x < 0 ? "Lift to left" : "Lift to right") :
                local.z > 0 ? "Lift ahead" : "Lift behind you";
            if (bearing == hint && distance == metres) return;
            bearing = hint;
            metres = distance;
            string range = aboard ? "" : $"  {distance} m";
            contract.text = session ? $"{hint}{range}     /     Crew expeditions" : $"{hint}{range}     /     Quota  {quota} cr";
        }

        public void Prompt(string text)
        {
            prompt.EnableInClassList("hidden", text == null);
            if (text != null) action.text = text;
        }

        private void RefreshContract()
        {
            int bonus = ExtractionRun.DeepRecoveryBonus(SectorIndex + 1);
            contractOption.text = DeepRecovery ? $"Deep recovery accepted  /  +{bonus} cr" : $"Recover distant cargo  /  +{bonus} cr";
            contractOption.EnableInClassList("accepted", DeepRecovery);
            contractOption.tooltip = "Deliver the designated find from the farthest room and extract to earn the bonus. The standard quota still applies.";
        }

        public void Show(DiveHub.Station page)
        {
            Visible = true;
            hud.EnableInClassList("hidden", page != DiveHub.Station.None);
            store.EnableInClassList("hidden", page != DiveHub.Station.Supply);
            crew.EnableInClassList("hidden", page != DiveHub.Station.Crew);
            charts.EnableInClassList("hidden", page != DiveHub.Station.Charts || session != null);
            crewPractice.EnableInClassList("hidden", page != DiveHub.Station.Charts || session == null);
            shaft.EnableInClassList("hidden", page != DiveHub.Station.Lift);
            if (page == DiveHub.Station.Charts)
            {
                if (session) { RefreshNetworkPanel(); practiceReady.Focus(); }
                else if (!TrainingDive.Completed && !training.ClassListContains("hidden")) training.Focus();
                else map.FocusSelection();
            }
            if (page == DiveHub.Station.Supply) store.Q<Button>("close-store").Focus();
            outfitter.Fitting(page == DiveHub.Station.Crew);
        }

        public void Dispose()
        {
            seats.Changed -= RefreshSeats;
            outfitter.Dispose();
        }

        public void Lift(bool down, bool training, int crewCombatSector = 0)
        {
            Show(DiveHub.Station.Lift);
            int sectorIndex = Mathf.Clamp(crewCombatSector - 1, 0, SectorNames.Length - 1);
            depthMetres = training ? TrainingDive.Depth : crewCombatSector > 0 ? SectorDepths[sectorIndex] : map.Depth;
            direction.text = down ? "DESCENDING" : "ASCENDING";
            destination.text = down ? (training ? "00   /   Training chamber" : crewCombatSector > 0
                ? $"B{crewCombatSector}   /   {SectorNames[sectorIndex]}" : $"{map.Code}   /   {map.Sector}") : "00   /   Dry dock";
            Travel(0, down);
        }

        public void Travel(float t, bool down)
        {
            depth.text = $"{Mathf.RoundToInt((down ? t : 1f - t) * depthMetres)} m";
            progress.style.width = Length.Percent(100f * t);
        }
    }
}
