using System.Collections.Generic;
using EchoSound.Combat;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.UI
{
    // The diver's in-helmet instruments. The layout is drawn into a texture and shown on a
    // curved visor in front of the camera by an overlay camera that renders after the echo
    // composite, so the HUD sits inside the helmet instead of on top of the screen.
    // PlayerStatsHUD feeds the suit readings, ExtractionView the cargo run.
    /// <summary>Salvage the visor can tag: registered by the item while it lies in the level.</summary>
    public interface IVisorFind
    {
        Transform Root { get; }
        Vector3 Centre { get; }
        string Kind { get; }
        int Value { get; }
    }

    public sealed class VisorHUD : MonoBehaviour
    {
        public static readonly HashSet<IVisorFind> Finds = new();

        public const int Layer = 31;
        private const int Width = 1920, Height = 1080;
        private const float SonarRange = 10, ScanRange = 7, ScanAngle = 34;

        [Range(0, 1)] public float noise, stamina = 1, damage;
        public int decoys;

        private Camera eye, overlay;
        private Transform owner;
        private RenderTexture texture;
        private UIDocument document;
        private VisualElement root, gauge, bars, findLayer, mission, ascent, slotHand, slotPack, slotSplit, training, lift;
        private Label deposit, noiseText, weight, cargo, cargoGoal, timer, objective, decoyCount, tips, crewState, trainingTitle, trainingText, liftRequirement;
        private Transform visor;
        private MeshFilter glass, mask;
        private float fitFov, fitAspect;
        private bool shown = true;
        private int lastCargo = -1;
        private float depositUntil, nextSweep;
        private readonly List<(Vector3 position, bool creature)> contacts = new();
        private readonly RaycastHit[] obstacles = new RaycastHit[8];

        public static VisorHUD Create(Camera target, Transform owner)
        {
            // Kept out of the player's hierarchy: a UIDocument under another one joins its panel.
            // Built inactive so the document clones its tree as soon as it is switched on.
            var holder = new GameObject("Visor HUD");
            holder.SetActive(false);
            var hud = holder.AddComponent<VisorHUD>();
            hud.owner = owner;
            hud.Attach(target);
            return hud;
        }

        private void Attach(Camera target)
        {
            eye = target;
            eye.cullingMask &= ~(1 << Layer);
            texture = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { name = "Visor HUD" };

            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("Visor/Theme");
            settings.targetTexture = texture;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.clearColor = true;
            settings.colorClearValue = Color.clear;
            document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = settings;
            document.visualTreeAsset = Resources.Load<VisualTreeAsset>("Visor/Visor");
            gameObject.SetActive(true);
            Bind();

            var camera = new GameObject("Visor camera");
            camera.transform.SetParent(eye.transform, false);
            overlay = camera.AddComponent<Camera>();
            overlay.clearFlags = CameraClearFlags.Depth;
            overlay.cullingMask = 1 << Layer;
            overlay.fieldOfView = eye.fieldOfView;
            overlay.nearClipPlane = .01f;
            overlay.farClipPlane = 4;
            overlay.depth = eye.depth + 1;
            overlay.targetTexture = eye.targetTexture;

            visor = new GameObject("Visor glass").transform;
            visor.gameObject.layer = Layer;
            visor.SetParent(camera.transform, false);
            glass = visor.gameObject.AddComponent<MeshFilter>();
            Fit();
            var material = new Material(Shader.Find("Hidden/EchoSound/Visor")) { mainTexture = texture };
            visor.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;

            // The helmet's dark rim, fixed to the view and drawn under the glass.
            var rim = new GameObject("Helmet mask").transform;
            rim.gameObject.layer = Layer;
            rim.SetParent(camera.transform, false);
            mask = rim.gameObject.AddComponent<MeshFilter>();
            FitMask();
            var shade = new Material(Shader.Find("Hidden/EchoSound/HelmetMask")) { mainTexture = Resources.Load<Texture2D>("Visor/HelmetMask") };
            rim.gameObject.AddComponent<MeshRenderer>().sharedMaterial = shade;
        }

        // The document clones a fresh tree whenever it is re-enabled, so elements are looked up
        // again when the root changes.
        private bool Bind()
        {
            if (!document) return false;
            var current = document.rootVisualElement;
            if (current == null) return false;
            if (current == root && tips != null) return true;
            if (current.Q("gauge") == null) return false;
            root = current;
            root.pickingMode = PickingMode.Ignore;
            gauge = root.Q("gauge");
            gauge.generateVisualContent += DrawGauge;
            bars = root.Q("bars");
            bars.generateVisualContent += DrawBars;
            findLayer = root.Q("finds");
            mission = root.Q("mission");
            ascent = root.Q("ascent");
            slotHand = root.Q("slot-hand");
            slotPack = root.Q("slot-pack");
            slotSplit = root.Q("slot-split");
            training = root.Q("training");
            trainingTitle = root.Q<Label>("training-title");
            trainingText = root.Q<Label>("training-text");
            lift = root.Q("lift");
            liftRequirement = root.Q<Label>("lift-requirement");
            deposit = root.Q<Label>("deposit");
            noiseText = root.Q<Label>("noise-text");
            weight = root.Q<Label>("weight");
            cargo = root.Q<Label>("cargo");
            cargoGoal = root.Q<Label>("cargo-goal");
            timer = root.Q<Label>("timer");
            objective = root.Q<Label>("objective");
            decoyCount = root.Q<Label>("decoys");
            tips = root.Q<Label>("tips");
            if (decoyTip.Length + visionTip.Length + tabletTip.Length + radioTip.Length > 0) Tips();
            Radio();
            crewState = root.Q<Label>("crew-state");
            Slots(false, false, true);
            root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            return true;
        }

        public void Show(bool visible)
        {
            if (shown == visible && root != null) return;
            shown = visible;
            if (!Bind()) return;
            if (overlay) overlay.enabled = visible && eye && eye.enabled;
            root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private string decoyTip = "", visionTip = "";

        public void SetDecoyKeys(KeyCode key, bool rightClick)
        {
            decoyTip = "\nDecoy  [" + key + (rightClick ? " / RMB]" : "]");
            Tips();
        }

        /// <summary>Night vision line under the tips; key None hides it.</summary>
        public void SetNightVision(KeyCode key, bool on)
        {
            visionTip = key == KeyCode.None ? "" : "\nNight vision " + (on ? "on" : "off") + "  [" + key + "]";
            Tips();
        }

        /// <summary>Camera tablet line under the tips; key None hides it.</summary>
        public void SetTablet(KeyCode key)
        {
            tabletTip = key == KeyCode.None ? "" : "\nCameras  [" + key + "]";
            Tips();
        }

        private string tabletTip = "", radioTip = "";
        private bool radioOwned, radioOn;

        /// <summary>Crew radio in the item row and the tips; key None hides it.</summary>
        public void SetRadio(KeyCode key, bool on)
        {
            radioOwned = key != KeyCode.None;
            radioOn = on;
            radioTip = radioOwned ? "\nRadio " + (on ? "on" : "off") + "  [" + key + "]" : "";
            Tips();
            Radio();
        }

        private void Radio()
        {
            if (root == null) return;
            var icon = root.Q("radio-icon");
            var label = root.Q<Label>("radio");
            if (icon == null || label == null) return;
            var display = radioOwned ? DisplayStyle.Flex : DisplayStyle.None;
            icon.style.display = label.style.display = display;
            icon.style.opacity = radioOn ? 1f : .45f;
            label.text = radioOn ? "radio  on" : "radio  off";
            label.EnableInClassList("amber", radioOn);
        }

        private void Tips()
        {
            if (Bind()) tips.text = "Map  [M]" + decoyTip + visionTip + tabletTip + radioTip;
        }

        public void SetVoice(string state, KeyCode key, bool visible)
        {
            if (!Bind()) return;
            crewState.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            string text = $"{state}  [{key}]";
            if (crewState.text != text) crewState.text = text;
        }

        /// <summary>Training dive guide under the sonar; null hides it.</summary>
        public void SetTraining(string instruction, string title)
        {
            if (!Bind()) return;
            training.EnableInClassList("hide", instruction == null);
            if (instruction == null) return;
            if (trainingTitle.text != title) trainingTitle.text = title;
            if (trainingText.text != instruction) trainingText.text = instruction;
        }

        /// <summary>The locked-lift notice in front of the gate.</summary>
        public void SetLift(bool visible, string requirement)
        {
            if (!Bind()) return;
            lift.EnableInClassList("hide", !visible);
            if (visible && liftRequirement.text != requirement) liftRequirement.text = requirement;
        }

        // Cargo run readings; called by ExtractionView whenever the run changes.
        public void SetRun(int amount, int quota, int carriedKg, bool hand, bool pack, bool hasPack, string clock, string hint)
        {
            if (!Bind()) return;
            mission.RemoveFromClassList("hide");
            if (lastCargo >= 0 && amount > lastCargo)
            {
                deposit.text = $"+ {amount - lastCargo}";
                depositUntil = Time.time + 3;
            }
            lastCargo = amount;
            cargo.text = amount.ToString();
            cargoGoal.text = $"/ {quota}";
            weight.text = $"{carriedKg} kg";
            Slots(hand, pack, hasPack);
            ascent.EnableInClassList("hide", clock == null);
            if (clock != null) timer.text = clock;
            objective.text = string.IsNullOrEmpty(hint) ? "" : "› " + hint;
        }

        // A held item lights its slot amber; an empty slot stays a faint outline of the icon.
        private void Slots(bool hand, bool pack, bool hasPack)
        {
            slotHand.style.unityBackgroundImageTintColor = hand ? new Color(Amber.r, Amber.g, Amber.b, .8f) : new Color(Echo.r, Echo.g, Echo.b, .6f);
            slotPack.style.unityBackgroundImageTintColor = pack ? new Color(Amber.r, Amber.g, Amber.b, .8f) : new Color(Echo.r, Echo.g, Echo.b, .7f);
            var shown = hasPack ? DisplayStyle.Flex : DisplayStyle.None;
            slotPack.style.display = shown;
            slotSplit.style.display = shown;
        }

        public void EndRun()
        {
            if (!Bind()) return;
            mission.AddToClassList("hide");
            ascent.AddToClassList("hide");
            Slots(false, false, true);
            training.AddToClassList("hide");
            lift.AddToClassList("hide");
            objective.text = "";
            lastCargo = -1;
        }

        // The glass always fills the view, so it is rebuilt when the window or zoom changes.
        private void Fit()
        {
            fitFov = eye.fieldOfView;
            fitAspect = eye.aspect;
            if (glass.sharedMesh) Destroy(glass.sharedMesh);
            glass.sharedMesh = BuildGlass(fitFov, fitAspect);
            if (mask) FitMask();
        }

        // A flat quad just in front of the camera that covers the whole view.
        private void FitMask()
        {
            const float distance = .3f;
            float halfH = Mathf.Tan(eye.fieldOfView * .5f * Mathf.Deg2Rad) * distance * 1.02f, halfW = halfH * eye.aspect;
            if (mask.sharedMesh) Destroy(mask.sharedMesh);
            var mesh = new Mesh { name = "Helmet mask" };
            mesh.SetVertices(new List<Vector3> { new(-halfW, -halfH, distance), new(halfW, -halfH, distance), new(-halfW, halfH, distance), new(halfW, halfH, distance) });
            mesh.SetUVs(0, new List<Vector2> { new(0, 0), new(1, 0), new(0, 1), new(1, 1) });
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            mask.sharedMesh = mesh;
        }

        // The glass bulges toward the eye at the rim, so the HUD swells and bends outward there.
        // The whole layout is drawn a little smaller so the swollen rim still fits the view.
        private static Mesh BuildGlass(float fov, float aspect)
        {
            const int columns = 32, rows = 18;
            const float distance = .6f, bend = -.07f, fit = 1 + bend;
            float halfH = Mathf.Tan(fov * .5f * Mathf.Deg2Rad) * distance, halfW = halfH * aspect;
            var vertices = new List<Vector3>(); var uvs = new List<Vector2>(); var triangles = new List<int>();
            for (int y = 0; y <= rows; y++)
                for (int x = 0; x <= columns; x++)
                {
                    float u = x / (float)columns, v = y / (float)rows, px = u * 2 - 1, py = v * 2 - 1;
                    vertices.Add(new Vector3(px * halfW * fit, py * halfH * fit, distance * (1 + bend * (px * px + .35f * py * py))));
                    uvs.Add(new Vector2(u, v));
                }
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                {
                    int i = y * (columns + 1) + x;
                    triangles.AddRange(new[] { i, i + columns + 1, i + 1, i + 1, i + columns + 1, i + columns + 2 });
                }
            var mesh = new Mesh { name = "Visor glass" };
            mesh.SetVertices(vertices); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        private void LateUpdate()
        {
            if (!eye || !Bind()) return;
            overlay.enabled = shown && eye.enabled;
            overlay.fieldOfView = eye.fieldOfView;
            if (!shown) return;
            if (!Mathf.Approximately(fitFov, eye.fieldOfView) || !Mathf.Approximately(fitAspect, eye.aspect)) Fit();
            // The visor is fixed to the view.
            visor.localRotation = Quaternion.Euler(0, 0, -1.2f);

            if (Time.unscaledTime >= nextSweep) Sweep();
            gauge.MarkDirtyRepaint();
            if (!mission.ClassListContains("hide")) bars.MarkDirtyRepaint();
            bool loud = noise > .7f;
            noiseText.text = loud ? "loud" : noise > .15f ? "noisy" : "quiet";
            noiseText.style.color = loud ? Paper : Echo;
            deposit.EnableInClassList("hide", Time.time >= depositUntil);
            decoyCount.text = $"decoys  {decoys}";
            PlaceFinds();
        }

        // Scene lookups are a few times a second: loot and creatures for the sonar, salvage for
        // creatures. Loot registers itself in Finds while it lies in the level.
        private void Sweep()
        {
            nextSweep = Time.unscaledTime + .25f;
            contacts.Clear();
            foreach (var find in Finds) contacts.Add((find.Root.position, false));
            foreach (var stalker in FindObjectsByType<StalkerController>(FindObjectsSortMode.None)) contacts.Add((stalker.transform.position, true));
            foreach (var mimic in FindObjectsByType<MimicController>(FindObjectsSortMode.None)) contacts.Add((mimic.transform.position, true));
        }

        // Salvage close ahead and in plain sight gets rings and a name and value plate.
        private void PlaceFinds()
        {
            findLayer.Clear();
            Vector3 from = eye.transform.position;
            foreach (var core in Finds)
            {
                Vector3 centre = core.Centre, ray = centre - from;
                if (ray.sqrMagnitude > ScanRange * ScanRange || Vector3.Angle(eye.transform.forward, ray) > ScanAngle) continue;
                if (Blocked(from, ray, core.Root)) continue;
                Vector3 p = eye.WorldToViewportPoint(centre);
                if (p.z <= 0) continue;
                float x = p.x * Width, y = (1 - p.y) * Height;
                float scale = Mathf.Clamp(6f / p.z, .55f, 1.2f);
                var rings = new VisualElement { pickingMode = PickingMode.Ignore };
                rings.AddToClassList("a");
                rings.style.left = x - 100; rings.style.top = y - 100; rings.style.width = 200; rings.style.height = 200;
                rings.generateVisualContent += c => Rings(c, scale);
                findLayer.Add(rings);
                findLayer.Add(Plate(core.Kind, x + 14 * scale, y - 40 * scale, 400, false));
                findLayer.Add(Plate($"value: {core.Value}", x + 14 * scale, y + 10 * scale, 280, true));
            }
        }

        private bool Blocked(Vector3 from, Vector3 ray, Transform target)
        {
            int count = Physics.RaycastNonAlloc(from, ray, obstacles, ray.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var hit = obstacles[i].collider.transform;
                if (!hit.IsChildOf(target) && !hit.IsChildOf(owner)) return true;
            }
            return false;
        }

        private static Label Plate(string text, float left, float top, float width, bool value)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("a"); label.AddToClassList("plate");
            if (value) label.AddToClassList("value"); else label.style.fontSize = 32;
            label.style.left = left; label.style.top = top; label.style.width = width;
            return label;
        }

        private static readonly Color Echo = new(.31f, .92f, .77f), Amber = new(1f, .59f, .16f), Paper = new(.95f, .97f, .98f), Threat = new(1f, .3f, .22f);

        // One dial, drawn in a 440 x 440 box that the layout squashes and tilts: the sonar disc
        // with loot and creatures, nine noise ticks over its upper left, stamina as the amber arc
        // round its right and bottom, and suit damage as a red arc inside it once the suit is hurt.
        private void DrawGauge(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            var centre = new Vector2(220, 220);
            const float radius = 120;
            paint.fillColor = new Color(.02f, .1f, .09f, .7f);
            paint.BeginPath(); paint.Arc(centre, radius, 0, 360); paint.Fill();
            paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, .9f); paint.lineWidth = 3;
            paint.BeginPath(); paint.Arc(centre, radius, 0, 360); paint.Stroke();
            paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, .45f); paint.lineWidth = 2;
            paint.BeginPath(); paint.Arc(centre, radius * .5f, 0, 360); paint.Stroke();

            int lit = Mathf.CeilToInt(Mathf.Clamp01(noise) * 9);
            var hot = noise > .7f ? Paper : Echo;
            paint.lineWidth = 2;
            for (int i = 0; i < 9; i++)
            {
                float angle = (200 + i * 9) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                paint.strokeColor = i < lit ? hot : new Color(Echo.r, Echo.g, Echo.b, .42f);
                paint.BeginPath(); paint.MoveTo(centre + dir * (radius + 12)); paint.LineTo(centre + dir * (radius + 24)); paint.Stroke();
            }
            Bar(paint, centre, radius + 34, -70, 120, stamina, Amber, 5);
            if (damage > .01f)
            {
                Bar(paint, centre, radius + 20, -40, 130, 1, new Color(Threat.r, Threat.g, Threat.b, .42f), 4);
                Bar(paint, centre, radius + 20, -40, 130, 1 - damage, Threat, 4);
            }

            paint.fillColor = Paper;
            paint.BeginPath(); paint.MoveTo(centre + new Vector2(0, -12)); paint.LineTo(centre + new Vector2(9, 9));
            paint.LineTo(centre + new Vector2(-9, 9)); paint.ClosePath(); paint.Fill();

            if (!eye) return;
            var heading = Quaternion.Euler(0, -eye.transform.eulerAngles.y, 0);
            foreach (var (position, creature) in contacts)
            {
                Vector3 local = heading * (position - eye.transform.position);
                var flat = new Vector2(local.x, local.z);
                if (flat.sqrMagnitude > SonarRange * SonarRange) continue;
                var dot = centre + new Vector2(flat.x, -flat.y) / SonarRange * (radius - 8);
                paint.fillColor = creature ? Threat : Echo;
                paint.BeginPath(); paint.Arc(dot, creature ? 7 : 5, 0, 360); paint.Fill();
            }
        }

        private static void Bar(Painter2D paint, Vector2 centre, float radius, float start, float end, float fill, Color color, float width)
        {
            if (fill <= 0) return;
            paint.strokeColor = color; paint.lineWidth = width; paint.lineCap = LineCap.Butt;
            paint.BeginPath(); paint.Arc(centre, radius, start, start + (end - start) * Mathf.Clamp01(fill)); paint.Stroke();
        }

        private static void Rings(MeshGenerationContext context, float scale)
        {
            var paint = context.painter2D;
            var centre = new Vector2(100, 100);
            float[] radii = { 30, 48, 70, 94 }, widths = { 2.5f, 1.5f, 1.5f, 1 }, alphas = { 1, .7f, .5f, .42f };
            for (int i = 0; i < 4; i++)
            {
                paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, alphas[i]); paint.lineWidth = widths[i];
                paint.BeginPath(); paint.Arc(centre, radii[i] * scale, 0, 360); paint.Stroke();
            }
        }

        // Signal strength beside the cargo tape: four rising bars, the last one flickering.
        private static void DrawBars(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            bool fourth = Mathf.PerlinNoise(Time.unscaledTime * 1.3f, 0) > .62f;
            for (int i = 0; i < 4; i++)
            {
                paint.fillColor = new Color(Echo.r, Echo.g, Echo.b, i < 3 || fourth ? .85f : .42f);
                float x = i * 14, top = 60 - i * 20;
                paint.BeginPath(); paint.MoveTo(new Vector2(x, top)); paint.LineTo(new Vector2(x + 9, top));
                paint.LineTo(new Vector2(x + 9, 75)); paint.LineTo(new Vector2(x, 75)); paint.ClosePath(); paint.Fill();
            }
        }

        private void OnDestroy()
        {
            if (texture != null) texture.Release();
            if (overlay != null) Destroy(overlay.gameObject);
            if (eye) eye.cullingMask |= 1 << Layer;
        }
    }
}
