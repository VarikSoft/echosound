using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.UI;
using EchoSound.VFX;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    /// <summary>
    /// Bought camera tablet. The key raises a hand-held screen showing the level's room cameras,
    /// placed when the level is generated. Each camera sweeps slowly left and right and sees
    /// through the same red sonar view as night vision; A/D switch cameras. The diver stands
    /// still while the tablet is up. A quiet room is black: the ping key sends a weak real sound
    /// from the camera, heard by monsters and seen by the whole crew, at most once per cooldown.
    /// </summary>
    public sealed class CameraTablet : MonoBehaviour
    {
        public KeyCode toggleKey = KeyCode.Tab;
        public KeyCode pingKey = KeyCode.Space;
        [Min(.5f)] public float pingCooldown = 5f;
        [Min(1)] public float pingRadius = 20f;
        [Range(.1f, 2)] public float pingLoudness = .5f;

        /// <summary>Marks a tablet ping on the sound bus so the crew relay can forward it.</summary>
        public const string PingTag = "Tablet";

        private const float Brightness = 1.5f;

        private sealed class Feed
        {
            public Camera camera;
            public EcholocationEffect effect;
            public Transform pivot;
            public Vector3 lookAt;
            public string room;
        }

        private readonly List<Feed> feeds = new();
        private FirstPersonPlayer player;
        private ExplorerAvatar avatar;
        private GameObject model;
        private VisorHUD visor;
        private RenderTexture screen;
        private UIDocument document;
        private VisualElement tablet, picture, statics;
        private Label title, rec, hint;
        private int current;
        private bool open;
        private float raise, nextPing, staticUntil;

        public bool IsOpen => open;
        /// <summary>True while the prop is in the hands, for the crew pose.</summary>
        public static bool LocalHeld { get; private set; }

        private void Start()
        {
            player = GetComponent<FirstPersonPlayer>();
            avatar = GetComponentInChildren<ExplorerAvatar>();
            BuildScreen();
            Hint();
        }

        private void Update()
        {
            if (!visor) Hint();
            // The cursor is free while the tablet is up, for the camera buttons on its map.
            bool playing = Time.timeScale > 0f && (open || Cursor.lockState == CursorLockMode.Locked);
            bool blocked = !player || player.IsCaptured || player.CrewDowned;
            // The hands are needed: no tablet while carrying salvage.
            bool busy = avatar && avatar.Carry.Holding && avatar.Carry.Held != model;
            if (open && blocked) Close();
            else if (playing && !blocked && Input.GetKeyDown(toggleKey) && (open || !busy))
            {
                if (open) Close();
                else Open();
            }
            if (open && playing)
            {
                if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) Switch(-1);
                if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) Switch(1);
                if (Input.mouseScrollDelta.y > .1f) Switch(-1);
                else if (Input.mouseScrollDelta.y < -.1f) Switch(1);
                if (Input.GetKeyDown(pingKey) && raise >= 1) Ping();
            }

            raise = Mathf.MoveTowards(raise, open ? 1 : 0, Time.unscaledDeltaTime * 2.2f);
            Animate();
            bool live = open && raise >= 1 && feeds.Count > 0 && !Broken(current);
            for (int i = 0; i < feeds.Count; i++)
            {
                if (!feeds[i].camera) continue;
                bool on = live && i == current;
                if (feeds[i].camera.enabled != on) feeds[i].camera.enabled = on;
                if (feeds[i].effect.enabled != on) feeds[i].effect.enabled = on;
            }
            if (live)
            {
                NightVision.Glow(this, true);
                if (Mathf.Max(0, Mathf.Ceil(nextPing - Time.time)) != shownCooldown || RoomCameras.Pings != shownPings ||
                    Broken(current) != shownBroken) Caption();
            }
        }

        private void OnDisable()
        {
            if (open) Close();
            if (document) document.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (document) document.gameObject.SetActive(true);
        }

        private void OnDestroy()
        {
            NightVision.Glow(this, false);
            if (document) Destroy(document.gameObject);
            if (screen) screen.Release();
            if (model) Destroy(model);
        }

        /// <summary>Called at departure: the tablet starts lowered.</summary>
        public void Lower()
        {
            if (open) Close();
            raise = 0;
            Animate();
        }

        private void Open()
        {
            Build();
            open = true;
            if (player) player.HoldStill = true;
            LocalHeld = true;
            EchoSound.Sound.PushToTalkVoice.ScreenUp = true;
            if (avatar) model = TabletProp.Raise(avatar, player ? player.view : null, model);
            current = Mathf.Clamp(current, 0, Mathf.Max(0, feeds.Count - 1));
            Shader.SetGlobalFloat("_EchoWaveVariant", NightVision.Variant);
            staticUntil = Time.unscaledTime + .35f;
            BuildMap();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Caption();
        }

        private void Close()
        {
            open = false;
            if (Time.timeScale > 0f)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            if (player) player.HoldStill = false;
            LocalHeld = false;
            EchoSound.Sound.PushToTalkVoice.ScreenUp = false;
            TabletProp.Lower(avatar, model);
            NightVision.Glow(this, false);
        }

        private void Switch(int step)
        {
            if (feeds.Count < 2) return;
            Select((current + step + feeds.Count) % feeds.Count);
        }

        private void Select(int index)
        {
            if (index < 0 || index >= feeds.Count) return;
            current = index;
            staticUntil = Time.unscaledTime + .25f;
            Caption();
        }

        // A weak click from the camera speaker. It is an ordinary sound: it lights the room for
        // every diver who sees it and monsters hear it like any other noise.
        private void Ping()
        {
            if (feeds.Count == 0 || Time.time < nextPing) return;
            var feed = feeds[current];
            if (!feed.pivot) return;
            // The speakers share one recharging cell; a smashed camera has no speaker.
            if (!RoomCameras.TryPing(RoomCameras.Find(feed.pivot), pingRadius, pingLoudness, PingTag)) return;
            nextPing = Time.time + pingCooldown;
            Caption();
        }

        private float shownCooldown;
        private int shownPings = -1;
        private bool shownBroken;

        private bool Broken(int index) => index >= 0 && index < feeds.Count && RoomCameras.Find(feeds[index].pivot) is { broken: true };

        // ---- Cameras ----

        // Looks through the level's room cameras, adding a lens to each the first time.
        private void Build()
        {
            var rigs = RoomCameras.Current;
            if (feeds.Count == rigs.Count && !feeds.Exists(f => !f.camera)) return;
            feeds.Clear();
            current = 0;
            foreach (var rig in rigs)
            {
                if (!rig.pivot) continue;
                var eye = rig.front.GetComponentInChildren<Camera>(true);
                if (!eye)
                {
                    eye = new GameObject("Lens").AddComponent<Camera>();
                    eye.transform.SetParent(rig.front, false);
                    eye.enabled = false;
                    eye.fieldOfView = 72;
                    eye.nearClipPlane = .05f;
                    eye.farClipPlane = 60;
                    eye.clearFlags = CameraClearFlags.SolidColor;
                    eye.backgroundColor = Color.black;
                    eye.cullingMask &= ~(1 << VisorHUD.Layer);
                    var lensEffect = eye.gameObject.AddComponent<EcholocationEffect>();
                    lensEffect.UseShader(NightVision.View);
                    lensEffect.masterBrightness *= Brightness;
                    lensEffect.enabled = false;
                }
                eye.targetTexture = screen;
                feeds.Add(new Feed { camera = eye, effect = eye.GetComponent<EcholocationEffect>(), pivot = rig.front, lookAt = rig.lookAt, room = rig.room });
            }
        }
        // ---- Screen ----

        private void BuildScreen()
        {
            screen = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32) { name = "Camera tablet" };
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("Visor/Theme");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.match = 1;
            settings.sortingOrder = 50;
            var holder = new GameObject("Camera tablet UI");
            holder.SetActive(false);
            document = holder.AddComponent<UIDocument>();
            document.panelSettings = settings;
            holder.SetActive(true);

            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            var font = Resources.Load<Font>("Visor/Tiny5");

            // The window sits over the screen of the tablet the diver holds; Place() keeps it there.
            tablet = Box(root, Color.black);
            tablet.style.overflow = Overflow.Hidden;

            picture = new Image { image = screen, scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            picture.style.position = Position.Absolute;
            picture.style.backgroundColor = Color.black;
            picture.style.left = picture.style.right = picture.style.top = picture.style.bottom = 0;
            tablet.Add(picture);

            statics = Box(tablet, new Color(.75f, .8f, .8f));
            statics.style.left = statics.style.right = statics.style.top = statics.style.bottom = 0;

            title = Text(tablet, font, 30, new Color(.31f, .92f, .77f));
            rec = Text(tablet, font, 26, new Color(1, .3f, .25f));
            rec.text = "REC";
            rec.style.unityTextAlign = TextAnchor.UpperRight;
            dot = Box(rec, new Color(1, .3f, .25f));
            hint = Text(tablet, font, 22, new Color(.31f, .92f, .77f, .8f));
            // Bottom left: the map takes the bottom right.
            hint.style.right = Length.Percent(48);
            hint.style.unityTextAlign = TextAnchor.MiddleLeft;

            mapBox = Box(tablet, Color.clear);
            mapBox.style.right = Length.Percent(2.5f);
            mapBox.style.bottom = Length.Percent(4);
            mapBox.style.width = Length.Percent(MapWidth);
            mapBox.style.height = Length.Percent(MapHeight);
            Animate();
        }

        private VisualElement dot;
        private readonly Vector3[] corners = new Vector3[4];

        // Fit the window to the held screen as the camera sees it, and scale the captions with it.
        private void Place()
        {
            var root = document.rootVisualElement;
            var size = root.layout.size;
            if (!model || !player || !player.view || float.IsNaN(size.x) || size.x <= 0) { tablet.style.display = DisplayStyle.None; return; }
            TabletProp.ScreenCorners(model.transform, corners);
            float minX = 1, minY = 1, maxX = 0, maxY = 0;
            foreach (var corner in corners)
            {
                var v = player.view.WorldToViewportPoint(corner);
                if (v.z <= 0) { tablet.style.display = DisplayStyle.None; return; }
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y);
            }
            float w = (maxX - minX) * size.x, h = (maxY - minY) * size.y;
            tablet.style.left = minX * size.x;
            tablet.style.top = (1 - maxY) * size.y;
            tablet.style.width = w;
            tablet.style.height = h;
            float unit = h / 800f;
            title.style.fontSize = 30 * unit;
            title.style.left = 26 * unit;
            title.style.top = 18 * unit;
            rec.style.fontSize = 26 * unit;
            rec.style.right = 26 * unit;
            rec.style.top = 20 * unit;
            rec.style.width = 90 * unit;
            dot.style.width = dot.style.height = 16 * unit;
            Radius(dot, 8 * unit);
            dot.style.left = 4 * unit;
            dot.style.top = 6 * unit;
            hint.style.fontSize = 22 * unit;
            ScaleMap(unit);
            hint.style.bottom = 16 * unit;
            hint.style.left = 26 * unit;
        }
        // ---- Map: a wire plan of the floor at its real proportions, a button on each camera, as on a security console ----

        private const float MapWidth = 44, MapHeight = 76;
        private static readonly Color Wire = new(.92f, .94f, .94f, .9f);
        private static readonly Color Idle = new(.28f, .3f, .3f, .92f);
        private static readonly Color Picked = new(.62f, .78f, .12f);
        private VisualElement mapBox, plan, youDot;
        private Label mapTitle, youLabel;
        private readonly List<Label> camButtons = new();
        private readonly List<VisualElement> wires = new();
        private readonly List<(VisualElement room, Vector4 open)> tiles = new();
        private GeneratedLevel mapFor;
        private LevelGenerator generator;
        private Vector2 mapMin;
        private float mapScale, mapAspect;

        private void BuildMap()
        {
            if (!generator) generator = FindAnyObjectByType<LevelGenerator>();
            var level = generator ? generator.Current : null;
            if (level == mapFor && camButtons.Count == feeds.Count) return;
            mapFor = level;
            mapBox.Clear();
            camButtons.Clear();
            wires.Clear();
            youDot = null;
            if (level == null || level.Rooms.Count == 0) return;

            var font = Resources.Load<Font>("Visor/Tiny5");
            mapTitle = Text(mapBox, font, 30, Wire);
            mapTitle.style.left = 0;
            mapTitle.style.top = 0;
            // The plan sits under the room title.
            plan = new VisualElement { pickingMode = PickingMode.Ignore };
            plan.style.position = Position.Absolute;
            plan.style.left = plan.style.right = plan.style.bottom = 0;
            plan.style.top = Length.Percent(PlanTop);
            mapBox.Add(plan);

            // Rooms, halls and links at their real size and place: the same shape as the facility map.
            shape = FloorShape.Read(level, generator.transform);
            var bounds = shape.Bounds;
            // The plan box is a share of a screen with the tablet's proportions; fit the floor with a margin.
            mapAspect = MapWidth * TabletProp.ScreenWidth / (MapHeight * (1 - PlanTop / 100) * TabletProp.ScreenHeight);
            mapScale = Mathf.Min(mapAspect * .94f / bounds.width, .94f / bounds.height);
            mapMin = bounds.center - new Vector2(mapAspect, 1) * (.5f / mapScale);
            mapTitle.style.left = Length.Percent(Map(bounds.min).x);

            // Links as single wires along their length, from wall to wall; rooms as outlines.
            float thin = .0035f / mapScale;
            foreach (var (_, _, rect, vertical) in shape.Links)
            {
                Vector2 c = rect.center;
                Vector2 a = vertical ? new Vector2(c.x, rect.yMin - Inset) : new Vector2(rect.xMin - Inset, c.y);
                Vector2 b = vertical ? new Vector2(c.x, rect.yMax + Inset) : new Vector2(rect.xMax + Inset, c.y);
                var link = Box(plan, Wire);
                MapRect(link, new Rect(a - Vector2.one * thin, b - a + Vector2.one * thin * 2));
            }
            // Vents dashed along their ducts, from wall to wall.
            foreach (var vent in Ventilation.Current)
                for (int k = 1; k < vent.path.Count; k++)
                {
                    Vector2 a = Plan(vent.path[k - 1]), b = Plan(vent.path[k]);
                    float length = Vector2.Distance(a, b), dash = 1.1f;
                    int dashes = Mathf.Max(1, Mathf.RoundToInt(length / (dash * 2)));
                    for (int d = 0; d < dashes; d++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, d / (float)dashes), q = Vector2.Lerp(a, b, (d + .55f) / dashes);
                        var piece = Box(plan, VentLine);
                        MapRect(piece, new Rect(Vector2.Min(p, q) - Vector2.one * thin, Vector2.Max(p, q) - Vector2.Min(p, q) + Vector2.one * thin * 2));
                    }
                }
            // Rooms as outlines round every floor rectangle. Parts of one hall meet with no line between them; a
            // part that meets only some of a longer edge is filled over that edge's line to hide it.
            tiles.Clear();
            foreach (var tile in shape.Tiles)
            {
                var room = Box(plan, Color.black);
                float Side(float open) => open == FloorShape.Over ? -Inset - 2 : open == FloorShape.Flush ? 0 : Inset;
                var r = tile.Rect;
                var e = tile.Open;
                MapRect(room, Rect.MinMaxRect(r.xMin + Side(e.x), r.yMin + Side(e.z), r.xMax - Side(e.y), r.yMax - Side(e.w)));
                tiles.Add((room, e));
            }

            // Buttons share one size, about a grid cell wide: larger than a room box on a big floor, as on
            // a console, and kept apart from each other.
            float cell = Map(Vector2.right * Cell).x - Map(Vector2.zero).x;
            buttonWidth = Mathf.Clamp(cell * 1.25f, 12, 19);
            // Wider than tall: height in percent of the plan's height for a 1.8 : 1 shape.
            buttonHeight = buttonWidth * mapAspect / 1.7f;
            var taken = new List<Vector2>();
            for (int i = 0; i < feeds.Count; i++)
            {
                int index = i;
                var button = Text(plan, font, 15, Color.white);
                button.text = $"CAM\n{i + 1}";
                button.pickingMode = PickingMode.Position;
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.whiteSpace = WhiteSpace.Normal;
                int home = shape.RoomAt(Plan(feeds[i].lookAt), out _);
                Vector2 lo = Vector2.zero, hi = Vector2.one * 100;
                // On the camera itself, so a camera in a corner has its button in that corner.
                var at = Map(Plan(feeds[i].pivot.position));
                // A camera in a duct has no room around it: its button stays as near the camera as it can.
                var spot = Free(at, home >= 0 ? Map(shape.Outline(home).center) : at, taken, lo, hi);
                taken.Add(spot);
                button.style.width = Length.Percent(buttonWidth);
                button.style.height = Length.Percent(buttonHeight);
                button.style.left = Length.Percent(spot.x);
                button.style.top = Length.Percent(spot.y);
                button.RegisterCallback<PointerDownEvent>(_ => Select(index));
                camButtons.Add(button);
                wires.Add(button);
            }
            youDot = Box(plan, Color.white);
            youLabel = Text(plan, font, 13, Color.white);
            youLabel.text = "YOU";
        }

        private const float PlanTop = 12;
        private static readonly Color VentLine = new(.45f, .72f, .78f, .85f);
        private FloorShape shape;
        private float buttonWidth = 19, buttonHeight = 14;
        // Metres a room's outline is drawn inside its walls, so rooms that touch read as two.
        private const float Inset = 1.2f;
        // A room's width in plan metres, for the button size.
        private const float Cell = 18;

        // The button's top left corner, centred on its camera; if another button is there already,
        // slid toward the room's middle until it is clear.
        private Vector2 Free(Vector2 at, Vector2 toward, List<Vector2> taken, Vector2 lo, Vector2 hi)
        {
            float w = buttonWidth, h = buttonHeight;
            var step = (toward - at).normalized * (h * .25f);
            if (step == Vector2.zero) step = Vector2.down * (h * .25f);
            Vector2 Corner(Vector2 p) => new(Mathf.Clamp(p.x - w * .5f, lo.x + .5f, Mathf.Max(lo.x + .5f, hi.x - w - .5f)),
                                             Mathf.Clamp(p.y - h * .5f, lo.y + .5f, Mathf.Max(lo.y + .5f, hi.y - h - .5f)));
            bool Clear(Vector2 corner) => !taken.Exists(o => Mathf.Abs(o.x - corner.x) < w + .5f && Mathf.Abs(o.y - corner.y) < h + .5f);
            // First toward the room's middle, as before.
            var spot = at;
            for (int tries = 0; tries < 12; tries++)
            {
                var corner = Corner(spot);
                if (Clear(corner)) return corner;
                spot += step;
            }
            // Then the nearest clear place around the camera, ring by ring: never on top of another button.
            float dx = w * .25f, dy = h * .25f;
            for (int ring = 1; ring < 60; ring++)
            {
                Vector2 best = default;
                float bestDistance = float.MaxValue;
                for (int x = -ring; x <= ring; x++)
                    for (int y = -ring; y <= ring; y++)
                    {
                        if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) != ring) continue;
                        var corner = Corner(at + new Vector2(x * dx, y * dy));
                        float distance = (corner - Corner(at)).sqrMagnitude;
                        if (distance < bestDistance && Clear(corner)) { bestDistance = distance; best = corner; }
                    }
                if (bestDistance < float.MaxValue) return best;
            }
            return Corner(at);
        }
        // Border widths and type follow the size of the held screen.
        private void ScaleMap(float unit)
        {
            if (mapTitle != null) mapTitle.style.fontSize = 30 * unit;
            if (youLabel != null) youLabel.style.fontSize = 16 * unit;
            // Type shrinks with the buttons on a large floor.
            float k = buttonWidth / 19f;
            foreach (var button in camButtons)
            {
                button.style.fontSize = 18 * unit * Mathf.Max(.8f, k);
                button.style.paddingLeft = 6 * unit * k;
            }
            foreach (var wire in wires) Border(wire, Mathf.Max(1, 2.5f * unit), Wire);
            foreach (var (room, open) in tiles)
            {
                float w = Mathf.Max(1, 2.5f * unit);
                Border(room, w, Wire);
                if (open.x > 0) room.style.borderLeftWidth = 0;
                if (open.y > 0) room.style.borderRightWidth = 0;
                if (open.z > 0) room.style.borderTopWidth = 0;
                if (open.w > 0) room.style.borderBottomWidth = 0;
            }
            if (youDot == null) return;
            youDot.style.width = youDot.style.height = 9 * unit;
        }

        private void UpdateMap()
        {
            for (int i = 0; i < camButtons.Count; i++)
                camButtons[i].style.backgroundColor = i == current ? Picked : Idle;
            if (mapTitle != null && feeds.Count > 0) mapTitle.text = feeds[current].room;
            if (youDot == null || !player || mapScale <= 0) return;
            var you = Map(Plan(player.transform.position));
            youDot.style.left = Length.Percent(you.x);
            youDot.style.top = Length.Percent(you.y);
            youLabel.style.left = Length.Percent(you.x - 2);
            youLabel.style.top = Length.Percent(you.y - 9);
        }
        private Vector2 Plan(Vector3 world)
        {
            var local = generator.transform.InverseTransformPoint(world);
            return new Vector2(local.x, -local.z);
        }

        // Plan point to percent of the map box.
        private Vector2 Map(Vector2 plan)
        {
            var p = (plan - mapMin) * mapScale;
            return new Vector2(p.x / mapAspect * 100, p.y * 100);
        }

        private void MapRect(VisualElement e, Rect plan)
        {
            var a = Map(plan.min);
            var b = Map(plan.max);
            e.style.left = Length.Percent(a.x);
            e.style.top = Length.Percent(a.y);
            e.style.width = Length.Percent(b.x - a.x);
            e.style.height = Length.Percent(b.y - a.y);
        }

        private void Caption()
        {
            if (title == null) return;
            if (feeds.Count == 0)
            {
                title.text = "NO SIGNAL";
                hint.text = toggleKey + "  put away";
                return;
            }
            var feed = feeds[current];
            shownCooldown = Mathf.Max(0, Mathf.Ceil(nextPing - Time.time));
            shownPings = RoomCameras.Pings;
            shownBroken = Broken(current);
            string cell = $"cell {shownPings}/{RoomCameras.MaxCharge}";
            string ping = shownBroken ? "no speaker" : shownPings < 1 ? $"{cell}  recharging" : shownCooldown > 0 ? $"ping {shownCooldown:0}  {cell}" : $"{pingKey}  ping  {cell}";
            title.text = shownBroken ? $"CAM {current + 1:00}   CAMERA DOWN" : $"CAM {current + 1:00}   {feed.room}";
            hint.text = feeds.Count > 1 ? $"A / D  camera   |   {ping}   |   {toggleKey}  put away" : $"{ping}   |   {toggleKey}  put away";
        }

        private void Animate()
        {
            if (tablet == null) return;
            // The prop is lifted by the arms; the window appears once it is up in front of the eyes.
            bool up = open && raise >= 1;
            tablet.style.display = up ? DisplayStyle.Flex : DisplayStyle.None;
            if (up) Place();
            bool live = up && feeds.Count > 0 && !Broken(current);
            if (up) UpdateMap();
            picture.style.opacity = live ? 1 : 0;
            float noise = Time.unscaledTime < staticUntil || !live ? Random.Range(.35f, .75f) : 0;
            statics.style.opacity = feeds.Count == 0 ? .08f : noise;
            rec.style.opacity = Mathf.Repeat(Time.unscaledTime, 1.2f) < .7f ? 1 : .15f;
        }

        private void Hint()
        {
            visor = TryGetComponent<PlayerStatsHUD>(out var stats) ? stats.Visor : null;
            if (visor) visor.SetTablet(toggleKey);
        }

        private static VisualElement Box(VisualElement parent, Color color)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.backgroundColor = color;
            parent.Add(box);
            return box;
        }

        private static Label Text(VisualElement parent, Font font, int size, Color color)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.fontSize = size;
            label.style.color = color;
            if (font) label.style.unityFontDefinition = FontDefinition.FromFont(font);
            parent.Add(label);
            return label;
        }

        private static void Radius(VisualElement e, float r) =>
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r;

        private static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }
    }
}
