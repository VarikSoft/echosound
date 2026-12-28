// Prototype only: marks pickups for EchoWaves through source alpha .875.
Shader "Hidden/EchoSound/LootMarker"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img_world
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert_img_world(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            half4 frag() : SV_Target { return half4(.2, 1, .3, .875); }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
