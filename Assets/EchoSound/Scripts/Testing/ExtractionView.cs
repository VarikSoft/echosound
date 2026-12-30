using UnityEngine;
using UnityEngine.UIElements;
using Phase = EchoSound.Testing.ExtractionRun.Phase;

namespace EchoSound.Testing
{
    internal sealed class ExtractionView
    {
        private readonly FirstPersonPlayer player;
        private readonly RaycastHit[] obstacles = new RaycastHit[8];
        private readonly VisualElement objective, fill, marker, binMarker, summary, gate, trainingGuide, contractGuide;
        private readonly Label heading, amount, hint, clock, toast, mapStatus, hand, pack, trainingInstruction, trainingTitle, contractTitle, contractInstruction;
        private readonly Button replay;
        private readonly VisualElement pause;
        private readonly Label statusCargo, statusLoad, statusLeft, statusTime;
        private float hideToastAt;
        private int lastRevision, lastSecond, lastElapsed = -1;
        private bool hasLift;
        private EchoSound.UI.VisorHUD Visor => player.TryGetComponent<EchoSound.UI.PlayerStatsHUD>(out var stats) ? stats.Visor : null;

        public ExtractionView(FirstPersonPlayer player, System.Action again, System.Action menu)
        {
            this.player = player;
            var root = player.GetComponent<UIDocument>().rootVisualElement;
            objective = root.Q("objective");
            heading = objective.Q<Label>("objective-title");
            amount = objective.Q<Label>("cargo");
            hand = objective.Q<Label>("hand-cargo");
            pack = objective.Q<Label>("pack-cargo");
            hint = objective.Q<Label>("instruction");
            clock = objective.Q<Label>("countdown");
            fill = objective.Q("cargo-bar");
            trainingGuide = objective.Q("training-guide");
            trainingInstruction = trainingGuide.Q<Label>("training-instruction");
            trainingTitle = trainingGuide.Q<Label>("training-title");
            contractGuide = objective.Q("bonus-contract");
            contractTitle = contractGuide.Q<Label>("bonus-title");
            contractInstruction = contractGuide.Q<Label>("bonus-instruction");
            marker = root.Q("core-marker");
            binMarker = root.Q("bin-marker");
            toast = root.Q<Label>("cargo-notice");
            gate = root.Q("lift-lock");
            gate.Q<Label>("lift-requirement").text = "Unload at the bin to the right of the lift";
            mapStatus = root.Q<Label>("map-cargo");
            summary = root.Q("debrief");
            pause = root.Q("pause");
            statusCargo = pause?.Q<Label>("status-cargo");
            statusLoad = pause?.Q<Label>("status-load");
            statusLeft = pause?.Q<Label>("status-left");
            statusTime = pause?.Q<Label>("status-time");
            replay = summary.Q<Button>("replay");
            replay.clicked += again;
            summary.Q<Button>("return-menu").clicked += menu;
        }

        public void Begin(ExtractionRun run, bool hasLift)
        {
            this.hasLift = hasLift;
            objective.RemoveFromClassList("hidden");
            mapStatus.RemoveFromClassList("hidden");
            summary.AddToClassList("hidden");
            pause?.Q("run-status")?.RemoveFromClassList("hidden");
            pack.EnableInClassList("hidden", !run.HasPack);
            contractGuide.EnableInClassList("hidden", run.ContractRoom < 0);
            lastRevision = lastSecond = -1;
            hideToastAt = 0f;
            Refresh(run, null);
        }

        public void Notify(string message)
        {
            toast.text = message;
            hideToastAt = Time.time + 3f;
        }

        public void SetTrainingHint(string instruction, string title = "TRAINING DIVE")
        {
            trainingGuide.EnableInClassList("hidden", instruction == null);
            if (trainingTitle.text != title) trainingTitle.text = title;
            if (instruction != null && trainingInstruction.text != instruction)
                trainingInstruction.text = instruction;
            var visor = Visor;
            if (visor) visor.SetTraining(instruction, title == "TRAINING DIVE" ? "training dive" : title);
        }

