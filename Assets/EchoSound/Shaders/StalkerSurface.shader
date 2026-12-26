Shader "EchoSound/StalkerSurface"
{
    Properties
    {
        _Color ("Deep tone", Color) = (.045,.019,.018,1)
        _GrainColor ("Raised tone", Color) = (.24,.11,.09,1)
        [NoScaleOffset] _TissueDetail ("Sculpted tissue (linear)", 2D) = "gray" {}
        _Sheen ("Sheen", Range(0,1)) = .33
        _Relief ("Surface relief (meters)", Range(0,.01)) = .003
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
            float _Sheen, _Relief;
            sampler2D _TissueDetail;

            struct Surface {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 skin : TEXCOORD0;
                float2 height : TEXCOORD1;
                float2 tissue : TEXCOORD2;
                float2 stencil : TEXCOORD3;
                fixed4 cavityTint : COLOR;
            };
            struct Interpolated {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float4 skin : TEXCOORD2;
                float2 tissue : TEXCOORD3;
                float3 stencil : TEXCOORD4;
            };
            Interpolated vert(Surface input)
            {
                Interpolated output;
                output.clip = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.skin = float4(input.skin, input.height);
                output.tissue = input.tissue;
                output.stencil = float3(input.stencil, input.cavityTint.a);
                return output;
            }
            // Height gradients follow the deformed surface, while their coordinates follow the rest skin.
            float3 SurfaceNormal(float3 world, float3 normal, float height)
            {
                float3 dx = ddx(world);
                float3 dy = ddy(world);
                float3 gradientX = cross(dy, normal);
                float3 gradientY = cross(normal, dx);
                float basis = dot(dx, gradientX);
                float3 gradient = ddx(height) * gradientX + ddy(height) * gradientY;
                return normalize(normal - gradient * sign(basis) * _Relief / max(abs(basis), 1e-6));
            }

            float3 TissueAxis(float2 encoded)
            {
                float2 xy = encoded * 2 - 1;
                float3 axis = float3(xy, 1 - abs(xy.x) - abs(xy.y));
                axis.xy -= sign(axis.xy) * saturate(-axis.z);
                return normalize(axis);
            }

            half4 frag(Interpolated input) : SV_Target
            {
                float3 silhouetteNormal = normalize(input.normal);
                float3 memory, contact;
                EvaluateEcho(input.world, silhouetteNormal, memory, contact);
                memory = max(memory, GripContact(input.world) * float3(.73,.48,.42) - contact);
                float3 rest = input.skin.xyz;
                float3 axis = TissueAxis(input.tissue);
                float3 alongTissue = rest - axis * dot(rest, axis) * .75;
                float cavity = saturate(input.skin.w);
                float mottling = EchoNoise(rest * float3(22,21,17));
                float fibers = EchoNoise(alongTissue * 127 + mottling * .7);
                float footprint = max(length(ddx(rest)), length(ddy(rest)));
                float fiberDetail = 1.0 - smoothstep(.005, .020, footprint);
                float poreDetail = 1.0 - smoothstep(.002, .008, footprint);
                float pores = lerp(.5, EchoNoise(rest * 232), poreDetail);
                float3 stencil = (tex2D(_TissueDetail, input.stencil.xy).rgb - .5) * input.stencil.z;
                float height = mottling * .6 + fibers * fiberDetail * .26 + pores * .14 + stencil.r * 1.4;
                float3 normal = SurfaceNormal(input.world, silhouetteNormal, height);
                float3 pigment = lerp(_Color.rgb, _GrainColor.rgb, smoothstep(.18,.84,mottling));
                pigment *= exp2(stencil.g * 1.85 + stencil.b * float3(.65, -.22, -.12));
                float shape = saturate(dot(normal,normalize(float3(-.44,.81,.39))));
                float darkGrain = lerp(1, lerp(.88,1.12,fibers), fiberDetail) * lerp(.94,1.06,pores);
                float rim = EchoFresnel(input.world,silhouetteNormal);
                float energy = dot(memory + contact,float3(.3,.4,.3));
                float3 glow = pigment * energy * (.45 + shape * 1.48) * darkGrain;
                float glint = pow(shape, 8) * _Sheen * .12;
                glow += (memory + contact) * (.014 + shape * .071 + glint + rim * _Sheen * .68);
                glow *= lerp(1, .23, cavity);
                return half4(1-exp(-glow * 1.65),StalkerTissueAlpha);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
