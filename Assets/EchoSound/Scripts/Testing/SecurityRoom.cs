using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Interaction;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.UI;
using EchoSound.VFX;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Testing
{
    /// <summary>
    /// The security office: a small dead-end room the generator builds on some floors, fitted here with a desk
    /// of five monitors on the level's room cameras and a narrow door that locks. Sitting at the desk shows
    /// the chosen camera on the big monitor and the next four on the small ones; A/D switch, Space pings the
    /// camera, S stands up. The lock panel by the door shuts and locks it while its cell lasts, about three
    /// minutes in all; the glowing strip over the door shows what is left. When the cell is flat the door
    /// opens and will not lock again. Screens and strip glow by themselves, drawn over the view like the
    /// tablet's window, so they show in the dark. In a crew the host runs the lock and the cell: a guest's
    /// press on the panel goes to the host, and the door, lock and charge come back in its mechanism state.
    /// </summary>
    public sealed class SecurityRoom : MonoBehaviour
    {
        public const float DoorWidth = 1.4f, DoorHeight = 2.3f;
        private const int Small = 4;
        private static readonly Color Mint = new(.31f, .92f, .77f), Amber = new(.94f, .59f, .2f), Red = new(1, .3f, .25f);

        [Tooltip("Seconds the door cell holds a lock, on average; each office varies a little.")]
        public float averageCharge = 180, spread = 15;

        private sealed class Screen
        {
            public Transform face;
            public float width, height;
            public RenderTexture texture;
            public VisualElement window;
            public Image picture;
            public Label caption;
            public int feed = -1;
        }

        private readonly List<Screen> screens = new();
        private readonly Vector3[] corners = new Vector3[4];
        private Door door;
        private Transform strip, seat;
        private Camera lens;
        private EcholocationEffect lensEffect;
        private UIDocument document;
        private VisualElement stripWindow, stripFill, help;
        private Label energyText, stripTime;
        private FirstPersonPlayer local, seated;
        private int current, roundRobin, seatedFrame;
        private float capacity, nextPing, nextSearch;

        public float Charge { get; private set; }
        public float Capacity => capacity;
        public bool Locked { get; private set; }
        /// <summary>On a crew guest: lock and charge follow the host.</summary>
        public bool IsReplica { get; set; }
        public bool Drained => Charge <= 0;
        public bool IsSeated => seated;
        public Door Door => door;
        public int Selected => current;
        /// <summary>Floor size of the room this fits: across the door wall (x) and from it to the back (z).</summary>
        public Vector2 Size { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Hook() => LevelGenerator.FitSecurityRoom = (room, side, offset, materials) => Fit(room, side, offset, materials);

        // ---- Fitting ----

        /// <summary>
        /// Fits a built room: its door on side (0 north, 1 east, 2 south, 3 west), offset metres along that wall
        /// from the room's middle. The fittings sit in a frame turned so the door wall is at its -Z.
        /// </summary>
        public static SecurityRoom Fit(RoomTemplate room, int side, float offset, HallBuilder.Materials materials)
        {
            Rect box = room.area;
            var frameObject = new GameObject("Security fittings");
            frameObject.SetActive(false);
            var t = frameObject.transform;
            t.SetParent(room.transform, false);
            t.localPosition = new Vector3(box.center.x, 0, box.center.y);
            t.localRotation = Quaternion.Euler(0, side switch { 0 => 180, 1 => -90, 2 => 0, _ => 90 }, 0);
            var office = frameObject.AddComponent<SecurityRoom>();
            bool northSouth = side == 0 || side == 2;
            float width = northSouth ? box.width : box.height, depth = northSouth ? box.height : box.width;
            office.Size = new Vector2(width, depth);
            // Frame x runs the other way on the north and west walls.
            float doorX = side == 0 || side == 3 ? -offset : offset;
            var dark = new Material(Shader.Find("Standard")) { name = "Security metal", color = new Color(.06f, .065f, .07f) };
            var glass = new Material(Shader.Find("Standard")) { name = "Security glass", color = new Color(.02f, .03f, .03f) };
            glass.SetFloat("_Glossiness", .9f);

            const float Wall = HallBuilder.Wall;
            float front = -depth * .5f + Wall * .5f, inner = -depth * .5f + Wall, back = depth * .5f - Wall;
            // The hall's doorway is wide; a frame in it leaves a narrow door, with wall either side for the panel.
            float gap = HallBuilder.DoorWidth * .5f, half = DoorWidth * .5f;
            Box(t, "Door frame left", new Vector3(doorX - (gap + half) * .5f, HallBuilder.DoorHeight * .5f, front),
                new Vector3(gap - half, HallBuilder.DoorHeight, Wall), materials.wall);
            Box(t, "Door frame right", new Vector3(doorX + (gap + half) * .5f, HallBuilder.DoorHeight * .5f, front),
                new Vector3(gap - half, HallBuilder.DoorHeight, Wall), materials.wall);
            Box(t, "Door frame top", new Vector3(doorX, (DoorHeight + HallBuilder.DoorHeight) * .5f, front),
                new Vector3(DoorWidth, HallBuilder.DoorHeight - DoorHeight, Wall), materials.wall);
            office.door = Door.Create("security", t, t.TransformPoint(new Vector3(doorX, 0, front)), t.rotation, DoorWidth, DoorHeight, materials.wall, true);
            office.door.slideSpeed = 3.2f;

            // The cell strip over the doorway, inside, and the lock panel left of the door.
            office.strip = new GameObject("Door cell strip").transform;
            office.strip.SetParent(t, false);
            office.strip.localPosition = new Vector3(doorX, DoorHeight + .16f, inner + .03f);
            var panel = Box(t, "Lock panel", new Vector3(doorX - half - .5f, 1.3f, inner + .05f), new Vector3(.28f, .38f, .1f), dark);
            var lockUse = panel.gameObject.AddComponent<BoothLock>();
            lockUse.booth = office;
            lockUse.id = "security_lock";
            lockUse.useDistance = 1.6f;

            // Desk along the back wall with the monitors; a cabinet in a back corner.
            float deskWidth = Mathf.Min(width - 1.6f, 3.6f);
            Box(t, "Desk", new Vector3(0, .76f, back - .35f), new Vector3(deskWidth, .06f, .7f), dark);
            Box(t, "Desk body", new Vector3(0, .37f, back - .08f), new Vector3(deskWidth, .74f, .16f), dark);
            Box(t, "Cabinet", new Vector3(width * .5f - Wall - .35f, .65f, back - .35f), new Vector3(.6f, 1.3f, .6f), dark);
            office.Monitor(t, "Monitor main", new Vector3(0, 1.36f, back - .3f), 1.04f, .6f, 0, dark, glass);
            office.Monitor(t, "Monitor left top", new Vector3(-.95f, 1.56f, back - .36f), .56f, .33f, -18, dark, glass);
            office.Monitor(t, "Monitor left low", new Vector3(-.95f, 1.13f, back - .36f), .56f, .33f, -18, dark, glass);
            office.Monitor(t, "Monitor right top", new Vector3(.95f, 1.56f, back - .36f), .56f, .33f, 18, dark, glass);
            office.Monitor(t, "Monitor right low", new Vector3(.95f, 1.13f, back - .36f), .56f, .33f, 18, dark, glass);
            var console = Box(t, "Console", new Vector3(0, .82f, back - .55f), new Vector3(.7f, .06f, .26f), dark);
            var use = console.gameObject.AddComponent<BoothConsole>();
            use.booth = office;
            use.id = "security_console";
            use.useDistance = 1.9f;
            // The chair stands where the diver sits, so it has no collider.
            float seatZ = back - .3f - 1.55f;
            foreach (var part in new[]
            {
                Box(t, "Chair seat", new Vector3(0, .46f, seatZ - .05f), new Vector3(.48f, .08f, .48f), dark),
                Box(t, "Chair back", new Vector3(0, .82f, seatZ - .29f), new Vector3(.46f, .62f, .06f), dark),
                Box(t, "Chair post", new Vector3(0, .22f, seatZ - .05f), new Vector3(.08f, .44f, .08f), dark)
            }) Strip(part.GetComponent<Collider>());
            office.seat = new GameObject("Seat").transform;
            office.seat.SetParent(t, false);
            office.seat.localPosition = new Vector3(0, 0, seatZ);

            frameObject.SetActive(true);
            return office;
        }

        private void Monitor(Transform parent, string name, Vector3 at, float width, float height, float yaw, Material body, Material glass)
        {
            var frame = new GameObject(name).transform;
            frame.SetParent(parent, false);
            frame.localPosition = at;
            frame.localRotation = Quaternion.Euler(-6, yaw, 0);
            Box(frame, "Body", new Vector3(0, 0, .04f), new Vector3(width + .06f, height + .06f, .08f), body);
            var face = Box(frame, "Glass", new Vector3(0, 0, -.002f), new Vector3(width, height, .004f), glass);
            Strip(face.GetComponent<Collider>());
            Box(frame, "Stand", new Vector3(0, -height * .5f - .12f, .06f), new Vector3(.06f, .24f, .06f), body);
            screens.Add(new Screen { face = face, width = width, height = height });
        }

        // Fitting also runs when a floor is generated in the editor, outside play.
        private static void Strip(Object part)
        {
            if (Application.isPlaying) Object.Destroy(part);
            else Object.DestroyImmediate(part);
        }

        private static Transform Box(Transform parent, string name, Vector3 at, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = at;
            box.transform.localScale = size;
            if (material) box.GetComponent<Renderer>().sharedMaterial = material;
            return box.transform;
        }

        // ---- Life ----

        private void Start()
        {
            // From where the office stands, so every diver in a crew gets the same cell.
            Vector3 at = transform.position;
            var random = new System.Random(Mathf.RoundToInt(at.x * 7) * 73856093 ^ Mathf.RoundToInt(at.z * 7) * 19349663);
            capacity = Mathf.Max(30, averageCharge + (float)(random.NextDouble() * 2 - 1) * spread);
            Charge = capacity;
            lens = new GameObject("Security lens").AddComponent<Camera>();
            lens.transform.SetParent(transform, false);
            lens.enabled = false;
            lens.fieldOfView = 72;
            lens.nearClipPlane = .05f;
            lens.farClipPlane = 60;
            lens.clearFlags = CameraClearFlags.SolidColor;
            lens.backgroundColor = Color.black;
            lens.cullingMask &= ~(1 << VisorHUD.Layer);
            lensEffect = lens.gameObject.AddComponent<EcholocationEffect>();
            lensEffect.UseShader(NightVision.View);
            lensEffect.masterBrightness *= 1.5f;
            for (int i = 0; i < screens.Count; i++)
                screens[i].texture = i == 0 ? new RenderTexture(960, 540, 24) { name = "Security main" } : new RenderTexture(384, 216, 24) { name = "Security small " + i };
            BuildOverlay();
        }

        private void OnDestroy()
        {
            if (seated) Stand();
            if (document) Destroy(document.gameObject);
            foreach (var screen in screens) if (screen.texture) screen.texture.Release();
            NightVision.Glow(this, false);
        }

        private void Update()
        {
            if (!local && Time.unscaledTime >= nextSearch)
            {
                nextSearch = Time.unscaledTime + 1;
                var stats = FindAnyObjectByType<PlayerStatsHUD>();
                local = stats ? stats.GetComponent<FirstPersonPlayer>() : null;
            }
            if (Locked)
            {
                Charge = Mathf.Max(0, Charge - Time.deltaTime);
                // A guest runs the clock down between the host's updates but leaves the unlocking to it.
                if (Charge <= 0 && !IsReplica) Unlock();
            }
            if (seated)
            {
                if (seated.IsCaptured || seated.CrewDowned) Stand();
                else if (Time.timeScale > 0 && Time.frameCount > seatedFrame)
                {
                    if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow) || Input.mouseScrollDelta.y > .1f) Switch(-1);
                    if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow) || Input.mouseScrollDelta.y < -.1f) Switch(1);
                    if (Input.GetKeyDown(KeyCode.Space)) Ping();
                    if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow)) Stand();
                }
            }
        }

        private void LateUpdate()
        {
            if (!document) return;
            var rigs = RoomCameras.Current;
            if (rigs.Count > 0) current = (current % rigs.Count + rigs.Count) % rigs.Count;
            bool anyShown = false;
            for (int i = 0; i < screens.Count; i++)
            {
                var screen = screens[i];
                screen.feed = rigs.Count == 0 ? -1 : i == 0 ? current : rigs.Count > i ? (current + i) % rigs.Count : -1;
                bool shown = Place(screen.window, screen.face, screen.width, screen.height, 1.4f);
                anyShown |= shown;
                if (!shown) continue;
                bool down = screen.feed >= 0 && rigs[screen.feed].broken;
                screen.caption.text = screen.feed < 0 ? "NO SIGNAL" : down ? $"CAM {screen.feed + 1:00}  DOWN" : i == 0
                    ? $"CAM {screen.feed + 1:00}  ·  {rigs[screen.feed].room}" : $"CAM {screen.feed + 1:00}";
                screen.caption.style.fontSize = Mathf.Max(8, screen.window.resolvedStyle.height * (i == 0 ? .075f : .13f));
                screen.picture.style.display = screen.feed < 0 || down ? DisplayStyle.None : DisplayStyle.Flex;
            }
            // The big monitor every frame, one small one in turn: cheap, and the small ones still move.
            if (anyShown && rigs.Count > 0)
            {
                Shader.SetGlobalFloat("_EchoWaveVariant", NightVision.Variant);
                NightVision.Glow(this, true);
                Render(screens[0], rigs);
                roundRobin = roundRobin % Small + 1;
                Render(screens[roundRobin], rigs);
            }
            else NightVision.Glow(this, false);

            float share = capacity > 0 ? Charge / capacity : 0;
            bool stripShown = PlaceStrip();
            if (stripShown)
            {
                stripFill.style.width = Length.Percent(share * 100);
                var colour = share > .3f ? Mint : share > .1f ? Amber : Red;
                if (share <= .1f && Locked && Mathf.Repeat(Time.time, .6f) < .3f) colour.a = .35f;
                stripFill.style.backgroundColor = colour;
                stripTime.text = Drained ? "CELL FLAT" : Locked ? "LOCKED  " + Clock(Charge) : "OPEN  " + Clock(Charge);
                stripTime.style.color = colour;
                stripWindow.style.borderTopColor = stripWindow.style.borderBottomColor =
                    stripWindow.style.borderLeftColor = stripWindow.style.borderRightColor = new Color(colour.r, colour.g, colour.b, .6f);
            }
            help.style.display = seated ? DisplayStyle.Flex : DisplayStyle.None;
            if (seated)
                energyText.text = (Drained ? "DOOR CELL FLAT" : $"DOOR {(Locked ? "LOCKED" : "OPEN")}  ·  CELL {Mathf.CeilToInt(share * 100)}%  {Clock(Charge)}") +
                    $"      SPEAKERS {RoomCameras.Pings}/{RoomCameras.MaxCharge}";
        }

        private void Render(Screen screen, IReadOnlyList<RoomCameras.Rig> rigs)
        {
            if (screen.feed < 0 || screen.feed >= rigs.Count || !rigs[screen.feed].front || rigs[screen.feed].broken) return;
            var front = rigs[screen.feed].front;
            lens.transform.SetPositionAndRotation(front.position, front.rotation);
            lens.aspect = 16 / 9f;
            lens.targetTexture = screen.texture;
            lens.Render();
            lens.targetTexture = null;
        }

        private static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return $"{s / 60}:{s % 60:00}";
        }

        // ---- Use ----

        public string LockState => Drained ? "cell flat" : (Locked ? "locked" : door && door.IsOpen ? "open" : "closed") +
            $", cell {Mathf.CeilToInt(capacity > 0 ? Charge / capacity * 100 : 0)}%";

        public bool CanLock(out string problem)
        {
            problem = Drained ? "the door cell is flat" : null;
            return !Drained;
        }

        /// <summary>The lock panel: shuts and locks the door, or unlocks and opens it.</summary>
        public void Toggle()
        {
            if (IsReplica) return;
            if (Locked) { Unlock(); return; }
            if (Drained || !door) return;
            if (!door.SetOpen(false)) return;
            door.IsLocked = true;
            Locked = true;
            SoundBus.Emit(door.transform.position, 8, .6f, SoundType.Interaction, gameObject);
        }

        /// <summary>The host's lock and charge, on a crew guest.</summary>
        public void ApplyReplica(bool locked, float charge)
        {
            Locked = locked;
            Charge = Mathf.Clamp(charge, 0, capacity > 0 ? capacity : charge);
        }

        private void Unlock()
        {
            Locked = false;
            if (!door) return;
            door.IsLocked = false;
            door.SetOpen(true);
        }

        public void Sit(FirstPersonPlayer player)
        {
            if (!player || seated) return;
            seated = player;
            seatedFrame = Time.frameCount;
            var main = screens[0].face;
            Vector3 eye = seat.position;
            Vector3 look = main.position - (eye + Vector3.up * 1.25f);
            player.Teleport(eye, Quaternion.LookRotation(new Vector3(look.x, 0, look.z)));
            player.HoldStill = true;
            // Tilt the view down to the big monitor.
            if (player.view) player.view.transform.localRotation = Quaternion.Euler(Mathf.Clamp(-Mathf.Atan2(look.y, new Vector2(look.x, look.z).magnitude) * Mathf.Rad2Deg, -30, 30), 0, 0);
        }

        public void Stand()
        {
            if (!seated) return;
            seated.HoldStill = false;
            seated = null;
        }

        private void Switch(int step)
        {
            int count = RoomCameras.Current.Count;
            if (count < 2) return;
            current = (current + step + count) % count;
        }

        // The same weak click from the camera's speaker as the tablet's ping.
        private void Ping()
        {
            var rigs = RoomCameras.Current;
            if (rigs.Count == 0 || Time.time < nextPing) return;
            if (!RoomCameras.TryPing(rigs[current], 20, .5f, CameraTablet.PingTag)) return;
            nextPing = Time.time + 5;
        }

        // ---- Overlay ----

        private void BuildOverlay()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("Visor/Theme");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.match = 1;
            settings.sortingOrder = 40;
            var holder = new GameObject("Security room UI");
            holder.transform.SetParent(transform, false);
            holder.SetActive(false);
            document = holder.AddComponent<UIDocument>();
            document.panelSettings = settings;
            holder.SetActive(true);
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = root.style.right = root.style.top = root.style.bottom = 0;
            var font = Resources.Load<Font>("Visor/Tiny5");

            foreach (var screen in screens)
            {
                var window = Element(root, Color.black);
                window.style.overflow = Overflow.Hidden;
                screen.window = window;
                screen.picture = new Image { image = screen.texture, scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
                screen.picture.style.position = Position.Absolute;
                screen.picture.style.left = screen.picture.style.right = screen.picture.style.top = screen.picture.style.bottom = 0;
                window.Add(screen.picture);
                // Faint scan lines and a mint caption, as on the tablet.
                var lines = Element(window, new Color(.31f, .92f, .77f, .05f));
                lines.style.left = lines.style.right = lines.style.top = lines.style.bottom = 0;
                screen.caption = new Label { pickingMode = PickingMode.Ignore };
                screen.caption.style.position = Position.Absolute;
                screen.caption.style.left = Length.Percent(4);
                screen.caption.style.top = Length.Percent(4);
                screen.caption.style.color = Mint;
                screen.caption.style.unityFontDefinition = FontDefinition.FromFont(font);
                window.Add(screen.caption);
            }

            stripWindow = Element(root, new Color(0, 0, 0, .6f));
            stripWindow.style.borderTopWidth = stripWindow.style.borderBottomWidth = 1;
            stripWindow.style.borderLeftWidth = stripWindow.style.borderRightWidth = 1;
            stripFill = Element(stripWindow, Mint);
            stripTime = new Label { pickingMode = PickingMode.Ignore };
            stripTime.style.position = Position.Absolute;
            stripTime.style.unityFontDefinition = FontDefinition.FromFont(font);
            stripTime.style.color = Mint;
            root.Add(stripTime);
            stripFill.style.left = stripFill.style.top = stripFill.style.bottom = 0;

            help = new VisualElement { pickingMode = PickingMode.Ignore };
            help.style.position = Position.Absolute;
            help.style.left = 0;
            help.style.right = 0;
            help.style.top = Length.Percent(5);
            help.style.alignItems = Align.Center;
            root.Add(help);
            energyText = Text(help, font, 26, Mint);
            var keys = Text(help, font, 22, new Color(.88f, .92f, .92f, .85f));
            keys.text = "A / D  switch camera      Space  ping      S  stand up";
        }

        private static VisualElement Element(VisualElement parent, Color colour)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.backgroundColor = colour;
            parent.Add(e);
            return e;
        }

        private static Label Text(VisualElement parent, Font font, float size, Color colour)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.unityFontDefinition = FontDefinition.FromFont(font);
            label.style.fontSize = size;
            label.style.color = colour;
            label.style.marginTop = 6;
            parent.Add(label);
            return label;
        }

        // Fits a window over a glowing face as the local view sees it, if nothing stands between.
        private bool Place(VisualElement window, Transform face, float width, float height, float stretch)
        {
            var eye = local ? local.view : null;
            var size = document.rootVisualElement.layout.size;
            if (!eye || float.IsNaN(size.x) || size.x <= 0 || !Visible(eye, face.position - face.forward * .03f))
            {
                window.style.display = DisplayStyle.None;
                return false;
            }
            float x = width * .5f, y = height * .5f;
            corners[0] = face.position + face.right * -x + face.up * y;
            corners[1] = face.position + face.right * x + face.up * y;
            corners[2] = face.position + face.right * x - face.up * y;
            corners[3] = face.position + face.right * -x - face.up * y;
            float minX = 1, minY = 1, maxX = 0, maxY = 0;
            foreach (var corner in corners)
            {
                var v = eye.WorldToViewportPoint(corner);
                if (v.z <= .05f) { window.style.display = DisplayStyle.None; return false; }
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y);
            }
            window.style.display = DisplayStyle.Flex;
            window.style.left = minX * size.x;
            window.style.top = (1 - maxY) * size.y;
            window.style.width = (maxX - minX) * size.x;
            window.style.height = (maxY - minY) * size.y;
            return true;
        }

        private bool PlaceStrip()
        {
            var eye = local ? local.view : null;
            var size = document.rootVisualElement.layout.size;
            if (!eye || float.IsNaN(size.x) || size.x <= 0 || !Visible(eye, strip.position + strip.forward * .02f))
            {
                stripWindow.style.display = stripTime.style.display = DisplayStyle.None;
                return false;
            }
            var a = eye.WorldToViewportPoint(strip.position - strip.right * DoorWidth * .45f + Vector3.up * .025f);
            var b = eye.WorldToViewportPoint(strip.position + strip.right * DoorWidth * .45f - Vector3.up * .025f);
            if (a.z <= .05f || b.z <= .05f) { stripWindow.style.display = stripTime.style.display = DisplayStyle.None; return false; }
            stripWindow.style.display = DisplayStyle.Flex;
            stripWindow.style.left = Mathf.Min(a.x, b.x) * size.x;
            stripWindow.style.top = (1 - Mathf.Max(a.y, b.y)) * size.y;
            stripWindow.style.width = Mathf.Abs(b.x - a.x) * size.x;
            stripWindow.style.height = Mathf.Max(3, Mathf.Abs(b.y - a.y) * size.y);
            // The time left under the strip, sized with it.
            float h = Mathf.Max(3, Mathf.Abs(b.y - a.y) * size.y);
            stripTime.style.display = DisplayStyle.Flex;
            stripTime.style.fontSize = Mathf.Clamp(h * 1.2f, 10, 40);
            stripTime.style.left = Mathf.Min(a.x, b.x) * size.x;
            stripTime.style.top = (1 - Mathf.Min(a.y, b.y)) * size.y + h * .4f;
            return true;
        }

        private readonly RaycastHit[] hits = new RaycastHit[8];

        private bool Visible(Camera eye, Vector3 point)
        {
            Vector3 from = eye.transform.position, ray = point - from;
            if (ray.magnitude > 14) return false;
            int count = Physics.RaycastNonAlloc(from, ray.normalized, hits, ray.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!hits[i].collider.transform.IsChildOf(local.transform)) return false;
            return true;
        }
    }

    /// <summary>The lock panel by the security office door.</summary>
    internal sealed class BoothLock : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Press };
        public SecurityRoom booth;
        public override string Kind => "door lock";
        public override string State => booth ? booth.LockState : "dead";
        public override IReadOnlyList<InteractionAction> Actions => actions;

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            problem = null;
            if (!booth) return false;
            return booth.Locked || booth.CanLock(out problem);
        }

        protected override void Perform(Interactor user, InteractionAction action) => booth.Toggle();
    }

    /// <summary>The security desk: sit down to watch the monitors.</summary>
    internal sealed class BoothConsole : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Press };
        public SecurityRoom booth;
        public override string Kind => "camera desk";
        public override string State => booth && booth.IsSeated ? "in use" : $"{RoomCameras.Current.Count} cameras";
        public override IReadOnlyList<InteractionAction> Actions => actions;

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            problem = booth && booth.IsSeated ? "someone is sitting there" : null;
            return problem == null;
        }

        protected override void Perform(Interactor user, InteractionAction action) => booth.Sit(user.GetComponent<FirstPersonPlayer>());
    }
}
