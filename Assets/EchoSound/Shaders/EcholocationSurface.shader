Shader "EchoSound/EcholocationSurface"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Color Tint", Color) = (1,1,1,1)
        _Emission ("Emission Intensity", Range(0,2)) = 0.5
        _AcousticSurfaceResponse ("Acoustic reflection / persistence", Vector) = (1,1,0,0)
        _TextureDetail ("World texture detail", Range(0,1)) = 0
        _MetersPerTile ("Metres per tile", Float) = 2
        [Toggle] _UseMeshUV ("Use model UVs for detail", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "EcholocationCommon.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST, _Color;
            float _Emission, _TextureDetail, _MetersPerTile, _UseMeshUV;
            float _RoomInspection;
            float4 _AcousticSurfaceResponse;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float3 normal:NORMAL; };
            struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; float3 normal:TEXCOORD2; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv,_MainTex);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }
            half4 frag(v2f i):SV_Target
            {
                float3 normal = normalize(i.normal), echo;
                float3 baseColor = tex2D(_MainTex,i.uv).rgb * _Color.rgb;
                float materialDetail = 0.55 + dot(baseColor, float3(0.2126,0.7152,0.0722)) * 0.45;
                float3 textureTint = 1;
                if (_TextureDetail > 0)
                {
                    float3 grain = tex2D(_MainTex, i.uv).rgb;
                    if (_UseMeshUV < .5)
                    {
                        float3 weights = pow(abs(normal), 8);
                        weights /= max(.001, weights.x + weights.y + weights.z);
                        float3 uv = i.world / max(.1, _MetersPerTile);
                        grain = tex2D(_MainTex, uv.zy).rgb * weights.x
                            + tex2D(_MainTex, uv.xz).rgb * weights.y + tex2D(_MainTex, uv.xy).rgb * weights.z;
                    }
                    materialDetail = lerp(materialDetail, .19 + 1.22 * sqrt(dot(grain,float3(.2126,.7152,.0722))),_TextureDetail);
                    textureTint = lerp(float3(1,1,1), lerp(.6,1.3,saturate(sqrt(grain) * 1.6)) * _Color.rgb,
                        _TextureDetail * .65);
                }
                if (_RoomInspection > .5)
                {
                    float diffuse = .74 + .26 * dot(normal, normalize(float3(-.6,.89,-.34)));
                    float3 paint = _Color.rgb * (.18 + .44 * materialDetail);
                    return half4(lerp(paint, baseColor, _UseMeshUV) * diffuse, 1);
                }
                float3 contact;
                EvaluateEchoResponse(i.world,normal,_AcousticSurfaceResponse.xy,echo,contact);
                float grid = EchoGrid(i.world,normal);
                float fresnel = EchoFresnel(i.world,normal);
                float corners = saturate(length(fwidth(normal)) * 2);
                float3 result = echo * (materialDetail * _EchoSurfaceTint + fresnel * _EchoFresnelIntensity
                    + corners * _EchoEdgeIntensity + grid * _EchoGridIntensity) * EchoFloorVisibility(i.world,normal);
                result += contact * (0.1+corners*2.5+fresnel*0.65) * lerp(1,0.08,EchoFloorMask(i.world,normal));
                result *= textureTint * lerp(1, materialDetail, _TextureDetail);
                result = EchoMaterialCue(result,i.world,normal,_AcousticSurfaceResponse);
                result *= EchoCeilingVisibility(i.world,normal);
                result *= _Emission * 2;
                return half4(1 - exp(-result * 1.6),1);
            }
            ENDCG
        }
        // Needed by camera depth and depth-normal textures.
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
    FallBack "Diffuse"
}
