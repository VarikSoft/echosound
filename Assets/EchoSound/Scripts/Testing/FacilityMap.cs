using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Rooms;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    /// <summary>
    /// The floor at its real proportions: every room and hall at its true size and place, every link as long
    /// and as wide as it is, and a small mark where each camera hangs. The tablet's plan reads the same shape.
    /// </summary>
    public sealed class FacilityMap : MonoBehaviour
    {
        private const float TileFraction = .77f;
        [SerializeField] private LevelGenerator generator;
        [SerializeField] private FirstPersonPlayer player;
        [SerializeField] private KeyCode mapKey = KeyCode.M;
        [SerializeField] private VisualTreeAsset roomTemplate, linkTemplate;

        private GeneratedLevel level;
        private Rect[] rooms;
        private Label[] tiles;
        private VisualElement[] salvage;
        private readonly List<(int a, int b, VisualElement line)> links = new();
        private readonly List<(Rect rect, bool vertical)> linkShapes = new();
        private readonly List<(VisualElement mark, Vector2 at)> cameraMarks = new();
        // Vent ducts as dashes along their centrelines, in plan metres.
        private readonly List<(VisualElement dash, Vector2 a, Vector2 b)> ventDashes = new();
        private FloorShape shape;
        // Every floor rectangle and what draws it: a room's main tile is its numbered label.
        private readonly List<(FloorShape.Tile tile, VisualElement element)> pieces = new();
        private static readonly string[] TileStates = { "visited", "here", "exit" };
        // Metres a room's box is drawn inside its walls, so rooms that touch read as two.
        private const float Inset = .9f;
        private Rect bounds;
        private int current = -1;
        private bool open;
        private VisualElement map, hint, plan, geometry, marker, locator, coverage, noData;
        private Label location, address, visited, magnification;
        private int explored;
        private ExtractionMission mission;
        private ExtractionRun markedRun;
        private int[] distanceHome;
        private int lastRoom, markedFrom, markedRevision;
        private float zoom = 1f;
        private Vector2 origin;
        private float scale;

        private void Start()
        {
            if (player == null || generator == null) return;
            var root = player.GetComponent<UIDocument>().rootVisualElement;
            hint = root.Q("map-hint");
            map = root.Q("floor-plan");
            mission = generator.GetComponent<ExtractionMission>();
            plan = map.Q("plan");
            geometry = plan.Q("geometry");
            locator = plan.Q("locator");
            marker = plan.Q("marker");
            location = map.Q<Label>("location");
            address = map.Q<Label>("address");
            visited = map.Q<Label>("visited");
            coverage = map.Q("coverage");
            magnification = map.Q<Label>("magnification");
            noData = plan.Q("no-data");
            hint.Q<Label>("map-key").text = map.Q<Label>("close-key").text = mapKey.ToString();
            plan.RegisterCallback<GeometryChangedEvent>(_ => LayoutPlan());
            ShowNoData(generator.Current == null);
        }

        // Before the first descent there is no floor to draw: say so instead of a lone locator in the corner.
        private void ShowNoData(bool empty)
        {
            noData?.EnableInClassList("hidden", !empty);
            locator.EnableInClassList("hidden", empty);
            if (!empty) return;
            map.Q<Label>("seed").text = "SEED ----";
            map.Q<Label>("total").text = "/ --";
            address.text = "DOCK";
            location.text = "Surface";
            visited.text = "00";
            coverage.style.width = Length.Percent(0);
        }

        private void OnDisable()
        {
            open = false;
            if (player) player.MapOpen = false;
            map?.AddToClassList("hidden");
            hint?.AddToClassList("hidden");
        }

        private void Update()
        {
            if (player == null || map == null || generator == null) return;
            if (level != generator.Current) ReadLevel(generator.Current);
            bool playing = level != null && Time.timeScale > 0f && (player.Health == null || player.Health.IsAlive);
            if (!playing || player.IsCaptured) open = false;
            else if (Cursor.lockState == CursorLockMode.Locked && Input.GetKeyDown(mapKey)) open = !open;
            player.MapOpen = open;
            map.EnableInClassList("hidden", !open);
            hint.EnableInClassList("hidden", !playing || open || player.IsCaptured);
            if (!playing) return;

            Vector2 point = PlanPosition(player.transform.position);
            int found = shape.RoomAt(point, out bool inside);
            int next = inside ? found : -1;
            if (next != current)
            {
                if (current >= 0) tiles[current].RemoveFromClassList("here");
                current = next;
                if (current >= 0)
                {
                    lastRoom = current;
                    if (!tiles[current].ClassListContains("visited"))
                    {
                        tiles[current].AddToClassList("visited");
                        explored++;
                        UpdateCoverage();
                    }
                    tiles[current].AddToClassList("here");
                    location.text = level.Rooms[current].displayName;
                    address.text = $"ROOM {current + 1:00}";
                    foreach (var link in links)
                        if (tiles[link.a].ClassListContains("visited") && tiles[link.b].ClassListContains("visited"))
                            link.line.AddToClassList("visited");
                }
                else ShowCorridor();
            }
            if (!open) return;
            if (mission != null && mission.Run != null) MarkSalvage(mission.Run);
            // The other rectangles of an L-shaped room or a bent hallway look like its numbered tile.
            foreach (var (tile, element) in pieces)
                if (!tile.Main)
                    foreach (string state in TileStates) element.EnableInClassList(state, tiles[tile.Room].ClassListContains(state));
            float nextZoom = Mathf.Clamp(zoom + Input.mouseScrollDelta.y * .25f, 1f, 3f);
            if (nextZoom != zoom)
            {
                zoom = nextZoom;
                LayoutPlan();
            }
            MoveMarker();
        }

        private void UpdateCoverage()
        {
            visited.text = explored.ToString("00");
            coverage.style.width = Length.Percent(100f * explored / Mathf.Max(1, rooms.Length));
        }

        private void ShowCorridor()
        {
            address.text = "IN TRANSIT";
            location.text = "Corridor";
        }

        private void MarkSalvage(ExtractionRun run)
        {
            if (markedRun == run && markedRevision == run.Revision && markedFrom == lastRoom) return;
            if (markedRun != run || markedRevision != run.Revision)
            {
                markedRun = run;
                PlaceSalvage(run);
                tiles[0].AddToClassList("exit");
                map.Q("salvage-legend").RemoveFromClassList("hidden");
                map.Q("contract-legend").EnableInClassList("hidden", run.ContractRoom < 0);
                map.Q("heavy-legend").EnableInClassList("hidden", run.HeavyRoom < 0 || run.IsDelivered(run.HeavyRoom));
                markedRevision = run.Revision;
            }
            markedFrom = lastRoom;
            foreach (var link in links) link.line.RemoveFromClassList("route");
            if (run.Hand < 0 && !run.QuotaMet) return;

            // Follow decreasing graph distance, including when a long corridor spans multiple cells.
            int room = lastRoom;
            while (room > 0)
            {
                int previous = room;
                foreach (var link in links)
                {
                    if (link.a != room && link.b != room) continue;
                    int other = link.a == room ? link.b : link.a;
                    if (distanceHome[other] >= distanceHome[room]) continue;
                    link.line.AddToClassList("route");
                    room = other;
                    break;
                }
                if (room == previous) break;
            }
        }

        private void PlaceSalvage(ExtractionRun run)
        {
            for (int i = 1; i < tiles.Length; i++)
            {
                var icon = salvage[i];
                bool available = run.ValueAt(i) > 0;
                icon.EnableInClassList("hidden", !available);
                if (!available) continue;
                var core = mission.CoreAt(i);
                bool heavy = i == run.HeavyRoom;
                icon.EnableInClassList("heavy-cargo", heavy);
                icon.EnableInClassList("rare", core && core.Rare);
                icon.EnableInClassList("contract-target", core && core.ContractTarget);
                Vector3 world = heavy ? mission.HeavyMarkerPosition : core.transform.position;
                // A dropped core may be in a different room or halfway down a corridor.
                Vector2 position = !heavy && world == level.Rooms[i].AnchorPosition
                    ? shape.Main(i).center + new Vector2(shape.Main(i).width, -shape.Main(i).height) * (.5f * TileFraction)
                    : PlanPosition(world);
                icon.style.left = origin.x + position.x * scale;
                icon.style.top = origin.y + position.y * scale;
            }
        }

        private void ReadLevel(GeneratedLevel next)
        {
            level = next;
            current = -1;
            var roomsLayer = plan.Q("rooms");
            var linesLayer = plan.Q("links");
            roomsLayer.Clear();
            linesLayer.Clear();
            links.Clear();
            linkShapes.Clear();
            cameraMarks.Clear();
            ShowNoData(next == null);
            if (next == null) return;

            ShowCorridor();
            lastRoom = 0;
            markedRun = null;
            markedRevision = markedFrom = -1;
            distanceHome = next.Graph.Distances();
            zoom = 1f;
            explored = 0;
            map.Q<Label>("seed").text = $"SEED {generator.seed}";
            shape = FloorShape.Read(next, generator.transform);
            rooms = shape.Rooms;
            bounds = shape.Bounds;
            map.Q<Label>("total").text = $"/ {rooms.Length:00}";
            UpdateCoverage();
            tiles = new Label[rooms.Length];
            salvage = new VisualElement[rooms.Length];
            for (int i = 0; i < rooms.Length; i++)
            {
                tiles[i] = roomTemplate.Instantiate().Q<Label>("room");
                salvage[i] = tiles[i].Q("salvage");
            }
            // Tiles that reach over another's wall come last, so they are drawn on top of it.
            pieces.Clear();
            foreach (var tile in shape.Tiles)
            {
                VisualElement element = tile.Main ? tiles[tile.Room] : new VisualElement { pickingMode = PickingMode.Ignore };
                if (!tile.Main) element.AddToClassList("tile");
                if (tile.Open.x > 0) element.style.borderLeftWidth = 0;
                if (tile.Open.y > 0) element.style.borderRightWidth = 0;
                if (tile.Open.z > 0) element.style.borderTopWidth = 0;
                if (tile.Open.w > 0) element.style.borderBottomWidth = 0;
                roomsLayer.Add(element);
                pieces.Add((tile, element));
            }
            foreach (var (a, b, rect, vertical) in shape.Links)
            {
                var line = linkTemplate.Instantiate().Q("link");
                linesLayer.Add(line);
                links.Add((a, b, line));
                linkShapes.Add((rect, vertical));
            }
            // Vents dashed along their ducts, from wall to wall, under the rooms.
            ventDashes.Clear();
            foreach (var network in Ventilation.Networks)
                foreach (var line in network.lines)
                    for (int k = 1; k < line.Count; k++)
                    {
                        Vector2 a = PlanPosition(line[k - 1]), b = PlanPosition(line[k]);
                        int dashes = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(a, b) / 2.2f));
                        for (int d = 0; d < dashes; d++)
                        {
                            var dash = new VisualElement { pickingMode = PickingMode.Ignore };
                            dash.AddToClassList("vent-dash");
                            linesLayer.Add(dash);
                            ventDashes.Add((dash, Vector2.Lerp(a, b, d / (float)dashes), Vector2.Lerp(a, b, (d + .55f) / dashes)));
                        }
                    }
            // Where the cameras hang: a small square each, no buttons.
            foreach (var rig in RoomCameras.Current)
            {
                if (!rig.pivot) continue;
                var mark = new VisualElement { pickingMode = PickingMode.Ignore };
                mark.AddToClassList("cam-mark");
                roomsLayer.Add(mark);
                cameraMarks.Add((mark, PlanPosition(rig.pivot.position)));
            }
            // Draw all icons above the tiles, even if a core has changed rooms.
            foreach (var icon in salvage) roomsLayer.Add(icon);
            LayoutPlan();
        }

        private Vector2 PlanPosition(Vector3 position)
        {
            Vector3 local = generator.transform.InverseTransformPoint(position);
            return new Vector2(local.x, -local.z);
        }

        private void LayoutPlan()
        {
            var viewport = plan.contentRect;
            if (level == null || rooms.Length == 0 || !(viewport.width > 0 && viewport.height > 0)) return;
            scale = zoom * Mathf.Min(viewport.width / bounds.width, viewport.height / bounds.height);
            magnification.text = zoom.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
            origin = viewport.center - bounds.center * scale;
            // Inset only where a wall is drawn: parts of one hall meet edge to edge, and a part that meets
            // only some of a longer edge reaches past that edge's wall line to hide it.
            float reachOver = Inset + 4f / scale;
            float Side(float open) => open == FloorShape.Over ? -reachOver : open == FloorShape.Flush ? 0 : Inset;
            foreach (var (tile, element) in pieces)
            {
                Rect r = tile.Rect;
                Vector4 e = tile.Open;
                r = Rect.MinMaxRect(r.xMin + Side(e.x), r.yMin + Side(e.z), r.xMax - Side(e.y), r.yMax - Side(e.w));
                Vector2 size = r.size * scale;
                Place(element, origin + r.center * scale, size);
                if (tile.Main) tiles[tile.Room].text = size.x >= 26f && size.y >= 18f ? (tile.Room + 1).ToString("00") : "";
            }
            if (markedRun != null) PlaceSalvage(markedRun);

            // Links at their real width, reaching into the insets so they meet the drawn walls.
            for (int k = 0; k < links.Count; k++)
            {
                var (rect, vertical) = linkShapes[k];
                Vector2 size = rect.size * scale;
                float reach = Inset * 2 * scale;
                if (vertical) size.y += reach; else size.x += reach;
                size = Vector2.Max(size, Vector2.one * 3);
                Place(links[k].line, origin + rect.center * scale, size);
            }
            float thick = Mathf.Max(2, scale * .7f);
            foreach (var (dash, a, b) in ventDashes)
            {
                Vector2 lo = Vector2.Min(a, b), hi = Vector2.Max(a, b);
                Place(dash, origin + (lo + hi) * .5f * scale, Vector2.Max((hi - lo) * scale, Vector2.one * thick));
            }
            float markSize = Mathf.Clamp(scale * 2.2f, 7, 14);
            foreach (var (mark, at) in cameraMarks) Place(mark, origin + at * scale, Vector2.one * markSize);
            MoveMarker();
        }

        private static void Place(VisualElement element, Vector2 centre, Vector2 size)
        {
            element.style.left = centre.x - size.x * .5f;
            element.style.top = centre.y - size.y * .5f;
            element.style.width = size.x;
            element.style.height = size.y;
        }

        private void MoveMarker()
        {
            Vector2 point = origin + PlanPosition(player.transform.position) * scale;
            Vector3 forward = generator.transform.InverseTransformDirection(player.transform.forward);
            // At 1x show the entire floor. When zooming, follow the player up to each map edge.
            Vector2 travel = Vector2.Max(Vector2.zero, (bounds.size * scale - plan.contentRect.size) * .5f);
            Vector2 focus = plan.contentRect.center - point;
            geometry.style.translate = new Translate(Mathf.Clamp(focus.x, -travel.x, travel.x),
                Mathf.Clamp(focus.y, -travel.y, travel.y));
            locator.style.left = point.x;
            locator.style.top = point.y;
            marker.style.rotate = new Rotate(new Angle(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg));
        }
    }
}