        public void SetCrewDebrief(bool host, bool practice, int share, int total)
        {
            summary.Q<Label>("report-status").text = practice ? "CREW PRACTICE" : "CREW PATROL";
            bool success = !summary.ClassListContains("failure");
            if (success)
            {
                summary.Q<Label>("report-title").text = "Crew extraction complete";
                if (!practice) summary.Q<Label>("report-credit").text = $"+{share} cr banked   /   {total} cr crew payout";
            }
            else if (!practice && summary.Q<Label>("report-title").text == "You died")
                summary.Q<Label>("report-title").text = "Crew member lost";
            replay.text = host ? "Return crew to dock" : "Waiting for host";
            replay.SetEnabled(host);
        }

        public void Refresh(ExtractionRun run, SalvageCore nearest, bool nearGate = false, SalvageBin bin = null)
        {
            bool returning = run.Status == Phase.Returning;
            int seconds = Mathf.CeilToInt(run.Remaining);
            int elapsed = Mathf.FloorToInt(run.Elapsed);
            if (statusCargo != null && (elapsed != lastElapsed || lastRevision != run.Revision))
            {
                // The pause screen's run status; kept current because the run stops while paused.
                lastElapsed = elapsed;
                statusCargo.text = $"{run.Cargo} / {run.Quota} cr";
                statusLoad.text = $"{run.LoadKg} kg";
                statusLeft.text = returning ? TimeLabel(seconds) : "--:--";
                statusTime.text = TimeLabel(elapsed);
            }
            if (lastRevision != run.Revision || lastSecond != seconds)
            {
                lastRevision = run.Revision;
                lastSecond = seconds;
                bool critical = returning && seconds <= 15;
                objective.EnableInClassList("returning", returning);
                objective.EnableInClassList("urgent", critical);
                bool carrying = run.Hand >= 0;
                heading.text = run.QuotaMet && !carrying ? "QUOTA MET" : "CARGO BIN 01";
                gate.Q<Label>("lift-tally").text = $"{run.Cargo} / {run.Quota} cr";
                amount.text = $"{run.Cargo} / {run.Quota} cr";
                Slot(hand, "HAND", run.Hand, run);
                if (run.HasPack) Slot(pack, "PACK", run.Back, run);
                clock.EnableInClassList("hidden", !returning);
                clock.text = TimeLabel(seconds);
                hint.text = carrying ? "Unload in 01   /   M route   /   Q drop" :
                    run.QuotaMet ? (hasLift ? "Board the lift in room 01" : "Return to room 01") :
                    returning ? "Find salvage and unload in 01" :
                    $"Follow the chimes. At {run.Quota} cr you have {seconds}s to unload and leave.";
                fill.style.width = Length.Percent(Mathf.Min(100f, run.Cargo * 100f / run.Quota));
                mapStatus.text = $"BIN 01   {amount.text}" + (carrying ? $"    +{run.Carried} cr carried" : "") +
                    (returning ? $"    {clock.text}" : "");
                mapStatus.EnableInClassList("urgent", critical);
                var visor = Visor;
                if (visor)
                    visor.SetRun(run.Cargo, run.Quota, run.LoadKg, run.Hand >= 0, run.Back >= 0, run.HasPack,
                        returning ? clock.text : null,
                        carrying ? "Unload at bin 01" :
                        run.QuotaMet ? (hasLift ? "Board the lift in 01" : "Return to 01") :
                        returning ? "Find salvage and bring it to 01" : "Follow the chime to the salvage");
                if (run.ContractRoom >= 0)
                {
                    contractTitle.text = $"DEEP RECOVERY   /   +{run.ContractBonus} cr";
                    contractInstruction.text = run.ContractDelivered
                        ? "Target delivered. Extract to secure the bonus."
                        : run.Hand == run.ContractRoom || run.Back == run.ContractRoom
                            ? "Contract item carried. Deliver it to bin 01."
                            : $"Find {run.ItemAt(run.ContractRoom).label} (room {run.ContractRoom + 1:00}). Violet marker on the map.";
                }
            }
            toast.EnableInClassList("hidden", Time.time >= hideToastAt);
            bool locked = nearGate && !run.QuotaMet && !player.IsCaptured;
            gate.EnableInClassList("hidden", !locked);
            var lockVisor = Visor;
            if (lockVisor) lockVisor.SetLift(locked, gate.Q<Label>("lift-requirement").text);
            bool visible = nearest && !player.IsCaptured && InSight(marker, nearest.Centre, nearest.HalfHeight);
            marker.EnableInClassList("hidden", !visible);
            marker.EnableInClassList("rare", nearest && nearest.Rare);
            marker.EnableInClassList("contract-target", nearest && nearest.ContractTarget);
            bool showBin = bin && !player.IsCaptured && (bin.transform.position - player.transform.position).sqrMagnitude < 196f &&
                InSight(binMarker, bin.transform.position + Vector3.up * 1.1f, 0f);
            binMarker.EnableInClassList("hidden", !showBin);
        }

