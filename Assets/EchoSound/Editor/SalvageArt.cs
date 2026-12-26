using System;
using System.Collections.Generic;
using EchoSound.Testing;
using UnityEditor;
using UnityEngine;
using V = UnityEngine.Vector3;
using static EchoSound.Editor.SalvageMesh;

namespace EchoSound.Editor
{
    internal static class SalvageArt
    {
        private const string Root = "Assets/EchoSound/";
        private const string Folder = Root + "Geometry/Salvage";
        private const string CatalogPath = Root + "Settings/Salvage.asset";
        private static readonly Color32 Ink = new(8,16,23,255), Rubber = new(22,39,45,255),
            Teal = new(16,87,94,255), Patina = new(47,145,139,255), Steel = new(111,157,160,255),
            Ivory = new(245,224,170,255), Copper = new(157,71,26,255), Brass = new(228,144,45,255),
            Gold = new(255,195,77,255), Alarm = new(189,35,15,255), Orange = new(247,82,16,255),
            Aqua = new(46,235,208,255), Blue = new(19,80,164,255);

        [MenuItem("EchoSound/Art/Rebuild salvage meshes")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root + "Geometry", "Salvage");
            var catalog = AssetDatabase.LoadAssetAtPath<SalvageCatalog>(CatalogPath);
            var items = new List<SalvageCatalog.Item>();
            void Add(string name, int kg, float size, V grip, float roll, Action<SalvageMesh> draw,
                bool rare, params string[] rooms)
            {
                var art = new SalvageMesh();
                draw(art);
                var mesh = art.Finish(name, size);
                string path = Folder + "/" + name + ".asset";
                var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (old)
                {
                    EditorUtility.CopySerialized(mesh, old);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    mesh = old;
                    EditorUtility.SetDirty(mesh);
                }
                else AssetDatabase.CreateAsset(mesh, path);
                items.Add(new SalvageCatalog.Item { mesh = mesh, label = name, kg = kg, grip = grip,
                    roll = roll, puzzle = rare, rooms = rooms });
            }

            Add("Deck lantern", 2, .3f, new(.087f,-.02f,0), 0, Lantern, false, "Silent well", "Switchback", "Labyrinth");
            Add("Dive radio", 2, .252f, new(.049f,-.047f,0), 0, Radio, false, "Terrace", "Index");
            Add("Sample rack", 5, .35f, new(.17f,-.036f,0), 0, Samples, false, "Shell cabinet", "Nautilus", "Cold garden");
            Add("Propeller", 8, .52f, new(.217f,-.004f,0), -13, Propeller, false, "Caldera", "Intake gallery");
            Add("Depth gauge", 5, .31f, new(.111f,.008f,0), 0, Gauge, false, "Bell chamber", "Fathoms");
            Add("Vent crystals", 5, .34f, new(.126f,-.118f,0), 0, Crystals, false, "Smokers", "Salt flats");
            Add("Tape reel", 2, .255f, new(.115f,-.034f,0), 0, Tape, false, "Tape room", "Index");
            Add("Gate valve", 8, .45f, new(.215f,-.084f,0), 0, Valve, false, "Floodgate", "Diving lock");
            Add("Hydrophone", 2, .287f, new(.073f,-.03f,0), 0, Hydrophone, false, "Hydrophones", "Echo horn", "Tuning forks");
            Add("Sextant", 2, .268f, new(.091f,-.023f,0), 0, Sextant, false, "Meridian", "Orrery", "Crown");
            Add("Air cylinders", 8, .52f, new(.208f,-.03f,0), 90, Cylinders, false, "Sounding bridge", "Windlass");
            Add("Fan coral", 5, .39f, new(.075f,-.12f,0), 0, Coral, false, "Spiral reef", "Whalebone", "Neptune");

