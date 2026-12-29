using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Rooms;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    /// <summary>Project the actual room footprints onto the plan, retaining long corridor gaps.</summary>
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
            int next = -1;
            for (int i = 0; i < rooms.Length; i++)
            {
                if (!rooms[i].Contains(point)) continue;
                next = i;
                break;
            }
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
                    ? rooms[i].center + new Vector2(rooms[i].width, -rooms[i].height) * (.5f * TileFraction)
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
            rooms = new Rect[next.Rooms.Count];
            map.Q<Label>("total").text = $"/ {rooms.Length:00}";
            UpdateCoverage();
            tiles = new Label[rooms.Length];
            salvage = new VisualElement[rooms.Length];
            for (int i = 0; i < rooms.Length; i++)
            {
                RoomTemplate room = next.Rooms[i];
                Vector2 centre = PlanPosition(room.transform.position);
                Vector2 size = Vector2.one * room.footprint;
                Rect rect = rooms[i] = new Rect(centre - size * .5f, size);
                bounds = i == 0 ? rect : Rect.MinMaxRect(Mathf.Min(bounds.xMin, rect.xMin),
                    Mathf.Min(bounds.yMin, rect.yMin), Mathf.Max(bounds.xMax, rect.xMax), Mathf.Max(bounds.yMax, rect.yMax));

                tiles[i] = roomTemplate.Instantiate().Q<Label>("room");
                salvage[i] = tiles[i].Q("salvage");
                roomsLayer.Add(tiles[i]);
                for (int side = 0; side < 4; side++)
                {
                    int neighbour = LevelReachability.Neighbour(next.Graph, i, side);
                    if (neighbour <= i) continue;
                    var line = linkTemplate.Instantiate().Q("link");
                    linesLayer.Add(line);
                    links.Add((i, neighbour, line));
                }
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
            for (int i = 0; i < rooms.Length; i++)
            {
                Vector2 size = rooms[i].size * (scale * TileFraction);
                Place(tiles[i], origin + rooms[i].center * scale, size);
                tiles[i].text = size.x >= 26f ? (i + 1).ToString("00") : "";
            }
            if (markedRun != null) PlaceSalvage(markedRun);

            float thickness = Mathf.Clamp(generator.catalog.roomSize * scale * .11f, 3f, 13f);
            foreach (var link in links)
            {
                Vector2 a = origin + rooms[link.a].center * scale;
                Vector2 b = origin + rooms[link.b].center * scale;
                Vector2 delta = b - a;
                var size = new Vector2(Mathf.Max(Mathf.Abs(delta.x), thickness), Mathf.Max(Mathf.Abs(delta.y), thickness));
                Place(link.line, (a + b) * .5f, size);
            }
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
