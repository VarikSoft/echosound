Shader "EchoSound/ServiceLevel"
{
    Properties
    {
        _MainTex ("Weathering", 2D) = "white" {}
        _Color ("Sector paint", Color) = (.95,.36,.086,1)
        [Enum(Hardware,0,Concrete,1,Floor,2,Catwalk,3,Soffit,4)] _Finish ("Finish", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Finish;
            half4 _Color;

            struct Input
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half3 enamel : TEXCOORD2;
            };

            Varyings vert(Input i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                o.pos = UnityObjectToClipPos(i.vertex);
                o.world = mul(unity_ObjectToWorld, i.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(i.normal);
                // The kit packs paint coverage and baked cavity shading into UV0.
                o.enamel = i.color.rgb * lerp(1, _Color.rgb, i.uv.x) * i.uv.y;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 axis = abs(n);
                float3 p = i.world;
                float2 uv = axis.y > max(axis.x, axis.z) ? p.xz : (axis.x > axis.z ? p.zy : p.xy);
                float pitch = _Finish == 1 ? 2.8 : _Finish == 2 ? 4.65 : _Finish == 3 ? 1.65 : 1.38;
                float3 grain = tex2D(_MainTex, uv / pitch).rgb;
                float wear = tex2D(_MainTex, uv * .182 + .31).g;
                float shade = .85 + .25 * dot(n, normalize(float3(-.6,.89,-.34)));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - p);
                float rim = pow(1 - saturate(dot(view,n)), 3);
                float3 color = i.enamel;
                if (_Finish < .5)
                {
                    float polish = pow(saturate(dot(reflect(-view,n),normalize(float3(-.44,.92,.3)))),12);
                    color *= clamp(.15 + grain.g * 1.32 + wear * .32,.39,1.33);
                    color += (.095 * polish + .085 * rim) * grain.g;
                }
                else
                {
                    float2 spacing = _Finish == 1 ? float2(2.25,1.875) : _Finish == 3 ? float2(1.5,.75) : float2(2.25,2.25);
                    float2 inset = (.5 - abs(frac(uv / spacing) - .5)) * spacing;
                    float2 aa = clamp(fwidth(uv),.002,.058);
                    float2 seams = smoothstep(.003,.011 + aa,inset);
                    float joint = min(seams.x,seams.y);
                    float bolt = length(inset - .075);
                    float fastener = 1 - smoothstep(.015,.021 + aa.x,bolt);
                    if (_Finish < 1.5)
                    {
                        color = float3(.535,.584,.592) * (.13 + 1.24 * grain.g + .29 * wear);
                        float y = p.y + .055 * (grain.g - .5);
                        float chipped = smoothstep(.221,.38,grain.r);
                        // Painted dado and a single identifying band around the bay.
                        if (y < .91) color *= float3(.39,.46,.51);
                        if (abs(y - 1.035) < .104 || abs(y - 1.219) < .022)
                            color = lerp(color,_Color.rgb * (grain.g + .38),chipped);
                        color *= .53 + .47 * smoothstep(0,.66,p.y);
                        color *= .62 + .38 * smoothstep(0,.67,3.75 - p.y);
                    }
                    else if (_Finish < 3.5)
                    {
                        bool tread = _Finish > 2.5;
                        color = float3(.35,.419,.445) * (.24 + 1.89 * grain.g + .38 * wear);
                        if (tread) color *= float3(.9,.98,1.05);
                        float sheen = saturate((wear - .175) * 2.3);
                        color += float3(.102,.147,.162) * rim * sheen;
                        // All room centres and quarter turns share an 18 m grid.
                        float2 edge = abs(frac(p.xz / 18 + .5) - .5) * 18;
                        float margin = 8.64 - max(edge.x,edge.y);
                        color *= lerp(1,.51 + .49 * smoothstep(0,1.04,margin),smoothstep(2.23,2.4,min(edge.x,edge.y)));
                    }
                    else
                    {
                        color = float3(.158,.198,.227) * (.3 + grain.g);
                    }
                    color *= (.46 + .54 * joint) * (1 - .58 * fastener);
                }
                // Vary the wash along the bays without adding lights to generated levels.
                float2 phase = cos(p.xz * 1.3962634);
                float wash = .89 + .108 * (phase.x + phase.y);
                return half4(saturate(color * shade * wash), 1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
    FallBack "Diffuse"
}
