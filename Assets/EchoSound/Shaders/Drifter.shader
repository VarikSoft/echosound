Shader "EchoSound/Drifter"
{
    Properties { _MainTex ("Erosion", 2D) = "gray" {} }
    SubShader
    {
        Tags { "Queue"="Geometry+495" "RenderType"="Opaque" }
        Pass
        {
            Stencil { Ref 4 ReadMask 4 Comp Equal }
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _DockShadow;
            float4 _DockGaze;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; half4 paint : COLOR; float2 finish : TEXCOORD0; };
            struct F {
                float4 pos : SV_POSITION;
                float3 p : TEXCOORD0;
                float3 view : TEXCOORD1;
                float3 n : TEXCOORD2;
                float eye : TEXCOORD3;
                half ao : TEXCOORD4;
            };

            F vert(V v)
            {
                F o;
                float3 p = v.vertex.xyz;
                float t = _Time.y;
                float tail = smoothstep(13,114,-p.x);
                p.z += tail*13*sin(t*.812+p.x*.082);
                p.y += tail*6.28*cos(t*.85+p.x*.078);
                p.y += smoothstep(1,17,p.z)*smoothstep(20,59,-p.x)*5.82*sin(t*.65+p.x*.054);
                o.pos = UnityObjectToClipPos(float4(p,1));
                o.view = ObjSpaceViewDir(float4(p,1));
                o.p = v.vertex.xyz;
                o.n = v.normal;
                o.eye = v.finish.x;
                o.ao = v.paint.a;
                return o;
            }

            half4 frag(F i) : SV_Target
            {
                // A stable coverage mask avoids a hard edge when the route wraps.
                float samplePoint = frac(52.982 * frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                clip(_DockGaze.w - max(.0001,samplePoint));
                float3 view = normalize(i.view);
                float3 p = i.p;
                float2 st = p.xy+p.z*float2(.33,.56);
                float grain = tex2D(_MainTex,st*.14).g;
                float pits = tex2D(_MainTex,st*.47).r;
                float grit = tex2D(_MainTex,st*.056).g;
                float3 n = normalize(i.n);
                if (dot(n,view)<0) n = -n;
                n = normalize(n+.87*float3(grain-grit,pits-grain,grit-pits));
                float toplight = saturate(dot(n,normalize(float3(-.2,.89,-.39))));
                float edge = pow(1-saturate(dot(view,n)),3);
                float3 ice = float3(.412,.779,.89);
                float3 c = ice*(.011+.147*toplight+.083*edge+.059*saturate(dot(n,normalize(float3(-.2,.96,.32)))))*(.17+grain+grit)*i.ao;
                float3 ember = float3(.76,.393,.118);
                c += ember*.076*exp(-.052*abs(dot(p.xy,p.xy)-49)) * i.ao*_DockGaze.z;
                if (i.eye>.5)
                {
                    // Travel of the pupil is constrained by the corneal bulge.
                    // Eye and lid use the real observer, including in the deck reflection.
                    float2 xy = float2(p.x,p.y-.069*p.x);
                    float2 iris = (xy-_DockGaze.xy)*float2(.184,.193);
                    float radius = length(iris);
                    float a = atan2(iris.y,iris.x+.00001);
                    float fibres = .7+.11*sin(a*79+radius*7)+.106*sin(a*129+13*grain)
                                    + .081*sin(a*32+4*radius+grain*5);
                    float limbus = 1-smoothstep(.71,1.05,radius);
                    float2 pupil = iris*float2(1.27,.85);
                    float pupilSize = .43+.051*sin(_Time.y*1.2);
                    float aperture = smoothstep(pupilSize-.035,pupilSize+.026,length(pupil));
                    float3 lens = lerp(float3(.419,.14,.047),float3(.867,.668,.389),fibres);
                    c = lens*limbus*aperture*fibres*.59;
                    c *= .71+.33*saturate(1-xy.y*.56);
                    c += float3(.047,.063,.071)*(1-limbus)*(.6+grain);
                    c += float3(.92,.47,.104)*exp(-23*abs(length(pupil)-pupilSize))*.37;
                    float2 shine = xy-float2(-1.28,1.93);
                    c += ice*(.55*exp(-1.07*dot(shine,shine))+.224*exp(-abs(xy.y-2.21)*6-abs(xy.x)*.44));
                    // Upper lid droops over the top of the iris, then closes in one sweep.
                    float lid = 5.53*sqrt(saturate(1-xy.x*xy.x*.014)) * _DockGaze.z;
                    float opening = smoothstep(.02,.81,lid-abs(xy.y+.31)-.18*grain);
                    c = lerp(ice*(.013+.026*grit),c,opening);
                }
                float fog = smoothstep(61,131,length(i.view));
                float3 water = ice*(.031+.018*smoothstep(-10,14,p.y));
                return half4((water+lerp(c,ice*.082,fog))*saturate(1-.76*_DockShadow),1);
            }
            ENDCG
        }
    }
}
