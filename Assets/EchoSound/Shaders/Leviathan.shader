Shader "EchoSound/Leviathan"
{
    Properties { _MainTex ("Skin relief", 2D) = "gray" {} }
    SubShader
    {
        Tags { "Queue"="Geometry+499" "RenderType"="Opaque" }
        Stencil { Ref 4 ReadMask 4 Comp Equal }
        Cull Off

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float _Emergence, _DockImpact, _DockVeil;
        float4 _DockStrike;
        struct V { float4 vertex : POSITION; float3 normal : NORMAL; half4 paint : COLOR; float2 finish : TEXCOORD0; };
        struct F {
            float4 pos : SV_POSITION;
            float3 p : TEXCOORD0;
            float3 n : TEXCOORD1;
            float3 view : TEXCOORD2;
            float2 finish : TEXCOORD3;
            half4 paint : COLOR;
        };

        F vert(V v)
        {
            F o;
            float3 p = v.vertex.xyz;
            o.p = p;
            float t = _Time.y;
            float wing = smoothstep(4,20,abs(p.x))*smoothstep(3,10,-p.z);
            p.z += wing*(3.28*sin(t*1.23-.18*abs(p.x))-2.8*_DockImpact);
            p.y += wing*2.39*sin(t*1.29+.171*abs(p.x));
            float chest = smoothstep(2.4,6.8,-p.y)*smoothstep(1,4,-p.z);
            p.x *= 1+.028*chest*sin(t*2.27);
            p.y += chest*.31*sin(t*2.27-.127*p.x);
            if (v.finish.x > 1.5 && v.finish.x < 21)
            {
                // Finish.x selects a distinct current per limb. The root and
                // cups share the limb's arc coordinate, so they cannot detach.
                float seed = v.finish.x;
                float u = v.finish.y;
                float freedom = smoothstep(.057,.91,u);
                float ripple = 2.71*t - 6.7*u + seed*2.41;
                float recoil = sin(_DockStrike.w*7.31-3.1*u)*exp(-1.59*_DockStrike.w);
                float swing = recoil*_Emergence;
                p.x += freedom*(.71*sin(ripple)+.35*sin(.54*ripple+seed)+.72*swing*cos(seed));
                p.y += freedom*(.71*cos(.869*ripple)+.41*sin(t+seed)+.92*swing);
                p.z += freedom*(.55*cos(ripple)-.93*_DockImpact+.49*swing);
            }
            // A second bite loads the jaw hinge. All rows of teeth, flesh and
            // throat follow the same gradient so the hooks stay in their sockets.
            float age = _DockStrike.w;
            float jaw = smoothstep(.3,3.8,-p.y)*smoothstep(1.11,2.38,p.z);
            float snap = smoothstep(.106,.262,age)*(1-smoothstep(.262,.363,age));
            p.y += jaw*(1.19*snap-.39*_DockImpact-.42*sin(age*12.18)*exp(-age*1.2));
            if (v.finish.x>1.5 && v.finish.x<21)
            {
                float reach = smoothstep(.01,.21,v.finish.y);
                p.x += (2*smoothstep(-.4,.4,p.x)-1)*reach*(.95*_DockImpact + .41*sin(age*6.2));
                p.z -= reach*.86;
            }
            o.pos = UnityObjectToClipPos(float4(p,1));
            o.view = ObjSpaceViewDir(float4(p,1));
            o.n = v.normal;
            o.finish = v.finish;
            o.paint = v.paint;
            return o;
        }

        half4 depthOnly(F i) : SV_Target { return 0; }

        half4 frag(F i) : SV_Target
        {
            float3 view = normalize(i.view);
            float3 n = normalize(i.n);
            if (dot(n,view) < 0) n = -n;
            float3 p = i.p;
            float3 axis = abs(n);
            axis *= axis;
            axis *= axis;
            axis /= max(.001,axis.x+axis.y+axis.z);
            // Rock salt, fine folds and pinprick wet highlights. Object-space
            // sampling keeps the pattern fixed as the skull turns.
            float3 bark = tex2D(_MainTex,p.yz*.49).rgb*axis.x
                        + tex2D(_MainTex,p.xz*.49).rgb*axis.y
                        + tex2D(_MainTex,p.xy*.49).rgb*axis.z;
            float2 uv = p.xy+p.z*float2(.742,.483);
            float grain = tex2D(_MainTex,uv*2.49+.174*bark.rg).g;
            float salt = tex2D(_MainTex,uv*.126).g;
            float pits = tex2D(_MainTex,uv*6.37).g;
            // Fine annular creases tighten where a tentacle bends. A warped
            // object-space pattern breaks up the contact between larger folds.
            float folds = i.finish.x > 1.5 ? i.finish.y*487 + 6*bark.g + 1.21*grain :
                          (p.x*.41+p.y+p.z*.19)*27 + 8.31*bark.r + salt*9.3;
            float furrow = pow(.5+.5*cos(folds),4)*saturate(1.33-abs(fwidth(folds))*.41);
            float coarse = tex2D(_MainTex,uv*.83+float2(.26,.64)).r;
            float2 ridge = tex2D(_MainTex,uv*float2(1.59,.38)+.27*bark.rg).rg;
            n = normalize(n+1.31*float3(ridge.x-grain, pits-bark.y, grain-ridge.y)
                      + float3(bark.r-.245, .141*sin(folds)*furrow, .5*(coarse-salt)));
            float3 key = normalize(float3(-.64,.73,.58));
            float3 fill = normalize(float3(.68,.53,-.42));
            float facing = saturate(dot(view,n));
            float rim = pow(1-facing,2.4);
            float wet = pow(saturate(dot(n,normalize(key+view))),33);
            float sheen = pow(saturate(dot(n,normalize(fill+view))),19);
            float ao = i.paint.a;
            float3 blue = float3(.46,.812,.94);
            float3 hide = lerp(float3(.068,.086,.084),float3(.258,.301,.268),saturate(2.73*(salt+.67*grain-.31)));
            if (i.paint.r > i.paint.g) hide *= float3(1.39,.86,.77);
            float fleck = clamp(.04+1.39*bark.g+1.23*grain+.69*pits+.37*coarse,.15,1.61)*(1-.32*furrow);
            float3 c = hide*(.079+.731*saturate(dot(n,key)))*fleck;
            c += blue*(.262*wet+.256*sheen+.321*rim*saturate(dot(n,fill)+.23))*(.09+2.57*grain);
            c += float3(.051,.025,.014)*saturate(-n.y+.1)*saturate(.17+n.x);
            c *= (.047+.953*ao*ao)*(.38+.62*smoothstep(-3,2,p.z))*(.35+.74*_Emergence+.21*_DockImpact);
            float tag = i.finish.x;
            if (tag>20.5)
            {
                float flesh = .19 + .51*saturate(dot(n,key)) + .23*grain;
                float enamel = .31+.56*saturate(dot(n,key))+.36*sheen;
                if (tag<21.5) c = float3(.064,.013,.012)*ao*ao;
                else if (tag<22.5) c = float3(.329,.119,.078)*flesh*fleck*ao;
                else if (tag<23.5) c = float3(.737,.713,.611)*enamel*lerp(.56,1,smoothstep(.08,.58,i.finish.y))*(.19+.81*ao);
                else c = float3(.59,.65,.63)*(.26+.59*wet+.25*rim);
                c += blue*(.47*wet+.18*sheen)*ao;
                c *= .2+.8*_Emergence;
            }
            if (abs(tag-1)<.1)
            {
                float2 eye = float2(abs(p.x)-1.218,p.y-.51);
                eye.y -= .21*eye.x;
                eye.x += .054 + .044 * sign(p.x)*sin(8*_DockStrike.w);
                eye.y += .059;
                float r = length(eye*float2(4.6,5.51));
                float a = atan2(eye.y,eye.x+.00001);
                float fibre = .62+.23*sin(a*37+grain*21)+.16*sin(a*17);
                float pupil = smoothstep(.55,.704,r);
                c = float3(.398,.46,.39)*(.41+.51*fibre)*pupil*(1-smoothstep(.58,1.53,r));
                c += float3(.8,.96,.93)*exp(-2270*dot(eye-.051,eye-.051));
                c *= _Emergence;
            }
            float distance = length(i.view);
            float fog = smoothstep(7,38,distance);
            float3 murk = float3(.004,.012,.014)+blue*.021*smoothstep(-2,14,p.y);
            // Water and wreck are already rendered. Blend only the nearest skin
            // surface into them, even where many coils overlap in silhouette.
            float visibility = _DockVeil*(1-smoothstep(18,44,distance));
            return half4(lerp(c,murk,fog),visibility);
        }
        ENDCG

        Pass
        {
            Name "NEAREST_SKIN"
            ColorMask 0
            ZWrite On
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment depthOnly
            ENDCG
        }
        Pass
        {
            Name "WATER_ATTENUATION"
            ZWrite Off
            ZTest Equal
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            ENDCG
        }
    }
}