            Add("Tuning fork", 2, .31f, new(.022f,-.093f,0), 0, Fork, true, "Choir");
            Add("Tide clock", 5, .335f, new(.118f,-.026f,0), 0, Clock, true, "Moon register");
            Add("Black box", 5, .372f, new(.183f,-.029f,.009f), 0, Recorder, true, "Dispatch");
            Add("Trim scales", 5, .429f, new(.073f,-.127f,0), 0, Scales, true, "Balance");
            Add("Cable winch", 8, .478f, new(.168f,-.066f,0), 0, Winch, true, "Transfer");
            Add("Optical prism", 2, .237f, new(.082f,-.071f,0), 0, Prism, true, "Spectrograph");

            // Rebuilding the geometry must preserve Inspector edits to labels, weights and rooms.
            if (!catalog)
            {
                catalog = ScriptableObject.CreateInstance<SalvageCatalog>();
                catalog.items = items.ToArray();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Salvage] Built {items.Count} meshes.");
        }

        private static void Lantern(SalvageMesh m)
        {
            m.Rod(new(0,0,0), new(0,8,0), 22, Rubber, 24, 21);
            m.Rod(new(0,8,0), new(0,16,0), 21, Orange, 24, 15);
            m.Rod(new(0,16,0), new(0,49,0), 14, Ivory, 16, 12);
            for (int i = 0; i < 6; i++)
            {
                V r = Radial(i*60, 17);
                m.Rod(new(r.x,12,r.y), new(r.x,50,r.y), 1.45f, Copper);
            }
            foreach (int y in new[] {16,32,48}) m.Arc(new(0,y,0),17,1.3f,Brass,horizontal:true);
            m.Rod(new(0,49,0), new(0,54,0), 21, Rubber, 24);
            m.Rod(new(0,54,0), new(0,62,0), 22, Orange, 24, 10);
            m.Rod(new(0,62,0), new(0,67,0), 9, Copper, 16);
            m.Arc(new(0,53,0),25,2,Steel,0,180);
            for (int s = -1; s <= 1; s += 2)
            {
                m.Rod(new(18*s,10,0), new(25*s,53,0), 2.4f, Alarm);
                m.Disc(new(25*s,53,0),4,7,Brass);
            }
            m.Disc(new(0,10,-20),4,5,Ink,10);
        }

        private static void Radio(SalvageMesh m)
        {
            m.Box(new(0,28,0), new(36,56,19), Rubber,5);
            m.Box(new(0,30,-1), new(38,42,18), Orange,3);
            m.Box(new(0,18,-10), new(29,21,3), Ink,3);
            for (int i=0; i<5; i++) m.Box(new(0,10+i*4,-12), new(26,1.6f,2), Steel,.6f);
            m.Box(new(0,41,-10), new(31,13,3), Rubber,2);
            m.Box(new(0,41,-12), new(24,7,1), Patina);
            for (int i=0; i<7; i++) m.Box(new(i*3-9,41,-13), new(1,i%3+2,1), Aqua);
            m.Rod(new(11,54,0), new(11,64,0), 5, Copper);
            m.Rod(new(11,61,0), new(11,93,0), 2.8f, Rubber, 10, 1.5f);
            m.Rod(new(-8,53,0), new(-8,62,0), 6, Ink,12);
            m.Rod(new(-8,60,0), new(-8,62,0), 6.2f, Gold,12);
            m.Box(new(-19,35,0),new(5,14,10),Alarm,2);
            for (int i=-1;i<=1;i++) m.Disc(new(i*9,31,-11),2.3f,3,i==0?Ivory:Rubber);
        }

        private static void Samples(SalvageMesh m)
        {
            m.Box(new(0,4,0),new(74,8,26),Teal,2);
            for (int i=-1;i<=1;i++)
            {
                int x = i * 22;
                m.Rod(new(x,8,0),new(x,43,0),9, i<0?Aqua:i==0?Brass:Blue,16);
                m.Rod(new(x,43,0),new(x,48,0),9,Steel,16,5);
                m.Rod(new(x,48,0),new(x,55,0),6,Rubber,12);
                m.Rod(new(x,53,0),new(x,56,0),6,Orange,12);
                m.Box(new(x,33,-8.5f),new(11,9,1.5f),Ivory,1);
                for (int j=0;j<=i+1;j++) m.Box(new(x-3+j*3,33,-9.6f),new(1.3f,5,1),Ink);
            }
            foreach(int s in new[]{-1,1})
            {
                m.Box(new(0,20,12*s), new(74,6,3), Brass,1);
                m.Box(new(35*s,24,0),new(5,39,24),Teal,2);
                m.Rod(new(35*s,40,0),new(25*s,64,0),2.3f,Steel);
            }
            m.Rod(new(-26,64,0),new(26,64,0),2.3f,Steel);
            m.Rod(new(-15,64,0),new(15,64,0),4,Rubber);
        }

