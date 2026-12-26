Shader "Hidden/EchoSound/Dock Lens"
{
    Properties { _MainTex ("Source", 2D) = "black" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex, _Halo;
        float4 _MainTex_TexelSize;
        float _Spread, _DockImpact;
        half4 Filter(v2f_img i) : SV_Target
        {
            float2 d = _MainTex_TexelSize.xy*_Spread;
            half3 c = tex2D(_MainTex,i.uv).rgb*.25;
            c += .1875*(tex2D(_MainTex,i.uv+d).rgb+tex2D(_MainTex,i.uv-d).rgb+
                        tex2D(_MainTex,i.uv+float2(d.x,-d.y)).rgb+tex2D(_MainTex,i.uv-float2(d.x,-d.y)).rgb);
            return half4(c,1);
        }
        half4 Bright(v2f_img i) : SV_Target
        {
            half3 c = Filter(i).rgb;
            return half4(c*smoothstep(.32,.85,max(c.r,max(c.b,c.g))),1);
        }
        half4 Composite(v2f_img i) : SV_Target
        {
            float2 wobble = float2(sin(_Time.y*91), cos(_Time.y*124));
            float2 uv = .5 + (i.uv-.5)*(1-.229*_DockImpact) + _DockImpact*float2(.018,.034)*wobble;
            uv = saturate(uv);
            float2 p = uv*2-1;
            float vignette = 1-.218*dot(p,p);
            float noise = frac(52.982*frac(dot(i.pos.xy+frac(_Time.y)*61,float2(.06711056,.00583715))));
            half3 c = tex2D(_MainTex,uv).rgb + tex2D(_Halo,uv).rgb*.77;
            float2 shear = (uv-.5)*_DockImpact*.012;
            c.r += _DockImpact*(tex2D(_MainTex,uv+shear).r - c.r);
            c.b += _DockImpact*(tex2D(_MainTex,uv-shear).b - c.b);
            c = c*vignette*(1+.32*_DockImpact) + .011*(noise-.5);
            return half4(c,1);
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Bright
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Filter
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Composite
            ENDCG
        }
    }
}
