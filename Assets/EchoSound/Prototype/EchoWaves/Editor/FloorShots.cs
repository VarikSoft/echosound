using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using EchoSound.Sound;

namespace EchoSound.Prototype
{
    // Check only: on a full patrol floor saves to HUD_SHOTS_OUT
    //   floor_plan.png  the generated rooms and links drawn from their real areas,
    //   floor_top.png   the level from above with the roofs off,
    //   floor_hall*.png the diver's echo view inside open halls,
    //   floor_map.png   the facility map (M),
    //   floor_tab.png   the camera tablet.
    // FLOOR_SEED picks the seed; FLOOR_SEEDS (comma separated) adds more floors after it, each with
    // its own plan, top view, map and tablet shot, named floor_<seed>_*.png.
    [InitializeOnLoad]
    public static class FloorShots
    {
        private const string Flag = "FloorShots.Active";
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private static int frame, step, hall;
        private static float startAt = -1, next;
        private static bool descended;
        private static RenderTexture ui;
        private static List<int> halls;
        private static readonly List<int> seeds = new();
        private static int seedIndex;
        private static string Tag(string name) => seedIndex == 0 ? name : name.Replace("floor_", $"floor_{seeds[seedIndex]}_");

        static FloorShots()
        {
            if (!SessionState.GetBool(Flag, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += change => { if (change == PlayModeStateChange.EnteredPlayMode) EditorApplication.LockReloadAssemblies(); };
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/GenerationTest.unity");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static string Out(string name) => Path.Combine(System.Environment.GetEnvironmentVariable("HUD_SHOTS_OUT"), name);

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            frame++;
            if (frame % 300 == 0) Debug.Log($"FLOOR beat {frame} step={step}");
            if (frame > 200000) { Finish("frame timeout"); return; }
            try
            {
                if (!descended && frame >= 200)
                {
                    var hub = Object.FindAnyObjectByType<EchoSound.Testing.DiveHub>();
                    if (hub && hub.GetType().GetField("view", Any).GetValue(hub) != null)
                    {
                        descended = true;
                        var generator = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>();
                        if (int.TryParse(System.Environment.GetEnvironmentVariable("FLOOR_SEED"), out int seed)) generator.seed = seed;
                        seeds.Add(generator.seed);
                        foreach (var part in (System.Environment.GetEnvironmentVariable("FLOOR_SEEDS") ?? "").Split(','))
                            if (int.TryParse(part, out int more)) seeds.Add(more);
                        hub.GetType().GetProperty("IsTraining", Any).SetValue(hub, false);
                        hub.StartCoroutine((System.Collections.IEnumerator)hub.GetType().GetMethod("Descend", Any).Invoke(hub, null));
                    }
                }
                var stats = Object.FindAnyObjectByType<EchoSound.UI.PlayerStatsHUD>();
                if (!stats || !stats.showHUD || stats.Visor == null) return;
                var player = stats.GetComponent<FirstPersonPlayer>();
                if (startAt < 0) { startAt = Time.realtimeSinceStartup; return; }
                if (Time.realtimeSinceStartup < startAt + 14 || Time.realtimeSinceStartup < next) return;
                foreach (var c in Object.FindObjectsByType<EchoSound.Combat.StalkerController>(FindObjectsSortMode.None)) c.enabled = false;
                var gen = Object.FindAnyObjectByType<EchoSound.Generation.LevelGenerator>();
                var level = gen.Current;
                switch (step)
                {
                    case 0:
                    {
                        int open = 0;
                        halls = new List<int>();
                        for (int i = 0; i < level.Rooms.Count; i++)
                        {
                            var r = level.Rooms[i];
                            var a = r.WorldArea.size;
                            Debug.Log($"FLOOR room {i + 1:00} {r.displayName,-22} {a.x:0.0} x {a.z:0.0} m  ratio {Mathf.Max(a.x, a.z) / Mathf.Min(a.x, a.z):0.00}" +
                                (level.Hallways[i] ? "  hallway" : level.OpenHalls[i] ? "  hall" : "") + (r.Parts.Length > 1 ? $"  {r.Parts.Length} parts" : ""));
                            if (level.OpenHalls[i]) { open++; halls.Add(i); }
                        }
                        int stubs = 0;
                        foreach (var c in level.Corridors) if (c.name.StartsWith("Link")) stubs++;
                        // Square rooms (one rectangle, sides within 20 %), and side-by-side pairs of them on the grid.
                        bool Square(int k)
                        {
                            var rr = level.Rooms[k];
                            if (rr.Parts.Length > 1) return false;
                            var size = rr.WorldArea.size;
                            return Mathf.Max(size.x, size.z) / Mathf.Min(size.x, size.z) < 1.2f;
                        }
                        int squares = 0, squarePairs = 0;
                        for (int k = 0; k < level.Rooms.Count; k++)
                        {
                            if (!Square(k)) continue;
                            squares++;
                            for (int side = 0; side < 2; side++)
                                if (level.Graph.Index.TryGetValue(level.Graph.Nodes[k].Cell + EchoSound.Rooms.DoorLayout.Steps[side], out int nb) && Square(nb)) squarePairs++;
                        }
                        Debug.Log($"FLOOR squares seed {gen.seed}: {squares} of {level.Rooms.Count} rooms square, {squarePairs} side-by-side pairs");
                        Debug.Log($"FLOOR seed {gen.seed}: rooms {level.Rooms.Count}, open halls {open}, halls joined {level.Halls.Count}, corridor pieces {level.Corridors.Count}, short links {stubs}");
                        halls.Sort((x, y) => (level.Rooms[y].WorldArea.size.x * level.Rooms[y].WorldArea.size.z).CompareTo(level.Rooms[x].WorldArea.size.x * level.Rooms[x].WorldArea.size.z));
                        foreach (int i in halls)
                        {
                            var floor = level.Rooms[i].transform.Find("Floor");
                            var m = floor ? floor.GetComponent<Renderer>().sharedMaterial : null;
                            Debug.Log($"FLOOR hall material {(m ? m.name + " / " + m.shader.name : "none")}");
                            break;
                        }
                        foreach (var r in gen.corridorPrefab.GetComponentsInChildren<Renderer>(true))
                            Debug.Log($"FLOOR corridor part {r.name}: {(r.sharedMaterial ? r.sharedMaterial.name + " / " + r.sharedMaterial.shader.name : "none")}");
                        // Every room's anchor must be reachable on foot from the lift.
                        int lost = 0;
                        var path = new UnityEngine.AI.NavMeshPath();
                        for (int i = 1; i < level.Rooms.Count; i++)
                        {
                            bool found = UnityEngine.AI.NavMesh.SamplePosition(level.Rooms[i].AnchorPosition, out var hit, 2.5f, UnityEngine.AI.NavMesh.AllAreas)
                                && UnityEngine.AI.NavMesh.SamplePosition(level.Spawn, out var home, 2.5f, UnityEngine.AI.NavMesh.AllAreas)
                                && UnityEngine.AI.NavMesh.CalculatePath(home.position, hit.position, UnityEngine.AI.NavMesh.AllAreas, path)
                                && path.status == UnityEngine.AI.NavMeshPathStatus.PathComplete;
                            if (!found)
                            {
                                lost++;
                                var r = level.Rooms[i];
                                Debug.Log($"FLOOR unreachable room {i + 1:00} {r.displayName} at {r.transform.localPosition} cell {level.Graph.Nodes[i].Cell} doors {level.Graph.Nodes[i].Doors} status {path.status}");
                                for (int side = 0; side < 4; side++)
                                {
                                    int other = EchoSound.Generation.LevelReachability.Neighbour(level.Graph, i, side);
                                    if (other < 0) continue;
                                    Debug.Log($"FLOOR   side {side} -> {other + 1:00} {level.Rooms[other].displayName} hall {level.OpenHalls[other]} hallway {level.Hallways[other]} shift {level.DoorShift(i, side):0.##}/{level.DoorShift(other, (side + 2) % 4):0.##} door {level.Doorway(i, side)} far {level.Doorway(other, (side + 2) % 4)}");
                                }
                                foreach (var c in level.Corridors)
                                    if (c.name.Contains($"{i + 1:00}-") || c.name.EndsWith($"-{i + 1:00}") || c.name.Contains($"-{i + 1:00} "))
                                        Debug.Log($"FLOOR   piece {c.name} at {c.transform.localPosition} scale {c.transform.localScale.z:0.##}");
                                foreach (var door in r.GetComponentsInChildren<EchoSound.Rooms.RoomDoor>())
                                    Debug.Log($"FLOOR   marker {door.side} at {door.transform.position}");
                            }
                        }
                        int shapes = 0, hallways = 0;
                        for (int i = 0; i < level.Rooms.Count; i++)
                        {
                            if (level.Rooms[i].Parts.Length > 1 && !level.Hallways[i]) shapes++;
                            if (level.Hallways[i]) hallways++;
                        }
                        int openings = 0, ventCams = 0;
                        foreach (var network in EchoSound.Testing.Ventilation.Networks)
                        {
                            openings += network.exits.Count;
                            float length = 0;
                            foreach (var line in network.lines)
                                for (int k = 1; k < line.Count; k++) length += Vector3.Distance(line[k - 1], line[k]);
                            Debug.Log($"FLOOR vent network rooms {string.Join(", ", network.exits.ConvertAll(e => (e.room + 1).ToString("00")))}: " +
                                      $"{network.lines.Count - 1} branches, {length:0} m of duct");
                        }
                        foreach (var vent in EchoSound.Testing.Ventilation.Current)
                        {
                            float duct = 0;
                            for (int k = 1; k < vent.path.Count; k++) duct += Vector3.Distance(vent.path[k - 1], vent.path[k]);
                            var walk = new UnityEngine.AI.NavMeshPath();
                            float walked = -1;
                            if (UnityEngine.AI.NavMesh.SamplePosition(vent.a.Front, out var p0, 1, UnityEngine.AI.NavMesh.AllAreas) &&
                                UnityEngine.AI.NavMesh.SamplePosition(vent.b.Front, out var p1, 1, UnityEngine.AI.NavMesh.AllAreas) &&
                                UnityEngine.AI.NavMesh.CalculatePath(p0.position, p1.position, UnityEngine.AI.NavMesh.AllAreas, walk))
                            {
                                walked = 0;
                                for (int k = 1; k < walk.corners.Length; k++) walked += Vector3.Distance(walk.corners[k - 1], walk.corners[k]);
                            }
                            Debug.Log($"FLOOR vent {vent.a.room + 1:00}-{vent.b.room + 1:00}: duct {duct:0} m, walk {walked:0} m");
                        }
                        foreach (var rig in EchoSound.Testing.RoomCameras.Current) if (rig.vent) ventCams++;
                        Debug.Log($"FLOOR check seed {gen.seed}: unreachable rooms {lost}, hallways {hallways}, L-shaped halls {shapes}, " +
                                  $"vent networks {EchoSound.Testing.Ventilation.Networks.Count}, openings {openings}, " +
                                  $"cameras {EchoSound.Testing.RoomCameras.Current.Count} ({ventCams} in vents)");
                        VentTop(gen.transform);
                        DrawPlan(level, gen.transform);
                        TopDown(level);
                        step = seedIndex == 0 ? 1 : 3;
                        return;
                    }
                    case 1:
                    {
                        if (hall >= Mathf.Min(3, halls.Count)) { step = 3; return; }
                        var room = level.Rooms[halls[hall]];
                        var area = room.WorldArea;
                        // From a corner of the hall towards the far one, at eye height.
                        var from = new Vector3(area.min.x + 2, room.transform.position.y, area.min.z + 2);
                        var look = Quaternion.LookRotation(new Vector3(area.max.x, from.y, area.max.z) - from);
                        player.Teleport(from, look);
                        EchoSound.VFX.EcholocationManager.Instance.ClearAllPulses();
                        step = 2;
                        next = Time.realtimeSinceStartup + .5f;
                        return;
                    }
                    case 2:
                    {
                        var room = level.Rooms[halls[hall]];
                        var area = room.WorldArea;
                        for (int i = 0; i < 4; i++)
                            SoundBus.Emit(Vector3.Lerp(area.min, area.max, (i + .5f) / 4f) + Vector3.up * .2f, 30, 1, SoundType.FootstepRun, null);
                        next = Time.realtimeSinceStartup + 1.2f;
                        step = 20;
                        return;
                    }
                    case 20:
                    {
                        SaveView(player.view, $"floor_hall{hall}.png");
                        hall++;
                        step = 1;
                        return;
                    }
                    case 3:
                    {
                        // Back to the lift, then the facility map.
                        player.Teleport(level.Spawn + Vector3.up * .1f, Quaternion.identity);
                        var map = Object.FindAnyObjectByType<EchoSound.Testing.FacilityMap>();
                        map.GetType().GetField("open", Any).SetValue(map, true);
                        foreach (var b in Object.FindObjectsByType<EchoSound.UI.PauseMenuController>(FindObjectsSortMode.None)) b.enabled = false;
                        step = 4;
                        next = Time.realtimeSinceStartup + 1.5f;
                        return;
                    }
                    case 4:
                    {
                        UIDocument document = null;
                        foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                            if (doc.rootVisualElement?.Q("floor-plan") != null) document = doc;
                        var panel = document.panelSettings;
                        // The shot is 1920 x 1080 with the panel's own scaling, as on a 1920 x 1080 screen.
                        ui = new RenderTexture(1920, 1080, 0, RenderTextureFormat.ARGB32);
                        panel.targetTexture = ui;
                        panel.clearColor = true;
                        panel.colorClearValue = Color.clear;
                        step = 5;
                        next = Time.realtimeSinceStartup + .6f;
                        return;
                    }
                    case 5:
                    {
                        SaveOver(player.view, ui, Tag("floor_map.png"));
                        UIDocument document = null;
                        foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
                            if (doc.rootVisualElement?.Q("floor-plan") != null) document = doc;
                        document.panelSettings.targetTexture = null;
                        var map = Object.FindAnyObjectByType<EchoSound.Testing.FacilityMap>();
                        map.GetType().GetField("open", Any).SetValue(map, false);
                        if (!player.TryGetComponent<EchoSound.Testing.CameraTablet>(out _))
                            player.gameObject.AddComponent<EchoSound.Testing.CameraTablet>();
                        step = 6;
                        next = Time.realtimeSinceStartup + .5f;
                        return;
                    }
                    case 6:
                    {
                        var tablet = player.GetComponent<EchoSound.Testing.CameraTablet>();
                        var type = tablet.GetType();
                        player.view.aspect = 16 / 9f;
                        var document = (UIDocument)type.GetField("document", Any).GetValue(tablet);
                        ui = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                        document.panelSettings.targetTexture = ui;
                        document.panelSettings.clearColor = true;
                        document.panelSettings.colorClearValue = Color.clear;
                        type.GetMethod("Open", Any).Invoke(tablet, null);
                        SoundBus.Emit(player.transform.position, 20, 1, SoundType.FootstepWalk, player.gameObject);
                        step = 7;
                        next = Time.realtimeSinceStartup + 3f;
                        return;
                    }
                    case 7:
                    {
                        SaveOver(player.view, ui, Tag("floor_tab.png"));
                        // The same tablet looking through the first camera inside a vent.
                        var rigs = EchoSound.Testing.RoomCameras.Current;
                        int ventFeed = -1;
                        for (int i = 0; i < rigs.Count; i++) if (rigs[i].vent && ventFeed < 0) ventFeed = i;
                        if (ventFeed >= 0)
                        {
                            var tabletNow = player.GetComponent<EchoSound.Testing.CameraTablet>();
                            tabletNow.GetType().GetMethod("Select", Any).Invoke(tabletNow, new object[] { ventFeed });
                            // A knock in the duct, so the feed has an echo to show.
                            var at = rigs[ventFeed].lookAt;
                            SoundBus.Emit(at + Vector3.up * .3f, 12, 1, SoundType.Impact, null);
                        }
                        step = 70;
                        next = Time.realtimeSinceStartup + .8f;
                        return;
                    }
                    case 70:
                    {
                        SaveOver(player.view, ui, Tag("floor_tabvent.png"));
                        // The held tablet's place in view over a second: it must not move.
                        var tablet = player.GetComponent<EchoSound.Testing.CameraTablet>();
                        var model = (GameObject)tablet.GetType().GetField("model", Any).GetValue(tablet);
                        Debug.Log($"FLOOR tablet in view at {player.view.transform.InverseTransformPoint(model.transform.position):F4}");
                        step = 8;
                        next = Time.realtimeSinceStartup + 1f;
                        return;
                    }
                    case 8:
                    {
                        var tablet = player.GetComponent<EchoSound.Testing.CameraTablet>();
                        var model = (GameObject)tablet.GetType().GetField("model", Any).GetValue(tablet);
                        Debug.Log($"FLOOR tablet in view at {player.view.transform.InverseTransformPoint(model.transform.position):F4}");
                        if (++seedIndex >= seeds.Count) { Finish("done"); return; }
                        tablet.GetType().GetMethod("Close", Any).Invoke(tablet, null);
                        gen.Generate(seeds[seedIndex]);
                        player.Teleport(gen.Current.Spawn + Vector3.up * .1f, Quaternion.identity);
                        step = 0;
                        next = Time.realtimeSinceStartup + 3f;
                        return;
                    }
                }
            }
            catch (System.Exception e) { Finish(e.ToString()); }
        }

        // The floor as the maps read it: rooms white, open halls mint, links grey, at real size.
        private static void DrawPlan(EchoSound.Generation.GeneratedLevel level, Transform frame)
        {
            var shape = EchoSound.Testing.FloorShape.Read(level, frame);
            var b = shape.Bounds;
            int w = 1600, h = 1200;
            float s = Mathf.Min((w - 80) / b.width, (h - 80) / b.height);
            var image = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.black;
            Vector2 offset = new Vector2(w, h) * .5f - b.center * s;
            void Fill(Rect r, Color c, bool outline)
            {
                int x0 = Mathf.RoundToInt(offset.x + r.xMin * s), x1 = Mathf.RoundToInt(offset.x + r.xMax * s);
                int y0 = Mathf.RoundToInt(offset.y + r.yMin * s), y1 = Mathf.RoundToInt(offset.y + r.yMax * s);
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(h, y1); y++)
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(w, x1); x++)
                    {
                        bool edge = x < x0 + 2 || x >= x1 - 2 || y < y0 + 2 || y >= y1 - 2;
                        if (outline && !edge) continue;
                        pixels[(h - 1 - y) * w + x] = c;
                    }
            }
            foreach (var link in shape.Links) Fill(link.rect, new Color(.45f, .5f, .5f), false);
            // Prefab rooms white, halls mint, hallways amber.
            foreach (var tile in shape.Tiles)
            {
                int i = tile.Room;
                var c = level.Hallways[i] ? new Color(.94f, .6f, .2f) : level.OpenHalls[i] ? new Color(.3f, .92f, .77f) : Color.white;
                Fill(tile.Rect, c * .35f + Color.black * .65f, false);
            }
            foreach (var tile in shape.Tiles)
            {
                var r = tile.Rect;
                var c = level.Hallways[tile.Room] ? new Color(.94f, .6f, .2f) : level.OpenHalls[tile.Room] ? new Color(.3f, .92f, .77f) : Color.white;
                // Edges only where the side is a wall.
                int x0 = Mathf.RoundToInt(offset.x + r.xMin * s), x1 = Mathf.RoundToInt(offset.x + r.xMax * s);
                int y0 = Mathf.RoundToInt(offset.y + r.yMin * s), y1 = Mathf.RoundToInt(offset.y + r.yMax * s);
                if (tile.Open.x == 0) Fill(Rect.MinMaxRect(r.xMin, r.yMin, r.xMin + 2 / s, r.yMax), c, false);
                if (tile.Open.y == 0) Fill(Rect.MinMaxRect(r.xMax - 2 / s, r.yMin, r.xMax, r.yMax), c, false);
                if (tile.Open.z == 0) Fill(Rect.MinMaxRect(r.xMin, r.yMin, r.xMax, r.yMin + 2 / s), c, false);
                if (tile.Open.w == 0) Fill(Rect.MinMaxRect(r.xMin, r.yMax - 2 / s, r.xMax, r.yMax), c, false);
            }
            image.SetPixels(pixels);
            image.Apply();
            File.WriteAllBytes(Out(Tag("floor_plan.png")), image.EncodeToPNG());
            Debug.Log("FLOOR saved plan");
        }