        private static void Propeller(SalvageMesh m)
        {
            var c = new V(0,38,0);
            for (int i=0;i<4;i++)
            {
                float a=i*90+10;
                m.Plate(c,6,Brass,a,new(-4,5),new(7,8),new(14,24),new(12,35),
                    new(4,41),new(-8,42),new(-16,37),new(-18,30),new(-11,20));
                m.Plate(c+V.back*3.1f,1,Copper,a,new(-3,10),new(-4,23),new(-16,34),new(-16,30));
            }
            m.Disc(c,12,17,Copper);
            m.Disc(c,10,20,Gold);
            m.Disc(c,7,23,Rubber,12);
            m.Disc(c,5,25,Steel,6);
        }

        private static void Gauge(SalvageMesh m)
        {
            m.Box(new(0,4,0),new(41,8,20),Teal,2);
            m.Rod(new(0,7,0),new(0,24,0),8,Brass,8);
            for(int i=0;i<3;i++) m.Rod(new(0,10+i*3,0),new(0,11+i*3,0),9,Copper,8);
            V c = new(0,47,0);
            m.Disc(c,29,17,Rubber,36);
            m.Arc(c+V.back*8,26,3,Brass);
            m.Disc(c+V.back*9,24,2,Ivory,36);
            for(int i=0;i<=24;i++)
            {
                float angle = -35+i*10.4f;
                m.Box(c+Radial(angle,20)+V.back*10.5f,new(i%4==0?6:3,1.4f,1),
                    i<5?Alarm:Ink,0,angle);
            }
            m.Box(c+Radial(50,6)+V.back*12,new(25,2.4f,1.5f),Alarm,1,50);
            m.Disc(c+V.back*13,3,2,Ink);
            m.Box(c+new V(0,-12,-11),new(10,4,1),Teal);
        }

