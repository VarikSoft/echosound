using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EchoSound.Generation;
using EchoSound.Interaction;
using EchoSound.Networking;
using EchoSound.Puzzles;
using EchoSound.Sound;
using EchoSound.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using Phase = EchoSound.Testing.ExtractionRun.Phase;

namespace EchoSound.Testing
{
    /// <summary>Opt-in objective for the generated bunker. Other playgrounds keep their own rules.</summary>
    [RequireComponent(typeof(LevelGenerator))]
    public sealed partial class ExtractionMission : MonoBehaviour
    {
        [SerializeField] private FirstPersonPlayer player;
        [SerializeField] private SalvageCore corePrefab;
        [SerializeField] private SalvageBin binPrefab;
        [SerializeField, Min(1)] private int quota = 100;
        [SerializeField, Min(1)] private float escapeSeconds = 75f;
        [SerializeField] private AudioClip beacon, pickup, alarm;

        private LevelGenerator generator;
        private DiveHub hub;
        private CharacterController body;
        private LiftLanding landing;
        private SalvageBin bin;
        private ExplorerAvatar avatar;
        private GameObject handModel, backModel;
        private float beaconRange;
        private SalvageCore[] cores;
        private ExtractionView view;
        private TrainingDive training;
        private LanSession crewSession;
        private readonly GameObject[] crewModels = new GameObject[LanSession.Capacity];
        private readonly int[] displayedCrewHands = new int[LanSession.Capacity];
        private int displayedCrewRevision = -1;
        private float nextCrewSnapshot;
        private float nextBeacon, nextAlarm;
        private static int? replaySeed;
        private static bool returning;
        private static bool returningFromTraining;
        public int Quota => quota;
        public bool ReturningToDock { get; private set; }
        public bool ReturningFromTraining { get; private set; }
        private bool OnFloor => hub == null || !hub.enabled || hub.InBunker;
        public ExtractionRun Run { get; private set; }
        internal SalvageCore CoreAt(int index) => cores[index];
        internal bool CanCollect => isActiveAndEnabled && OnFloor && Run != null && !Run.Finished &&
            Time.timeScale > 0f && player.Health.IsAlive && !player.IsCaptured && !player.CrewHelping && !player.MapOpen &&
            !RoomRecord.OpenRecord && (crewSession == null || crewSession.EveryoneArrived);

        private void Awake()
        {
            generator = GetComponent<LevelGenerator>();
            hub = GetComponent<DiveHub>();
            ReturningToDock = returning;
            ReturningFromTraining = returningFromTraining;
            returning = false;
            returningFromTraining = false;
            body = player.GetComponent<CharacterController>();
            if (replaySeed.HasValue) generator.seed = replaySeed.Value;
            replaySeed = null;
        }

        private void OnEnable() => generator.Generated += Begin;

        private void OnDisable()
        {
            generator.Generated -= Begin;
            DetachCrew();
            training?.Dispose();
            training = null;
            if (player) player.CargoKg = 0;
            if (player) player.CarryingPressureCase = false;
            if (avatar) avatar.Carry.Clear();
            if (handModel) Destroy(handModel);
            if (backModel) Destroy(backModel);
            foreach (var model in crewModels) if (model) Destroy(model);
            if (Run != null && Run.Finished) Time.timeScale = 1f;
        }

