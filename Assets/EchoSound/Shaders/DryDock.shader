Shader "EchoSound/Dry Dock"
{
    Properties
    {
        _MainTex ("Brushed metal", 2D) = "white" {}
        _Power ("Cabin power", Range(0,1)) = 1
        _Shaft ("Passing decks", Float) = 0
        _Locked ("Return interlock", Range(0,1)) = 0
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
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Power, _Shaft, _Locked;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; half4 pigment : COLOR; float2 finish : TEXCOORD0; };
            struct F {
                float4 pos : SV_POSITION;
                float3 p : TEXCOORD0;
                float3 n : TEXCOORD1;
                float3 view : TEXCOORD2;
                float2 finish : TEXCOORD3;
                half3 paint : COLOR;
            };
            F vert(V v)
            {
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.p = v.vertex.xyz;
                o.n = v.normal;
                o.view = ObjSpaceViewDir(v.vertex);
                o.paint = v.pigment.rgb;
                o.finish = v.finish;
                return o;
            }
            float Spot(float3 v, float3 n, float3 view)
            {
                float3 l = normalize(v);
                float reflected = saturate(dot(normalize(l+view),n));
                return (.13 + saturate(dot(n,l)) + .72*pow(reflected,29)) / (1 + dot(v,v)*.41);
            }
            half4 frag(F i) : SV_Target
            {
                float3 p = i.p;
                float3 n = normalize(i.n);
                float3 view = normalize(i.view);
                float3 an = abs(n);
                float2 uv = an.y > .65 ? p.xz : (an.x > .74 ? p.zy : p.xy);
                float grain = tex2D(_MainTex,uv*.285).g;
                float scratches = tex2D(_MainTex,uv*1.6).r;
                float time = _Time.y;
                float3 brass = float3(1,.57,.27);
                float3 sea = float3(.28,.92,1);
                float3 c = i.paint;
                float ao = i.finish.y;
                if (i.finish.x > .8)
                {
                    float glow = .94+.06*sin(time*3.1 + p.x);
                    if (p.z > 2.3 && c.b > c.r && abs(p.x) < 2.2)
                        c = lerp(c, float3(1,.32,.073), _Locked);
                    return half4(c * glow * (1.42+.04*grain) * _Power,1);
                }
                if (i.finish.x > .3)
                {
                    // Deep water seen through the circular ports. Light shifts with the angle of view.
                    float d = dot(p.xz,float2(.8,1.3)) + p.y*.51 - dot(view.xz,float2(.3,.44));
                    float beams = pow(saturate(.51+.21*sin(d*7+time*.27)+.29*sin(16*d-time*.34)),4);
                    float mist = tex2D(_MainTex,float2(d,p.y)*.45 + time*.008).g;
                    float haze = smoothstep(.67,3.8,p.y);
                    c = lerp(float3(.003,.026,.057),float3(.025,.55,.72),haze);
                    c += (.15+mist)*(.058+beams*.47)*sea*haze;
                    c += .064*pow(1-saturate(dot(view,n)),3);
                    return half4(c,1);
                }
                float rim = pow(1-saturate(dot(view,n)),3);
                float3 lighting = float3(.21,.32,.38) * (.77 + .24*n.y);
                lighting += Spot(float3(-3.35,2.52,1.14)-p,n,view)*brass*1.68;
                lighting += Spot(float3(3.28,2.62,1.09)-p,n,view)*sea*1.42;
                lighting += Spot(float3(0,2.82,5.15)-p,n,view)*float3(.96,1,.88)*1.57;
                lighting += Spot(float3(0,3.19,2.18)-p,n,view)*float3(1,.84,.57)*1.71;
                lighting += Spot(float3(0,3.51,-1.7)-p,n,view)*float3(.72,.93,1)*1.78;
                lighting += Spot(float3(0,2.2,-4.76)-p,n,view)*sea*1.34;
                lighting += Spot(float3(4.99*sign(p.x),2,-1.78)-p,n,view)*sea*.95;
                if (p.z < -5.3)
                {
                    // The station extends past the dock footprint. Low light leads into the sector.
                    lighting += Spot(float3(0,3.54,-8.07)-p,n,view)*sea*2.85;
                    lighting += Spot(float3(4.17*sign(p.x),2.82,-7.65)-p,n,view)*brass*1.63;
                }
                float wear = .52 + .72*grain + .31*scratches;
                c = (c*lighting*wear+.105*rim*lighting)*ao;
                // Reflected strips on the wet catwalk and soft contact under the furniture.
                if (an.y>.91 && p.y<.075)
                {
                    float reach = smoothstep(.2,2.7,p.z);
                    float edge = smoothstep(1.63,3.85,abs(p.x));
                    c *= .79 - .45*reach*edge;
                    float reflection = pow(saturate(1-abs(abs(p.x)-1.11+.18*(grain-.5))*.86),5);
                    float3 col = p.x<0 ? brass : sea;
                    c += col*reflection*(.025+.32*grain)*pow(saturate(1-view.y),1.5);
                }
                c += .018*sea*saturate(length(i.view)/10);
                float strip = 1 - smoothstep(.06, .69, abs(p.y - (frac(_Shaft) * 5 - 1)));
                return half4(c * _Power + strip * sea * (c*.7 + .075)*ao,1);
            }
            ENDCG
        }
        // Include the deck and bulkheads in the camera depth used by the crew preview.
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