        private static void Slot(Label slot, string name, int item, ExtractionRun run)
        {
            slot.EnableInClassList("empty", item < 0);
            if (item < 0) slot.text = $"{name}  empty";
            else
            {
                string label = item == run.HeavyRoom ? HeavyCargo.Label : run.ItemAt(item).label;
                slot.text = $"{name}  {label.PadRight(14, '\u00a0')} {run.ValueOf(item)} cr   {run.WeightOf(item)} kg";
            }
        }

        private bool InSight(VisualElement icon, Vector3 centre, float offset)
        {
            var camera = player.view;
            Vector3 point = camera.WorldToViewportPoint(centre + Vector3.up * offset);
            if (point.z < .6f || point.x <= 0 || point.x >= 1 || point.y <= 0 || point.y >= 1) return false;
            Vector3 from = camera.transform.position;
            Vector3 ray = centre - from;
            int count = Physics.RaycastNonAlloc(from, ray, obstacles, ray.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!obstacles[i].collider.transform.IsChildOf(player.transform)) return false;
            icon.style.left = Length.Percent(point.x * 100f);
            icon.style.top = Length.Percent((1f - point.y) * 100f);
            return true;
        }

        public void Finish(ExtractionRun run, bool training = false, int unlockedSector = 0, bool expeditionCompleted = false)
        {
            bool success = run.Status == Phase.Extracted;
            if (Visor) Visor.EndRun();
            summary.EnableInClassList("failure", !success);
            summary.Q<Label>("report-title").text = run.Status switch
            {
                Phase.Extracted => training ? "Training complete" : "Extraction complete",
                Phase.TimedOut => "Exit sealed",
                _ => "You died"
            };
            summary.Q<Label>("report-status").text = training ? "PRACTICE DIVE" : success ? "CARGO SECURED" : "CARGO LOST";
            summary.Q<Label>("report-credit").text = training
                ? (success ? "Ready for a live expedition. Practice cargo does not pay credits." : "Try the training again from the dock.")
                : success ? $"+{run.Payout} cr banked" : $"{run.Cargo + run.Carried} cr lost";
            var contractReport = summary.Q<Label>("report-contract");
            contractReport.EnableInClassList("hidden", run.ContractRoom < 0);
            if (run.ContractRoom >= 0)
                contractReport.text = run.EarnedContractBonus > 0
                    ? $"Deep recovery complete   /   +{run.EarnedContractBonus} cr included"
                    : "Deep recovery bonus not secured";
            var progression = summary.Q<Label>("report-progression");
            progression.EnableInClassList("hidden", unlockedSector == 0 && !expeditionCompleted);
            progression.text = expeditionCompleted ? "All six sectors cleared. Expedition complete!"
                : unlockedSector > 0 ? $"B{unlockedSector} unlocked. Select it in the dock lift." : "";
            summary.Q<Label>("report-count").text = run.Count.ToString("00");
            summary.Q<Label>("report-time").text = TimeLabel(Mathf.FloorToInt(run.Elapsed));
            summary.Q<Label>("report-bank").text = $"{SalvageAccount.Balance:N0} cr";
            replay.text = success ? "Ride to dry dock" : "Regroup at dock";
            summary.RemoveFromClassList("hidden");
            replay.Focus();
        }

        private static string TimeLabel(int s) => $"{s / 60:00}:{s % 60:00}";
    }
}