        private void Begin(GeneratedLevel level)
        {
            crewFinished = false;
            displayedCrewRevision = -1;
            System.Array.Fill(displayedCrewHands, -1);
            view ??= new ExtractionView(player, Replay, MainMenu);
            training?.Dispose();
            bool practice = hub && hub.enabled && hub.IsTraining;
            crewSession = hub && hub.IsCrewDive ? hub.Session : null;
            training = practice && !crewSession ? new TrainingDive(player, hub) : null;
            if (crewSession)
            {
                crewSession.ActionRequested += OnCrewAction;
                crewSession.SnapshotReceived += OnCrewSnapshot;
                crewSession.RosterChanged += OnCrewRoster;
            }
            landing = level.Rooms[0].GetComponent<LiftLanding>();
            var start = level.Rooms[0].transform;
            bin = Instantiate(binPrefab, start);
            bin.transform.position = landing ? start.TransformPoint(2.42f, 0, 2.12f) : level.Spawn + start.right * 1.3f;
            bin.Mission = this;
            beaconRange = DockOutfitter.BeaconRange;
            var solutions = new Dictionary<int, Signal>();
            for (int i = 1; i < level.Rooms.Count; i++)
                foreach (var signal in level.Rooms[i].GetComponentsInChildren<Signal>())
                    if (signal.ReleasesCore) solutions.Add(i, signal);
            Run = new ExtractionRun(level.Graph, generator.seed,
                practice ? (crewSession ? 60 : TrainingDive.Quota) : quota, practice ? TrainingDive.EscapeSeconds : escapeSeconds,
                corePrefab.catalog, !practice && DockOutfitter.HasPack, new HashSet<int>(solutions.Keys), level.Rooms,
                !practice && hub && hub.enabled && hub.DeepRecovery ? ExtractionRun.DeepRecoveryBonus(generator.bunkerSector) : 0,
                crewSession ? crewSession.LocalSeat : -1);
            PlaceHeavyCargo(level);
            avatar = player.GetComponentInChildren<ExplorerAvatar>();
            cores = new SalvageCore[level.Rooms.Count];
            for (int i = 1; i < cores.Length; i++)
            {
                if (Run.ValueAt(i) == 0 || i == Run.HeavyRoom) continue;
                var room = level.Rooms[i];
                // Room anchors are tested for both floor support and a route to the doors.
                var core = Instantiate(corePrefab, room.AnchorPosition, room.transform.rotation, room.transform);
                cores[i] = core;
                solutions.TryGetValue(i, out var solution);
                core.Place(this, i, room.displayName, solution);
            }
            UpdateLoad();
            nextBeacon = nextAlarm = 0f;
            view.Begin(Run, landing);
            view.SetTrainingHint(training?.Instruction(Run));
            if (crewSession) RefreshCrewHint();
        }

        private void UpdateLoad()
        {
            player.CargoKg = Run.LoadKg;
            if (!avatar) return;
            if (Run.Hand >= 0 && Run.Hand != Run.HeavyRoom)
            {
                var item = Run.ItemAt(Run.Hand);
                handModel = cores[Run.Hand].CarryModel(avatar.transform, handModel);
                avatar.Carry.Hold(handModel, player.view, item.kg, item.grip, item.roll);
            }
            else if (handModel)
            {
                avatar.Carry.Clear();
                handModel.SetActive(false);
            }
            if (Run.Back >= 0)
            {
                var bounds = Run.ItemAt(Run.Back).mesh.bounds;
                backModel = cores[Run.Back].CarryModel(avatar.Chest, backModel);
                backModel.transform.localPosition = new Vector3(0, -.024f, -.32f - bounds.extents.z) - bounds.center;
            }
            else if (backModel) backModel.SetActive(false);
        }

        internal void Release(int room)
        {
            if (!Run.TryRelease(room) || !OnFloor) return;
            var core = cores[room];
            view.Notify($"Unlocked    /    {core.Description}");
            AudioManager.Instance.PlayClip(beacon, core.Centre, .8f, 1.3f);
            SoundBus.Emit(core.Centre, 8f, .85f, SoundType.CameraPing, core.gameObject);
        }

        internal void ExplainPickup(int room)
        {
            view.Notify(Run.IsLocked(room) ? cores[room].Hint :
                "Hands full    /    Q to drop or unload at bin 01");
        }

        // A fall or manual respawn returns carried items to safe ground, never to the bin.
        internal void DropCargo()
        {
            if (crewSession)
            {
                if (Run != null && Run.Hand >= 0) crewSession.RequestAction("drop");
                return;
            }
            if (Run == null || Run.Hand < 0 || Run.Finished) return;
            while (Run.TryDrop(out int room))
            {
                var source = generator.Current.Rooms[room];
                cores[room].transform.SetPositionAndRotation(source.AnchorPosition, source.transform.rotation);
                cores[room].gameObject.SetActive(true);
            }
            UpdateLoad();
            view.Notify("Carried items returned to their rooms");
        }

