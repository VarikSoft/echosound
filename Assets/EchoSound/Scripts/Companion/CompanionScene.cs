using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using EchoSound.Interaction;

namespace EchoSound.Companion
{
    /// <summary>
    /// One order's view of the world for the language model: where the player and the companion are, the objects
    /// they may act on with their sides and distances already worked out for both, and every action that is
    /// allowed right now. The model copies actions from that list, so it cannot invent targets.
    /// Without a named room, only the rooms the player and the companion are in can be acted on.
    /// </summary>
    public sealed class CompanionScene
    {
        public enum StepKind { Follow, Wait, Come, Escort, GoToRoom, Use }

        public readonly struct Step
        {
            public readonly StepKind Kind;
            public readonly Interactable Target;
            public readonly InteractionAction Action;
            public readonly int Room;

            public Step(StepKind kind, Interactable target = null, InteractionAction action = default, int room = 0)
            {
                Kind = kind;
                Target = target;
                Action = action;
                Room = room;
            }
        }

        /// <summary>The scene as plain text, ending with the list of allowed actions.</summary>
        public string Text { get; private set; }
        /// <summary>Every allowed action, exactly as the model must write it.</summary>
        public IReadOnlyList<string> Actions => actions;
        /// <summary>Names the model can see, such as "door 3-4", with the objects they stand for.</summary>
        public IReadOnlyDictionary<string, Interactable> Names => names;

        private readonly List<string> actions = new List<string>();
        private readonly Dictionary<string, Step> steps = new Dictionary<string, Step>();
        private readonly Dictionary<string, Interactable> names = new Dictionary<string, Interactable>();

        public bool TryGet(string action, out Step step) => steps.TryGetValue(action ?? "", out step);

        public static CompanionScene Build(CompanionPerception perception, CompanionAgent body, Interactable aimed, string words)
        {
            var scene = new CompanionScene();
            scene.Describe(perception, body, aimed, words);
            return scene;
        }

        private void Describe(CompanionPerception perception, CompanionAgent body, Interactable aimed, string words)
        {
            RoomMap map = perception.Rooms;
            Transform player = body.curator;
            Transform self = body.transform;
            Place playerPlace = map != null && player != null ? map.Locate(player.position) : default;
            Place ownPlace = map != null ? map.Locate(self.position) : default;

            Add("follow", new Step(StepKind.Follow));
            Add("wait", new Step(StepKind.Wait));
            Add("come", new Step(StepKind.Come));
            Add("escort", new Step(StepKind.Escort));

            // The rooms the player and the companion are in, plus any room the player names by number.
            var current = new SortedSet<int>(playerPlace.Rooms.Concat(ownPlace.Rooms));
            var named = new SortedSet<int>(map == null ? Enumerable.Empty<int>() : RoomNumbers.Mentioned(words).Where(map.Exists));
            List<Interactable> objects;
            if (map != null && (current.Count > 0 || named.Count > 0))
                objects = map.ObjectsIn(current.Concat(named));
            else
                objects = perception.Perceived();
            if (aimed != null && !objects.Contains(aimed)) aimed = null;
            objects.Sort((a, b) => Distance(self, a).CompareTo(Distance(self, b)));

            var text = new StringBuilder();
            text.Append("Player: ").Append(player == null ? "not found"
                : map != null ? playerPlace.ToString() : Mathf.RoundToInt(Vector3.Distance(player.position, self.position)) + " m from you");
            if (aimed != null) text.Append(", looking at ").Append(NameOf(map, aimed, objects));
            text.AppendLine(".");
            text.Append("You: ").Append(map != null ? ownPlace + ", " : "").Append(body.Activity).AppendLine(".");

            if (objects.Count == 0) text.AppendLine("No objects you can use.");
            foreach (Interactable item in objects)
            {
                string name = NameOf(map, item, objects);
                names[name] = item;
                text.Append("- ").Append(name).Append(": ");
                if (map != null) text.Append(WhereIs(map, item)).Append(", ");
                text.Append(item.State).Append(".");
                if (player != null) text.Append(" Player's ").Append(Side(player, item.transform.position)).Append(", ").Append(Meters(player, item)).Append(';');
                text.Append(" your ").Append(Side(self, item.transform.position)).Append(", ").Append(Meters(self, item)).AppendLine(".");
                foreach (InteractionAction action in item.Actions)
                    Add(action.Verb() + " " + name, new Step(StepKind.Use, item, action));
            }

            if (map != null)
            {
                var reachable = new SortedSet<int>(current.Concat(named));
                foreach (int room in current)
                {
                    List<int> next = map.Neighbours(room);
                    reachable.UnionWith(next);
                    if (next.Count > 0) text.Append("Rooms next to room ").Append(room).Append(": ").Append(string.Join(", ", next)).AppendLine(".");
                }
                foreach (int room in reachable) Add("go room " + room, new Step(StepKind.GoToRoom, room: room));
                text.Append("Map: rooms 1 to ").Append(map.Count).AppendLine(".");
            }
            text.Append("Actions: ").Append(string.Join(", ", actions));
            Text = text.ToString();
        }

