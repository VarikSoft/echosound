Shader "EchoSound/StudioDeck"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float3 _LeftBoot, _RightBoot;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float up : TEXCOORD1;
            };

            Varyings vert(appdata_base input)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(input.vertex);
                o.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                o.up = input.normal.y;
                return o;
            }

            float contact(float2 p, float3 boot)
            {
                float2 d = (p - boot.xz - float2(0, .04)) / float2(.14, .22);
                return exp(-dot(d,d)) * saturate(1.16 - boot.y * 3);
            }

            float stripe(float d, float width, float aa)
            {
                return 1 - smoothstep(width - aa, width + aa, abs(d));
            }

            fixed4 frag(Varyings input) : SV_Target
            {
                float2 p = input.world.xz;
                float r = length(p);
                float aa = max(fwidth(r) * .65, .001);
                float3 teal = float3(.32,.85,.77);
                float3 color = float3(.035,.081,.104) + float3(.051,.105,.115) * saturate(1.3 - r * .8);
                color += float3(.055,.105,.11) * (stripe(r - 1.07, .004, aa) + stripe(r - 1.47, .006, aa));
                float a = atan2(p.y, p.x) * (16 / UNITY_PI);
                float tick = stripe(frac(a + .5) - .5, .033, .02);
                color += teal * .44 * tick * stripe(r - 1.335, .031, aa);
                color += teal * .7 * stripe(r - 1.225, .007, aa);
                float marks = stripe(min(abs(p.x), abs(p.y)), .025, .004) * stripe(r - 1.335, .068, aa);
                color = lerp(color, float3(1,.62,.27), marks);
                color *= 1 - .86 * max(contact(p, _LeftBoot), contact(p, _RightBoot));
                float side = .046 + .014 * sin(a * UNITY_PI * 3) + .057 * exp(input.world.y * 40);
                return fixed4(lerp(float3(.45,.87,1) * side, color, input.up), 1);
            }
            ENDCG
        }
    }
}
