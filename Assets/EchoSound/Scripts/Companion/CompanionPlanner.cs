using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace EchoSound.Companion
{
    /// <summary>
    /// Understands the player's words with the local language model. One request per order carries the scene
    /// (CompanionScene); a JSON schema limits the answer to the kind of words, actions copied from the scene's
    /// list and a short reply. The game never matches phrases itself; it only checks what comes back.
    /// </summary>
    public sealed class CompanionPlanner
    {
        public const string Prompt =
@"You are the player's teammate in a dark facility made of numbered rooms.
Read the player's latest words. First decide ""kind"":
- ""order"": a direct request to do something now.
- ""question"": the player asks about something. Answer from the Scene. No actions.
- ""talk"": anything else, including negated orders (don't ...), conditional orders (if ..., when ...), and quoted or reported words. No actions.
For an order, ""do"" lists actions copied exactly from Actions, in the order to perform them. Otherwise ""do"" is empty.
follow = keep walking with the player. wait = stop and stay where you are. come = walk to the player once.
escort = follow the player and open closed doors on the way. go room N = walk to room N, opening doors on the way.
open X, close X and other verbs = use object X. To use several objects, list one action for each.
Each object lists where it is for the player (""Player's left"") and for you (""your left""). ""My left"", ""behind me"" and ""in front of me"" are the player's sides. ""The left"", ""your left"", ""ahead"" and ""behind you"" are your sides. ""This door"" or ""the door"" without a side is the one the player is looking at.
If several objects fit equally well, ask which one, with no actions.
""say"" is one short sentence in the reply language. For an order, say what you will do. Never claim an action is already done.
Examples:
""Stój"" -> {""kind"":""order"",""do"":[""wait""],""say"":""Czekam.""}
""Is the door on my right open?"" -> {""kind"":""question"",""do"":[],""say"":""No, it is closed.""}
""Don't close it"" -> {""kind"":""talk"",""do"":[],""say"":""Okay, I'll leave it.""}
""Jeśli coś usłyszysz, zamknij drzwi"" -> {""kind"":""talk"",""do"":[],""say"":""Dobrze, będę nasłuchiwać.""}";

        public const int MaxActions = 6;

        public sealed class Turn
        {
            public string Kind { get; }
            /// <summary>Only for an order, and only actions from the scene's list.</summary>
            public IReadOnlyList<string> Actions { get; }
            public string Say { get; }

            public Turn(string kind, IReadOnlyList<string> actions, string say)
            {
                Kind = kind;
                Actions = actions;
                Say = say;
            }
        }

        private UnityWebRequest pending;

        public static JObject CreateRequest(string words, CompanionScene scene, JArray recent, string language, bool detailed)
        {
            var messages = new JArray(new JObject { ["role"] = "system", ["content"] = Prompt });
            if (recent != null) foreach (JToken message in recent) messages.Add(message.DeepClone());
            messages.Add(new JObject
            {
                ["role"] = "user",
                ["content"] = "Scene:\n" + scene.Text + "\nReply language: " + language
                    + (detailed ? ". You may use two short sentences." : ".") + "\nPlayer said: " + JsonConvert.ToString(words)
            });
            var schema = new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject
                {
                    ["kind"] = new JObject { ["type"] = "string", ["enum"] = new JArray("order", "question", "talk") },
                    ["do"] = new JObject
                    {
                        ["type"] = "array", ["minItems"] = 0, ["maxItems"] = MaxActions,
                        ["items"] = new JObject { ["type"] = "string", ["enum"] = new JArray(scene.Actions) }
                    },
                    ["say"] = new JObject { ["type"] = "string" }
                },
                ["required"] = new JArray("kind", "do", "say"),
                ["additionalProperties"] = false
            };
            return new JObject
            {
                ["messages"] = messages,
                ["temperature"] = 0, ["cache_prompt"] = true,
                ["max_tokens"] = detailed ? 140 : 90,
                ["chat_template_kwargs"] = new JObject { ["enable_thinking"] = false },
                ["response_format"] = new JObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JObject { ["name"] = "turn", ["strict"] = true, ["schema"] = schema }
                }
            };
        }

        /// <summary>Reads the model's answer. Actions outside the scene's list, or on anything but an order, are dropped.</summary>
        public static Turn Read(string content, CompanionScene scene)
        {
            JObject json = JObject.Parse(content);
            string kind = (string)json["kind"] ?? "talk";
            string say = ((string)json["say"] ?? "").Trim();
            if (say.Length > 240 || say.IndexOfAny(new[] { '<', '>', '{', '}' }) >= 0) say = "";
            var actions = new List<string>();
            if (kind == "order" && json["do"] is JArray list)
            {
                foreach (JToken item in list)
                {
                    string action = (string)item;
                    if (scene.TryGet(action, out _) && actions.Count < MaxActions) actions.Add(action);
                }
            }
            return new Turn(kind, actions, say);
        }

        /// <param name="deadline">Seconds to wait for the answer; 0 for the usual limit. The warm-up reads the whole prompt and needs longer.</param>
        public IEnumerator Send(string words, CompanionScene scene, JArray recent, string language, bool detailed,
            Action<Turn> onTurn, Action<string> onError, double deadline = 0)
        {
            Cancel();
            LocalAiRuntime runtime = LocalAiRuntime.Instance;
            if (!runtime.ChatReady) { onError("The language model is not ready."); yield break; }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            JObject request = CreateRequest(words, scene, recent, language, detailed);
            var web = new UnityWebRequest(runtime.ChatUrl, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(request.ToString(Formatting.None))),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 30
            };
            web.SetRequestHeader("Content-Type", "application/json");
            web.SetRequestHeader("Authorization", "Bearer " + runtime.ApiKey);
            pending = web;
            var operation = web.SendWebRequest();
            // About 1 s on the GPU, but the CPU fallback took 8-10 s per order on four threads, mostly reading the scene.
            double budget = deadline > 0 ? deadline : detailed ? 20 : 15;
            while (!operation.isDone && timer.Elapsed.TotalSeconds < budget) yield return null;
            if (pending != web) yield break;
            if (!operation.isDone)
            {
                Cancel();
                Debug.LogWarning($"[Planner] deadline={budget:0.0}s exceeded; no actions executed.");
                onError("Interpretation timed out.");
                yield break;
            }
            pending = null;
            bool success = web.result == UnityWebRequest.Result.Success;
            string body = web.downloadHandler.text;
            web.Dispose();
            if (!success) { onError("Interpretation failed."); yield break; }
            Turn turn;
            try
            {
                JObject response = JObject.Parse(body);
                if ((string)response["choices"]?[0]?["finish_reason"] != "stop") throw new JsonException("Incomplete answer.");
                turn = Read((string)response["choices"]?[0]?["message"]?["content"] ?? "", scene);
                Debug.Log($"[Planner] {timer.Elapsed.TotalSeconds:0.000}s prompt_tokens={response["usage"]?["prompt_tokens"]} "
                    + $"cached_tokens={response["usage"]?["prompt_tokens_details"]?["cached_tokens"]} output_tokens={response["usage"]?["completion_tokens"]}");
            }
            catch (JsonException) { onError("Invalid interpretation."); yield break; }
            onTurn(turn);
        }

        public void Cancel()
        {
            if (pending == null) return;
            pending.Abort();
            pending.Dispose();
            pending = null;
        }
    }
}