        private void Add(string action, Step step)
        {
            if (steps.ContainsKey(action)) return;
            steps[action] = step;
            actions.Add(action);
        }

        // Doors are named by the rooms they connect ("door 3-4"), so a room number never looks like a door number.
        // Other objects, and every object in scenes without a map, get a letter.
        private static string NameOf(RoomMap map, Interactable item, List<Interactable> objects)
        {
            IReadOnlyList<int> rooms = map?.RoomsOf(item);
            if (item is Door && rooms != null && rooms.Count == 2)
                return $"door {Mathf.Min(rooms[0], rooms[1])}-{Mathf.Max(rooms[0], rooms[1])}";
            int index = objects.IndexOf(item);
            return item.Kind + " " + Letter(index < 0 ? objects.Count : index);
        }

        private static string Letter(int index)
        {
            string name = "";
            for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
            return name;
        }

        private static string WhereIs(RoomMap map, Interactable item)
        {
            IReadOnlyList<int> rooms = map.RoomsOf(item);
            if (rooms.Count == 2) return $"between room {rooms[0]} and room {rooms[1]}";
            if (rooms.Count == 1) return $"in room {rooms[0]}";
            return "outside the rooms";
        }

        private static string Side(Transform viewer, Vector3 point)
        {
            Vector3 offset = point - viewer.position;
            Vector3 forward = viewer.forward;
            offset.y = forward.y = 0;
            if (offset.sqrMagnitude < 0.25f) return "here";
            float angle = Vector3.SignedAngle(forward, offset, Vector3.up);
            if (Mathf.Abs(angle) <= 45) return "front";
            if (Mathf.Abs(angle) >= 135) return "back";
            return angle > 0 ? "right" : "left";
        }

        private static float Distance(Transform viewer, Interactable item) => Vector3.Distance(viewer.position, item.transform.position);

        private static string Meters(Transform viewer, Interactable item)
            => Mathf.RoundToInt(Distance(viewer, item)).ToString(CultureInfo.InvariantCulture) + " m";
    }

    /// <summary>
    /// Room numbers in the player's words: digits and number words up to twenty, in English and Polish.
    /// This is the only text the game reads itself; it decides which far rooms the model may act on.
    /// </summary>
    public static class RoomNumbers
    {
        private static readonly string[] English = { "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
            "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty" };
        private static readonly string[] Polish = { "jeden", "dwa", "trzy", "cztery", "piec", "szesc", "siedem", "osiem", "dziewiec", "dziesiec",
            "jedenascie", "dwanascie", "trzynascie", "czternascie", "pietnascie", "szesnascie", "siedemnascie", "osiemnascie",
            "dziewietnascie", "dwadziescia" };
        // Polish ordinals take case endings: "trzecim", "trzeciego", "piątym".
        private static readonly string[] PolishOrdinals = { "pierwsz", "drug", "trzec", "czwart", "piat", "szost", "siodm", "osm", "dziewiat",
            "dziesiat", "jedenast", "dwunast", "trzynast", "czternast", "pietnast", "szesnast", "siedemnast", "osiemnast", "dziewietnast",
            "dwudziest" };
        private static readonly Regex Ordinal = new Regex("^(" + string.Join("|", PolishOrdinals) + ")(y|i|ego|iego|ym|im|emu|iemu|a|ej|e)$",
            RegexOptions.CultureInvariant);

        public static IEnumerable<int> Mentioned(string words)
        {
            var found = new SortedSet<int>();
            foreach (string word in CompanionLanguage.Simplify(words).Split(' '))
            {
                if (word.Length == 0) continue;
                if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int digits)) found.Add(digits);
                int index = System.Array.IndexOf(English, word);
                if (index < 0) index = System.Array.IndexOf(Polish, word);
                if (index >= 0) found.Add(index + 1);
                Match ordinal = Ordinal.Match(word);
                if (ordinal.Success) found.Add(System.Array.IndexOf(PolishOrdinals, ordinal.Groups[1].Value) + 1);
            }
            return found;
        }
    }
}
