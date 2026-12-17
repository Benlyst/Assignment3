Shader "A3/PlaneGlass"
{
    Properties
    {
        _Tint ("Smoke RGB and base opacity", Vector) = (0.04, 0.05, 0.06, 0.78)
        _GlossPower ("Highlight exponent", Range(16, 512)) = 192
        _Glint ("Highlight strength", Range(0, 2)) = 0.65
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float _GlossPower;
                float _Glint;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 n = normalize(input.normalWS);
                float3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float3 r = reflect(-v, n);
                half4 encoded = SAMPLE_TEXTURECUBE_LOD(unity_SpecCube0, samplerunity_SpecCube0, r, 0);
                half3 sky = DecodeHDREnvironment(encoded, unity_SpecCube0_HDR);
                float f = pow(1.0 - saturate(dot(n, v)), 3.0) * 0.9 + 0.08;
                Light sun = GetMainLight();
                float spec = pow(saturate(dot(r, sun.direction)), _GlossPower);
                half3 rgb = lerp(_Tint.rgb, sky, f) + sun.color * (spec * _Glint * saturate(dot(n, sun.direction)));
                return half4(MixFog(rgb, input.fog), lerp(_Tint.a, 1.0, f));
            }
            ENDHLSL
        }
    }
}
