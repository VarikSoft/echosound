using System.Collections.Generic;
using UnityEngine;

namespace EchoSound.Editor
{
    // One skin per visibility group. Vertex paint keeps the hardware, fabric and lights in one draw.
    internal sealed class ExplorerMesh
    {
        private readonly List<Vector3> points = new();
        private readonly List<int> indices = new();
        private readonly List<Vector2> grain = new();
        private readonly List<Color32> paint = new();
        private readonly List<BoneWeight> weights = new();
        private readonly List<(int vertex, Vector3 normal)> smooth = new();
        private int bone;

        // Scales the round sections of every part. 1 is the original showcase density.
        internal static float Detail = 1f;
        private static int Scaled(int count, int minimum) => Mathf.Max(minimum, Mathf.RoundToInt(count * Detail));

        // Alpha selects the finish in Explorer.shader. The white tape takes the diver's crew colour.
        private static readonly Color32 Cloth = new(43, 82, 88, 0), Seam = new(27, 49, 56, 0),
            Rubber = new(24, 33, 40, 35), Black = new(9, 16, 23, 35), Shell = new(60, 92, 100, 92),
            Enamel = new(144, 157, 145, 92), Ceramic = new(207, 220, 207, 92), Steel = new(104, 132, 140, 136),
            Glass = new(8, 36, 51, 180), Tape = new(255, 255, 255, 215),
            Phosphor = new(89, 255, 227, 255), Amber = new(255, 158, 51, 255);

        public void Bake(Mesh mesh)
        {
            mesh.ClearBlendShapes();
            mesh.Clear(false);
            mesh.SetVertices(points);
            mesh.SetTriangles(indices, 0);
            mesh.SetUVs(0, grain);
            mesh.SetColors(paint);
            mesh.boneWeights = weights.ToArray();
            mesh.RecalculateNormals();
            Vector3[] normals = mesh.normals;
            foreach (var sample in smooth) normals[sample.vertex] = sample.normal;
            mesh.normals = normals;
        }

