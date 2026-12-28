using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.Prototype
{
    // Prototype only, not wired into the game. Renders a HUD layout into a texture and shows
    // it on a curved visor in front of the camera, drawn by an overlay camera after the echo
    // composite, so the HUD sits inside the helmet instead of on top of the screen.
    public sealed class HudConcept : MonoBehaviour
    {
        public const int Layer = 31;
        private const int Width = 1920, Height = 1080;

        [Range(0, 1)] public float noise = .06f, stamina = 1, damage;
        public int cargo = 40, cargoGoal = 100, deposit, decoys = 3, bins, binsGoal = 1, maxHealth = 100, maxStamina = 40;
        public float weight;
        public bool carrying, ascent, prompt;
        public string timer = "01:15";
        public readonly List<(Vector3 position, string name, int price)> finds = new();
        // Extra sonar contacts for previews; loot and creatures in the scene are found on their own.
        public readonly List<(Vector3 position, bool creature)> contacts = new();
        public float sonarRange = 10;

        private Camera eye, overlay;
        private RenderTexture texture;
        private VisualElement root, sonar, findLayer;
        private Transform visor;
        private Quaternion lagged;

        public void Attach(Camera target)
        {
            eye = target;
            eye.cullingMask &= ~(1 << Layer);
            texture = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { name = "HUD concept" };

            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("HudConcept/Theme");
            settings.targetTexture = texture;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.clearColor = true;
            settings.colorClearValue = Color.clear;
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = settings;
            document.visualTreeAsset = Resources.Load<VisualTreeAsset>("HudConcept/HudConcept");
            root = document.rootVisualElement;
            root.Q("bolt").generateVisualContent += DrawBolt;
            sonar = root.Q("sonar");
            sonar.generateVisualContent += DrawSonar;
            findLayer = root.Q("finds");

            var holder = new GameObject("Visor camera");
            holder.transform.SetParent(eye.transform, false);
            overlay = holder.AddComponent<Camera>();
            overlay.clearFlags = CameraClearFlags.Depth;
            overlay.cullingMask = 1 << Layer;
            overlay.fieldOfView = eye.fieldOfView;
            overlay.nearClipPlane = .01f; overlay.farClipPlane = 4;
            overlay.depth = eye.depth + 1;
            overlay.targetTexture = eye.targetTexture;
            overlay.enabled = eye.enabled;

            visor = new GameObject("Visor glass").transform;
            visor.gameObject.layer = Layer;
            visor.SetParent(holder.transform, false);
            visor.gameObject.AddComponent<MeshFilter>().sharedMesh = BuildGlass(eye.fieldOfView, eye.aspect);
            var material = new Material(Shader.Find("Hidden/EchoSound/HudVisor")) { mainTexture = texture };
            visor.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            lagged = eye.transform.rotation;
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
            if (root == null) return;
            // The visor trails the head by a few degrees when turning and settles back.
            lagged = Quaternion.Slerp(lagged, eye.transform.rotation, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 14));
            visor.localRotation = Quaternion.Inverse(eye.transform.rotation) * lagged * Quaternion.Euler(0, 0, -1.2f);
            Refresh();
        }

        public void Refresh()
        {
            bool loud = noise > .7f;
            var noiseText = root.Q<Label>("noise-text");
            noiseText.text = loud ? "loud" : noise > .15f ? "active" : "quiet";
            noiseText.style.color = loud ? new Color(.91f, .93f, .94f) : new Color(.25f, .78f, .65f);
            root.Q<Label>("weight").text = $"{weight:0} kg";
            sonar.MarkDirtyRepaint();
            root.Q<Label>("cargo").text = cargo.ToString();
            root.Q<Label>("cargo-goal").text = cargoGoal.ToString();
            root.Q<Label>("hp").text = Mathf.RoundToInt(maxHealth * (1 - damage)).ToString();
            root.Q<Label>("hp-max").text = "/" + maxHealth;
            root.Q<Label>("stamina").text = Mathf.RoundToInt(maxStamina * stamina).ToString();
            root.Q<Label>("stamina-max").text = "/" + maxStamina;
            root.Q<Label>("bins").text = $"{bins} / {binsGoal}";
            Show("deposit", deposit > 0); root.Q<Label>("deposit").text = $"+{deposit}";
            Show("ascent", ascent); root.Q<Label>("timer").text = timer;
            Show("prompt", prompt);
            Show("slot-hand", carrying);
            root.Q<Label>("decoys").text = $"приманки {decoys}";
            PlaceFinds();
        }

        private void Show(string name, bool visible) => root.Q(name).EnableInClassList("hide", !visible);

        private void PlaceFinds()
        {
            findLayer.Clear();
            foreach (var (position, name, price) in finds)
            {
                Vector3 p = eye.WorldToViewportPoint(position);
                if (p.z <= 0) continue;
                float x = p.x * Width, y = (1 - p.y) * Height;
                float scale = Mathf.Clamp(6f / p.z, .55f, 1.2f);
                var rings = new VisualElement { pickingMode = PickingMode.Ignore };
                rings.AddToClassList("a");
                rings.style.left = x - 100; rings.style.top = y - 100; rings.style.width = 200; rings.style.height = 200;
                rings.generateVisualContent += c => Rings(c, scale);
                findLayer.Add(rings);
                findLayer.Add(Plate(name, x + 14 * scale, y - 40 * scale, 400, false));
                findLayer.Add(Plate("цена: " + price, x + 14 * scale, y + 10 * scale, 280, true));
            }
        }

        private static Label Plate(string text, float left, float top, float width, bool value)
        {
            var label = new Label(text);
            label.AddToClassList("a"); label.AddToClassList("plate");
            if (value) label.AddToClassList("value"); else label.style.fontSize = 32;
            label.style.left = left; label.style.top = top; label.style.width = width;
            return label;
        }

        private static readonly Color Echo = new(.31f, .92f, .77f), Amber = new(1f, .59f, .16f), Paper = new(.95f, .97f, .98f);

        // Stamina hangs under the suit as a broad lower arc; suit noise is a bar arching over
        // its upper left with 0 and max at the ends, the louder the further it runs.
        private void DrawGauge(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            var centre = new Vector2(200, 160);
            // Noise: a thick bar over the helmet's upper left.
            Bar(paint, centre, 112, 195, 285, 1, new Color(Echo.r, Echo.g, Echo.b, .2f), 16);
            Bar(paint, centre, 112, 195, 285, noise, noise > .7f ? Paper : Echo, 16);
            Ticks(paint, centre, 112, 195, 285, 6, 14, new Color(Echo.r, Echo.g, Echo.b, .7f));
            // Stamina: from the upper right, down round the feet and up the left side.
            Bar(paint, centre, 140, 300, 540, stamina, Amber, 6);
            Ticks(paint, centre, 140, 300, 300 + 240 * stamina, 10, 10, Amber);
            // Suit integrity: a red arc just inside stamina, emptying as the suit takes damage.
            Bar(paint, centre, 122, 300, 540, 1, new Color(1f, .3f, .22f, .18f), 5);
            Bar(paint, centre, 122, 300, 540, 1 - damage, new Color(1f, .3f, .22f), 5);
        }

        private static void Bar(Painter2D paint, Vector2 centre, float radius, float start, float end, float fill, Color color, float width)
        {
            if (fill <= 0) return;
            paint.strokeColor = color; paint.lineWidth = width; paint.lineCap = LineCap.Butt;
            paint.BeginPath(); paint.Arc(centre, radius, start, start + (end - start) * fill); paint.Stroke();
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

        private static readonly Color Threat = new(1f, .3f, .22f);

        private static void DrawBolt(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            paint.fillColor = Amber;
            paint.BeginPath();
            foreach (var p in new[] { new Vector2(34, 0), new Vector2(4, 42), new Vector2(24, 42), new Vector2(14, 74), new Vector2(50, 26), new Vector2(28, 26), new Vector2(40, 0) })
                paint.LineTo(p);
            paint.ClosePath(); paint.Fill();
        }
        private readonly List<(Vector3, bool)> sweep = new();

        // A round sonar where the suit used to be: the diver at the centre facing up, nearby loot
        // as small echo dots and creatures as larger red ones, nothing beyond the range.
        private void DrawSonar(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            var centre = new Vector2(110, 110);
            const float radius = 100;
            Disc(paint, centre, radius, 1, new Color(.04f, .2f, .17f, .45f));
            paint.strokeColor = Echo; paint.lineWidth = 2.5f;
            paint.BeginPath(); paint.Arc(centre, radius, 0, 360); paint.Stroke();
            paint.strokeColor = new Color(Echo.r, Echo.g, Echo.b, .25f); paint.lineWidth = 1;
            paint.BeginPath(); paint.Arc(centre, radius * .5f, 0, 360); paint.Stroke();

            paint.fillColor = Paper;
            paint.BeginPath(); paint.MoveTo(centre + new Vector2(0, -9)); paint.LineTo(centre + new Vector2(6, 6));
            paint.LineTo(centre + new Vector2(-6, 6)); paint.ClosePath(); paint.Fill();

            if (eye == null) return;
            sweep.Clear();
            sweep.AddRange(contacts);
            foreach (var core in FindObjectsByType<EchoSound.Testing.SalvageCore>(FindObjectsSortMode.None)) sweep.Add((core.transform.position, false));
            foreach (var stalker in FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None)) sweep.Add((stalker.transform.position, true));
            foreach (var mimic in FindObjectsByType<EchoSound.Combat.MimicController>(FindObjectsSortMode.None)) sweep.Add((mimic.transform.position, true));
            var heading = Quaternion.Euler(0, -eye.transform.eulerAngles.y, 0);
            foreach (var (position, creature) in sweep)
            {
                Vector3 local = heading * (position - eye.transform.position);
                var flat = new Vector2(local.x, local.z);
                if (flat.magnitude > sonarRange) continue;
                var dot = centre + new Vector2(flat.x, -flat.y) / sonarRange * radius;
                paint.fillColor = creature ? Threat : Echo;
                paint.BeginPath(); paint.Arc(dot, creature ? 7 : 5, 0, 360); paint.Fill();
            }
        }

        // Fills the part of a disc below a level line, fill being the share of the height.
        private static void Disc(Painter2D paint, Vector2 centre, float radius, float fill, Color color)
        {
            float level = centre.y + radius - 2 * radius * Mathf.Clamp01(fill);
            paint.fillColor = color;
            paint.BeginPath();
            for (int i = 0; i <= 64; i++)
            {
                float angle = i / 64f * Mathf.PI * 2;
                var point = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                point.y = Mathf.Max(point.y, level);
                if (i == 0) paint.MoveTo(point); else paint.LineTo(point);
            }
            paint.ClosePath(); paint.Fill();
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
        private void DrawBars(MeshGenerationContext context)
        {
            var paint = context.painter2D;
            for (int i = 0; i < 3; i++)
            {
                float h = 110 * Mathf.Lerp(.45f, 1, Mathf.PerlinNoise(i * 3.1f, Time.unscaledTime * 6));
                paint.fillColor = new Color(.17f, .75f, .59f, .8f);
                for (float y = 110 - h; y < 110; y += 5)
                {
                    paint.BeginPath(); paint.MoveTo(new Vector2(i * 24, y)); paint.LineTo(new Vector2(i * 24 + 14, y));
                    paint.LineTo(new Vector2(i * 24 + 14, y + 3)); paint.LineTo(new Vector2(i * 24, y + 3)); paint.ClosePath(); paint.Fill();
                }
            }
        }

        private void DrawSlots(MeshGenerationContext context)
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
        }
    }
}
