// Prototype: draws the HUD render texture on the curved visor glass. The HUD is
// premultiplied by UI Toolkit; it is laid over the scene like light on glass, with a
// faint uneven brightness so it reads as a projected image rather than a flat overlay.
Shader "Hidden/EchoSound/HudVisor"
{
    Properties { _MainTex ("HUD", 2D) = "black" {} _Strength ("Strength", Range(0, 1.5)) = 1.1 }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        ZWrite Off ZTest Always Cull Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex; float _Strength;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float hash (float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float noise (float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + 1), f.x), f.y);
            }
            fixed4 frag (v2f i) : SV_Target
            {
                // Crumpled print: every edge is pushed about by fixed noise, a slow wobble of a couple
                // of pixels plus a fine fringe, then the coverage is hardened so the edges tear
                // instead of blurring. The pattern does not move, like ink on the glass.
                float2 px = i.uv * float2(1920, 1080);
                float2 wobble = float2(noise(px / 38), noise(px / 38 + 17.3)) - .5;
                float2 fringe = float2(noise(px / 2.3), noise(px / 2.3 + 41.7)) - .5;
                float2 offset = (wobble * 2.6 + fringe * 1.4) / float2(1920, 1080);
                fixed4 c = tex2D(_MainTex, i.uv + offset);
                float coverage = smoothstep(.28, .62, c.a);
                c.rgb *= coverage / max(c.a, .001);
                c.a = coverage;
                // Slow, coarse brightness drift across the glass and a little per-pixel grain.
                float drift = .9 + .1 * sin(i.uv.y * 9 + _Time.y * .7) * sin(i.uv.x * 5 - _Time.y * .4);
                float grain = .94 + .06 * hash(floor(i.uv * float2(960, 540)) + floor(_Time.y * 24));
                // The glass loses a little of the image towards its rim.
                float2 d = abs(i.uv - .5) * 2;
                float rim = 1 - smoothstep(.82, 1.02, max(d.x * .96, d.y));
                c *= _Strength * drift * grain * rim;
                return c;
            }
            ENDCG
        }
    }
}
