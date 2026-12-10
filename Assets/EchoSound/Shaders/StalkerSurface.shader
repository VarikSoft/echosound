Shader "EchoSound/StalkerSurface"
{
    Properties
    {
        _Color ("Deep tone", Color) = (.045,.019,.018,1)
        _GrainColor ("Raised tone", Color) = (.24,.11,.09,1)
        _Sheen ("Sheen", Range(0,1)) = .33
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "EcholocationCommon.cginc"
            float4 _Color, _GrainColor;
            float _Sheen;

            struct Surface {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 skin : TEXCOORD0;
                float2 height : TEXCOORD1;
            };
            struct Interpolated {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 skin : TEXCOORD2;
            };
            Interpolated vert(Surface input)
            {
                Interpolated output;
                output.clip = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.skin = float3(input.skin, input.height.x);
                return output;
            }
            half4 frag(Interpolated input) : SV_Target
            {
                float3 normal = normalize(input.normal);
                float3 memory, contact;
                EvaluateEcho(input.world, normal, memory, contact);
                float mottling = EchoNoise(input.skin * float3(19,15,12));
                float fibers = EchoNoise(input.skin * float3(96,81,56));
                float pores = EchoNoise(input.skin * 242);
                float3 pigment = lerp(_Color.rgb, _GrainColor.rgb, saturate(mottling * .87 + fibers * .15));
                float shape = saturate(dot(normal,normalize(float3(-.44,.81,.39))));
                float darkGrain = lerp(.84,1.12,fibers) * lerp(.87,1.09,pores);
                float rim = EchoFresnel(input.world,normal);
                float energy = dot(memory + contact,float3(.3,.4,.3));
                float3 glow = pigment * (energy * (.73 + shape * 1.4) + .002) * darkGrain;
                glow += (memory + contact) * (.023 + shape * .09 + rim * _Sheen * lerp(.44,1.14,pores));
                return half4(1-exp(-glow * 1.65),1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