        private void Vertex(Vector3 point, Color tint)
        {
            points.Add(point);
            grain.Add(new Vector2(point.x + .61f * point.z, point.y - .77f * point.z) * 5);
            paint.Add(tint);
            weights.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1 });
        }

        private void Join(int first, int count)
        {
            for (int i = 0; i < count; i++)
            {
                int a = first + i, b = first + (i + 1) % count;
                indices.Add(a); indices.Add(a + count); indices.Add(b);
                indices.Add(b); indices.Add(a + count); indices.Add(b + count);
            }
        }

        private void Cap(int start, int count, bool top, Vector3 centre, Color tint, bool tangent = false)
        {
            // Only a hard edge needs separate vertices on the cap.
            int middle = points.Count;
            Vertex(centre, tint);
            int rim = tangent ? start : middle + 1;
            if (!tangent)
                for (int j = 0; j < count; j++) Vertex(points[start + j], tint);
            for (int j = 0; j < count; j++)
            {
                int a = rim + j, b = rim + (j + 1) % count;
                indices.Add(middle); indices.Add(top ? b : a); indices.Add(top ? a : b);
            }
        }

        private readonly struct Section
        {
            public readonly Vector3 centre;
            public readonly float rx, rz, shade;
            public Section(float y, float rx, float rz, float z = 0, float x = 0, float shade = 1)
            {
                centre = new Vector3(x, y, z);
                this.rx = rx; this.rz = rz; this.shade = shade;
            }
        }

        private static float Curve(float v, float power) =>
            Mathf.Abs(v) < 1e-5f ? 0 : Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), power);

        // Interpolate the profile between the measured rings. Keep intermediate
        // samples within each pair so cuffs and straps still fit the fabric.
        private static float Midpoint(float a,float b,float c,float d)
        {
            float value = .5f*(b+c) + (b-a+c-d)*.0625f;
            return Mathf.Clamp(value,Mathf.Min(b,c),Mathf.Max(b,c));
        }

        private static Section Between(Section a, Section b, Section c, Section d)
        {
            return new Section((b.centre.y+c.centre.y)*.5f,
                Midpoint(a.rx,b.rx,c.rx,d.rx),Midpoint(a.rz,b.rz,c.rz,d.rz),
                Midpoint(a.centre.z,b.centre.z,c.centre.z,d.centre.z),
                Midpoint(a.centre.x,b.centre.x,c.centre.x,d.centre.x),
                (b.shade+c.shade)*.5f);
        }

        private void Loft(Vector3 origin, Color colour, float round, Quaternion rotation, int sides,
            params Section[] rows)
        {
            int start = points.Count;
            int subdivisions = bone == 3 ? 1 : 2;
            if (subdivisions > 1) sides = Mathf.Max(sides,24);
            sides = Scaled(sides, 8);
            for (int k = 0; k <= (rows.Length-1)*subdivisions; k++)
            {
                int rowIndex = k/subdivisions;
                Section row = rows[rowIndex];
                if (k % subdivisions != 0)
                    row = Between(rows[Mathf.Max(0,rowIndex-1)],row,rows[rowIndex+1],rows[Mathf.Min(rowIndex+2,rows.Length-1)]);
                int ring = points.Count;
                Color tone = new(colour.r * row.shade, colour.g * row.shade, colour.b * row.shade, colour.a);
                for (int i = 0; i < sides; i++)
                {
                    float a = (i + .5f) * 2 * Mathf.PI / sides;
                    var p = new Vector3(row.rx * Curve(Mathf.Cos(a), round), 0, row.rz * Curve(Mathf.Sin(a), round));
                    Vertex(origin + rotation * (row.centre + p), tone);
                }
                if (ring != start) Join(ring - sides, sides);
            }
            int last = points.Count - sides;
            Cap(start, sides, false, origin + rotation * rows[0].centre, colour);
            Cap(last, sides, true, origin + rotation * rows[^1].centre, colour);
        }

        // Rounded rectangles are extruded along their thin axis. Circular parts (seals,
        // pressure vessels and valves) keep their original local Y axis.
        private void Panel(Vector3 centre, Vector3 size, Color colour, float round = .32f,
            float pitch = 0, float yaw = 0, float roll = 0, int sides = 12)
        {
            Vector3 r = size * .5f;
            Quaternion rotation = Quaternion.Euler(pitch, yaw, roll);
            bool circular = round >= .75f;
            if (!circular && r.z < r.y && r.z <= r.x)
            {
                r = new Vector3(r.x,r.z,r.y);
                rotation *= Quaternion.Euler(90,0,0);
            }
            else if (!circular && r.x < r.y)
            {
                r = new Vector3(r.y,r.x,r.z);
                rotation *= Quaternion.Euler(0,0,-90);
            }

            // Roll both faces into the side wall along a quarter circle. Analytic
            // normals keep long flats tangent to the corners even on narrow straps.
            float extent = Mathf.Min(r.x,r.z);
            float corner = extent * Mathf.Lerp(.44f,.98f,Mathf.InverseLerp(.25f,.75f,round));
            float rx = circular ? r.x : corner, rz = circular ? r.z : corner;
            float bevel = Mathf.Min(rx,rz,r.y) * (round == 1 ? .57f : .82f);
            // Spend the extra arcs on the silhouette, not on dial ticks and fasteners.
            int steps = Scaled(bevel < .0035f ? 1 : bevel < .017f ? 2 : 3, 1);
            int quarter = Scaled(Mathf.Max((sides+3)/4, extent < .009f ? 2 : extent < .029f ? 3 : extent < .047f ? 4 : 5), 2);
            int count = quarter * 4;
            var edges = new Vector3[count];
            var normals = new Vector3[count];
            for (int j = 0; j < count; j++)
            {
                int quadrant = j / quarter;
                float angle = circular ? j * (2*Mathf.PI/count)
                    : (quadrant + (j % quarter)/(quarter-1f)) * (Mathf.PI*.5f);
                float x = Mathf.Cos(angle), z = Mathf.Sin(angle);
                float cx = (quadrant == 0 || quadrant == 3 ? 1 : -1) * (r.x - rx);
                float cz = (quadrant < 2 ? 1 : -1) * (r.z - rz);
                edges[j] = new Vector3(cx + rx*x,0,cz + rz*z);
                normals[j] = new Vector3(x/rx,0,z/rz).normalized;
            }

            int start = points.Count;
            for (int k = 0; k <= 2*steps+1; k++)
            {
                int sign = k <= steps ? -1 : 1;
                float a = (k <= steps ? k - steps : k - steps - 1) * (.5f*Mathf.PI/steps);
                Vector3 axis = Vector3.up * (sign * (r.y-bevel));
                int ring = points.Count;
                for (int j = 0; j < count; j++)
                {
                    Vector3 n = normals[j] * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
                    Vector3 p = edges[j] + axis + (n-normals[j])*bevel;
                    smooth.Add((points.Count, rotation*n));
                    Vertex(centre + rotation*p, colour);
                }
                if (ring != start) Join(ring-count,count);
            }
            int last = points.Count-count;
            Cap(start,count,false,centre - rotation * Vector3.up*r.y,colour,true);
            Cap(last,count,true,centre + rotation * Vector3.up*r.y,colour,true);
        }

        private void Hose(float radius, Color colour, params Vector3[] path)
        {
            // Round the bends without moving either coupling.
            var curve = new List<Vector3> { path[0] };
            for (int j = 1; j < path.Length-1; j++)
            {
                Vector3 a = Vector3.Lerp(path[j],path[j-1],.38f);
                Vector3 b = Vector3.Lerp(path[j],path[j+1],.38f);
                for (int k=0;k<=4;k++)
                {
                    float t = k*.25f;
                    curve.Add(Vector3.Lerp(Vector3.Lerp(a,path[j],t),Vector3.Lerp(path[j],b,t),t));
                }
            }
            curve.Add(path[^1]);
            path = curve.ToArray();
            // The regulator exits horizontally. Seed its cross-section off the hose axis.
            Vector3 direction = (path[1]-path[0]).normalized;
            Vector3 axis = Mathf.Abs(direction.x) > .9f ? Vector3.up : Vector3.right;
            for (int i = 0; i < path.Length; i++)
            {
                var tangent = (path[Mathf.Min(i + 1, path.Length - 1)] - path[Mathf.Max(0, i - 1)]).normalized;
                axis = Vector3.ProjectOnPlane(axis, tangent).normalized;
                var side = Vector3.Cross(axis, tangent);
                int start = points.Count;
                for (int j = 0; j < 10; j++)
                {
                    float a = j * Mathf.PI / 5;
                    Vertex(path[i] + radius * (axis * Mathf.Cos(a) + side * Mathf.Sin(a)), colour);
                }
                if (i > 0) Join(start - 10, 10);
            }
        }

        private static int LensSegments => Scaled(64, 24);
        private void Rim(float scale, float offset, Color32 colour, bool first = false)
        {
            int start = points.Count;
            for (int i = 0; i < LensSegments; i++)
            {
                float a = -i * (Mathf.PI*2/LensSegments);
                float u = Curve(Mathf.Cos(a), .60f) * scale, v = Curve(Mathf.Sin(a), .70f) * scale;
                float x = u * (.098f + .007f*v);
                float y = .051f*v + .005f*u*u + .012f*Mathf.Max(-v,0) * Mathf.Exp(-20*u*u);
                // The exact normal of the curved glass keeps reflections continuous at the centre.
                if (colour.a == Glass.a) smooth.Add((points.Count,new Vector3(8.7f*x,6.4f*y,1).normalized));
                Vertex(new Vector3(x,1.623f+y,.17f-4.35f*x*x-3.2f*y*y+offset),colour);
            }
            if (!first) Join(start-LensSegments, LensSegments);
        }

        public void Helmet()
        {
            bone = 3;
            // Neoprene cowl, flared where it meets the neck seal.
            Loft(Vector3.zero, Rubber, .9f, Quaternion.identity, 32,
                new(1.421f,.091f,.091f,.015f), new(1.476f,.106f,.11f,.019f),
                new(1.51f,.093f,.116f,.025f), new(1.557f,.107f,.119f,.021f),
                new(1.622f,.119f,.12f,.012f), new(1.675f,.113f,.112f,.009f),
                new(1.709f,.099f,.1f,.01f), new(1.739f,.058f,.07f,.01f));
            // Scuffed composite hard cap, short brim and a rear rubber gasket.
            var cap = Quaternion.Euler(-9,0,0);
            var crown = new Vector3(0,1.66f,.014f);
            Loft(crown, Black, .86f,cap,32,
                new(-.027f,.127f,.132f),new(-.006f,.137f,.15f,.01f),
                new(.003f,.137f,.152f,.01f), new(.01f,.129f,.139f));
            Loft(crown, Enamel, .89f,cap,32,
                new(-.008f,.137f,.154f,.011f),new(.003f,.14f,.155f,.011f),
                new(.014f,.133f,.139f,.002f),new(.044f,.122f,.127f),
                new(.071f,.098f,.109f),new(.088f,.063f,.075f), new(.097f,.026f,.036f));

            // Rubber skirt, inset fasteners and a rolled metal edge around the glass.
            Rim(1.22f,-.057f,Black,first:true);
            Rim(1.23f,-.013f,Rubber);
            Rim(1.20f,.002f,Seam);
            Rim(1.16f,.007f,Steel);
            Rim(1.11f,.009f,Shell);
            Rim(1.085f,.009f,Black);
            Rim(1.04f,.008f,Black);
            for (int j=14; j>0; j--) Rim(j/14f,0,Glass);
            smooth.Add((points.Count,Vector3.forward));
            Cap(points.Count-LensSegments,LensSegments,true,new Vector3(0,1.623f,.17f),Glass,true);

            // Moulded half-mask with a single demand valve below the nose bridge.
            Loft(Vector3.zero, Rubber,.78f,Quaternion.identity,24,
                new(1.482f,.047f,.045f,.096f),new(1.506f,.074f,.055f,.108f),
                new(1.544f,.089f,.057f,.112f),new(1.563f,.081f,.048f,.124f),
                new(1.574f,.046f,.036f,.147f),new(1.588f,.025f,.021f,.164f),
                new(1.597f,.011f,.013f,.166f));
            Panel(new(0,1.537f,.17f),new(.098f,.046f,.098f),Black,1,98,sides:24);
            Panel(new(0,1.534f,.189f),new(.085f,.016f,.085f),Steel,1,98,sides:24);
            Panel(new(0,1.533f,.196f),new(.073f,.016f,.073f),Rubber,1,98,sides:24);
            for (int i=-2; i<=2; i++)
                Panel(new(0,1.533f+i*.009f,.204f+i*.0012f),new(.051f-i*i*.004f,.0035f,.004f),Black,pitch:8,sides:8);
            for(int s=-1; s<=1; s+=2)
            {
                Panel(new(s*.099f,1.615f,.088f),new(.044f,.045f,.074f),Black,.58f,yaw:s*14);
                Panel(new(s*.121f,1.62f,.084f),new(.012f,.031f,.039f),Steel,yaw:s*14);
                Panel(new(s*.118f,1.598f,.001f),new(.124f,.04f,.105f),Black,.82f,roll:90,sides:20);
                Panel(new(s*.14f,1.598f,.001f),new(.097f,.019f,.083f),Shell,.86f,roll:90,sides:20);
                Panel(new(s*.151f,1.598f,.001f),new(.074f,.012f,.064f),Seam,.92f,roll:90,sides:20);
                for (int j=-1; j<=1; j++)
                    Panel(new(s*.158f,1.598f,j*.012f),new(.004f,.042f-.008f*j*j,.005f),Black,pitch:-17);
                Panel(new(s*.073f,1.533f,.144f),new(.053f,.042f,.053f),Black,1,roll:90,sides:16);
                Panel(new(s*.091f,1.533f,.144f),new(.052f,.015f,.052f),s>0?Steel:Tape,1,roll:90,sides:16);
                Panel(new(s*.101f,1.533f,.144f),new(.038f,.009f,.038f),Rubber,1,roll:90,sides:16);
            }
            // One hose returns to the neck seal. Opposite it, a small inspection lamp.
            Hose(.017f,Black,new(-.09f,1.533f,.144f),new(-.124f,1.533f,.144f),
                new(-.142f,1.521f,.133f),new(-.145f,1.503f,.106f),new(-.127f,1.48f,.057f),new(-.087f,1.468f,.019f));
            Panel(new(-.114f,1.533f,.144f),new(.043f,.009f,.043f),Steel,1,roll:90);
            Panel(new(.12f,1.676f,.042f),new(.048f,.042f,.091f),Seam,.51f);
            Panel(new(.138f,1.683f,.073f),new(.053f,.101f,.053f),Black,1,90,sides:16);
            Panel(new(.138f,1.683f,.109f),new(.055f,.023f,.055f),Tape,1,90,sides:16);
            Panel(new(.138f,1.683f,.124f),new(.05f,.012f,.05f),Steel,1,90,sides:16);
            Panel(new(.138f,1.683f,.13f),new(.04f,.009f,.04f),Black,1,90,sides:16);
            Panel(new(.138f,1.683f,.135f),new(.027f,.004f,.027f),Enamel,1,90,sides:16);
        }

        public void Suit()
        {
            bone = 0;
            Loft(Vector3.zero,Seam,.87f,Quaternion.identity,24,
                new(.835f,.123f,.083f,-.015f),new(.86f,.169f,.118f,-.006f),
                new(.909f,.199f,.15f),new(.978f,.187f,.14f),new(1.02f,.171f,.128f));
            Panel(new(0,1.01f,0), new(.41f,.092f,.319f), Rubber,.74f,sides:20);
            Panel(new(0,1.011f,.159f), new(.105f,.068f,.032f), Steel);
            Panel(new(0,1.012f,.177f), new(.076f,.043f,.012f), Black);
            Panel(new(0,1.012f,.184f), new(.041f,.012f,.005f), Tape);
            bone = 1;
            Loft(Vector3.zero, Cloth, .8f, Quaternion.identity, 24,
                new(.981f,.172f,.126f), new(1.064f,.194f,.143f),
                new(1.15f,.174f,.132f), new(1.28f,.205f,.155f),
                new(1.382f,.212f,.144f), new(1.434f,.193f,.125f), new(1.463f,.116f,.106f));
            for (int i = 0; i < 3; i++)
                Panel(new(0,1.079f+.044f*i,.119f),new(.262f+i*.013f,.043f,.072f), Seam,.55f);
            bone = 2;
            Panel(new(0,1.459f,0),new(.252f,.084f,.261f),Rubber,1,sides:24);
            Panel(new(0,1.464f,0),new(.273f,.016f,.273f),Steel,1,sides:24);
            Panel(new(0,1.48f,0),new(.252f,.012f,.26f),Seam,1,sides:24);
            // Ballast jacket and recessed sonar screen.
            Loft(Vector3.zero, Shell, .7f, Quaternion.identity, 20,
                new(1.178f,.118f,.041f,.111f,shade:.52f),new(1.193f,.139f,.052f,.109f),
                new(1.24f,.164f,.061f,.107f),new(1.329f,.172f,.06f,.113f),
                new(1.376f,.16f,.053f,.108f),new(1.405f,.116f,.039f,.1f));
            Panel(new(0,1.309f,.173f), new(.165f,.137f,.042f), Rubber);
            Panel(new(0,1.315f,.195f), new(.134f,.076f,.012f), Black);
            Wave(new(0,1.315f,.203f),1);
            for (int j = -1; j <= 1; j++)
                Panel(new(j*.036f,1.26f,.196f),new(.028f,.009f,.01f),j==1 ? Amber : Steel);
            Panel(new(0,1.228f,-.181f), new(.329f,.441f,.173f), Rubber,.5f);
            Panel(new(0,1.248f,-.266f), new(.181f,.349f,.101f), Shell);
            Panel(new(0,1.289f,-.318f), new(.149f,.2f,.032f), Black);
            Wave(new(0,1.34f,-.338f),-1);
            for (int i=0; i<5; i++)
                Panel(new(0,1.215f + .017f*i,-.336f),new(.118f,.009f,.013f),Steel,pitch:16);
            Panel(new(0,1.13f,-.321f),new(.129f,.031f,.016f),Tape);

            for (int s = -1; s <= 1; s += 2)
            {
                bone = 0;
                Panel(new(s*.139f,.976f,.124f),new(.118f,.141f,.083f),Seam,.39f,yaw:s*24);
                Panel(new(s*.153f,1.013f,.152f),new(.123f,.054f,.047f),Shell,yaw:s*24);
                Panel(new(s*.161f,.987f,.17f),new(.029f,.036f,.017f),Steel,yaw:s*24);
                bone = 2;
                Panel(new(s*.135f,1.314f,.129f),new(.065f,.286f,.089f),Rubber,.43f,roll:-s*10);
                Panel(new(s*.132f,1.31f,.175f),new(.043f,.232f,.01f),Tape,roll:-s*10);
                Panel(new(s*.121f,1.24f,.183f),new(.061f,.058f,.026f),Steel,roll:-s*10);
                Panel(new(s*.121f,1.24f,.197f),new(.04f,.031f,.008f),Black,roll:-s*10);
                Panel(new(s*.146f,1.387f,.184f),new(.046f,.029f,.016f),Black,roll:-s*10);
                Panel(new(s*.146f,1.387f,.195f),new(.032f,.012f,.008f),s>0?Phosphor:Steel,roll:-s*10);
                Vector3 tank = new(s*.147f,1.229f,-.236f);
                Panel(tank,new(.119f,.389f,.119f),Steel,1,sides:20);
                Panel(tank,new(.122f,.25f,.122f),Ceramic,1,sides:20);
                Panel(tank+Vector3.up*.193f,new(.073f,.067f,.073f),Rubber,1);
                for (int k=-1;k<=1;k+=2)
                {
                    Panel(tank+Vector3.up*(k*.118f),new(.134f,.052f,.134f),Rubber,1);
                    Panel(tank+Vector3.up*(k*.118f),new(.138f,.023f,.138f),Tape,1);
                }
                Hose(.018f, Black, new(s*.147f,1.439f,-.236f), new(s*.177f,1.486f,-.18f),
                    new(s*.181f,1.493f,-.062f), new(s*.182f,1.454f,.11f),
                    new(s*.192f,1.374f,.172f), new(s*.203f,1.32f,.166f), new(s*.19f,1.294f,.101f));
                for (int i = 0; i < 5; i++)
                    Panel(new(s*(.183f+i*.003f),1.44f-i*.016f,.121f+i*.012f),new(.041f,.009f,.041f), Seam,1,-37);
                Arm(s);
                Leg(s);
            }
        }

        private void Wave(Vector3 centre, float scale)
        {
            int[] heights = { 1, 3, 2, 5, 8, 3, 6, 2, 4, 2, 1 };
            for (int i=0; i<heights.Length; i++)
                Panel(centre + Vector3.right * ((i-5)*.01f*scale),new(.005f,.007f*heights[i],.006f),Phosphor,sides:8);
        }

        // Break up the folds around compressed fabric without moving joint caps.
        private void Crease(int start, float x, float y, float span, int side)
        {
            for (int i=start; i<points.Count; i++)
            {
                var p = points[i];
                float d = (p.y-y)/span;
                float falloff = Mathf.Clamp01(1-d*d);
                float angle = Mathf.Atan2(p.z, (p.x-x)*side);
                float fold = Mathf.Sin(2*angle+d*5+side) + .43f*Mathf.Cos(5*angle-d*9);
                Vector3 radial = new(p.x-x,0,p.z);
                points[i] += (radial*.07f + Vector3.up*.013f) * (fold*falloff);
                Color32 c = paint[i];
                float shade = 1 + .21f*fold*falloff;
                paint[i] = new Color32((byte)(c.r*shade),(byte)(c.g*shade),(byte)(c.b*shade),c.a);
            }
        }

        private void Arm(int s)
        {
            bone = s < 0 ? 4 : 7;
            float x = s * .245f;
            // The sleeve follows the deltoid into a narrower, gathered elbow.
            int start = points.Count;
            Loft(new(x,0,0), Cloth, .96f, Quaternion.identity, 24,
                new(1.054f,.063f,.064f,-.004f),new(1.101f,.075f,.077f,-.006f),
                new(1.122f,.078f,.082f),new(1.139f,.074f,.079f),
                new(1.153f,.078f,.083f),new(1.172f,.076f,.084f),new(1.21f,.077f,.085f,.006f),
                new(1.277f,.084f,.09f,.008f,-s*.005f),new(1.333f,.092f,.096f,0,-s*.013f),
                new(1.38f,.099f,.098f,0,-s*.022f),new(1.416f,.089f,.092f,0,-s*.028f),
                new(1.444f,.069f,.076f,0,-s*.039f),new(1.461f,.04f,.052f,0,-s*.05f));
            Crease(start,x,1.14f,.095f,s);
            Panel(new(x,1.103f,-.002f),new(.172f,.037f,.177f),Seam,.94f,pitch:-6,sides:20);
            // Reinforced yoke, a single sewn reflective band and the radio pocket.
            Loft(new(x,0,0), Seam, .93f, Quaternion.identity, 24,
                new(1.336f,.095f,.099f,0,-s*.013f),new(1.37f,.101f,.103f,0,-s*.019f),
                new(1.392f,.101f,.104f,0,-s*.025f),new(1.423f,.092f,.095f,0,-s*.032f),
                new(1.448f,.074f,.082f,0,-s*.042f),new(1.464f,.046f,.059f,0,-s*.051f),
                new(1.469f,.029f,.038f,0,-s*.06f));
            Panel(new(x-s*.011f,1.318f,0),new(.189f,.027f,.204f),Tape,1,roll:-s*6,sides:24);
            Panel(new(x-s*.01f,1.3f,0),new(.196f,.008f,.212f),Seam,1,roll:-s*6,sides:24);
            if (s > 0)
            {
                Panel(new(x+.074f,1.234f,0),new(.051f,.146f,.104f),Rubber,.62f,pitch:-6);
                Panel(new(x+.102f,1.248f,0),new(.011f,.092f,.083f),Seam,.48f,pitch:-6);
                Panel(new(x+.096f,1.288f,0),new(.029f,.034f,.112f),Shell,pitch:-6);
                Panel(new(x+.113f,1.265f,0),new(.011f,.027f,.023f),Steel);
            }
            else
            {
                Panel(new(x-.079f,1.242f,0),new(.019f,.092f,.099f),Rubber,.68f);
                for (int j=-1;j<=1;j++)
                    Panel(new(x-.09f,1.242f,j*.017f),new(.006f,.059f-j*j*.022f,.009f),Enamel,pitch:18);
            }
            bone++;
            Panel(new(x,1.083f,-.007f),new(.153f,.131f,.169f),Rubber,.96f,sides:18);
            Panel(new(x,1.09f,-.074f),new(.128f,.116f,.048f),Seam,.8f,-9,sides:16);
            Loft(new(x,0,0), Shell, .93f, Quaternion.identity, 16,
                new(.823f,.06f,.06f),new(.885f,.072f,.071f),new(1.006f,.085f,.084f),
                new(1.035f,.09f,.087f),new(1.061f,.072f,.071f));
            Panel(new(x+s*.068f,.963f,0),new(.049f,.157f,.116f),Ceramic,.62f,roll:-s*6);
            Panel(new(x,.849f,0),new(.151f,.081f,.15f),Black,.88f);
            Panel(new(x,.862f,0),new(.157f,.033f,.157f),Tape,.88f);
            Panel(new(x,.827f,0),new(.147f,.015f,.147f),Steel,.88f);
            // The gauge sits on the radial (thumb) side of the left wrist.
            if (s < 0)
            {
                Panel(new(x,.925f,.072f),new(.122f,.109f,.041f),Rubber,.42f,6);
                Panel(new(x,.925f,.094f),new(.107f,.087f,.015f),Steel,.38f,6);
                Panel(new(x,.925f,.103f),new(.096f,.078f,.012f),Black,.37f,6);
                Wave(new(x,.924f,.112f),.71f);
            }
            else
            {
                for (int i=0;i<3;i++)
                    Panel(new(x,.915f+i*.027f,.078f),new(.066f,.013f,.013f), i==0 ? Phosphor : Seam,roll:15);
            }
            bone++;
            Panel(new(x,.774f,0),new(.091f,.123f,.124f),Rubber,.71f);
            Panel(new(x+s*.041f,.768f,0),new(.022f,.082f,.114f),Seam,.48f);
            Panel(new(x+s*.052f,.774f,0),new(.008f,.054f,.092f),Shell,.54f);
            Panel(new(x+s*.057f,.779f,0),new(.006f,.012f,.064f),Tape);
            Panel(new(x+s*.058f,.762f,.018f),new(.006f,.005f,.028f),Phosphor);
            for (int j = 0; j < 4; j++)
            {
                float z = .043f - j*.028f, bend = 12+j*5;
                float length = j==3 ? .037f : j==1 ? .059f : .052f;
                Panel(new(x+s*.021f,.73f,z),new(.049f,.035f,.026f),Seam,.7f);
                Panel(new(x,.722f-length*.45f,z),new(.038f,length,.027f),Rubber,.65f,roll:-s*bend);
                Panel(new(x+s*.015f,.718f-length*.36f,z),new(.012f,length*.48f,.021f),Seam,.6f,roll:-s*bend);
                Panel(new(x-s*.025f,.714f-length*.82f,z),new(.032f,.045f,.026f),Black,.74f,roll:-s*(bend+39));
            }
            Panel(new(x-s*.039f,.771f,.052f),new(.044f,.082f,.05f),Rubber,.78f,-29,roll:-s*24);
            Panel(new(x-s*.059f,.735f,.071f),new(.037f,.05f,.04f),Black,.75f,roll:s*7);
        }

        private void Leg(int s)
        {
            bone = s < 0 ? 10 : 13;
            float x = .116f*s;
            int start = points.Count;
            Loft(new(x,0,0),Cloth,.94f,Quaternion.identity,24,
                new(.486f,.073f,.082f),new(.56f,.079f,.092f),new(.608f,.082f,.101f),
                new(.631f,.088f,.101f),new(.65f,.085f,.11f),new(.698f,.095f,.115f,0,-s*.005f),
                new(.79f,.104f,.126f,0,-s*.011f),new(.863f,.11f,.139f,0,-s*.016f),
                new(.907f,.096f,.123f,0,-s*.015f),new(.941f,.078f,.092f));
            Crease(start,x,.63f,.09f,s);
            // Taper the thigh band with the leg so the webbing clears the creases.
            Loft(new(x-s*.006f,0,0),Rubber,.94f,Quaternion.identity,24,
                new(.691f,.097f,.116f),new(.696f,.103f,.122f),
                new(.731f,.107f,.126f),new(.736f,.101f,.12f));
            Panel(new(x+s*.087f,.734f,.053f),new(.083f,.193f,.137f),Seam,.42f,yaw:s*24);
            Panel(new(x+s*.113f,.783f,.064f),new(.048f,.072f,.144f),Shell,yaw:s*24);
            Panel(new(x+s*.138f,.771f,.074f),new(.007f,.035f,.066f),Tape,yaw:s*24);
            Panel(new(x,.647f,.096f),new(.129f,.106f,.039f),Seam,.43f,6);
            Panel(new(x,.663f,.117f),new(.101f,.017f,.008f),Steel,roll:-s*8);
            bone++;
            Panel(new(x,.501f,0),new(.167f,.148f,.179f),Rubber,.95f,sides:16);
            Loft(new(x,0,0), Black,.92f,Quaternion.identity,16,
                new(.414f,.046f,.024f,.066f),new(.462f,.079f,.046f,.064f),
                new(.539f,.081f,.049f,.063f),new(.577f,.055f,.036f,.06f));
            Loft(new(x,0,0), Shell,.94f,Quaternion.identity,16,
                new(.428f,.039f,.016f,.099f),new(.478f,.069f,.032f,.096f),
                new(.511f,.074f,.033f,.099f),new(.549f,.068f,.028f,.098f),new(.565f,.045f,.021f,.086f));
            Panel(new(x,.541f,.125f),new(.082f,.011f,.009f),Tape);
            start=points.Count;
            Loft(new(x,0,0),Cloth,.95f,Quaternion.identity,20,
                new(.158f,.062f,.069f),new(.25f,.066f,.078f,-.004f),
                new(.278f,.074f,.078f,-.005f),new(.305f,.073f,.083f,-.011f),
                new(.37f,.086f,.095f,-.014f),new(.419f,.079f,.088f,-.01f),new(.478f,.071f,.081f));
            Crease(start,x,.287f,.085f,s);
            Panel(new(x,.208f,0),new(.167f,.085f,.182f),Rubber,.92f);
            Panel(new(x,.232f,0),new(.167f,.016f,.183f),Enamel,.91f);
            Panel(new(x,.184f,0),new(.177f,.015f,.199f),Tape,.84f,sides:20);
            bone++;
            Loft(new(x,0,0), Rubber, .68f, Quaternion.identity, 16,
                new(.025f,.095f,.169f,.065f),new(.083f,.094f,.164f,.064f),
                new(.114f,.09f,.157f,.061f),new(.139f,.084f,.111f,.021f),new(.172f,.076f,.082f));
            Panel(new(x,.032f,.069f),new(.202f,.046f,.355f),Black,.63f);
            Panel(new(x,.054f,.069f),new(.201f,.012f,.353f),Steel,.63f);
            Panel(new(x,.093f,.184f),new(.18f,.072f,.127f),Shell,.70f,10);
            Panel(new(x,.132f,.167f),new(.088f,.009f,.023f),Tape,pitch:10);
            for(int j=0; j<3; j++)
                Panel(new(x,.135f+j*.013f,.147f-j*.019f),new(.115f,.01f,.015f),Seam,pitch:36);
            for (int i=0;i<6;i++)
            {
                float width = i == 0 || i == 5 ? .131f : .184f;
                Panel(new(x,.013f,-.065f+.054f*i),new(width,.026f,.029f),Rubber,.7f);
            }
        }
    }
}