        // The first vent network from above, close: its ducts and the rooms they join.
        private static void VentTop(Transform frame)
        {
            var networks = EchoSound.Testing.Ventilation.Networks;
            if (networks.Count == 0) return;
            var line = networks[0].lines[0];
            var area = new Bounds(line[0], Vector3.zero);
            foreach (var l in networks[0].lines) foreach (var p in l) area.Encapsulate(p);
            area.Expand(14);
            var hidden = new List<GameObject>();
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if (r.name.Contains("roof") || r.name.Contains("Roof") || r.name.Contains("ceiling") || r.name.Contains("Ceiling"))
                    if (r.gameObject.activeSelf) { r.gameObject.SetActive(false); hidden.Add(r.gameObject); }
            var eye = new GameObject("Vent top").AddComponent<Camera>();
            eye.orthographic = true;
            eye.orthographicSize = Mathf.Max(area.size.z, area.size.x * 9 / 16f) * .5f;
            eye.transform.position = area.center + Vector3.up * 60;
            eye.transform.rotation = Quaternion.Euler(90, 0, 0);
            eye.farClipPlane = 70;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = Color.black;
            eye.cullingMask &= ~(1 << EchoSound.UI.VisorHUD.Layer);
            var light = new GameObject("Vent light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(70, 30, 0);
            light.intensity = 1.2f;
            bool culling = EchoSound.VFX.EchoCulling.Enabled;
            EchoSound.VFX.EchoCulling.Enabled = false;
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            File.WriteAllBytes(Out(Tag("floor_vent.png")), Read(rt).EncodeToPNG());
            rt.Release();
            EchoSound.VFX.EchoCulling.Enabled = culling;
            Object.DestroyImmediate(eye.gameObject);
            Object.DestroyImmediate(light.gameObject);
            foreach (var g in hidden) g.SetActive(true);
        }

        // From above with the roofs off, the raw scene without the echo composite.
        private static void TopDown(EchoSound.Generation.GeneratedLevel level)
        {
            var hidden = new List<GameObject>();
            foreach (var roof in Object.FindObjectsByType<EchoSound.Rooms.RoomCeiling>(FindObjectsSortMode.None))
                if (roof.gameObject.activeSelf) { roof.gameObject.SetActive(false); hidden.Add(roof.gameObject); }
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if (r.name.Contains("roof") || r.name.Contains("Roof") || r.name.Contains("ceiling") || r.name.Contains("Ceiling"))
                    if (r.gameObject.activeSelf) { r.gameObject.SetActive(false); hidden.Add(r.gameObject); }
            Bounds all = level.Rooms[0].WorldArea;
            foreach (var r in level.Rooms) all.Encapsulate(r.WorldArea);
            var eye = new GameObject("Top").AddComponent<Camera>();
            eye.orthographic = true;
            eye.orthographicSize = Mathf.Max(all.size.z, all.size.x * 9 / 16f) * .55f;
            eye.transform.position = all.center + Vector3.up * 60;
            eye.transform.rotation = Quaternion.Euler(90, 0, 0);
            eye.farClipPlane = 70;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = Color.black;
            eye.cullingMask &= ~(1 << EchoSound.UI.VisorHUD.Layer);
            var light = new GameObject("Top light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(70, 30, 0);
            light.intensity = 1.2f;
            bool culling = EchoSound.VFX.EchoCulling.Enabled;
            EchoSound.VFX.EchoCulling.Enabled = false;
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            File.WriteAllBytes(Out(Tag("floor_top.png")), Read(rt).EncodeToPNG());
            rt.Release();
            EchoSound.VFX.EchoCulling.Enabled = culling;
            Object.DestroyImmediate(eye.gameObject);
            Object.DestroyImmediate(light.gameObject);
            foreach (var g in hidden) g.SetActive(true);
            Debug.Log("FLOOR saved top");
        }

        private static void SaveView(Camera eye, string name)
        {
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            File.WriteAllBytes(Out(name), Read(rt).EncodeToPNG());
            rt.Release();
            Debug.Log("FLOOR saved " + name);
        }

        private static void SaveOver(Camera eye, RenderTexture over, string name)
        {
            var rt = new RenderTexture(1920, 1080, 24);
            eye.targetTexture = rt;
            eye.Render();
            eye.targetTexture = null;
            var under = Read(rt);
            rt.Release();
            var top = Read(over);
            var a = under.GetPixels();
            var b = top.GetPixels();
            for (int i = 0; i < a.Length; i++) { a[i] = Color.Lerp(a[i], new Color(b[i].r, b[i].g, b[i].b, 1), b[i].a); a[i].a = 1; }
            under.SetPixels(a);
            under.Apply();
            File.WriteAllBytes(Out(name), under.EncodeToPNG());
            Debug.Log("FLOOR saved " + name);
        }

        private static Texture2D Read(RenderTexture source)
        {
            RenderTexture.active = source;
            var image = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            image.Apply();
            RenderTexture.active = null;
            return image;
        }

        private static void Finish(string message)
        {
            Debug.Log("FLOOR end: " + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(0);
        }
    }
}
