Shader "EchoSound/MimicGel"
{
    Properties
    {
        _Color ("Deep gel", Color) = (.018,.105,.115,1)
        _Belly ("Thin film", Color) = (.18,.52,.45,1)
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
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 world : TEXCOORD2;
                float4 tissue : COLOR;
            };
            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.clip = UnityObjectToClipPos(v.vertex);
                o.local = v.vertex.xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.tissue = v.color;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normal);
                float3 v = normalize(_WorldSpaceCameraPos.xyz - i.world);
                float3 echo, hit;
                EvaluateEcho(i.world,n,echo,hit);
                float3 pulse = max(echo + hit, GripContact(i.world) * float3(.82,.62,.55));
                float energy = dot(pulse,float3(.3,.4,.3));
                float exposure = rcp(1 + .5 * energy);
                pulse *= exposure;
                energy *= exposure;
                float3 p = i.local + float3(0,-.045,.082) * _Time.y;
                float flow = EchoNoise(p * float3(4,5,3));
                float fold = EchoNoise(p * float3(12,9,6) + flow * 2.4);
                float grain = EchoNoise(p * 48 + fold);
                float bubbles = smoothstep(.74,.94,grain);
                float h = flow * .014 + fold * .006 + grain * .0009;
                float3 dx = ddx(i.world), dy = ddy(i.world);
                float3 u = cross(dy,n), w = cross(n,dx);
                float det = dot(dx,u);
                float3 perturb = (ddx(h)*u + ddy(h)*w) * sign(det) / max(abs(det),1e-7);
                n = normalize(n - perturb * (1-i.tissue.g));
                float3 key = normalize(float3(-.44,.78,.42));
                float3 halfVector = normalize(key + v);
                float fresnel = pow(1-saturate(dot(n,v)), 2.7);
                float soft = saturate(dot(n,key)*.62+.38);
                float gloss = pow(saturate(dot(halfVector,n)),64);
                float strip = pow(saturate(dot(reflect(-v,n),normalize(float3(.71,.61,-.3)))),30);
                bool eye = i.tissue.g > .98 && i.tissue.b > .98;
                float thin = saturate((eye ? .36 : i.tissue.a) * .55 + fresnel*.42 + .17 * flow);
                float3 gel = lerp(_Color.rgb,_Belly.rgb,thin*thin);
                gel *= .46 + .8*flow + .32*fold;
                gel += float3(.04,.11,.08)*bubbles;
                gel = lerp(gel, float3(.31,.041,.067)*(.61+fold),i.tissue.r);
                gel = lerp(gel, float3(.69,.60,.41), eye ? 0 : i.tissue.g);
                float depth = eye ? 1 : 1 - i.tissue.b;
                float3 light = energy * gel * (.34 + 1.17*soft) + pulse * (.012 + .09*fresnel);
                light += (pulse*.45 + energy*.55) * (1.45*gloss + .57*strip + .22*fresnel);
                // Glints travel down the contracting folds as the viewer crosses the lip.
                float foldWave = .5 + .5 * sin(i.local.z * 42 + _Time.y * 11 + 2.2 * fold);
                float lining = (1-depth) * GripContact(i.world) * (.075 + .16 * foldWave);
                light *= .015 + .985*depth*depth + lining;
                float aa = max(.016, fwidth(i.tissue.a) * .8);
                if (eye && i.tissue.a < .68)
                {
                    float white = 1 - smoothstep(.60 - aa, .60 + aa, i.tissue.a);
                    float3 socket = light * .44;
                    float3 cornea = .99 - .14 * smoothstep(.35, .63, i.tissue.a) + .09 * gloss;
                    return half4(saturate(lerp(socket,cornea,white)), MimicEyeAlpha);
                }
                return half4(saturate(1-exp(-light*1.6)), MimicGelAlpha);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
