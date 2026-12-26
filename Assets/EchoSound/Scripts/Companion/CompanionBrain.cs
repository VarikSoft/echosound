using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EchoSound.Interaction;

namespace EchoSound.Companion
{
    /// <summary>
    /// Turns the curator's words into actions. Every order goes to the local language model together with the
    /// scene (CompanionScene); the model may only pick actions from the scene's list, and the brain carries them out.
    /// The game matches no phrases itself. A new order interrupts the current one; questions and small talk do not.
    /// </summary>
    [RequireComponent(typeof(CompanionAgent), typeof(CompanionPerception), typeof(Interactor))]
    public sealed class CompanionBrain : MonoBehaviour
    {
        public bool logToConsole = true;

        /// <summary>The curator's order as the companion received it.</summary>
        public event Action<string> OrderReceived;
        /// <summary>The companion's words: shown in the chat now, spoken by TTS later.</summary>
        public event Action<string> Spoke;
        /// <summary>Actual generated text while the current reply is being written; empty clears it.</summary>
        public event Action<string> ReplyProgress;
        /// <summary>Short progress text, for example "thinking"; empty when idle.</summary>
        public event Action<string> StatusChanged;
        /// <summary>Connection or model problems the player should see.</summary>
        public event Action<string> Failed;

        public CompanionAgent Body { get; private set; }
        public CompanionPerception Perception { get; private set; }
        /// <summary>Uses objects through the same rules as the player's hands.</summary>
        public Interactor Hands { get; private set; }
        public bool IsBusy => orderInProgress || interpreting;
        /// <summary>How the last words were handled: order, question, talk, clarify, direct, not-ready or error.</summary>
        public string LastCommandRoute { get; private set; }

        /// <summary>
        /// FreeDialogue allows longer replies. QuickCommands is kept only so saved settings and test fixtures
        /// still parse; without phrase matching it behaves like FastLlm.
        /// </summary>
        public enum CompanionMode { QuickCommands, FastLlm, FreeDialogue }
        public CompanionMode Mode { get; private set; }
        public bool FreeDialogue => Mode == CompanionMode.FreeDialogue;
        /// <summary>The language model is running and has read its instructions once.</summary>
        public bool FastReady { get; private set; }
        public bool FastStarting { get; private set; }

        private const string ModePreference = "EchoSound.CompanionMode";
        private readonly CompanionPlanner planner = new CompanionPlanner();
        private readonly CompanionPlanner warmup = new CompanionPlanner();
        private readonly CompanionDialogue dialogue = new CompanionDialogue();
        private readonly GoToTool walkToCurator = new GoToTool();
        private bool orderInProgress;
        private bool interpreting;
        private Coroutine activeOrder;
        private Coroutine input;
        private Coroutine doorEscort;
        private Coroutine preparation;
        private bool started;

        public void SetFreeDialogue(bool enabled, bool remember = true)
            => SetMode(enabled ? CompanionMode.FreeDialogue : CompanionMode.FastLlm, remember);

        public void SetMode(CompanionMode mode, bool remember = true)
        {
            Mode = mode == CompanionMode.FreeDialogue ? CompanionMode.FreeDialogue : CompanionMode.FastLlm;
            if (started && isActiveAndEnabled && !FastReady && !FastStarting) preparation = StartCoroutine(PrepareModel());
            if (!remember) return;
            PlayerPrefs.SetInt(ModePreference, (int)Mode);
            PlayerPrefs.Save();
        }

        private void Awake()
        {
            Body = GetComponent<CompanionAgent>();
            Perception = GetComponent<CompanionPerception>();
            Hands = GetComponent<Interactor>();
            int saved = PlayerPrefs.GetInt(ModePreference, PlayerPrefs.GetInt("EchoSound.FreeDialogue", 0) == 1 ? 2 : 1);
            Mode = saved == (int)CompanionMode.FreeDialogue ? CompanionMode.FreeDialogue : CompanionMode.FastLlm;
        }

        private void Start()
        {
            started = true;
            if (!FastStarting) preparation = StartCoroutine(PrepareModel());
        }

        private void OnEnable()
        {
            if (started && !FastStarting) preparation = StartCoroutine(PrepareModel());
        }

        private IEnumerator PrepareModel()
        {
            FastReady = false;
            FastStarting = true;
            LocalAiRuntime runtime = LocalAiRuntime.Instance;
            runtime.EnsureChatStarted();
            while (runtime.ChatStarting) yield return null;
            if (runtime.ChatReady)
            {
                // The first request reads the whole instructions; later orders reuse them from the server's cache.
                CompanionScene scene = CompanionScene.Build(Perception, Body, null, "");
                yield return warmup.Send("wait", scene, null, "English", false, _ => { },
                    error => Debug.LogWarning("[Companion] Warm-up: " + error, this), deadline: 120);
                FastReady = runtime.ChatReady;
            }
            FastStarting = false;
            preparation = null;
        }