        internal void Collect(int room, Interactor user)
        {
            if (user.gameObject != player.gameObject || !CanCollect) return;
            if (crewSession) { crewSession.RequestAction("take", room); return; }
            var core = cores[room];
            bool searching = Run.Status == Phase.Searching;
            if (!Run.TryCollect(room)) return;
            core.gameObject.SetActive(false);
            UpdateLoad();
            view.Notify(searching && Run.Status == Phase.Returning
                ? "Alarm active    /    Unload at bin 01 before time runs out"
                : Run.Back >= 0 ? $"Packed {cores[Run.Back].Kind}    /    Holding {core.Kind}" : core.Description);
            AudioManager.Instance.PlayClip(pickup, core.Centre, .7f, 1.2f - .04f * Run.WeightOf(room), .5f);
            SoundBus.Emit(core.Centre, 14f, 1f, SoundType.Interaction, player.gameObject);
        }

        internal void Unload(Interactor user)
        {
            if (user.gameObject != player.gameObject || !CanCollect) return;
            if (crewSession) { crewSession.RequestAction("unload"); return; }
            int amount = Run.Carried;
            int hand = Run.Hand, back = Run.Back;
            bool wasLocked = !Run.QuotaMet;
            if (!Run.TryUnload()) return;
            bin.Receive(cores[hand], player.transform, handModel ? handModel.transform : null);
            if (back >= 0) bin.Receive(cores[back], player.transform, null, true);
            UpdateLoad();
            if (wasLocked && Run.QuotaMet && landing && hub) hub.PlaySeal(landing);
            view.Notify(Run.QuotaMet ? $"+{amount} cr delivered    /    Quota met" :
                $"+{amount} cr delivered    /    {Run.Quota - Run.Cargo} cr to go");
            var point = bin.transform.position + Vector3.up;
            AudioManager.Instance.PlayClip(pickup, point, .8f, .78f);
            SoundBus.Emit(point, 11f, .9f, SoundType.Interaction, player.gameObject);
        }

