Shader "EchoSound/Porthole"
{
    Properties { _MainTex ("Water turbulence", 2D) = "gray" {} }
    SubShader
    {
        Tags { "Queue"="Geometry+490" "RenderType"="Opaque" }
        // Only exposed glass opens a view into the sea. Keep the hull, bars and divers in front.
        Pass
        {
            ColorMask 0
            ZWrite Off
            Stencil { Ref 4 WriteMask 4 Comp Always Pass Replace }
        }
        Pass
        {
            Stencil { Ref 4 ReadMask 4 Comp Equal }
            ZTest Always
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "TrenchLight.cginc"
            sampler2D _MainTex;
            float _DockShadow;
            struct V { float4 vertex : POSITION; };
            struct F { float4 pos : SV_POSITION; float3 ray : TEXCOORD0; };
            F vert(V v)
            {
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.ray = -ObjSpaceViewDir(v.vertex);
                return o;
            }
            half4 frag(F i, out float depth : SV_Depth) : SV_Target
            {
                // Clear depth only inside the stencil. Keep occlusion between the wreck, the rocks and the creature.
                #if defined(UNITY_REVERSED_Z)
                    depth = 0;
                #else
                    depth = 1;
                #endif
                float t = _Time.y;
                float3 d = normalize(i.ray);
                float3 p = ObjSpaceViewDir(float4(0,0,0,1)) + d * 36;
                float haze = smoothstep(-11,24,p.y);
                float mist = tex2D(_MainTex, p.xy*.026 + float2(t*.006,0)).g;
                float3 water = lerp(float3(.001,.003,.006),float3(.096,.174,.198),haze)*(.85+mist);
                return half4((water+TrenchLight(d,180))*(saturate(1-.69*_DockShadow)),1);
            }
            ENDCG
        }
    }
}