        private void StopPreparation()
        {
            if (preparation != null) StopCoroutine(preparation);
            preparation = null;
            warmup.Cancel();
            FastStarting = FastReady = false;
        }

        /// <summary>Only for direct player input from push-to-talk or chat. NPC speech and world audio are not orders.</summary>
        public void Command(string order)
        {
            order = order?.Trim();
            if (string.IsNullOrEmpty(order)) return;
            if (logToConsole) Debug.Log("[Companion] Order: " + order, this);
            OrderReceived?.Invoke(order);
            CancelInput();

            if (order.Length > 500)
            {
                LastCommandRoute = "clarify";
                Spoke?.Invoke(LocalReply(order, "That's too long for me. Say it in a few words.", "To dla mnie za długie. Powiedz to krócej."));
                return;
            }
            LocalAiRuntime runtime = LocalAiRuntime.Instance;
            if (!FastReady || !runtime.ChatReady)
            {
                LastCommandRoute = "not-ready";
                if (!FastStarting && !runtime.ChatStarting && !string.IsNullOrEmpty(runtime.ChatError))
                    Failed?.Invoke(runtime.ChatError);
                else Spoke?.Invoke(FastStarting || runtime.ChatStarting
                    ? LocalReply(order, "Give me a second, I'm still getting ready.", "Daj mi chwilę, jeszcze się przygotowuję.")
                    : LocalReply(order, "I can't understand orders right now.", "Teraz nie rozumiem poleceń."));
                return;
            }
            input = StartCoroutine(Interpret(order));
        }

        /// <summary>Follow, wait or come without asking the language model, for buttons rather than words.</summary>
        public void Act(CompanionScene.StepKind kind, string label)
        {
            if (kind != CompanionScene.StepKind.Follow && kind != CompanionScene.StepKind.Wait && kind != CompanionScene.StepKind.Come)
                throw new ArgumentException("Only follow, wait and come can be ordered directly.", nameof(kind));
            OrderReceived?.Invoke(label);
            CancelInput();
            Interrupt();
            orderInProgress = true;
            LastCommandRoute = "direct";
            Spoke?.Invoke(kind == CompanionScene.StepKind.Follow ? LocalReply(label, "Following you.", "Idę za tobą.")
                : kind == CompanionScene.StepKind.Wait ? LocalReply(label, "Waiting here.", "Czekam tutaj.")
                : LocalReply(label, "Coming to you.", "Idę do ciebie."));
            activeOrder = StartCoroutine(Execute(label, new List<CompanionScene.Step> { new CompanionScene.Step(kind) }));
        }

        private IEnumerator Interpret(string order)
        {
            interpreting = true;
            if (!orderInProgress) SetStatus("thinking");
            CompanionScene scene = CompanionScene.Build(Perception, Body, AimedObject(), order);
            string language = CompanionLanguage.Name(CompanionLanguage.Detect(order));
            CompanionPlanner.Turn turn = null;
            string error = null;
            yield return planner.Send(order, scene, dialogue.RecentMessages(), language, FreeDialogue,
                result => turn = result, problem => error = problem);
            FinishInput();

            if (turn == null)
            {
                LastCommandRoute = "error";
                Debug.LogWarning("[Companion] " + (error ?? "No interpretation."), this);
                Spoke?.Invoke(LocalReply(order, "Sorry, I didn't get that. Could you say it again?", "Przepraszam, nie zrozumiałem. Powtórzysz?"));
                yield break;
            }
            if (logToConsole) Debug.Log($"[Companion] {turn.Kind}: [{string.Join(", ", turn.Actions)}] \"{turn.Say}\"", this);

            var steps = new List<CompanionScene.Step>();
            foreach (string action in turn.Actions)
                if (scene.TryGet(action, out CompanionScene.Step step)) steps.Add(step);

            if (turn.Kind == "order" && steps.Count > 0)
            {
                string say = turn.Say.Length > 0 ? turn.Say : LocalReply(order, "Okay.", "Dobrze.");
                Interrupt();
                orderInProgress = true;
                LastCommandRoute = "order";
                dialogue.Remember(order, say);
                Spoke?.Invoke(say);
                activeOrder = StartCoroutine(Execute(order, steps));
                yield break;
            }

            // Questions, small talk, and orders the model could not tie to one allowed action: then it asks which one.
            string reply = turn.Say.Length > 0 ? turn.Say
                : turn.Kind == "order" ? LocalReply(order, "Which one do you mean?", "Które masz na myśli?")
                : LocalReply(order, "Okay.", "Dobrze.");
            LastCommandRoute = turn.Kind == "order" ? "clarify" : turn.Kind;
            dialogue.Remember(order, reply);
            Spoke?.Invoke(reply);
        }

