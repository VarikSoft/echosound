using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EchoSound
{
    /// <summary>Fixed topology. Ring positions, saliva and tooth bases all follow the same lip.</summary>
    internal sealed class MimicGel
    {
        private const float Tau = 2f * PI;
        // Rebuilt on the CPU every visible frame: keep the rings coarse. Rows stay as they are,
        // because drips and contacts sample the mantle by row index.
        private const int Sides = 64, Throat = 26, Back = 32, Pool = 14;
        private const int Arms = 10, Segments = 24, ArmSides = 10;
        private const int Teeth = 38, ToothSegments = 7, Threads = 7, ThreadSegments = 14;
        private const int Drips = 11, DripSegments = 18;
        private const int EyeRows = 14, EyeSides = 48;
        private const int Count = Sides * (Throat + Back + 1 + Pool) + Arms * Segments * ArmSides +
                                  Teeth * ToothSegments * 10 + Threads * ThreadSegments * 7 + Drips * DripSegments * 9 +
                                  EyeRows * EyeSides;

        public readonly Mesh Mesh = new Mesh { name = "Mimic | viscous mantle", hideFlags = HideFlags.DontSave };
        public float Time, Phase, Open, Grab, Reach, Windup, Height, Spread, Lean, Melt;
        public float Bloom, Gulp, Twist, Hoist;
        private Quaternion pitch;
        private static readonly Vector3 Hinge = new Vector3(0f, .40f, .17f);
        public Vector3 Mouth { get; private set; }
        public Vector3 ThroatCenter { get; private set; }
        public Vector3 Flow, Prey, Gravity, Gaze;

        private readonly Vector3[] points = new Vector3[Count];
        private readonly Vector3[] spine = new Vector3[Segments];
        private readonly float[] width = new float[Segments];
        private readonly Color32[] pigment = new Color32[Count];
        private readonly Vector3[] lip = new Vector3[Sides];
        private readonly Vector3[] collar = new Vector3[Sides];
        private readonly Vector2[] circle = new Vector2[Sides];
        private int cursor;
        private Vector3 mouth;
        private bool building = true;

        // Width, height, tail length, lateral lean. These are envelopes for a
        // travelling wave, not independent random displacements of the vertices.
        private readonly System.Random random = new System.Random();
        private Vector4 from, to, form = new Vector4(1f, 1f, 1f, 0f);
        private int lastForm = -1;
        private float clock, duration, offset, drift;

        // Vertex channels are gum, enamel, cavity depth and thin-film highlight.
        private static readonly Color32 Skin = new Color32(0, 0, 0, 45);
        private static readonly Color32 Film = new Color32(0, 0, 0, 225);

        public MimicGel()
        {
            for (int i = 0; i < Sides; i++)
                circle[i] = new Vector2(Cos(Tau * i / Sides), Sin(Tau * i / Sides));
            Mesh.MarkDynamic();
            offset = (float)random.NextDouble() * Tau;
            from = PickForm();
            to = PickForm();
            duration = 1.65f + (float)random.NextDouble();
            Morph(0f, 0f);
        }

        private Vector4 PickForm()
        {
            int choice = random.Next(lastForm < 0 ? 5 : 4);
            if (lastForm >= 0 && choice >= lastForm) choice++;
            lastForm = choice;
            float lean = ((float)random.NextDouble() - .5f) * .52f;
            return choice switch
            {
                0 => new Vector4(1.38f, .49f, 1.29f, lean), // broad, shallow pool
                1 => new Vector4(.79f, 1.53f, .81f, lean), // rising crest
                2 => new Vector4(.73f, .89f, 1.58f, lean), // trailing ribbon
                3 => new Vector4(1.23f, 1.09f, .77f, lean < 0f ? -.43f : .43f),
                _ => new Vector4(.98f, 1.26f, 1.05f, lean)
            };
        }

        public void Morph(float dt, float tension)
        {
            clock += dt;
            if (clock >= duration)
            {
                clock -= duration;
                from = to;
                to = PickForm();
                duration = 1.45f + 1.55f * (float)random.NextDouble();
            }
            // Pull mass in towards the mouth before a pounce, then release it
            // back into the current wave without resetting the shape clock.
            Vector4 flowing = Vector4.Lerp(from, to, SmoothStep(0f, 1f, clock / duration));
            form = Vector4.Lerp(flowing, new Vector4(1f, 1f, 1f, 0f), SmoothStep(0f, 1f, tension));
            drift = offset + Time * 1.46f + Phase * .49f;
        }

        public void Update(Plane[] contacts, int count)
        {
            cursor = 0;
            pitch = Hoist > .001f ? Quaternion.AngleAxis(-51f * Hoist, Vector3.right) : Quaternion.identity;
            Mantle();
            Foot();
            for (int i = 0; i < Arms; i++) Tendril(i);
            int teethStart = cursor;
            for (int i = 0; i < Teeth; i++) Fang(i);
            for (int i = 0; i < Threads; i++) Saliva(i);
            if (Hoist > .001f)
                for (int i = teethStart; i < cursor; i++) points[i] = Tilt(points[i]);
            for (int i = 0; i < Drips; i++) Drip(i);

            // Compress the last few centimetres into a meniscus at each wall. Never
            // allow a projected vertex to cross another plane in an inside corner.
            int bodyCount = cursor;
            for (int i = 0; i < bodyCount; i++)
            {
                Vector3 p = points[i];
                // Warp roots, teeth and strands with the surface they belong to.
                // Preserve the reach of the front arms and stretch the tail behind.
                float tail = Clamp01(.47f - p.z * .57f);
                p.x = p.x * form.x + form.w * p.y * (1f + tail);
                p.z *= 1f + (form.z - 1f) * tail;
                p.y *= Height * form.y;
                points[i] = p;
            }
            // Sample the already deformed skin so the eye rides every wave but
            // stays round. Apply the same wall constraints to both afterwards.
            Eye();
            for (int i = 0; i < cursor; i++)
            {
                Vector3 p = points[i];
                for (int k = 0; k < count; k++)
                {
                    float d = contacts[k].GetDistanceToPoint(p);
                    if (d >= .09f) continue;
                    float gap = d <= .006f ? .006f : .006f + (d - .006f) * (d - .006f) / .084f;
                    Vector3 clamped = p + contacts[k].normal * (gap - d);
                    // A radial contraction is inside every previously satisfied half-space.
                    for (int j = 0; j < k; j++)
                    {
                        float depth = contacts[j].GetDistanceToPoint(clamped);
                        if (depth >= .005f) continue;
                        Vector3 core = Vector3.up * .415f;
                        clamped = Vector3.Lerp(clamped, core, (.005f - depth) /
                            Max(.001f, contacts[j].GetDistanceToPoint(core) - depth));
                    }
                    p = clamped;
                }
                points[i] = p;
            }
            Mouth = RingCenter(Throat);
            ThroatCenter = RingCenter(3);
            Mesh.vertices = points;
            if (building)
            {
                Debug.Assert(cursor == Count);
                Mesh.colors32 = pigment;
                BuildTriangles();
                building = false;
            }
            Mesh.RecalculateNormals();
            Mesh.RecalculateBounds();
            // Shapes skipped off screen are stale; a margin keeps culling from missing the next pose.
            var bounds = Mesh.bounds;
            bounds.Expand(1f);
            Mesh.bounds = bounds;
        }

        private Vector3 RingCenter(int row)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < Sides; i += Sides / 8) sum += points[row * Sides + i];
            return sum / 8f;
        }

        private Vector3 SkinAt(float row, float angle)
        {
            float column = Repeat(angle / Tau, 1f) * Sides;
            int i = FloorToInt(column);
            int j = (i + 1) % Sides;
            int k = FloorToInt(row);
            int first = (Throat + k) * Sides;
            Vector3 a = Vector3.Lerp(points[first + i], points[first + j], column - i);
            Vector3 b = Vector3.Lerp(points[first + Sides + i], points[first + Sides + j], column - i);
            return Vector3.Lerp(a, b, row - k);
        }

        private void Eye()
        {
            // Travel around the brow and back over the crest, then settle towards
            // the target before the strike. Interpolate both mesh coordinates.
            float t = Time * 1.24f + offset;
            float lockOn = Max(Reach, Windup);
            float driftAngle = .89f * Sin(t) + .27f * Sin(2.23f * t + .8f);
            float angle = PI * .5f - Clamp(Gaze.x * .91f + driftAngle * (1f - .74f * lockOn), -1.11f, 1.11f);
            float row = Lerp(7.5f + 2.7f * Sin(t * 1.47f) + .76f * Sin(t * .81f), 5f, lockOn);
            Vector3 center = SkinAt(row, angle);
            Vector3 across = SkinAt(row, angle + .16f) - SkinAt(row, angle - .16f);
            Vector3 along = SkinAt(row + 1.6f, angle) - SkinAt(row - 1.6f, angle);
            Vector3 outward = pitch * new Vector3(Cos(angle), Sin(angle), 1.1f).normalized;
            Vector3 normal = Vector3.Cross(along, across).normalized;
            if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
            normal = (outward + .72f * normal + .65f * Gaze).normalized;
            Vector3 right = Vector3.Cross(pitch * Vector3.up, normal).normalized;
            Vector3 up = Vector3.Cross(normal, right);
            center -= normal * (.026f * Hoist);
            float swell = (1f + .055f * Sin(3.9f * t) + .13f * lockOn) * (1f - Melt);
            float lid = 1f - .26f * Pow(.5f + .5f * Sin(2.47f * t), 12f);
            for (int k = 0; k < EyeRows; k++)
            {
                float r = (float)k / (EyeRows - 1);
                float bulge = .089f * (1f - r * r) + .021f * Exp(-Pow((r - .72f) * 13f, 2f))
                    - (.097f - .046f * Hoist) * SmoothStep(0f, 1f, (r - .72f) / .28f);
                // Both enamel and depth at 1 are reserved for the eye. Alpha
                // stores radial distance across the cornea and its wet socket.
                var color = new Color32(0, 255, 255, (byte)RoundToInt(r * 255f));
                for (int i = 0; i < EyeSides; i++)
                {
                    float a = Tau * i / EyeSides;
                    float x = Cos(a), y = Sin(a);
                    Vector3 rim = right * (.192f * x) + up * (.145f * y * lid * (1f - .32f * x * x));
                    Add(center + swell * (rim * Max(.001f, r) + normal * bulge), color);
                }
            }
        }

        private void Add(Vector3 position, Color32 color)
        {
            if (building) pigment[cursor] = color;
            points[cursor++] = position;
        }

        private void Mantle()
        {
            float sway = .088f * Sin(drift) + .11f * Twist;
            mouth = new Vector3(sway, .375f + .085f * Open + .148f * Grab + .084f * Bloom, .648f + Lean);
            // A pitched throat expands along the surface instead of punching
            // back through the thin layer of gel between the body and the wall.
            Vector3 deep = new Vector3(-.05f * Twist, .40f + .08f * Bloom,
                .114f - .29f * Bloom * (1f - Hoist));
            for (int i = 0; i < Sides; i++)
            {
                float a = i * Tau / Sides, x = circle[i].x, y = circle[i].y;
                float r = 1f + .063f * Sin(a * 3f + Time) + .038f * Sin(a * 7f - Time * 2f);
                lip[i] = mouth + new Vector3(x * (.311f + .09f * Open + .155f * Bloom) * r,
                    y * (.055f + .248f * Open + .115f * Bloom) * r + .014f * x * x + .033f * Sin(3f * x + Time),
                    (.017f - .193f * Grab) * y - .12f * x * x + .017f * Sin(5f * a + Time)
                    + .09f * Bloom * Sin(4f * a + Time * 6f));
                collar[i] = lip[i] + new Vector3(.087f * x, .085f * y, -.022f + .017f * Sin(8f * a));
            }

            // Inverted folds telescope into a dark gullet. The front rim rolls over
            // into the upper mantle, with no separate jaw or rigid shell.
            for (int k = 0; k <= Throat; k++)
            {
                float t = (float)k / Throat;
                float roll = Sin(t * PI);
                float contraction = Sin(19f * t + Time * 8f);
                float twist = .94f * Twist * (1f - t);
                float c = Cos(twist), s = Sin(twist);
                var color = new Color32((byte)(245f - 115f * t), 0, (byte)(255f * (1f - t * t)), 48);
                for (int i = 0; i < Sides; i++)
                {
                    float a = Tau * i / Sides;
                    float fold = roll * (.068f * Sin(t * 27f + 2f * a) + .052f * Cos(11f * a - Time * 2f));
                    Vector3 v = lip[i] - mouth;
                    v.z *= t;
                    Vector3 spiral = new Vector3(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
                    float throat = k == 0 ? .0001f : .035f + .965f * t + fold + Bloom * roll * (.18f + .094f * contraction);
                    Vector3 lining = Vector3.Lerp(deep, mouth, t) + spiral * throat;
                    Add(Hoist > .001f ? Tilt(lining) : lining, color);
                }
            }

            for (int k = 1; k <= Back; k++)
            {
                float t = (float)k / Back;
                float dome = Sqrt(Max(.0001f, 1f - Pow(t, 3f)));
                float blend = SmoothStep(0f, 1f, t * 2.4f);
                float rise = Sin(PI * t);
                float surge = Sin(Phase - t * 7f);
                float crest = drift - t * 5.9f;
                float swallow = Gulp * Exp(-Pow((t - .12f - .56f * Gulp) * 5f, 2f));
                float wave = .15f * Sin(crest) * rise * (1f - Reach);
                float bulge = .36f * swallow + wave;
                float bend = 1f - SmoothStep(0f, 1f, (k - 2f) / 17f);
                float sleeve = SmoothStep(0f, 1f, k * .4f) * (1f - SmoothStep(0f, 1f, (k - 9f) / 10f));
                var color = new Color32((byte)(122f * Max(0f, 1f - t * 6f)), 0, 0, (byte)(45 + 66 * t));
                for (int i = 0; i < Sides; i++)
                {
                    float x = circle[i].x, y = circle[i].y, a = Tau * i / Sides;
                    float lobe = Sin(a * 5f + t * 7f + Time * 1.65f);
                    float ripple = .066f * lobe + .031f * Cos(a * 9f - t * 5f + Time) + .023f * Sin(a * 14f + Phase);
                    float baseFlare = 1f + .86f * Max(0f, -y);
                    float w = (.636f + .04f * surge + ripple + bulge) * dome * Spread * baseFlare;
                    float dorsal = y > 0f ? .511f + .034f * surge + ripple * .67f + bulge : .45f;
                    float droop = Max(0f, -y) * rise;
                    Vector3 mass = new Vector3(x * w + .174f * rise * Sin(crest + .9f),
                        .022f + dome * (.381f + y * dorsal), .548f - 1.64f * t + Lean * (1f - t) + .21f * droop);
                    // A tall lobe folds to one side while a second one grows beside it.
                    float ridge = .5f + .5f * Sin(crest * .76f + a * 3f);
                    mass.y += Max(0f, y) * rise * (ridge * ridge * .32f - .092f) * (1f - Reach);
                    mass.y = Max(.018f, mass.y);
                    Vector3 neck = collar[i];
                    neck.z -= t * 1.20f;
                    Vector3 p = Vector3.Lerp(neck, mass, blend);
                    float roll = SmoothStep(0f, 1f, k * .5f);
                    p = Vector3.Lerp(lip[i], p, roll);
                    if (k == 1) p.z += .054f;
                    float skirt = Max(0f, -y) * SmoothStep(0f, 1f, (k - 1f) / 5f) * (1f - t);
                    p.y -= skirt * (.176f + .065f * lobe);
                    p.z += skirt * (.094f + .037f * lobe);
                    p.y = Max(.009f, p.y);
                    p += Flow * (.066f * rise * surge);
                    // Above the player the soft belly stretches away from the contact patch.
                    p += Gravity * (Max(0f, Vector3.Dot(new Vector3(x, y, 0), Gravity)) *
                        rise * (.104f + .049f * lobe) * (1f - Grab));
                    if (Hoist > .001f)
                    {
                        // Keep the outside of the bent neck (and the eye on it)
                        // around the expanding gullet, then blend back into the pool.
                        float texture = ripple * .46f + .038f * roll;
                        Vector3 ring = Vector3.Lerp(mouth, deep, k / 14f) +
                            new Vector3(x * (.445f + .25f * Bloom + texture),
                                y * (.29f + .14f * Open + .22f * Bloom + texture + .04f * y),
                                -.13f * y * Grab - .04f * x * x);
                        p = Vector3.Lerp(p, Tilt(p), bend);
                        p = Vector3.Lerp(p, Tilt(ring), Hoist * sleeve);
                    }
                    Add(p, color);
                }
            }
        }

        private void Foot()
        {
            // A shallow spreading skirt with an irregular raised bead around its edge.
            for (int k = 0; k < Pool; k++)
            {
                float t = (float)k / (Pool - 1);
                float r = Sin(t * PI * .545f + .044f);
                float depth = .33f * Pow(1f - t, 1.65f) + .019f * Exp(-Pow((t - .77f) * 13f, 2f));
                for (int i = 0; i < Sides; i++)
                {
                    float a = Tau * i / Sides;
                    float pulse = Sin(5f * a - drift) + .56f * Cos(9f * a + Phase * .7f)
                        + .59f * Sin(3f * a + drift * .82f);
                    float edge = r * Spread * (1f + (.052f + .114f * r) * pulse + .032f * Sin(17f * a + Time));
                    float front = Max(0f, circle[i].y);
                    Vector3 p = new Vector3(circle[i].x * edge * .994f, depth * (1f + .19f * pulse) * (1f - .34f * front),
                        circle[i].y * edge * 1.012f - .133f);
                    Add(p - Flow * (.26f * r), new Color32(0, 0, 0, (byte)(44 + t * 91)));
                }
            }
        }

        private Vector3 Tilt(Vector3 point) => Hinge + pitch * (point - Hinge);

        private void Tendril(int index)
        {
            int pair = index / 2;
            float side = index % 2 == 0 ? -1f : 1f;
            float a = 1.01f + pair * .452f + .06f * Sin(index * 3.2f);
            Vector3 ray = new Vector3(side * Sin(a), 0f, Cos(a));
            Vector3 across = new Vector3(ray.z, 0f, -ray.x);
            bool feeder = pair < 2;
            float phase = Time * 2.1f + index * 2.37f + offset;
            float unfurl = .5f + .5f * Sin(drift * .8f + index * 2.13f);
            float height = pair == 0 ? .323f : pair == 1 ? .177f : .126f;
            Vector3 root = ray * .516f + Vector3.up * height;
            float reach = feeder ? Reach : 0f;
            for (int i = 0; i < Segments; i++)
            {
                float t = (float)i / (Segments - 1);
                float wave = Sin(phase - t * 6f);
                float w = Sin(t * PI);
                float length = .32f + .57f * unfurl + .15f * Cos(phase * .73f);
                Vector3 drag = -Flow * (t * t * .43f);
                Vector3 p = root + ray * (t * (length + Windup * .31f)) + drag +
                    across * (t * .26f * wave + .19f * side * w);
                p.y = height * (1f - t) + .04f * t + .056f * w * wave;
                if (!feeder)
                {
                    // Sweep the skirt forward like pseudopods, then pool behind it.
                    p.y += w * (.12f + .19f * wave) * unfurl + .33f * Bloom * w;
                    p.x += side * .16f * w * Sin(drift - t * PI);
                }
                else
                {
                    p.y += t * (.145f + .12f * wave + .38f * Windup) + w * (.071f + .06f * Cos(phase));
                    float wrap = SmoothStep(0f, 1f, (t - .48f) / .52f);
                    float turn = wrap * (1.38f + Grab * 2.65f + 1.12f * Bloom);
                    Vector3 focus = Prey;
                    focus.y /= Max(.25f, Height);
                    focus.y += (pair == 0 ? .049f : -.28f) + side * .11f * wrap + .089f * Sin(phase + turn);
                    focus += new Vector3(side * .40f * Cos(turn), 0f, .34f * Sin(turn));
                    focus += new Vector3(side * .18f * Bloom, (pair == 0 ? .34f : -.11f) * Bloom, -.16f * Gulp);
                    if (Hoist > .001f)
                    {
                        // Wind around the upright torso, including on vertical walls.
                        Vector3 lateral = Vector3.ProjectOnPlane(Vector3.right, Gravity).normalized;
                        if (lateral.sqrMagnitude < .01f) lateral = Vector3.forward;
                        Vector3 acrossChest = Vector3.Cross(lateral, Gravity);
                        float angle = turn + pair * .66f;
                        // Keep both loops below eye level as the head is tipped
                        // back. The lower one tightens around the waist.
                        Vector3 coil = Prey + lateral * (side * .39f * Cos(angle))
                            + acrossChest * (.34f * Sin(angle))
                            + Gravity * ((pair == 0 ? .22f : .51f) + .064f * Sin(phase) - .056f * wrap);
                        coil.y /= Max(.25f, Height);
                        focus = Vector3.Lerp(focus, coil, Hoist);
                    }
                    Vector3 strike = Vector3.Lerp(root, focus, SmoothStep(0f, 1f, t * 1.45f));
                    strike += Vector3.right * (side * .32f * w) + Vector3.up * (w * (.09f + .08f * wave));
                    if (Hoist > .001f)
                    {
                        float tension = Hoist * Sin(PI * Clamp01(t * 1.52f));
                        strike.x += side * tension * (.12f + .18f * pair + .11f * wave);
                        strike.z += tension * ((pair == 0 ? .39f : -.22f) + .13f * Cos(phase + 6f * t));
                    }
                    // Wrap around the expanding lip, then fold back over the
                    // outside of the mantle. Keep tips clear of the throat.
                    float encircle = SmoothStep(0f, 1f, Clamp01(Bloom + Gulp));
                    float arc = (pair == 0 ? 1f : -1f) * (.14f + 1.19f * t);
                    Vector3 rim = mouth + new Vector3(side * (.22f + .63f * Cos(arc)),
                        .44f * Sin(arc) + .075f * wave, -.39f + t * .85f + .17f * w);
                    // Grow from behind the throat. Turn outwards first so the
                    // thick base cannot punch through the lining at full gape.
                    Vector3 socket = new Vector3(side * (.38f + .20f * Hoist), height, -.06f);
                    float baseBlend = Clamp01(t / .33f);
                    Vector3 around = Vector3.Lerp(socket, rim, 1f - Pow(1f - baseBlend, 2.6f));
                    around.x += side * (.14f + .12f * Hoist) * Sin(PI * baseBlend);
                    if (Hoist > .001f) around = Tilt(around);
                    strike = Vector3.Lerp(strike, around, encircle);
                    // Unwind at the waist before lifting the tips up to the lip.
                    float unwind = Hoist * Sin(PI * Sqrt(encircle)) * wrap;
                    strike += (Vector3.right * (side * .64f) + Gravity * .28f) * unwind;
                    p = Vector3.Lerp(p, strike, reach);
                }
                float taper = Pow(1f - t, 1.45f);
                width[i] = (.012f + (.106f + .055f * (1f - t)) * taper + .018f * Exp(-Pow((t - .93f) * 19f, 2f))) *
                    (1f + .14f * wave + reach * .18f) * (1f - .7f * Melt);
                width[i] *= 1f + w * (.36f * unfurl + .69f * Bloom);
                width[i] *= 1f - .22f * Hoist * reach * (1f - Bloom);
                if (i == Segments - 1) width[i] *= .26f;
                p.y = Max(width[i] * .72f, p.y);
                p += Gravity * (Max(0f, Gravity.y) * t * (.15f + .14f * wave) * (1f - reach));
                spine[i] = p;
            }
            Tube(Segments, ArmSides, Skin, Film);
        }

        private void Fang(int index)
        {
            // Derive every root from the moving lip. Bases sit inside the rolled tissue.
            int step = (index * Sides + Sides / 2) / Teeth;
            Vector3 socket = lip[step];
            Vector3 inward = mouth - socket;
            inward.y *= 1.65f;
            inward.z = 0f;
            inward.Normalize();
            float size = (.075f + .026f * Sin(index * 16.3f) + .022f * Cos(index * 4.5f)) *
                (.7f + .37f * Open);
            for (int k = 0; k < ToothSegments; k++)
            {
                float t = (float)k / (ToothSegments - 1);
                spine[k] = socket + inward * (size * t - .019f) -
                    Vector3.forward * (.014f + .054f * t * t);
                width[k] = (.016f + .004f * Sin(index * 4.5f)) * (1f - .978f * t * t);
            }
            Tube(ToothSegments, 10, new Color32(169, 40, 0, 80), new Color32(0, 255, 0, 125));
        }

        private void Saliva(int index)
        {
            int k = 4 + index * 6 + index % 3;
            Vector3 a = lip[k], b = lip[Sides - k - 1];
            for (int i = 0; i < ThreadSegments; i++)
            {
                float t = (float)i / (ThreadSegments - 1);
                Vector3 p = Vector3.Lerp(a, b, t);
                p.x += .014f * Sin(2.8f * Time + index) * Sin(PI * t);
                p.z += .011f + .017f * Sin(PI * t);
                spine[i] = p;
                width[i] = .0024f + .009f * Pow(Abs(2f * t - 1f), 5f) +
                    .0031f * Exp(-Pow(14f * (t - .56f - .21f * Sin(Time + index)), 2f));
            }
            Tube(ThreadSegments, 7, Film, Film);
        }

        private void Drip(int index)
        {
            // Roots are sampled on the deformed mantle. Gravity stays in world
            // space as the animal turns over, so the strands always hang down.
            int row = 4 + index * 13 % 22;
            float angle = Atan2(Gravity.y, Gravity.x) + 1.20f * Sin(index * 2.39f);
            float column = Repeat(Sides * angle / Tau, Sides);
            int col = FloorToInt(column);
            int first = (Throat + row) * Sides;
            Vector3 root = Vector3.Lerp(points[first + col], points[first + (col + 1) % Sides], column - col);
            float pulse = .5f + .5f * Sin(Time * 2.35f + index * 1.63f);
            float scale = .68f + .42f * Sin(index * 7.72f + 1.15f);
            float fall = .046f + pulse * (.108f + .276f * Max(0f, Gravity.y)) * scale + .04f * Sin(index * 8.6f);
            if (Gravity.y < -.1f) fall = Min(fall, Max(.018f, (root.y - .012f) / -Gravity.y));
            for (int k = 0; k < DripSegments; k++)
            {
                float t = (float)k / (DripSegments - 1);
                float neck = 1f - t;
                spine[k] = root + Gravity * (fall * t - .046f * neck) -
                    Flow * (.051f * t * t) + Vector3.right * (.024f * Sin(index + Time * 3f) * t);
                width[k] = scale * (.007f + .079f * neck * neck * neck +
                    (.019f + .007f * pulse) * Exp(-Pow((t - .86f) * 10f, 2f)));
                if (k == DripSegments - 1) width[k] *= .20f;
            }
            Tube(DripSegments, 9, Skin, Film);
        }

        private void Tube(int rows, int sides, Color32 start, Color32 end)
        {
            Vector3 axis = Vector3.up;
            for (int i = 0; i < rows; i++)
            {
                Vector3 tangent = (spine[Min(i + 1, rows - 1)] - spine[Max(0, i - 1)]).normalized;
                if (tangent.sqrMagnitude < .01f) tangent = Vector3.forward;
                axis = Vector3.ProjectOnPlane(axis, tangent);
                if (axis.sqrMagnitude < .001f)
                    axis = Vector3.Cross(tangent, Abs(tangent.x) < .8f ? Vector3.right : Vector3.forward);
                axis.Normalize();
                Vector3 other = Vector3.Cross(tangent, axis);
                Color32 color = Color32.Lerp(start, end, (float)i / (rows - 1));
                for (int j = 0; j < sides; j++)
                {
                    float a = Tau * j / sides;
                    Add(spine[i] + width[i] * (axis * Cos(a) + other * Sin(a)), color);
                }
            }
        }

        private void BuildTriangles()
        {
            var triangles = new List<int>(Count * 6);
            int start = 0;
            void Strip(int rows, int sides, bool reverse)
            {
                void Face(int a, int b, int c)
                {
                    triangles.Add(a);
                    triangles.Add(reverse ? c : b);
                    triangles.Add(reverse ? b : c);
                }
                for (int k = 0; k < rows - 1; k++)
                for (int i = 0; i < sides; i++)
                {
                    int a = start + k * sides + i;
                    int b = start + k * sides + (i + 1) % sides;
                    Face(a, a + sides, b);
                    Face(b, a + sides, b + sides);
                }
                int last = start + (rows - 1) * sides;
                for (int i = 1; i < sides - 1; i++)
                {
                    Face(start, start + i, start + i + 1);
                    Face(last, last + i + 1, last + i);
                }
                start += rows * sides;
            }
            Strip(Throat + Back + 1, Sides, false);
            Strip(Pool, Sides, true);
            for (int i = 0; i < Arms; i++) Strip(Segments, ArmSides, true);
            for (int i = 0; i < Teeth; i++) Strip(ToothSegments, 10, true);
            for (int i = 0; i < Threads; i++) Strip(ThreadSegments, 7, true);
            for (int i = 0; i < Drips; i++) Strip(DripSegments, 9, true);
            Strip(EyeRows, EyeSides, false);
            Mesh.SetTriangles(triangles, 0);
        }
    }
}
