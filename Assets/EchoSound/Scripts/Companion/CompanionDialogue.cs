using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace EchoSound.Companion
{
    /// <summary>
    /// Short-term memory of the conversation: the last few exchanges, sent to the language model with each order
    /// so follow-ups such as "and the other one?" or the player's name keep their meaning.
    /// </summary>
    public sealed class CompanionDialogue
    {
        private const int MaxExchanges = 4;
        private const int MaxCharacters = 600;

        private readonly Queue<(string Player, string Echo)> exchanges = new Queue<(string Player, string Echo)>();

        public JArray RecentMessages()
        {
            var messages = new JArray();
            foreach (var exchange in exchanges)
            {
                messages.Add(new JObject { ["role"] = "user", ["content"] = exchange.Player });
                messages.Add(new JObject { ["role"] = "assistant", ["content"] = exchange.Echo });
            }
            return messages;
        }

        public void Remember(string player, string reply)
        {
            if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(reply)) return;
            if (exchanges.Count == MaxExchanges) exchanges.Dequeue();
            exchanges.Enqueue((Shorten(player), Shorten(reply)));
            int characters = 0;
            foreach (var exchange in exchanges) characters += exchange.Player.Length + exchange.Echo.Length;
            while (exchanges.Count > 2 && characters > MaxCharacters)
            {
                var oldest = exchanges.Dequeue();
                characters -= oldest.Player.Length + oldest.Echo.Length;
            }
        }

        private static string Shorten(string text)
        {
            if (text.Length <= 160) return text;
            int end = text.LastIndexOfAny(new[] { '.', '!', '?' }, 159);
            if (end < 20) end = text.LastIndexOf(' ', 159);
            return text.Substring(0, end > 0 ? end + 1 : 160).TrimEnd();
        }

        public void Reset() => exchanges.Clear();
    }
}