        private IEnumerator Execute(string order, List<CompanionScene.Step> steps)
        {
            SetStatus("acting");
            foreach (CompanionScene.Step step in steps)
            {
                string problem = null;
                yield return Run(order, step, failure => problem = failure);
                if (logToConsole) Debug.Log($"[Companion] {step.Kind} {step.Target?.id} {step.Room} -> {problem ?? "done"}", this);
                if (problem != null)
                {
                    Spoke?.Invoke(problem);
                    break;
                }
                // Following and escorting last until the next order, so nothing after them would ever run.
                if (step.Kind == CompanionScene.StepKind.Follow || step.Kind == CompanionScene.StepKind.Escort) break;
            }
            activeOrder = null;
            orderInProgress = false;
            SetStatus("");
        }

        // Carries out one step. fail receives what to tell the player when the step did not work.
        private IEnumerator Run(string order, CompanionScene.Step step, Action<string> fail)
        {
            switch (step.Kind)
            {
                case CompanionScene.StepKind.Wait:
                    Body.Halt();
                    yield break;

                case CompanionScene.StepKind.Follow:
                case CompanionScene.StepKind.Escort:
                    if (Body.curator == null) { fail(LocalReply(order, "I can't find you.", "Nie mogę cię znaleźć.")); yield break; }
                    Body.Follow();
                    if (step.Kind == CompanionScene.StepKind.Escort) doorEscort = StartCoroutine(FollowAndOpenDoors());
                    yield break;

                case CompanionScene.StepKind.Come:
                    if (Body.curator == null) { fail(LocalReply(order, "I can't find you.", "Nie mogę cię znaleźć.")); yield break; }
                    yield return walkToCurator.Run(this, new JObject { ["target"] = "curator" }, _ => { });
                    if (!walkToCurator.Succeeded) fail(LocalReply(order, "I can't get to you.", "Nie mogę do ciebie dojść."));
                    yield break;

                case CompanionScene.StepKind.GoToRoom:
                    yield return GoToRoom(order, step.Room, fail);
                    yield break;

                case CompanionScene.StepKind.Use:
                    Interactable item = step.Target;
                    if (item == null || !item.isActiveAndEnabled) { fail(LocalReply(order, "It's gone.", "Tego już nie ma.")); yield break; }
                    // A door already in the wanted state needs nothing; the model may still list it.
                    if (item is Door door && !door.IsBusy && door.IsOpen == (step.Action == InteractionAction.Open)) yield break;
                    string outcome = null;
                    bool succeeded = false;
                    yield return UseObjectTool.Use(this, item, step.Action, result => outcome = result, result => succeeded = result);
                    if (!succeeded) fail(UseFailure(order, outcome));
                    yield break;
            }
        }

        private static string UseFailure(string order, string outcome)
        {
            if (outcome == null) return LocalReply(order, "I couldn't do that.", "Nie udało mi się.");
            if (outcome.Contains("standing in the doorway"))
                return LocalReply(order, "The doorway is blocked. Move away so I can close it.", "Przejście jest zajęte. Odsuń się od drzwi.");
            if (outcome.Contains("locked")) return LocalReply(order, "It's locked.", "Jest zablokowane.");
            if (outcome.Contains("reach")) return LocalReply(order, "I can't find a way there.", "Nie mogę tam dotrzeć.");
            return LocalReply(order, "I couldn't do that.", "Nie udało mi się.");
        }

        // Walks room by room through the fewest doors, opening closed ones on the way, then into the room.
        private IEnumerator GoToRoom(string order, int room, Action<string> fail)
        {
            RoomMap map = Perception.Rooms;
            string unreachable = LocalReply(order, $"I can't find a way to room {room}.", $"Nie znam drogi do pokoju {room}.");
            if (map == null || !map.Exists(room)) { fail(unreachable); yield break; }

            Place here = map.Locate(Body.transform.position);
            List<int> route = null;
            foreach (int start in here.Rooms)
            {
                List<int> candidate = map.Route(start, room, door => !door.IsLocked || door.IsOpen);
                if (candidate != null && (route == null || candidate.Count < route.Count)) route = candidate;
            }
            if (here.Known && route == null) { fail(unreachable); yield break; }

            for (int index = 0; route != null && index + 1 < route.Count; index++)
            {
                Door door = map.DoorBetween(route[index], route[index + 1]);
                if (door == null || door.IsOpen) continue;
                yield return UseObjectTool.UseDoor(this, door, InteractionAction.Open);
                if (door == null || !door.IsOpen)
                {
                    fail(LocalReply(order, $"I couldn't open the way to room {room}.", $"Nie udało mi się otworzyć drogi do pokoju {room}."));
                    yield break;
                }
            }

            Body.Activity = "walking to room " + room;
            string problem = null;
            yield return Body.WalkTo(map.Anchor(room), 0.5f, reason => problem = reason);
            if (problem != null)
            {
                Body.Halt();
                fail(unreachable);
                yield break;
            }
            Body.Halt("waiting in room " + room);
        }