        private void PutDown()
        {
            if (crewSession) { crewSession.RequestAction("drop"); return; }
            var feet = player.transform.position;
            Vector3 ahead = feet + player.transform.forward * 1.25f;
            // Keep the entire item in reach and on this side of walls and pit edges.
            if (!body.isGrounded || Occupied(ahead) ||
                Physics.Linecast(feet + Vector3.up * .55f, ahead + Vector3.up * .55f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(ahead + Vector3.up * .45f, Vector3.down, out var floor, .8f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || floor.normal.y < .9f ||
                floor.collider.GetComponentInParent<SignalMover>() ||
                Physics.CheckCapsule(floor.point + Vector3.up * .4f, floor.point + Vector3.up * .8f, .36f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                view.Notify("Find clear floor in front of you");
                return;
            }
            if (!Run.TryDrop(out int room)) return;
            var core = cores[room];
            core.transform.SetPositionAndRotation(floor.point, player.transform.rotation);
            core.gameObject.SetActive(true);
            UpdateLoad();
            view.Notify($"Dropped   {core.Description}");
            AudioManager.Instance.PlayClip(pickup, core.Centre, .55f, .65f);
            SoundBus.Emit(core.Centre, 4f + Run.WeightOf(room), .8f, SoundType.Interaction, player.gameObject);
        }

        private bool Occupied(Vector3 point)
        {
            // Triggers are ignored by the clearance cast, including the other items.
            foreach (var core in cores)
                if (core && core.isActiveAndEnabled && (core.transform.position - point).sqrMagnitude < 1f)
                    return true;
            return false;
        }

        private void LateUpdate()
        {
            if (!OnFloor || Run == null || generator.Current == null || Time.timeScale <= 0f) return;
            ShowHeavyCargo();
            if (Run.Finished)
            {
                if (crewSession && !crewFinished) { crewFinished = true; StartCoroutine(Finish()); }
                return;
            }
            if (Run.Hand >= 0 && CanCollect && Cursor.lockState == CursorLockMode.Locked &&
                Input.GetKeyDown(KeyCode.Q)) PutDown();
            if (landing && Run.QuotaMet) landing.Unlock(Time.deltaTime);
            if (crewSession)
            {
                if (crewSession.IsHost && crewSession.EveryoneArrived)
                {
                    if (hub.CombatWorld) hub.CombatWorld.AdvanceInjuries();
                    AdvanceHeavyCargo();
                    bool allInLift = landing && Run.QuotaMet && (!hub.CombatWorld || hub.CombatWorld.CanEvacuate) &&
                        System.Linq.Enumerable.All(crewSession.Members, member => landing.Inside(member.position));
                    bool alive = hub.CombatWorld ? hub.CombatWorld.CanContinue : player.Health.IsAlive;
                    Run.Advance(Time.deltaTime, alive, allInLift);
                    if (Time.unscaledTime >= nextCrewSnapshot || Run.Finished)
                    {
                        nextCrewSnapshot = Time.unscaledTime + (Run.HeavyLifted ? .10f : .2f);
                        if (Run.Finished && hub.IsCrewCombat)
                        {
                            Run.AssignCrewPayout(crewSession.Members.Select(member => member.seat).OrderBy(seat => seat).ToArray());
                            hub.CombatWorld.PublishNow();
                        }
                        PublishCrewState();
                    }
                }
                RefreshCrewHint();
            }
            else Run.Advance(Time.deltaTime, player.Health.IsAlive, AtExit());
            if (Run.Finished)
            {
                crewFinished = true;
                StartCoroutine(Finish());
                return;
            }

            var nearest = NearestCore();
            if (nearest != null && Time.time >= nextBeacon)
            {
                nextBeacon = Time.time + 3.2f;
                AudioManager.Instance.PlayClip(beacon, nearest.Centre, .52f, nearest.Rare ? 1.2f : 1f,
                    minDistance: 3f, maxDistance: beaconRange + 1f);
                SoundBus.Emit(nearest.Centre, 5f, .64f, SoundType.CameraPing, nearest.gameObject);
            }
            if (Run.Status == Phase.Returning && Time.time >= nextAlarm)
            {
                // The carried load reveals a fresh position, never a continuously tracked target.
                nextAlarm = Time.time + (Run.Remaining <= 15f ? 3f : 8f);
                Vector3 position = player.transform.position + Vector3.up;
                AudioManager.Instance.PlayClip(alarm, position, .53f, spatialBlend: 0f);
                if (crewSession && crewSession.IsHost && hub.IsCrewCombat)
                {
                    foreach (var member in crewSession.Members)
                    {
                        var diver = hub.Replicas.Avatar(member.seat);
                        var source = member.seat == crewSession.LocalSeat ? player.gameObject : diver ? diver.gameObject : null;
                        SoundBus.Emit(member.position + Vector3.up, 22f, 1.15f, SoundType.Interaction, source);
                    }
                }
                else SoundBus.Emit(position, 22f, 1.15f, SoundType.Interaction, player.gameObject);
            }
            view.Refresh(Run, nearest, landing && landing.FacingGate(player.transform), bin);
            if (training != null) view.SetTrainingHint(training.Instruction(Run));
        }

        private bool AtExit()
        {
            if (!Run.QuotaMet || player.IsCaptured || !body.isGrounded) return false;
            if (landing) return landing.Inside(player.transform.position);
            var start = generator.Current.Rooms[0];
            Vector3 local = start.transform.InverseTransformPoint(player.transform.position);
            return Mathf.Abs(local.y) < .75f && Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.z)) < start.footprint * .5f - .25f;
        }

        private SalvageCore NearestCore()
        {
            SalvageCore nearest = null;
            float range = beaconRange * beaconRange;
            Vector3 origin = player.transform.position;
            foreach (var core in cores)
            {
                if (core == null || !core.isActiveAndEnabled) continue;
                float distance = (core.Centre - origin).sqrMagnitude;
                if (distance >= range) continue;
                nearest = core;
                range = distance;
            }
            return nearest;
        }

        private IEnumerator Finish()
        {
            bool practice = hub && hub.IsTraining;
            int newlyUnlocked = 0;
            bool expeditionCompleted = false;
            if (practice)
            {
                if (Run.Status == Phase.Extracted) TrainingDive.Complete();
                training?.Dispose();
            }
            else
            {
                SalvageAccount.Deposit(crewSession ? Run.LocalCrewPayout : Run.Payout);
                if (Run.Status == Phase.Extracted && hub && hub.enabled)
                {
                    bool hadCompletedAll = SectorProgress.AllCompleted;
                    newlyUnlocked = SectorProgress.RecordExtraction(generator.bunkerSector);
                    expeditionCompleted = !hadCompletedAll && SectorProgress.AllCompleted;
                }
            }
            if (Run.Status == Phase.Extracted)
                AudioManager.Instance.PlayClip(pickup, player.transform.position, .65f, .8f, 0f);
            else if (Run.Status == Phase.TimedOut)
                AudioManager.Instance.PlayClip(alarm, player.transform.position, .52f, .6f, 0f);
            player.GetComponent<PushToTalkVoice>().StopCapture();
            player.GetComponent<PauseMenuController>().enabled = false;
            player.GetComponent<PlayerStatsHUD>().enabled = false;
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            if (Run.Status == Phase.Extracted && landing && hub != null && hub.InBunker)
                yield return hub.SealExit(landing);
            Cursor.visible = true;
            view.Finish(Run, practice, newlyUnlocked, expeditionCompleted);
            if (crewSession) view.SetCrewDebrief(crewSession.IsHost, practice, Run.LocalCrewPayout, Run.Payout);
        }

        private void Replay()
        {
            if (crewSession) { if (crewSession.IsHost) crewSession.ReturnToDock(); return; }
            returning = Run.Status == Phase.Extracted;
            returningFromTraining = returning && training != null;
            int seed = hub != null && hub.InBunker ? hub.ContractSeed : generator.seed;
            replaySeed = returning && training == null ? unchecked(seed + 1) : seed;
            Time.timeScale = 1f;
            SceneManager.LoadScene(gameObject.scene.name);
        }

        private void MainMenu() => player.GetComponent<PauseMenuController>().LeaveToMainMenu();

        private bool crewFinished;

        internal void ReplayFromCrew()
        {
            returning = returningFromTraining = false;
            int seed = hub.ContractSeed;
            replaySeed = !hub.IsTraining && Run != null && Run.Status == Phase.Extracted ? unchecked(seed + 1) : seed;
            Time.timeScale = 1f;
            SceneManager.LoadScene(gameObject.scene.name);
        }

        private void DetachCrew()
        {
            if (!crewSession) return;
            crewSession.ActionRequested -= OnCrewAction;
            crewSession.SnapshotReceived -= OnCrewSnapshot;
            crewSession.RosterChanged -= OnCrewRoster;
        }

        private void OnCrewAction(int seat, LanMessage message)
        {
            if (!crewSession || !crewSession.IsHost || !crewSession.EveryoneArrived || !OnFloor || Run == null || Run.Finished) return;
            var member = crewSession.Find(seat);
            if (member == null || !member.positioned) return;
            if (hub.IsCrewCombat && (!hub.Replicas.Health(seat) || !hub.Replicas.Health(seat).IsAlive ||
                hub.CombatWorld && hub.CombatWorld.IsHelping(seat))) return;
            bool changed = false;
            if (message.text == "take" && message.number > 0 && message.number < cores.Length)
            {
                var core = cores[message.number];
                if (core && core.isActiveAndEnabled && core.IsInReach(member.position))
                    changed = Run.TryCrewCollect(seat, message.number);
            }
            else if (message.text == "grip-case")
                changed = ClaimHeavy(member, message.number);
            else if (message.text == "unload" && bin.IsInReach(member.position))
                changed = UnloadCrewCargo(member);
            else if (message.text == "drop")
                changed = ReleaseCrewCargo(seat);
            if (!changed) return;
            RefreshCrewVisuals();
            PublishCrewState();
        }

        private void OnCrewRoster()
        {
            if (!crewSession || !crewSession.IsHost || Run == null || Run.Finished) return;
            bool changed = false;
            for (int seat = 0; seat < LanSession.Capacity; seat++)
                if (crewSession.Find(seat) == null && ReleaseCrewCargo(seat)) changed = true;
            if (changed) { RefreshCrewVisuals(); PublishCrewState(); }
        }

        internal void ReleaseCargoForWound(int seat)
        {
            if (!ReleaseCrewCargo(seat)) return;
            RefreshCrewVisuals();
            PublishCrewState();
        }

        private void PublishCrewState()
        {
            if (!crewSession || !crewSession.IsHost) return;
            var state = Run.CaptureCrewState();
            heavyCargo?.Write(state);
            crewSession.PublishSnapshot(JsonUtility.ToJson(state));
        }

        private void OnCrewSnapshot(LanMessage message)
        {
            if (!crewSession || crewSession.IsHost || Run == null || Run.Finished) return;
            ExtractionRun.CrewState state;
            try { state = JsonUtility.FromJson<ExtractionRun.CrewState>(message.text); }
            catch (System.ArgumentException) { return; }
            if (!Run.ApplyCrewState(state)) return;
            heavyCargo?.Read(state);
            RefreshCrewVisuals();
        }

        private void RefreshCrewVisuals()
        {
            if (displayedCrewRevision == Run.Revision) return;
            displayedCrewRevision = Run.Revision;
            for (int i = 1; i < cores.Length; i++)
                if (cores[i]) cores[i].gameObject.SetActive(Run.ValueAt(i) > 0);
            for (int seat = 0; seat < LanSession.Capacity; seat++)
            {
                int hand = Run.CrewHand(seat);
                int previous = displayedCrewHands[seat];
                if (hand == previous) continue;
                displayedCrewHands[seat] = hand;
                var diver = hub.Replicas.Avatar(seat);
                var model = seat == crewSession.LocalSeat ? handModel : crewModels[seat];
                if (previous >= 0 && previous != Run.HeavyRoom && Run.IsDelivered(previous) && diver)
                    bin.Receive(cores[previous], diver.transform, model ? model.transform : null);
                if (hand >= 0 && hand != Run.HeavyRoom)
                {
                    var source = cores[hand];
                    AudioManager.Instance.PlayClip(pickup, source.Centre, .7f, 1.2f - .04f * Run.WeightOf(hand), .5f);
                    SoundBus.Emit(source.Centre, 14f, 1f, SoundType.Interaction, diver ? diver.gameObject : source.gameObject);
                }
                if (seat == crewSession.LocalSeat) continue;
                if (model) model.SetActive(false);
                if (!diver) continue;
                diver.Carry.Clear();
                if (hand < 0 || hand == Run.HeavyRoom) continue;
                var item = Run.ItemAt(hand);
                crewModels[seat] = cores[hand].CarryModel(diver.transform, crewModels[seat]);
                diver.Carry.Hold(crewModels[seat], null, item.kg, item.grip, item.roll);
            }
            UpdateLoad();
        }

        private void RefreshCrewHint()
        {
            string instruction = !crewSession.EveryoneArrived ? "Waiting for all divers to arrive."
                : HeavyCargoInstruction() ?? (Run.QuotaMet ? "Quota met! Unload all carried cargo and enter the lift together."
                : Run.Hand >= 0 ? "Carry the salvage to bin 01. Q returns it to its original room."
                : hub.IsTraining ? "Pick up the remaining salvage or guide your teammates using your echoes."
                : "Stay together. Sound draws the stalkers. Hold E to revive an injured diver.");
            view.SetTrainingHint(instruction, hub.IsTraining ? "CREW PRACTICE" : "CREW PATROL");
        }
    }
}
