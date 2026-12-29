// The dark inside of the helmet around the glass: a black texture with soft edges, fixed to
// the view and drawn before the visor glass so the HUD stays readable on top of it.
Shader "Hidden/EchoSound/HelmetMask"
{
    Properties { _MainTex ("Mask", 2D) = "clear" {} }
    SubShader
    {
        Tags { "Queue" = "Transparent-1" "RenderType" = "Transparent" }
        ZWrite Off ZTest Always Cull Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            fixed4 frag (v2f i) : SV_Target { return fixed4(0, 0, 0, tex2D(_MainTex, i.uv).a); }
            ENDCG
        }
    }
}
