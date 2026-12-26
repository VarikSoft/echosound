Shader "EchoSound/Observation"
{
    Properties
    {
        _MainTex ("Scuffed steel", 2D) = "gray" {}
        _Wear ("Deposit", 2D) = "gray" {}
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
            sampler2D _MainTex, _Wear, _DockReflection;
            float _DockShadow, _DockPing;
            float2 _DockContact;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; half4 pigment : COLOR; float2 finish : TEXCOORD0; };
            struct F {
                float4 pos : SV_POSITION;
                float3 p : TEXCOORD0;
                float3 n : TEXCOORD1;
                float3 view : TEXCOORD2;
                float2 finish : TEXCOORD3;
                float4 screen : TEXCOORD4;
                half3 paint : COLOR;
            };
            F vert(V v)
            {
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screen = ComputeScreenPos(o.pos);
                o.p = v.vertex.xyz;
                o.n = v.normal;
                o.view = ObjSpaceViewDir(v.vertex);
                o.paint = v.pigment.rgb;
                o.finish = v.finish;
                return o;
            }
            float Spot(float3 delta, float3 n, float3 view)
            {
                float3 l = normalize(delta);
                float spec = pow(saturate(dot(normalize(l+view),n)),32);
                return (.072 + saturate(dot(n,l)) + 1.22*spec) / (1 + dot(delta,delta)*.56);
            }
            float Blip(float2 uv, float2 position, float size)
            {
                float d = length(uv-position)/size;
                return 1.26*exp(-d*d*5)+.73*exp(-d*1.35);
            }
            float3 Sonar(float2 uv, float t)
            {
                float r = length(uv);
                float a = atan2(uv.y,uv.x);
                float phi = frac(a*.159155+t*.218);
                float radial = abs(frac(r*4+.5)-.5);
                float grid = 1-smoothstep(.003,.023,radial);
                grid += .55*(1-smoothstep(.002,.021,abs(frac(a*1.27324+.5)-.5)));
                float pulse = exp(-49*abs(r-_DockPing*1.28));
                float scan = .31*pow(phi,6)+.82*smoothstep(.985,.999,phi);
                float3 screen = float3(.006,.069,.061)+float3(.052,.639,.49)*(.42*grid+scan+.83*pulse);
                // Fixed returns from the wreck and moorings, plus the moving shoals.
                float returns = Blip(uv,float2(-.02,.604),.068);
                returns += Blip(uv,float2(.278,.158),.044)+Blip(uv,float2(-.278,.158),.044);
                returns += Blip(uv,float2(.297+.132*sin(t*.126),.23),.022);
                returns += Blip(uv,float2(-.094+.132*sin(t*.126+.29),.338),.021);
                screen += float3(.61,1,.76)*returns*(.39+.65*phi+pulse);
                float2 d = uv - _DockContact;
                float live = 1-smoothstep(.98,1,length(_DockContact));
                float lock = Blip(uv,_DockContact,.116);
                float ring = 1-smoothstep(.001,.013,abs(length(d)-.121-.059*frac(t*2)));
                screen += float3(1,.238,.063)*live*(lock+ring*.929)*(.84+.16*sin(t*12));
                screen += float3(.28,.91,.73)*(1-smoothstep(.021,.041,r));
                return screen*(.938+.068*cos(uv.y*291));
            }
            half4 frag(F i) : SV_Target
            {
                float3 p = i.p;
                float3 n = normalize(i.n);
                float3 view = normalize(i.view);
                float3 an = abs(n);
                float2 uv = an.y > .65 ? p.xz : (an.x > .74 ? p.zy : p.xy);
                float grain = tex2D(_Wear,uv*.302).g;
                float scale = tex2D(_Wear,uv*.728+float2(.37,.2)).g;
                float scratches = tex2D(_MainTex,uv*1.76).r;
                float t = _Time.y;
                float3 amber = float3(1,.423,.157);
                float3 ice = float3(.36,.74,.91);
                float3 c = i.paint;
                float ao = i.finish.y;
                float dim = 1-_DockShadow*(.36+.037*sin(t*19));
                if (i.finish.x > .8)
                {
                    float glow = .951+.049*sin(t*3.1 + p.x);
                    if (c.b < .5) return half4(c*float3(1.33,.98,.71)*glow,1);
                    return half4(c*glow*dim*1.18,1);
                }
                if (i.finish.x > .3)
                {
                    float2 scope = float2(3.626-p.x,(p.y-1.384)*.8419-(p.z+10.37)*.5396);
                    return half4(Sonar(scope/.688,t),1);
                }
                float rim = pow(1-saturate(dot(view,n)),3);
                float3 q = float3(abs(p.x),p.y,p.z);
                float3 ln = float3(n.x*sign(p.x),n.yz);
                float3 lv = float3(view.x*sign(p.x),view.yz);
                float3 lighting = float3(.162,.207,.25) * (.72 + .33*n.y);
                // Diffuse spill from the ports and overhead work lamps
                lighting += Spot(float3(0,5.9,-10.76)-p,n,view)*ice*2.15;
                lighting += Spot(float3(3.28,1.91,-9.41)-p,n,view)*float3(.24,.91,.86)*.81;
                lighting += Spot(float3(4.385,4.76,-11.78)-q,ln,lv)*ice*2.7;
                lighting += Spot(float3(6.84,3.8,-9.972)-q,ln,lv)*ice*2.54;
                lighting += Spot(float3(1.8,8.52,-.72)-q,ln,lv)*ice*3.91;
                lighting += Spot(float3(0,3.1,1.978)-p,n,view)*float3(.96,.895,.768)*1.99;
                lighting += Spot(float3(9.113,2.77,-1.7)-q,ln,lv)*float3(1,.91,.73)*2.12;
                lighting += Spot(float3(8.46,3.42,-1.7)-q,ln,lv)*(p.x>0?amber:ice)*1.46;
                lighting += Spot(float3(9.26,3.72,-6.4)-q,ln,lv)*ice*2.35;
                lighting += Spot(float3(2.16,.52,-6.63)-q,ln,lv)*amber*.58;
                lighting *= dim;
                lighting += Spot(float3(5.36,1.841,-7.49)-q,ln,lv)*amber*2.22;
                lighting += Spot(float3(5.12,2.56,-12.22)-q,ln,lv)*amber*1.95;
                lighting += Spot(float3(2.346,1.724,2.43)-q,ln,lv)*amber*1.83;
                lighting += Spot(float3(7.21,4.96,-.64)-q,ln,lv)*amber*2.32;
                lighting += Spot(float3(2.16,.428,-2.36)-q,ln,lv)*amber*.51;
                float corrosion = saturate(4*(.496-grain)+1.93*(.46-scale));
                float wear = clamp(1.05+1.25*(grain-.55)+.84*(scale-.55)+1.54*(scratches-.19),.2,1.37);
                c *= lerp(1, float3(1.07,.75,.49),corrosion*.73);
                c = (c*lighting*wear+.12*rim*lighting)*ao;
                if (an.y>.91 && p.y<.075)
                {
                    float2 screen = i.screen.xy/i.screen.w;
                    float puddle = smoothstep(.41,.638,grain);
                    screen += float2(grain-.535,scale-.55)*float2(.018,.056);
                    float3 mirror = tex2Dlod(_DockReflection,float4(screen,0,1.75+2.3*puddle)).rgb;
                    float wet = pow(1-saturate(view.y),1.44);
                    float contact = saturate(min(length(q.xz-float2(5.36,-8.51))-.62,8.91-q.x));
                    c *= .59*(.53+.47*contact);
                    c += mirror*(.124+wet*.564)*(.94-.41*puddle)*ao*contact;
                }
                float dist = length(i.view);
                // Low warm haze around the armoured lamps and mist under the trusses.
                float3 lamp = q-float3(5.36,1.8,-7.605);
                float3 farLamp = q-float3(5.176,2.7,-12.53);
                c += amber*(.097*exp(-dot(lamp,lamp))+.107*exp(-dot(farLamp,farLamp)));
                c += ice*(.051+.095*smoothstep(3,10,p.y))*saturate((dist-2)/14);
                return half4(c,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
