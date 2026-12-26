Shader "EchoSound/Pressure Glass"
{
    Properties { _MainTex ("Salt", 2D) = "gray" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Stencil { Ref 4 ReadMask 4 Comp Equal }
            Blend One One
            ZTest Always
            ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _DockImpact;
            float4 _DockStrike;
            struct V { float4 vertex : POSITION; float3 normal : NORMAL; };
            struct F { float4 pos : SV_POSITION; float3 ray : TEXCOORD0; float3 p : TEXCOORD1; float3 n : TEXCOORD2; };
            F vert(V v)
            {
                F o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.ray = -ObjSpaceViewDir(v.vertex);
                o.p = v.vertex.xyz;
                o.n = v.normal;
                return o;
            }
            float Snow(float2 p, float t)
            {
                p.y += t;
                p.x += .27*sin(p.y*.375+t) + t*.35;
                float2 cell = floor(p);
                float2 id = frac(sin(float2(dot(cell,float2(25.1,83.5)),dot(cell,float2(93.7,17.2))))*14531.1);
                float2 d = frac(p) - (.18 + .64*id);
                return (1-smoothstep(.001,.004+.007*id.x,dot(d,d))) * pow(id.y,6);
            }
            half4 frag(F i) : SV_Target
            {
                float t = _Time.y;
                float3 d = normalize(i.ray);
                float3 p = i.p+d*2.6;
                float2 q = float2(atan2(p.x,-p.z)*12,p.y);
                float column = saturate(.15+.72*smoothstep(-1,10,i.p.y));
                float drift = Snow(q*2.6,t*.33) + .64*Snow(q*5.8+d.xy*4,t*.54);
                float2 pane = float2(i.p.x-sign(i.p.x)*i.p.z*.29,i.p.y);
                float salt = tex2D(_MainTex,pane*.43).r;
                float sheen = pow(1-saturate(dot(-d,normalize(i.n))),4);
                float ray = tex2D(_MainTex,float2(q.x*.215+q.y*.06+t*.012,q.y*.021)).g;
                float glint = (.003+.032*sheen+.021*column*column)*(.5+salt*salt*3+ray);
                float2 offset = pane*float2(2.9,.18) + float2(.015*salt,.013*t);
                float streaks = pow(saturate(3*(tex2D(_MainTex,offset).g-.256)),3);
                glint += (.06+.14*sheen)*streaks + .062*saturate(5*(salt-.474));
                // Shock travelling across the pane, followed by turbulent bubbles.
                float3 from = i.p - _DockStrike.xyz;
                float r = length(from);
                float age = _DockStrike.w;
                float shock = exp(-5*abs(r-age*18+.98*salt+.47*ray))*_DockImpact;
                float angle = atan2(from.y,from.x+from.z*.43+.001);
                float spoke = frac(angle*1.59155+.07*sin(5*r+angle*4)+.39*salt);
                float fracture = (1-smoothstep(.003,.029,abs(spoke-.5)))
                    * smoothstep(.004,.045,age) * saturate(1-age*1.11)
                    * saturate(1-r*.37)*saturate(age*59-r);
                float2 foam = q + normalize(from.xy + .001)*min(3,age*2.7);
                float burst = Snow(foam*7.31,age*7) + .67*Snow(foam*12.7,age*9);
                float wash = saturate(1-age*.79)*saturate(age*36)*exp(-r*.21);
                float spray = wash*(burst*.695 + .079*streaks + .061*ray);
                return half4((glint + drift*.21 + .176*shock + spray + fracture*.46)*float3(.56,.82,.87),0);
            }
            ENDCG
        }
    }
}
