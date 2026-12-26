Shader "EchoSound/Trench"
{
    Properties { _MainTex ("Basalt", 2D) = "gray" {} }
    SubShader
    {
        Tags { "Queue"="Geometry+493" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            Stencil { Ref 4 ReadMask 4 Comp Equal }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "TrenchLight.cginc"
            sampler2D _MainTex;
            float _DockShadow, _DockPing;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; half4 paint : COLOR; float2 finish : TEXCOORD0; };
            struct F { float4 pos : SV_POSITION; float3 p : TEXCOORD0; float3 n : TEXCOORD1;
                float3 view : TEXCOORD2; half4 paint : COLOR; };
            F vert(V v)
            {
                F o;
                float3 p = v.vertex.xyz;
                if (v.finish.x > .25 && v.finish.x < .75)
                {
                    float t = _Time.y;
                    p.x += 8.71*sin(t*.126+p.z*.034);
                    p.y += .52*sin(t*.887+.719*p.x+.54*p.z);
                    p.z += .94*sin(t*.711+.31*p.x)+.115*sin(t*7+p.x*4);
                }
                o.pos = UnityObjectToClipPos(float4(p,1));
                o.p = p;
                o.view = ObjSpaceViewDir(float4(p,1));
                o.n = v.normal;
                o.paint = half4(v.paint.rgb, v.finish.x);
                return o;
            }

            half4 frag(F i) : SV_Target
            {
                float3 view = normalize(i.view);
                float3 n = normalize(i.n);
                float distance = length(i.view);
                if(dot(n,view) < 0) n = -n;
                float fog = smoothstep(12,104,distance);
                float2 uv = i.p.xy + i.p.z*float2(.37,.45);
                float grit = tex2D(_MainTex,uv*.129).g;
                float erosion = tex2D(_MainTex,uv*.68).r;
                float grain = tex2D(_MainTex,uv*.334+float2(.61,.47)).g;
                float relief = tex2D(_MainTex,uv*float2(.37,2.41)+grit*.31).g;
                float3 chips = float3(grain-erosion, relief-grit, grit-grain);
                n = normalize(n + 1.84*chips);
                float high = smoothstep(-.35,.49,-view.y);
                float3 blue = float3(.43,.779,.89);
                float3 mist = blue*(.052+.19*high)*(.041+.949*fog);
                float sun = saturate(dot(n,normalize(float3(-.39,.86,-.42))));
                float edge = pow(1-saturate(dot(view,n)),3);
                float3 c = blue*(.077+1.31*sun+.314*edge)*i.paint.g*(.023+1.072*grit+.63*erosion)*(.39+1.21*relief)*(1-fog);
                if (i.paint.a > .8)
                {
                    bool beacon = i.paint.b < .5;
                    float pulse = beacon ? .129+.87*pow(.5+.5*cos(_Time.y*1.52),11) : .484;
                    c = (beacon ? float3(1,.183,.053) : i.paint.r < .7 ? float3(.071,.737,.779) : float3(1,.755,.536))*pulse;
                }
                else if (i.paint.a > .25) c = blue*.008;
                float ping = exp(-abs(length(i.p-float3(0,0,-10.37))-_DockPing*81.92)*.55);
                c += blue*(.91*ping+.47*saturate(view.y)*edge)*i.paint.g;
                return half4((c+mist+TrenchLight(-view,distance))*(saturate(1-.76*_DockShadow)),1);
            }
            ENDCG
        }
    }
}
