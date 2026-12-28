Shader "Hidden/EchoSound/EchoWaves"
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
            #include "../../Shaders/EcholocationCommon.cginc"
            sampler2D _MainTex;
            sampler2D _EchoAcousticMap;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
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
            // ---- Prototype wave variants (selected by the global _EchoWaveVariant) ----
            float _EchoWaveVariant;
            float Dots(float3 world, float3 normal, float density, float size)
            {
                float3 n = abs(normal);
                float2 uv = n.y > max(n.x, n.z) ? world.xz : (n.x > n.z ? world.zy : world.xy);
                float2 cell = uv * density;
                float2 pixel = fwidth(cell);
                float width = max(pixel.x, pixel.y);
                float aa = clamp(.5 * width, .025, .24);
                float coverage = 1 - smoothstep(size - aa, size + aa, length(frac(cell) - .5));
                return lerp(coverage, .05, smoothstep(.3, .7, width));
            }
            float3 AgeTint(float t)
            {
                float3 a = float3(1,1,1), b = float3(.3,.95,1), c = float3(.12,.2,.85);
                return t < .2 ? lerp(a, b, t / .2) : lerp(b, c, saturate((t - .2) / .8));
            }
            void Waves(float3 pos, float2 response, int v, out float3 fill, out float3 ring)
            {
                fill = 0; ring = 0;
                if (_EchoPulseCount <= 0) return;
                float variation = EchoNoise(pos * 3.5);
                [loop] for (int p = 0; p < min(_EchoPulseCount,16); p++)
                {
                    float4 origin = _EchoPulseOrigins[p], param = _EchoPulseParams[p], tint = _EchoPulseColors[p];
                    float dist = distance(pos, origin.xyz);
                    if (dist >= origin.w) continue;
                    float age = _EchoTime - param.x - dist / max(1, param.y);
                    float duration = param.w * clamp(response.y, .35, 1) * (v == 8 ? 2.2 : 1);
                    if (age < 0 || age > duration) continue;
                    float behind = age * param.y;
                    float progress = saturate(age / duration);
                    float atten = (.5 + .5 / (1 + dist * .08)) * (1 - smoothstep(origin.w * .8, origin.w, dist));
                    float refl = response.x <= 0 ? 0 : lerp(.25, 1, saturate(response.x));
                    float3 col = tint.rgb;
                    bool hostile = tint.r > .6 && tint.g < .3 && tint.b < .3;
                    if (v == 3 && !hostile) col = AgeTint(progress) * .9;
                    if (v == 5 && !hostile) col = lerp(float3(1,.55,.2), float3(.25,.6,1), saturate(distance(pos, _CameraWS.xyz) / 14));
                    if (v == 7) col = hostile ? float3(1,.18,.1) : float3(1,.62,.2);
                    float3 rad = col * param.z * atten * refl;
                    float3 f, r;
                    if (v == 8)
                    {
                        // Long-lived paint of the source colour plus a thin front.
                        r = rad * exp(-behind / .08) * .8;
                        f = rad * pow(1 - progress, .7) * smoothstep(0, .1, behind);
                    }
                    else if (v == 1)
                    {
                        r = rad * exp(-behind / .10);
                        f = rad * exp(-age / .45) * .25;
                    }
                    else if (v == 6)
                    {
                        float k = 0;
                        [unroll] for (int j = 0; j < 3; j++) k += exp(-abs(behind - j * .9) / .06) * (1 - j * .3);
                        r = rad * k * (1 - progress);
                        f = rad * pow(1 - progress, 3) * .15;
                    }
                    else
                    {
                        float width = max(.05, tint.w);
                        f = rad * pow(1 - progress, 2) * exp(-progress * 1.5) * smoothstep(0, width * .16, behind) * .65;
                        float ra = age / (max(.07, width / max(1, param.y) * 2) * clamp(response.y, .05, 1));
                        r = rad * (1 - exp(-ra * 12)) * exp(-ra * 2.3) * lerp(1, .25 + variation * 1.5, _EchoContactStyle.w) * _EchoContactStyle.z * 2.5;
                    }
                    // A monster's call wins over the diver's own steps where they overlap.
                    if (v == 8 && hostile) { f *= 2; r *= 2; }
                    if (v == 2 || v == 3 || v == 7 || v == 8) { fill = max(fill, f); ring = max(ring, r); }
                    else { fill += f; ring += r; }
                }
            }
            float Hash21(float2 c) { return frac(sin(dot(c, float2(127.1, 311.7))) * 43758.5453); }
            // Scattered world-anchored specks: random position, size and presence per cell.
            float Speckle(float2 uv, float density, float radius, float keep)
            {
                float2 g = uv * density, cell = floor(g), f = frac(g);
                float h = Hash21(cell), h2 = Hash21(cell + 17.3), h3 = Hash21(cell + 41.9);
                float2 centre = .5 + (float2(h2, h3) - .5) * .55;
                float r = radius * (.45 + .9 * h);
                float width = max(fwidth(g).x, fwidth(g).y);
                float aa = clamp(.6 * width, .02, .3);
                float spot = (1 - smoothstep(r - aa, r + aa, length(f - centre))) * step(h3, keep);
                return lerp(spot, keep * .1, smoothstep(.35, .8, width));
            }
            float2 SurfaceUV(float3 world, float3 normal)
            {
                float3 n = abs(normal);
                return n.y > max(n.x, n.z) ? world.xz : (n.x > n.z ? world.zy : world.xy);
            }
            half4 VariantFrag(int v, float3 world, float3 normal, float edge, float fresnel, float points, float detail, float4 response, float2 uv)
            {
                float3 fill, ring;
                Waves(world, response.xy, v, fill, ring);
                float floorVis = EchoFloorVisibility(world, normal);
                float floorMask = EchoFloorMask(world, normal);
                float outline = .26 * edge * _EchoEdgeIntensity + .15 * fresnel * _EchoFresnelIntensity;
                float3 result;
                if (v == 1 || v == 6)
                    result = ring * (.35 + .6 * outline + .3 * points) * lerp(1, .5, floorMask) + fill * (.05 + .6 * outline) * floorVis;
                else if (v == 8)
                {
                    float3 lit = fill + ring * 2;
                    float bright = min(max(lit.r, max(lit.g, lit.b)), 3);
                    float3 hue = lit / max(max(lit.r, max(lit.g, lit.b)), 1e-4);
                    // Neutral (diver) sounds read as blue-violet, coloured sources keep their hue.
                    float chroma = 1 - min(hue.r, min(hue.g, hue.b));
                    hue = lerp(float3(.42, .45, 1), pow(saturate(hue), 2), smoothstep(.25, .5, chroma));
                    // Less saturation: mix towards grey of the same brightness.
                    hue = lerp(dot(hue, float3(.3, .5, .2)).xxx * 1.3, hue, .55);
                    // Small per-surface shifts so floor, walls of each axis and ceiling differ.
                    float3 n = abs(normal);
                    float3 shade = normal.y > .6 ? float3(1.08, .96, .82)
                                 : normal.y < -.6 ? float3(.78, .84, .95)
                                 : n.x > n.z ? float3(.86, 1.02, 1.1) : float3(1.04, .88, 1.08);
                    shade *= .9 + .25 * EchoNoise(world * .35);
                    hue *= shade;
                    float relief = .55 + .45 * saturate(dot(normal, normalize(float3(-.45, .8, .35))));
                    float facing = saturate(dot(normal, normalize(_CameraWS.xyz - world)));
                    float close = 1 - smoothstep(1.4, 3.8, distance(world, _CameraWS.xyz));
                    float2 suv = SurfaceUV(world, normal);
                    float fine = Speckle(suv, 20, .24, .22) * (.35 + .65 * Hash21(floor(suv * 20) + 9.1));
                    float blob = Speckle(suv, 4.5, .4, .45);
                    float3 palette = Hash21(floor(suv * 4.5)) > .82 ? float3(.9, .5, .65) : float3(.5, .5, .95);
                    float plane = normal.y > .6 ? .3 : (normal.y < -.6 ? .14 : .24);
                    result = hue * bright * plane * relief * (.7 + .3 * facing);
                    result += hue * bright * fine * .9 * (1 - close) + palette * bright * blob * close * .45;
                    result += hue * bright * outline * .6;
                }
                else if (v == 4)
                    result = (fill + ring * .6) * outline * 1.6 * floorVis;
                else if (v == 5)
                    result = (fill + ring * .5) * Dots(world, normal, 9, .2) * 2.2 * floorVis;
                else
                {
                    result = fill * (_EchoSurfaceTint * (.21 + .9 * points) * detail + outline) * floorVis;
                    result += ring * ((.075 + .35 * points) * detail + .78 * outline) * lerp(1, .18, floorMask);
                }
                result = EchoMaterialCue(result, world, normal, response) * EchoCeilingVisibility(world, normal);
                result = 1 - exp(-result * _MasterBrightness * 2.2);
                float vignette = 1 - smoothstep(.25, .8, length(uv - .5)) * .28;
                return half4(saturate(result * vignette), 1);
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
                int variant = (int)round(_EchoWaveVariant);
                if (variant > 0 && response.z >= -1.5) return VariantFrag(variant, world, normal, edge, fresnel, points, detail, response, i.uv);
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
            float _EchoWaveVariant;
            float Hash11(float2 c) { return frac(sin(dot(c, float2(12.9898, 78.233))) * 43758.5453); }
            float _BloomStrength;
            half4 frag(v2f_img i) : SV_Target
            {
                half3 scene = tex2D(_MainTex,i.uv).rgb;
                half3 glow = tex2D(_EchoBloom,i.uv).rgb * _BloomStrength;
                if (_EchoWaveVariant > 7.5)
                {
                    // Signal damage: banded horizontal tearing, RGB split and scanlines.
                    float2 uv = i.uv;
                    float band = floor(uv.y * 140);
                    float g = Hash11(float2(band, floor(_Time.y * 9)));
                    uv.x += g > .95 ? (g - .95) * .5 * .08 : 0;
                    float2 split = float2(.0009 + .0022 * length(uv - .5), 0);
                    scene = half3(tex2D(_MainTex, uv + split).r, tex2D(_MainTex, uv).g, tex2D(_MainTex, uv - split).b);
                    glow = tex2D(_EchoBloom, uv).rgb * _BloomStrength;
                    scene *= frac(uv.y * 180) < .5 ? 1 : .72;
                }
                return half4(scene + glow * (1 - scene),1);
            }
            ENDCG
        }
    }
    FallBack Off
}
