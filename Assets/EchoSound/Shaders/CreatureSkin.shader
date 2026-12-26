Shader "EchoSound/CreatureSkin"
{
    Properties
    {
        _Color ("Mantle", Color) = (.28,.044,.10,1)
        _Belly ("Underside", Color) = (.79,.26,.23,1)
        _Ambient ("Ambient", Range(0,0.2)) = .027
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
            float4 _Color, _Belly;
            float _Ambient;

            struct Surface {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 pigment : COLOR;
            };
            struct Interpolated {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 local : TEXCOORD1;
                float3 normal : TEXCOORD2;
                float belly : TEXCOORD3;
            };
            Interpolated vert(Surface input)
            {
                Interpolated output;
                output.clip = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.local = input.vertex.xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.belly = input.pigment.r;
                return output;
            }
            half4 frag(Interpolated input) : SV_Target
            {
                float3 normal = normalize(input.normal);
                float3 memory, contact;
                EvaluateEcho(input.world, normal, memory, contact);
                float grip = GripContact(input.world);
                memory = max(memory, grip * float3(.36,.15,.13) - contact);
                float marble = EchoNoise(input.local * float3(10,4,10));
                float pores = EchoNoise(input.local * 57);
                float rim = EchoFresnel(input.world,normal);
                float facing = saturate(dot(normal,normalize(float3(-.5,.9,.4))));
                float3 pigment = lerp(_Color.rgb,_Belly.rgb,input.belly);
                pigment *= lerp(.5,1.35,marble) * lerp(.73,1.24,pores);
                float energy = dot(memory + contact,float3(.3,.4,.3));
                float slick = pow(saturate(rim + .16 * (pores - .35)),4);
                float3 tissue = pigment * (_Ambient * (.6+facing) + energy * (1.5 + .75 * facing));
                tissue += (memory + contact) * (.034 + slick * .57);
                // Use the tissue composite during a grab, retaining the normal scan elsewhere.
                return half4(1-exp(-tissue * 1.65), grip > 0 ? StalkerTissueAlpha : 1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
