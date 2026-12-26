using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.UI
{
    // The dock hides the mission HUD. The picker belongs to the shared gameplay layer.
    internal sealed class EmoteMenu
    {
        private readonly VisualElement hint, menu;
        private readonly Label hintText, counter;
        private readonly VisualElement[] rows = new VisualElement[ExplorerEmotes.Choices.Count];
        private ExplorerEmote? lastActive;
        private ExplorerEmote highlighted;

        public EmoteMenu(VisualElement root)
        {
            hint = root.Q("emote");
            hintText = hint.Q<Label>("emote-name");
            menu = root.Q("emote-menu");
            counter = menu.Q<Label>("emote-index");
            var list = menu.Q("emote-list");
            list.Clear();
            for (int i = 0; i < rows.Length; i++)
            {
                var move = ExplorerEmotes.Choices[i];
                var row = rows[i] = new VisualElement();
                row.AddToClassList("row");
                row.AddToClassList("emote-option");
                row.Add(PoseIcon(move));
                row.Add(new Label(ExplorerEmotes.Label(move)));
                var arrow = new VisualElement();
                arrow.AddToClassList("arrow");
                row.Add(arrow);
                list.Add(row);
            }
        }

        public void Refresh(ExplorerEmotes moves)
        {
            bool open = moves != null && moves.Choosing;
            hint.EnableInClassList("hidden", moves == null || open);
            menu.EnableInClassList("hidden", !open);
            if (moves == null) return;
            if (lastActive != moves.Active)
            {
                lastActive = moves.Active;
                hintText.text = moves.Dancing ? $"{ExplorerEmotes.Label(moves.Active)}   ·   Stop" : "Emotes   ·   Hold";
            }
            if (!open || highlighted == moves.Highlighted) return;
            highlighted = moves.Highlighted;
            for (int i = 0; i < rows.Length; i++)
            {
                bool selected = ExplorerEmotes.Choices[i] == highlighted;
                rows[i].EnableInClassList("selected", selected);
                if (selected) counter.text = $"{i + 1:00} / {rows.Length:00}";
            }
        }

        internal static VisualElement PoseIcon(ExplorerEmote move)
        {
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("pose");
            icon.generateVisualContent += ctx => DrawPose(ctx.painter2D, move, icon.resolvedStyle.color);
            return icon;
        }

        private static void DrawPose(Painter2D pen, ExplorerEmote move, Color color)
        {
            // Each silhouette uses the same helmet, shoulders and hip joints in a 34 x 36 box.
            pen.strokeColor = color;
            pen.lineWidth = 2.4f;
            pen.lineCap = LineCap.Round;
            pen.lineJoin = LineJoin.Round;
            pen.BeginPath();
            pen.Arc(new Vector2(17, 5), 3, Angle.Degrees(0), Angle.Degrees(360));
            pen.Stroke();
            pen.BeginPath();
            void Limb(int x, int y, int a, int b, int c, int d)
            {
                pen.MoveTo(new Vector2(x, y));
                pen.LineTo(new Vector2(a, b));
                pen.LineTo(new Vector2(c, d));
            }
            int hip = move == ExplorerEmote.Floss ? 22 : 17;
            Limb(17, 11, 17, 15, hip, 21);
            switch (move)
            {
                case ExplorerEmote.SixSeven:
                    Limb(17, 11, 9, 18, 3, 10);
                    Limb(17, 11, 25, 19, 32, 18);
                    break;
                case ExplorerEmote.DefaultStep:
                    Limb(17, 11, 7, 16, 23, 12);
                    Limb(17, 11, 27, 16, 11, 12);
                    break;
                case ExplorerEmote.Floss:
                    Limb(17, 11, 8, 15, 2, 20);
                    Limb(17, 11, 20, 17, 12, 23);
                    break;
                case ExplorerEmote.TocToc:
                    Limb(17, 11, 8, 12, 2, 7);
                    Limb(17, 11, 26, 12, 32, 7);
                    break;
                case ExplorerEmote.Phew:
                    Limb(17, 11, 8, 8, 14, 2);
                    Limb(17, 11, 26, 16, 20, 17);
                    break;
                case ExplorerEmote.Flinch:
                    Limb(17, 11, 6, 14, 11, 4);
                    Limb(17, 11, 28, 14, 23, 4);
                    break;
                default:
                    Limb(17, 11, 10, 14, 7, 22);
                    Limb(17, 11, 27, 12, 30, 3);
                    break;
            }
            Limb(hip, 21, 14, 27, 10, 33);
            if (move == ExplorerEmote.TocToc) Limb(hip, 21, 26, 19, 30, 26);
            else Limb(hip, 21, 21, 27, 25, 33);
            pen.Stroke();
        }
    }
}
