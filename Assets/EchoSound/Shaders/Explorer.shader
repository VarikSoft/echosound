Shader "EchoSound/Explorer"
{
    Properties
    {
        _Grain ("Worker fabric", 2D) = "gray" {}
        _CrewColor ("Crew stripe", Color) = (1,.56,.11,1)
        _FabricColor ("Suit dye", Color) = (0,0,0,0)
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
            #include "UnityCG.cginc"
            sampler2D _Grain;
            half3 _CrewColor;
            half4 _FabricColor;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; half4 paint : COLOR; };
            struct F
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                float3 view : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 paint : COLOR;
            };
            F vert(V v)
            {
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.n = UnityObjectToWorldNormal(v.normal);
                o.view = WorldSpaceViewDir(v.vertex);
                o.paint = v.paint;
                o.uv = v.uv;
                return o;
            }
            half4 frag(F i) : SV_Target
            {
                float3 n = normalize(i.n), view = normalize(i.view);
                half finish = i.paint.a;
                if (finish > .95) return half4(i.paint.rgb * 1.24, 1);
                // Warm work lights and a cool shaft reflection, as in Dry Dock.
                float3 key = normalize(float3(-.58,.85,.42));
                float3 fill = normalize(float3(.41,.39,-.81));
                float rim = pow(1 - saturate(dot(n,view)), 3);
                float3 light = float3(.28,.39,.45) * (.8 + .35*n.y)
                    + saturate(dot(key,n)) * float3(.96,.79,.57)
                    + saturate(dot(fill,n)) * float3(.31,.67,.8);
                float metallic = smoothstep(.16,.56,finish) * (1 - step(.8,finish));
                float3 reflection = reflect(-view,n);
                float spec = pow(saturate(dot(reflection,key)),28) + pow(saturate(dot(reflection,fill)),38);
                float grain = tex2D(_Grain,i.uv).r;
                float weave = tex2D(_Grain,i.uv*4).g;
                float wear = lerp(.69+.44*grain+.21*weave, .94+.12*grain, metallic);
                float3 base = i.paint.rgb * (finish > .8 ? _CrewColor : 1);
                // Cloth and stitched seams have zero finish. Preserve their baked shading.
                if (finish < .06 && _FabricColor.a > .5)
                    base = _FabricColor.rgb * (i.paint.b * (255.0 / 88.0));
                float3 c = base * light * wear + (.035 + .38 * metallic) * spec;
                c += (.07 + .23 * metallic) * rim * float3(.54,.91,1);
                if (finish > .64 && finish < .8)
                {
                    // Smoked glass catches the long overhead dock lights as the head turns.
                    float band = reflection.y + .23 * reflection.x;
                    float strip = 1 - smoothstep(.008,.075,abs(band - .36));
                    float sky = smoothstep(-.18,.74,reflection.y);
                    float side = smoothstep(.68,.99,abs(reflection.x));
                    c = base * (.23 + .66 * sky);
                    c += float3(.21,.56,.67) * (.31*sky + .22*side + .64*rim);
                    c += float3(.68,.91,.94) * strip * (.12 + .45*saturate(-reflection.x));
                    c += float3(.9,.72,.43) * pow(saturate(dot(reflection,key)),56) * .62;
                }
                return half4(c,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
