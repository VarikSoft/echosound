Shader "EchoSound/Echolocation"
{
    Properties
    {
        _MainTex ("Base", 2D) = "white" {}
        _MasterBrightness ("Master Brightness", Range(0.1,3)) = 1
        _RevealTexture ("Reveal Texture", Range(0,1)) = 1
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "EcholocationCommon.cginc"
            sampler2D _MainTex;
            sampler2D _EchoAcousticMap;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            sampler2D _CameraDepthNormalsTexture;
            float4x4 _FrustumCornersWS;
            float4x4 _EchoViewToWorld;
            float4 _CameraWS;
            float _MasterBrightness, _RevealTexture;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 depthUV : TEXCOORD1; float3 ray : TEXCOORD2; };
            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.depthUV = v.texcoord;
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0) o.depthUV.y = 1 - o.depthUV.y;
                #endif
                float3 top = lerp(_FrustumCornersWS[0].xyz, _FrustumCornersWS[1].xyz, o.depthUV.x);
                float3 bottom = lerp(_FrustumCornersWS[3].xyz, _FrustumCornersWS[2].xyz, o.depthUV.x);
                o.ray = lerp(bottom, top, o.depthUV.y);
                return o;
            }
            // Project samples onto the surface so they stay fixed as the listener moves.
            // At a distance blend towards average coverage to avoid shimmering.
            float ScanPoints(float3 world, float3 normal)
            {
                float3 n = abs(normal);
                float2 uv = n.y > max(n.x, n.z) ? world.xz : (n.x > n.z ? world.zy : world.xy);
                float2 cell = uv * 13;
                float2 pixel = fwidth(cell);
                float width = max(pixel.x, pixel.y);
                float radius = length(frac(cell) - .5);
                float aa = clamp(.5 * width, .025, .24);
                float coverage = 1 - smoothstep(.16 - aa, .16 + aa, radius);
                return lerp(coverage, .08, smoothstep(.24, .64, width));
            }
            half4 frag(v2f i) : SV_Target
            {
                float depth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV));
                if (depth >= _ProjectionParams.z * 0.99) return half4(0,0,0,1);
                float3 world = _CameraWS.xyz + i.ray * depth;
                // Geometric normals keep normal-map microdetail from becoming emissive edges.
                float3 normal = normalize(cross(ddy(world),ddx(world)));
                if (dot(normal,_CameraWS.xyz-world) < 0) normal = -normal;
                float2 texel = abs(_MainTex_TexelSize.xy);
                float dr = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV + float2(texel.x,0)));
                float dl = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV - float2(texel.x,0)));
                float du = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV + float2(0,texel.y)));
                float dd = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.depthUV - float2(0,texel.y)));
                float edge = smoothstep(0.015, 0.09, (abs(dr-dl) + abs(du-dd)) / max(1, depth));
                edge = max(edge, saturate(length(fwidth(normal)) * 2));
                float3 echo;
                float3 contact;
                float4 response = tex2D(_EchoAcousticMap, i.depthUV);
                EvaluateEchoResponse(world, normal, response.xy, echo, contact);
                float grid = EchoGrid(world, normal);
                float4 source = tex2D(_MainTex, i.uv);
                float3 scene = source.rgb;
                float fresnel = EchoFresnel(world, normal);
                float surface = _EchoSurfaceTint;
                float floorVisibility = EchoFloorVisibility(world,normal);
                // Only sound contributes hue. Surface detail modulates the strength of the return.
                float peak = max(scene.r,max(scene.g,scene.b));
                float detail = lerp(1, .07 + 2.75 * smoothstep(.04,.85,peak), _RevealTexture);
                float points = ScanPoints(world, normal);
                // Average coverage on the local sleeves instead of projecting large spots at eye level.
                if (response.z < -1.5 && response.w > .5) points = .08;
                float outline = .26 * edge * _EchoEdgeIntensity + .15 * fresnel * _EchoFresnelIntensity;
                float fill = surface * (.21 + .9 * points) * detail;
                float3 result = echo * (fill + outline + grid * _EchoGridIntensity) * floorVisibility;
                float hit = (.075 + .35 * points) * detail + .78 * outline;
                result += contact * hit * lerp(1,.18,EchoFloorMask(world,normal));

                // Preserve recesses between ribs, gum and teeth under overlapping
                // pulses. Targets without alpha fall back to the standard echo.
                float pressure = saturate(dot(echo + contact, float3(.32,.43,.25)) * 1.5);
                if (abs(source.a - MimicGelAlpha) < .008)
                {
                    float3 film = scene * max(pressure, GripContact(world)) * 1.47;
                    result = lerp(result, film + saturate(result) * (.034 + .14 * edge), saturate(_RevealTexture * 2.15));
                }
                else if (abs(source.a - StalkerTissueAlpha) < .008)
                {
                    float3 tissue = scene * max(pressure, GripContact(world)) * 1.95;
                    float contour = .085 + .14 * edge + .08 * fresnel;
                    result = lerp(result, tissue + contour * result, saturate(_RevealTexture * 2));
                }
                // Gentle exposure rolloff preserves color when several steps overlap.
                result = EchoMaterialCue(result,world,normal,response);
                result *= EchoCeilingVisibility(world,normal);
                if (response.z < -2.5)
                {
                    // The hand-held instrument is close enough for a continuous return.
                    // Shape it with the original enamel and bevels, without world-space dots.
                    float relief = saturate(dot(normal, normalize(float3(-.44,.81,.39))));
                    float enamel = smoothstep(.015,.68,dot(scene, float3(.28,.55,.17)));
                    float body = .10 + .14 * relief + lerp(.12, .39 * enamel, _RevealTexture);
                    result = (echo + contact) * (body + .19 * fresnel + .25 * edge);
                }
                else if (response.z < -1.5)
                {
                    // Wet cloth and glass shape the return, but never add light.
                    // Even the local diver's hands disappear as the pulse expires.
                    float relief = saturate(dot(normal, normalize(float3(-.44,.81,.39))));
                    float fabric = smoothstep(.025,.56,dot(scene, float3(.25,.55,.20)));
                    float responseGain = (.11 + .19 * relief + .18 * fabric) * (.36 + .64 * pressure);
                    float3 suit = (echo + contact) * (responseGain + .15 * fresnel);
                    float contour = .17 + .29 * edge + .11 * fresnel + .13 * points;
                    result = lerp(result, suit + contour * result, saturate(_RevealTexture * 2));
                    result *= lerp(1, .77, response.w);
                }
                // A shaft multiplies the complete response,
                // including contours, so the depth fade cannot create a bright horizontal edge.
                else if (response.z < 0) result *= saturate(response.w);
                result = 1 - exp(-result * _MasterBrightness * 2.2);
                float vignette = 1 - smoothstep(0.25, 0.8, length(i.uv - 0.5)) * 0.28;
                // Only the depth-tested eye bypasses the echo exposure.
                if (abs(source.a - MimicEyeAlpha) < .008) return half4(saturate(scene), 1);
                return half4(saturate(result * vignette), 1);
            }
            ENDCG
        }
        // Small separable glow, restricted to bright echo highlights.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float2 _BlurDirection;
            float _ExtractGlow;
            half3 ReadGlow(float2 uv)
            {
                half3 c = tex2D(_MainTex, uv).rgb;
                return c * lerp(1, smoothstep(0.2,0.65,max(c.r,max(c.g,c.b))), _ExtractGlow);
            }
            half4 frag(v2f_img i) : SV_Target
            {
                float2 stepUV = _MainTex_TexelSize.xy * _BlurDirection;
                half3 color = ReadGlow(i.uv) * 0.4;
                color += (ReadGlow(i.uv + stepUV * 1.5) + ReadGlow(i.uv - stepUV * 1.5)) * 0.24;
                color += (ReadGlow(i.uv + stepUV * 3.5) + ReadGlow(i.uv - stepUV * 3.5)) * 0.06;
                return half4(color,1);
            }
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex, _EchoBloom;
            float _BloomStrength;
            half4 frag(v2f_img i) : SV_Target
            {
                half3 scene = tex2D(_MainTex,i.uv).rgb;
                half3 glow = tex2D(_EchoBloom,i.uv).rgb * _BloomStrength;
                return half4(scene + glow * (1 - scene),1);
            }
            ENDCG
        }
    }
    FallBack Off
}
