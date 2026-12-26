Shader "EchoSound/Pelagic"
{
    Properties
    {
        _MainTex ("Patina", 2D) = "white" {}
        _Contact ("Contact shading", 2D) = "white" {}
        _Color ("Enamel", Color) = (.18,.45,.46,1)
        [Enum(Cast,0,Stone,1,Terrazzo,2,Bridge,3,Ceiling,4,Metal,5)] _Finish ("Finish", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex, _Contact;
            float _Finish;
            half4 _Color;
            struct V {
                float4 vertex : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct F {
                float4 pos : SV_POSITION;
                float3 p : TEXCOORD0;
                half3 n : TEXCOORD1;
                half3 enamel : TEXCOORD2;
                float2 centre : TEXCOORD3;
                float2 localUV : TEXCOORD4;
            };
            F vert(V v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.localUV = v.vertex.xz+.5;
                o.p = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.enamel = v.color.rgb * lerp(1, _Color.rgb, v.uv.x) * v.uv.y;
                o.centre = mul(unity_ObjectToWorld,float4(0,0,0,1)).xz;
                return o;
            }
            half4 frag(F i) : SV_Target
            {
                float3 n = normalize(i.n);
                float3 an = abs(n);
                float2 uv = an.y > .65 ? i.p.xz : (an.x > an.z ? i.p.zy : i.p.xy);
                float3 grit = tex2D(_MainTex,uv * .29).rgb;
                float dust = tex2D(_MainTex,uv * 1.18).g;
                float3 view = normalize(_WorldSpaceCameraPos.xyz - i.p);
                float sheen = pow(1-saturate(dot(view,n)),3);
                float3 col = i.enamel;
                float y = i.p.y;
                float3 spec = float3(.97,.79,.51);
                float3 light = normalize(float3(-.54,.8,.34));
                float3 reflected = reflect(-view,n);
                float sparkle = pow(saturate(dot(reflected,light)),16);
                float2 cell = cos(i.p.xz*1.39626);
                float wash = (.905+.095*(cell.x+cell.y));
                float exposure = .49+.51*smoothstep(-.05,.72,y);
                if (_Finish < .5)
                {
                    float brass = smoothstep(.08,.33,col.r-col.b);
                    float lens = smoothstep(.38,.57,col.g-col.r);
                    col *= (.36+grit.g*.94+dust*.42)*exposure;
                    col += (sparkle*.44 + sheen*.13)*lerp(float3(.7,.89,1),spec,brass);
                    col += lens*float3(.12,.37,.31);
                }
                else if (_Finish == 5)
                    col = _Color.rgb*(.65+.78*grit.g)+.12*sheen+.26*spec*sparkle;
                else
                {
                    float2 span = _Finish==3 ? float2(.75,.375) : _Finish==1 ? float2(1.5,.75) : float2(1.5,1.5);
                    float2 lines = abs(frac(uv/span+.5)-.5)*span;
                    float2 fw = min(.16,max(.001,fwidth(uv)));
                    float2 gap = smoothstep(.004,.012+fw,lines);
                    float seam = min(gap.x,gap.y);
                    float2 band = 1-smoothstep(.007,.009+fw,abs(lines-.054));
                    float wire = max(band.x,band.y);
                    col = _Color.rgb*(.35+grit.g*1.13+dust*.28);
                    if (_Finish==1)
                    {
                        col *= .72*exposure;
                        col *= .62+.38*smoothstep(0,.5,3.8-y);
                    }
                    else if (_Finish==4)
                    {
                        col *= .75;
                        col += .066*wire;
                    }
                    else
                    {
                        float2 d = abs(frac((i.p.xz-i.centre)/18+.5)-.5)*18;
                        float margin = 8.67-max(d.x,d.y);
                        col *= .43+.57*smoothstep(0,1.6,margin);
                        col += float3(.13,.21,.23)*sheen*(.46+grit.g);
                        if (_Finish==2)
                        {
                            float lozenge = 1-smoothstep(.007,.01+fw.x+fw.y,abs(lines.x+lines.y-.268));
                            col=lerp(col,spec*(.28+grit.g),saturate(wire*.4+lozenge*.57));
                            col *= tex2D(_Contact,i.localUV).r;
                        }
                        else col+=.088*wire;
                    }
                    col*=.55+.45*seam;
                }
                col *= (1.015+.31*dot(n,light))*wash;
                col *= lerp(float3(.72,.878,.96),float3(1,.95,.87),saturate(.6+.45*sin(i.p.x*.58+i.p.z*.42)));
                float2 key = cos(i.p.xz * 1.04719755);
                float overhead = pow(saturate(.51+.245*(key.x+key.y)),4);
                col *= 1.09 + overhead*.32;
                return half4(saturate(col),1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
    Fallback "Diffuse"
}