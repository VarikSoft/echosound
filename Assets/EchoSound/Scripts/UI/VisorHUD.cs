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
        private VisualElement root, gauge, sonar, findLayer, mission, ascent, slotHand, slotPack;
        private Label deposit, noiseText, weight, cargo, cargoGoal, timer, objective, decoyCount, tips, crewState, crewKey;
        private Transform visor;
        private MeshFilter glass;
        private float fitFov, fitAspect;
        private Quaternion lagged;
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
            lagged = eye.transform.rotation;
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
            root.Q("crew-frame").generateVisualContent += c => DashedCorners(c, new Color(.38f, .41f, .9f));
            root.Q("slots").generateVisualContent += DrawSlots;
            root.Q("bars").generateVisualContent += DrawBars;
            sonar = root.Q("sonar");
            sonar.generateVisualContent += DrawSonar;
            findLayer = root.Q("finds");
            mission = root.Q("mission");
            ascent = root.Q("ascent");
            slotHand = root.Q("slot-hand");
            slotPack = root.Q("slot-pack");
            deposit = root.Q<Label>("deposit");
            noiseText = root.Q<Label>("noise-text");
            weight = root.Q<Label>("weight");
            cargo = root.Q<Label>("cargo");
            cargoGoal = root.Q<Label>("cargo-goal");
            timer = root.Q<Label>("timer");
            objective = root.Q<Label>("objective");
            decoyCount = root.Q<Label>("decoys");
            tips = root.Q<Label>("tips");
            crewState = root.Q<Label>("crew-state");
            crewKey = root.Q<Label>("crew-key");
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

        public void SetDecoyKeys(KeyCode key, bool rightClick)
        {
            if (Bind()) tips.text = "Карта : [M]\nПриманка : [" + key + (rightClick ? " / ПКМ]" : "]");
        }

        public void SetVoice(string state, KeyCode key, bool visible)
        {
            if (!Bind()) return;
            root.Q("crew").style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (crewState.text != state) crewState.text = state;
            crewKey.text = $"Держи [{key}] чтобы говорить.";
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
            cargoGoal.text = $" / {quota}";
            weight.text = $"{carriedKg} kg";
            slotHand.EnableInClassList("hide", !hand);
            slotPack.style.display = hasPack ? DisplayStyle.Flex : DisplayStyle.None;
            slotPack.style.unityBackgroundImageTintColor = pack ? new Color(1f, .59f, .16f) : new Color(.38f, .41f, .9f, .35f);
            ascent.EnableInClassList("hide", clock == null);
            if (clock != null) timer.text = clock;
            objective.text = string.IsNullOrEmpty(hint) ? "" : "цель : " + hint;
        }

        public void EndRun()
        {
            if (!Bind()) return;
            mission.AddToClassList("hide");
            ascent.AddToClassList("hide");
            slotHand.AddToClassList("hide");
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
            // The visor trails the head by a few degrees when turning and settles back.
            lagged = Quaternion.Slerp(lagged, eye.transform.rotation, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 14));
            visor.localRotation = Quaternion.Inverse(eye.transform.rotation) * lagged * Quaternion.Euler(0, 0, -1.2f);

            if (Time.unscaledTime >= nextSweep) Sweep();
            gauge.MarkDirtyRepaint();
            sonar.MarkDirtyRepaint();
            if (!mission.ClassListContains("hide")) root.Q("bars").MarkDirtyRepaint();
            bool loud = noise > .7f;
            noiseText.text = loud ? "loud" : noise > .15f ? "active" : "quiet";
            noiseText.style.color = loud ? new Color(.91f, .93f, .94f) : new Color(.25f, .78f, .65f);
            deposit.EnableInClassList("hide", Time.time >= depositUntil);
            decoyCount.text = $"приманки  {decoys}";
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
                findLayer.Add(Plate($"цена: {core.Value}", x + 14 * scale, y + 10 * scale, 280, true));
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

        // Noise arches over the sonar's upper left, stamina runs round its right and bottom,
        // with suit integrity as a red arc just inside it.
        private void DrawGauge(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            var centre = new Vector2(200, 160);
            Bar(paint, centre, 112, 195, 285, 1, new Color(Echo.r, Echo.g, Echo.b, .2f), 16);
            Bar(paint, centre, 112, 195, 285, noise, noise > .7f ? Paper : Echo, 16);
            Ticks(paint, centre, 112, 195, 285, 6, 14, new Color(Echo.r, Echo.g, Echo.b, .7f));
            Bar(paint, centre, 140, 300, 540, stamina, Amber, 6);
            Ticks(paint, centre, 140, 300, 300 + 240 * stamina, 10, 10, Amber);
            Bar(paint, centre, 122, 300, 540, 1, new Color(Threat.r, Threat.g, Threat.b, .18f), 5);
            Bar(paint, centre, 122, 300, 540, 1 - damage, Threat, 5);
        }

        private static void Bar(Painter2D paint, Vector2 centre, float radius, float start, float end, float fill, Color color, float width)
        {
            if (fill <= 0) return;
            paint.strokeColor = color; paint.lineWidth = width; paint.lineCap = LineCap.Butt;
            paint.BeginPath(); paint.Arc(centre, radius, start, start + (end - start) * Mathf.Clamp01(fill)); paint.Stroke();
        }

        private static void Ticks(Painter2D paint, Vector2 centre, float radius, float start, float end, int count, float length, Color color)
        {
            paint.strokeColor = color; paint.lineWidth = 2;
            for (int i = 0; i <= count; i++)
            {
                float angle = Mathf.Lerp(start, end, i / (float)count) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                paint.BeginPath(); paint.MoveTo(centre + dir * (radius - length * .4f)); paint.LineTo(centre + dir * (radius + length * .6f)); paint.Stroke();
            }
        }

        // The diver at the centre facing up, loot within range as echo dots and creatures as
        // larger red ones. No walls, no rooms.
        private void DrawSonar(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            var centre = new Vector2(110, 110);
            const float radius = 100;
            paint.fillColor = new Color(.04f, .2f, .17f, .45f);
            paint.BeginPath(); paint.Arc(centre, radius, 0, 360); paint.Fill();
            paint.strokeColor = Echo; paint.lineWidth = 2.5f;
            paint.BeginPath(); paint.Arc(centre, radius, 0, 360); paint.Stroke();
            paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, .25f); paint.lineWidth = 1;
            paint.BeginPath(); paint.Arc(centre, radius * .5f, 0, 360); paint.Stroke();

            paint.fillColor = Paper;
            paint.BeginPath(); paint.MoveTo(centre + new Vector2(0, -9)); paint.LineTo(centre + new Vector2(6, 6));
            paint.LineTo(centre + new Vector2(-6, 6)); paint.ClosePath(); paint.Fill();

            if (!eye) return;
            var heading = Quaternion.Euler(0, -eye.transform.eulerAngles.y, 0);
            foreach (var (position, creature) in contacts)
            {
                Vector3 local = heading * (position - eye.transform.position);
                var flat = new Vector2(local.x, local.z);
                if (flat.sqrMagnitude > SonarRange * SonarRange) continue;
                var dot = centre + new Vector2(flat.x, -flat.y) / SonarRange * radius;
                paint.fillColor = creature ? Threat : Echo;
                paint.BeginPath(); paint.Arc(dot, creature ? 7 : 5, 0, 360); paint.Fill();
            }
        }

        private static void Rings(MeshGenerationContext context, float scale)
        {
            var paint = context.painter2D;
            var centre = new Vector2(100, 100);
            float[] radii = { 30, 48, 70, 94 }, widths = { 2.5f, 1.5f, 1.5f, 1 }, alphas = { 1, .7f, .45f, .25f };
            for (int i = 0; i < 4; i++)
            {
                paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, alphas[i]); paint.lineWidth = widths[i];
                paint.BeginPath(); paint.Arc(centre, radii[i] * scale, 0, 360); paint.Stroke();
            }
        }

        // Three level bars beside the cargo plate that jitter while the counter is live.
        private static void DrawBars(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            paint.fillColor = new Color(.17f, .75f, .59f, .8f);
            for (int i = 0; i < 3; i++)
            {
                float h = 110 * Mathf.Lerp(.45f, 1, Mathf.PerlinNoise(i * 3.1f, Time.unscaledTime * 6));
                for (float y = 110 - h; y < 110; y += 5)
                {
                    paint.BeginPath(); paint.MoveTo(new Vector2(i * 24, y)); paint.LineTo(new Vector2(i * 24 + 14, y));
                    paint.LineTo(new Vector2(i * 24 + 14, y + 3)); paint.LineTo(new Vector2(i * 24, y + 3)); paint.ClosePath(); paint.Fill();
                }
            }
        }

        private static void DrawSlots(MeshGenerationContext context)
        {
            var blue = new Color(.38f, .41f, .9f);
            DashedRect(context.painter2D, new Rect(3, 3, 96, 96), blue);
            DashedRect(context.painter2D, new Rect(123, 3, 96, 96), blue);
        }

        // Dash, gap, dot, gap: the broken line of a cheap display.
        private static void DashedLine(Painter2D paint, Vector2 a, Vector2 b)
        {
            float length = Vector2.Distance(a, b), t = 0;
            Vector2 dir = (b - a) / length;
            float[] pattern = { 12, 6, 3, 6 };
            for (int i = 0; t < length; i++)
            {
                float step = pattern[i % 4];
                if (i % 2 == 0) { paint.BeginPath(); paint.MoveTo(a + dir * t); paint.LineTo(a + dir * Mathf.Min(t + step, length)); paint.Stroke(); }
                t += step;
            }
        }

        private static void DashedRect(Painter2D paint, Rect r, Color color)
        {
            paint.strokeColor = color; paint.lineWidth = 3;
            DashedLine(paint, new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin));
            DashedLine(paint, new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax));
            DashedLine(paint, new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax));
            DashedLine(paint, new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMin));
        }

        private static void DashedCorners(MeshGenerationContext context, Color color)
        {
            var paint = context.painter2D; var r = context.visualElement.contentRect;
            paint.strokeColor = color; paint.lineWidth = 3;
            const float arm = 40, drop = 28;
            DashedLine(paint, new Vector2(2, drop), new Vector2(2, 2)); DashedLine(paint, new Vector2(2, 2), new Vector2(arm, 2));
            DashedLine(paint, new Vector2(r.width - arm, 2), new Vector2(r.width - 2, 2)); DashedLine(paint, new Vector2(r.width - 2, 2), new Vector2(r.width - 2, drop));
            DashedLine(paint, new Vector2(2, r.height - drop), new Vector2(2, r.height - 2)); DashedLine(paint, new Vector2(2, r.height - 2), new Vector2(arm, r.height - 2));
            DashedLine(paint, new Vector2(r.width - arm, r.height - 2), new Vector2(r.width - 2, r.height - 2)); DashedLine(paint, new Vector2(r.width - 2, r.height - 2), new Vector2(r.width - 2, r.height - drop));
        }

        private void OnDestroy()
        {
            if (texture != null) texture.Release();
            if (overlay != null) Destroy(overlay.gameObject);
            if (eye) eye.cullingMask |= 1 << Layer;
        }
    }
}