        private static void Crystals(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,12,0),31,Rubber,9,24);
            for (int i=-2; i<=2; i++)
            {
                var root = new V(i*9,7,i%2*11);
                var axis = Radial(90-i*15,1);
                var end = root+axis*(56-Mathf.Abs(i)*12);
                m.Rod(root,end,9,i%2==0?Teal:Blue,6,7);
                m.Rod(end,end+axis*11,7,i==0?Ivory:Aqua,6,.35f);
                m.Rod(root+axis*8,root+axis*13,9.3f,Patina,6,9);
            }
            for(int i=-2;i<=2;i++)
                m.Rod(new(i*9,7,-17),new(i*10,16+i%2*3,-19),6,i%2==0?Brass:Copper,6,2);
        }

        private static void Reel(SalvageMesh m, V centre, float r, Color32 metal)
        {
            m.Disc(centre,r,r*.44f,metal);
            m.Disc(centre,r*.91f,r*.46f,Ink);
            m.Disc(centre,r*.26f,r*.65f,metal,12);
            m.Disc(centre,r*.12f,r*.7f,Rubber,8);
            foreach (int s in new[] {-1,1})
            {
                V c = centre+V.forward*(r*.26f*s);
                m.Arc(c,r*.92f,r*.073f,metal);
                for (int i=0;i<5;i++)
                {
                    float a = i*72+18;
                    m.Box(c+Radial(a,r*.56f),new(r*.72f,r*.21f,r*.11f),metal,r*.05f,a);
                }
            }
        }

        private static void Tape(SalvageMesh m)
        {
            Reel(m,new(0,32,0),32,Steel);
            m.Disc(new(0,32,-11),7,1,Orange);
            m.Disc(new(0,32,-12),4,2,Ink,6);
        }

        private static void Valve(SalvageMesh m)
        {
            m.Rod(new(-36,13,0),new(36,13,0),9,Patina,16);
            foreach(int s in new[]{-1,1})
            {
                m.Rod(new(s*30,13,0),new(s*36,13,0),13,Steel,12);
                m.Rod(new(s*35,13,0),new(s*36.5f,13,0),7,Rubber,12);
            }
            m.Rod(new(0,3,0),new(0,27,0),15,Teal,12);
            m.Rod(new(0,27,0),new(0,48,0),5,Brass,12);
            m.Rod(new(0,24,0),new(0,29,0),16,Steel,12);
            m.Arc(new(0,46,0),28,3.8f,Alarm,horizontal:true);
            for(int i=0;i<5;i++)
            {
                V end = Radial(i*72,28);
                m.Rod(new(0,46,0),new(end.x,46,end.y),2.4f,Orange);
            }
            m.Rod(new(0,42,0),new(0,51,0),6,Alarm);
            m.Rod(new(0,51,0),new(0,54,0),4,Steel,6);
        }

        private static void Hydrophone(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,7,0),23,Teal,24,17);
            m.Rod(new(0,7,0),new(0,23,0),5,Brass);
            m.Arc(new(0,43,0),23,2.4f,Brass,180,180);
            foreach (int side in new[]{-1,1})
            {
                m.Rod(new(23*side,42,0),new(23*side,55,0),2.4f,Brass);
                m.Rod(new(13*side,53,0),new(26*side,53,0),4,Steel);
                m.Disc(new(23*side,53,-3),3,3,Ink,6);
            }
            m.Rod(new(0,32,0),new(0,73,0),14,Rubber,18);
            m.Rod(new(0,28,0),new(0,34,0),9,Patina,18,14);
            m.Rod(new(0,73,0),new(0,79,0),14,Patina,18,8);
            for(int i=0;i<8;i++) m.Arc(new(0,35+i*5,0),14,1.3f,Steel,horizontal:true);
            m.Box(new(0,53,-15),new(5,43,3),Brass,1);
        }

        private static void Sextant(SalvageMesh m)
        {
            V pin = new(0,62,0);
            m.Arc(pin,57,3.8f,Brass,228,84);
            m.Arc(pin,46,1.7f,Copper,228,84);
            for (int i=0;i<=14;i++)
            {
                float a=228+i*6;
                m.Rod(pin+Radial(a,58),pin+Radial(a,i%2==0?49:53),.9f,Ivory,6);
            }
            foreach (float a in new[]{230,270,310}) m.Rod(pin,pin+Radial(a,57),2.6f,Brass);
            m.Rod(pin+V.back*6,pin+Radial(250,61)+V.back*6,2.8f,Patina);
            m.Disc(pin,7,17,Brass);
            m.Disc(pin+V.back*9,4,3,Ink,6);
            m.Rod(new(-23,39,0),new(24,39,0),2.4f,Brass);
            m.Rod(new(-31,46,0),new(-8,46,0),5,Teal,16);
            m.Rod(new(-32,46,0),new(-28,46,0),6,Gold,16);
            m.Rod(new(-9,46,0),new(-3,46,0),3,Rubber,12);
            m.Box(new(27,44,0),new(9,19,10),Copper,1,-17);
            m.Box(new(27,45,-6),new(7,14,2),Aqua,1,-17);
        }

        private static void Cylinders(SalvageMesh m)
        {
            foreach (int s in new[]{-1,1})
            {
                int x=s*13;
                m.Rod(new(x,0,0),new(x,67,0),12,s==1?Orange:Ivory,20);
                m.Rod(new(x,67,0),new(x,75,0),12,Steel,20,5);
                m.Rod(new(x,74,0),new(x,81,0),4,Brass,8);
                m.Rod(new(x,81,0),new(x+s*9,81,0),3,Steel);
                m.Rod(new(x+s*7,81,0),new(x+s*10,81,0),5,Alarm,10);
                foreach(int y in new[]{0,14,52}) m.Rod(new(x,y,0),new(x,y+7,0),12.8f,Rubber,20);
                for(int y=30;y<=40;y+=5) m.Rod(new(x,y,0),new(x,y+2,0),12.2f,Teal,20);
            }
            m.Rod(new(-13,78,0),new(13,78,0),2,Brass);
            m.Box(new(0,36,7),new(12,65,6),Rubber,2);
            foreach(int y in new[]{17,55}) m.Box(new(0,y,-12),new(16,7,4),Steel,1);
        }

        private static void Coral(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,9,0),20,Copper,9,16);
            m.Rod(new(0,9,0),new(0,13,0),17,Teal,9,10);
            void Branch(V root, float angle, float length, float width, int depth)
            {
                V tip = root + Radial(angle,length) + new V(0,0,Mathf.Sin(angle)*length*.24f);
                m.Rod(root,tip,width,depth==0?Ivory:depth==1?Orange:Alarm,8,width*.72f);
                if (depth==0) return;
                Branch(tip,angle-19,length*.74f,width*.76f,depth-1);
                Branch(tip,angle+21,length*.82f,width*.74f,depth-1);
            }
            Branch(new V(0,10,0),90,22,5,3);
            Branch(new V(0,15,0),35,18,4,3);
            Branch(new V(0,19,0),148,17,4,3);
        }

        private static void Fork(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,6,0),19,Teal,20,17);
            m.Rod(new(0,6,0),new(0,10,0),17,Gold,20,9);
            m.Rod(new(0,10,0),new(0,27,0),5,Copper,12);
            m.Arc(new(0,41,0),15,4.7f,Gold,180,180);
            for(int s=-1;s<=1;s+=2)
            {
                int x=s*15;
                m.Box(new(x,67,0),new(9,53,10),Gold,1);
                m.Box(new(x,79,0),new(16,16,16),Teal,2);
                m.Box(new(x,79,0),new(17,5,17),Aqua);
                m.Disc(new(x,79,-10),3,4,Brass,6);
                m.Box(new(x,91,0),new(10,4,11),Ivory,1);
            }
        }

        private static void Clock(SalvageMesh m)
        {
            m.Box(new(0,4,0),new(56,8,26),Teal,3);
            V c = new(0,39,0);
            m.Disc(c,34,17,Copper,40);
            m.Disc(c,32,19,Teal,40);
            m.Arc(c + V.back*10,30,3,Gold);
            m.Arc(c + V.back*10,20,1,Patina);
            m.Arc(c + V.up*40,7,2,Gold);
            for(int i=0;i<24;i++)
            {
                float a=i*15;
                m.Box(c+Radial(a,24)+V.back*11,new(i%3==0?7:3,1.7f,1.5f),i%3==0?Gold:Ivory,0,a);
            }
            // Crescent moon above the high and low tide pointers.
            m.Disc(c+new V(0,10,-10),7,2,Ivory);
            m.Disc(c+new V(3,12,-11.2f),6,1,Teal);
            foreach(int a in new[]{206,325})
                m.Plate(c+V.back*13,1.8f,a>300?Aqua:Gold,a,new(-4,0),new(5,-3),new(24,0),new(5,3));
            m.Disc(c+V.back*15,4,3,Brass);
        }

        private static void Recorder(SalvageMesh m)
        {
            m.Box(new(0,30,0),new(78,60,28),Alarm,6);
            m.Box(new(0,30,-12),new(74,54,8),Orange,4);
            m.Box(new(0,35,-16),new(67,39,4),Rubber,3);
            foreach(int s in new[]{-1,1})
            {
                m.Box(new(35*s,30,0),new(7,62,31),Ink,2);
                Reel(m,new(16*s,39,-20),13.5f,Steel);
                m.Box(new(15*s,63,0),new(5,15,9),Gold,1);
                m.Disc(new(26*s,21,-20),3,5,Brass);
            }
            m.Box(new(0,69,0),new(34,5,9),Gold,1);
            m.Rod(new(-27,20,-21),new(27,20,-21),1,Brass,6);
            for (int i=0;i<5;i++)
                m.Box(new(i*9-19,9,-18),new(7,6,5),i==0?Alarm:Ivory,1);
            m.Disc(new(27,9,-18),3,4,Aqua);
        }

        private static void Scales(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,6,0),21,Teal,24,18);
            m.Rod(new(0,6,0),new(0,14,0),17,Gold,16,6);
            m.Rod(new(0,14,0),new(0,65,0),4,Brass,12,2.5f);
            for (int y=18;y<48;y+=21) m.Rod(new(0,y,0),new(0,y+3,0),6,Patina);
            m.Box(new(0,58,0),new(81,5,6),Gold,1);
            m.Arc(new(0,69,0),6,2,Brass);
            m.Disc(new(0,58,0),7,10,Teal);
            m.Disc(new(0,58,-6),4,3,Aqua);
            foreach (int s in new[]{-1,1})
            {
                var joint = new V(s*36,58,0);
                m.Disc(joint,4,8,Copper);
                for (int i=0;i<3;i++)
                {
                    var r = Radial(120*i+30,15);
                    m.Rod(joint,new(s*36+r.x,24,r.y),.95f,Gold,6);
                }
                m.Rod(new(s*36,17,0),new(s*36,24,0),6,Brass,20,16);
                m.Arc(new(s*36,24,0),16,1.6f,Gold,horizontal:true);
            }
        }

        private static void Winch(SalvageMesh m)
        {
            m.Box(new(0,4,0),new(82,8,45),Teal,2);
            m.Rod(new(-42,34,0),new(44,34,0),7,Steel,12);
            for (int s=-1;s<=1;s+=2)
            {
                m.Rod(new(s*23,34,0),new(s*27,34,0),25,Brass,24);
                m.Box(new(s*32,23,0),new(8,38,27),Patina,3);
                m.Rod(new(s*36,34,0),new(s*39,34,0),10,Copper,12);
                m.Disc(new(32*s,14,-14),3,4,Gold,6);
            }
            for (int i=-5;i<=5;i++)
            {
                int x=i*4;
                m.Rod(new(x-2,34,0),new(x+2,34,0),18,Rubber,20);
                m.Rod(new(x-1,34,0),new(x+1,34,0),18.6f,Steel,20);
            }
            m.Rod(new(43,34,0),new(43,63,9),3.7f,Brass);
            m.Rod(new(40,63,9),new(59,63,9),5,Alarm);
            m.Rod(new(-10,36,-18),new(-10,21,-23),2,Steel);
            m.Arc(new(-5,21,-23),5,2,Orange,180,200);
        }

        private static void Prism(SalvageMesh m)
        {
            m.Rod(new(0,0,0),new(0,8,0),31,Teal,6,29);
            m.Rod(new(0,8,0),new(0,12,0),29,Gold,6,24);
            m.Box(new(0,16,0),new(46,8,17),Rubber,2);
            V centre = new(0,19,0);
            m.Plate(centre,23,Patina,0,new(-32,0),new(32,0),new(0,54));
            foreach(int s in new[]{-1,1})
            {
                m.Rod(new(0,73,s*12),new(s*32,19,s*12),1.6f,Gold);
                m.Rod(new(0,73,s*12),new(-s*32,19,s*12),1.6f,Gold);
                m.Plate(centre + V.forward*(12*s),.5f,Aqua,0,new(-26,3),new(-8,3),new(0,48));
                m.Plate(centre + V.forward*(12*s),.5f,Blue,0,new(-8,3),new(27,3),new(0,48));
                m.Plate(centre + V.forward*(12*s),.65f,Ivory,0,new(-8,3),new(-5,3),new(0,48));
                m.Box(new(s*29,21,0),new(12,10,29),Brass,2);
            }
            m.Box(new(0,71,0),new(9,8,29),Gold,2);
        }
    }
}