        // The object the player is looking at, so "this door" has a meaning.
        private Interactable AimedObject()
        {
            Transform player = Body.curator;
            if (player == null) return null;
            Camera camera = player.GetComponentInChildren<Camera>();
            Vector3 origin = camera != null ? camera.transform.position : player.position + Vector3.up * 1.6f;
            Vector3 forward = camera != null ? camera.transform.forward : player.forward;
            return Physics.Raycast(origin, forward, out RaycastHit hit, Perception.radius, ~0, QueryTriggerInteraction.Ignore)
                ? hit.collider.GetComponentInParent<Interactable>() : null;
        }

        private IEnumerator FollowAndOpenDoors()
        {
            var interval = new WaitForSeconds(0.2f);
            Door lastUnavailable = null;
            float retryAt = 0;
            while (Body.curator != null)
            {
                yield return interval;
                if (!Body.IsPlaced || Body.curator == null) continue;
                Door door = FindEscortDoor();
                if (door == null || (door == lastUnavailable && Time.time < retryAt)) continue;
                if (!door.IsInReach(Body.transform.position) && !CompanionTool.TryChooseStandPoint(Body, door, out _))
                {
                    lastUnavailable = door;
                    retryAt = Time.time + 1;
                    continue;
                }
                yield return UseObjectTool.UseDoor(this, door, InteractionAction.Open);
                Body.Follow();
                if (door != null && !door.IsOpen)
                {
                    lastUnavailable = door;
                    retryAt = Time.time + 1;
                }
            }
            doorEscort = null;
        }

        private Door FindEscortDoor()
        {
            Transform player = Body.curator;
            Vector3 toPlayer = player.position - Body.transform.position;
            float distance = toPlayer.magnitude;
            if (distance > 0.01f)
            {
                Door between = ClosedDoorOnRay(Body.transform.position + Vector3.up, toPlayer / distance, Mathf.Min(distance, Perception.radius));
                if (between != null) return between;
            }
            return distance <= Body.followDistance + 2
                ? ClosedDoorOnRay(player.position + Vector3.up, player.forward, 3)
                : null;
        }

        private Door ClosedDoorOnRay(Vector3 origin, Vector3 direction, float distance)
        {
            Collider closest = null;
            float nearest = float.PositiveInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, direction, distance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= nearest || hit.transform.IsChildOf(Body.transform)
                    || hit.transform.IsChildOf(Body.curator)) continue;
                closest = hit.collider;
                nearest = hit.distance;
            }
            Door door = closest == null ? null : closest.GetComponentInParent<Door>();
            return door != null && door.isActiveAndEnabled && !door.IsOpen
                && Vector3.Distance(door.transform.position, Body.transform.position) <= Perception.radius ? door : null;
        }

        private void CancelInput()
        {
            if (input != null) StopCoroutine(input);
            input = null;
            if (!interpreting) return;
            planner.Cancel();
            FinishInput();
        }

        private void FinishInput()
        {
            input = null;
            interpreting = false;
            ReplyProgress?.Invoke("");
            if (!orderInProgress) SetStatus("");
        }

        /// <summary>Stops interpreting and cancels the current interaction or door escort.</summary>
        public void Interrupt()
        {
            CancelInput();
            bool wasEscorting = doorEscort != null;
            if (wasEscorting) StopCoroutine(doorEscort);
            doorEscort = null;
            if (!orderInProgress && !wasEscorting) return;
            if (activeOrder != null) StopCoroutine(activeOrder);
            activeOrder = null;

            if (Body.IsWalking || wasEscorting) Body.Halt();
            orderInProgress = false;
            SetStatus("");
        }

        /// <summary>Forgets the conversation, for example when a new level replaces every object.</summary>
        public void ResetConversation()
        {
            Interrupt();
            dialogue.Reset();
        }

        /// <summary>The reply in the language of the player's words; the speech language setting breaks ties.</summary>
        internal static string LocalReply(string order, string english, string polish) => CompanionLanguage.Pick(order, english, polish);

        private void SetStatus(string status) => StatusChanged?.Invoke(status);

        private void OnDisable()
        {
            Interrupt();
            StopPreparation();
            planner.Cancel();
        }
    }
}
