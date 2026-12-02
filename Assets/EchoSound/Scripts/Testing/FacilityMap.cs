using EchoSound.Generation;
using EchoSound.Rooms;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>The floor plan uses the placed rooms, including the gaps occupied by long corridors.</summary>
    public sealed class FacilityMap : MonoBehaviour
    {
        [SerializeField] private LevelGenerator generator;
        [SerializeField] private FirstPersonPlayer player;
        [SerializeField] private KeyCode mapKey = KeyCode.M;

        private static readonly Color Ink = new Color(.07f, .11f, .14f, .97f);
        private static readonly Color Line = new Color(.23f, .34f, .37f);
        private static readonly Color Unvisited = new Color(.13f, .19f, .23f);
        private static readonly Color Visited = new Color(.19f, .34f, .37f);
        private static readonly Color Here = new Color(.58f, .92f, .84f);
        private static readonly Color Letter = new Color(.88f, .92f, .92f);

        private GeneratedLevel level;
        private Rect[] rooms;
        private bool[] visited;
        private Rect bounds;
        private int current = -1;
        private bool open;
        private GUIStyle title, label, number, darkNumber;

        private void Update()
        {
            if (generator == null || player == null) return;
            if (level != generator.Current) ReadLevel(generator.Current);
            if (level == null) return;
            if (Time.timeScale <= 0f || player.Health != null && !player.Health.IsAlive)
            {
                open = false;
                return;
            }
            if (Cursor.lockState == CursorLockMode.Locked && Input.GetKeyDown(mapKey)) open = !open;

            Vector2 point = PlanPosition(player.transform.position);
            current = -1;
            for (int index = 0; index < rooms.Length; index++)
            {
                if (!rooms[index].Contains(point)) continue;
                current = index;
                visited[index] = true;
                break;
            }
        }

        private void ReadLevel(GeneratedLevel next)
        {
            level = next;
            if (next == null) return;
            rooms = new Rect[next.Rooms.Count];
            visited = new bool[rooms.Length];
            for (int index = 0; index < rooms.Length; index++)
            {
                RoomTemplate room = next.Rooms[index];
                Vector2 centre = PlanPosition(room.transform.position);
                Vector2 size = Vector2.one * room.footprint;
                rooms[index] = new Rect(centre - size * .5f, size);
                Rect rect = rooms[index];
                bounds = index == 0 ? rect : Rect.MinMaxRect(Mathf.Min(bounds.xMin, rect.xMin),
                    Mathf.Min(bounds.yMin, rect.yMin), Mathf.Max(bounds.xMax, rect.xMax), Mathf.Max(bounds.yMax, rect.yMax));
            }
        }

        private Vector2 PlanPosition(Vector3 position)
        {
            Vector3 local = generator.transform.InverseTransformPoint(position);
            return new Vector2(local.x, -local.z);
        }

        private void OnGUI()
        {
            if (level == null || Time.timeScale <= 0f || player.Health != null && !player.Health.IsAlive) return;
            if (Event.current.type != EventType.Repaint) return;
            EnsureStyles();
            Color previous = GUI.color;
            int depth = GUI.depth;
            GUI.depth = -20;
            try
            {
                if (open) DrawMap();
                else GUI.Label(new Rect(Screen.width - 98f, 20f, 80f, 24f), $"{mapKey}  /  MAP", label);
            }
            finally
            {
                GUI.color = previous;
                GUI.depth = depth;
            }
        }

        private void DrawMap()
        {
            float width = Mathf.Min(Screen.width * .91f, 1110f);
            float height = Mathf.Min(Screen.height * .88f, 780f);
            Rect panel = new Rect((Screen.width - width) * .5f, (Screen.height - height) * .5f, width, height);
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(.008f, .019f, .025f, .65f));
            Box(panel, Ink);
            Box(new Rect(panel.x, panel.y, panel.width, 2f), Here);
            GUI.Label(new Rect(panel.x + 23, panel.y + 13, 195, 32), "FACILITY MAP", title);
            GUI.Label(new Rect(panel.xMax - 67, panel.y + 18, 60, 25), $"{mapKey}  CLOSE", label);
            Box(new Rect(panel.x + 22, panel.y + 54, width - 44, 1), Line);
            Box(new Rect(panel.x + 22, panel.yMax - 58, width - 44, 1), Line);

            Rect viewport = new Rect(panel.x + 22, panel.y + 65, width - 44, height - 136);
            float scale = Mathf.Min(viewport.width / bounds.width, viewport.height / bounds.height);
            Vector2 origin = viewport.center - bounds.center * scale;
            DrawFloorPlan(origin, scale);

            Vector2 point = origin + PlanPosition(player.transform.position) * scale;
            Vector3 forward = generator.transform.InverseTransformDirection(player.transform.forward);
            DrawMarker(point, Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);

            string location = current >= 0 ? level.Rooms[current].name : "Connector";
            GUI.Label(new Rect(panel.x + 23, panel.yMax - 52, width - 46, 22), $"{location}    ·    Seed {generator.seed}", label);
            Legend(panel.x + 24, panel.yMax - 24, Here, "You");
            Legend(panel.x + 92, panel.yMax - 24, Visited, "Visited");
            Legend(panel.x + 184, panel.yMax - 24, Unvisited, "Unvisited");
        }

        private void DrawFloorPlan(Vector2 origin, float scale)
        {
            float linkWidth = Mathf.Clamp(generator.catalog.roomSize * scale * .20f, 2f, 19f);
            for (int index = 0; index < rooms.Length; index++)
            {
                for (int side = 0; side < 4; side++)
                {
                    int next = LevelReachability.Neighbour(level.Graph, index, side);
                    if (next <= index) continue;
                    Vector2 a = origin + rooms[index].center * scale;
                    Vector2 b = origin + rooms[next].center * scale;
                    bool vertical = side == (int)DoorSide.North || side == (int)DoorSide.South;
                    Rect link = vertical
                        ? new Rect(a.x - linkWidth * .5f, Mathf.Min(a.y, b.y), linkWidth, Mathf.Abs(a.y - b.y))
                        : new Rect(Mathf.Min(a.x, b.x), a.y - linkWidth * .5f, Mathf.Abs(a.x - b.x), linkWidth);
                    Box(link, visited[index] && visited[next] ? Visited : Line);
                }
            }

            for (int index = 0; index < rooms.Length; index++)
            {
                Rect room = rooms[index];
                Rect tile = new Rect(origin + room.position * scale + Vector2.one * 2f, room.size * scale - Vector2.one * 4f);
                if (tile.width < 2f || tile.height < 2f) continue;
                bool selected = index == current;
                Box(tile, selected ? Here : Line);
                Box(new Rect(tile.x + 1, tile.y + 1, tile.width - 2, tile.height - 2),
                    selected ? Here : visited[index] ? Visited : Unvisited);
                if (tile.width >= 24f) GUI.Label(tile, (index + 1).ToString("00"), selected ? darkNumber : number);
            }
        }

        private static void DrawMarker(Vector2 point, float angle)
        {
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, point);
            Box(new Rect(point.x - 3, point.y - 7, 6, 12), Ink);
            Box(new Rect(point.x - 1, point.y - 11, 2, 10), Letter);
            Box(new Rect(point.x - 2, point.y - 3, 4, 6), Letter);
            GUI.matrix = matrix;
        }

        private void Legend(float x, float y, Color colour, string text)
        {
            Box(new Rect(x, y + 6, 9, 9), colour);
            GUI.Label(new Rect(x + 14, y, 100, 19), text, label);
        }

        private static void Box(Rect rectangle, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rectangle, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void EnsureStyles()
        {
            if (title != null) return;
            title = new GUIStyle(GUI.skin.label) { fontSize = 23, fontStyle = FontStyle.Bold, normal = { textColor = Letter } };
            label = new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = Letter } };
            number = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            darkNumber = new GUIStyle(number) { normal = { textColor = Ink } };
        }
    }
}
