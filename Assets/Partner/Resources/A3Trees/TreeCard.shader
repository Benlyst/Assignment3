Shader "A3/TreeCard"
{
    Properties { _BaseMap ("Tree views", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 lightFog : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(i.positionOS);
                o.uv = i.uv;
                // Colour is stable for each tree across frames and both eyes.
                float3 root = TransformObjectToWorld(float3(0,0,0));
                half variation = 0.82h + 0.3h * frac(dot(root.xz, float2(0.157,0.313)));
                half3 ambient = max(0, half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w));
                o.lightFog.rgb = (ambient * 1.25h + _MainLightColor.rgb * 0.43h) * variation;
                // Leaves let light through: crowns between you and the sun glow yellow-green.
                float3 seen = normalize(root + float3(0, i.positionOS.y, 0) - GetCameraPositionWS());
                half through = saturate(dot(seen, _MainLightPosition.xyz)); through *= through; through *= through;
                o.lightFog.rgb += _MainLightColor.rgb * half3(0.34h, 0.40h, 0.10h) * through * variation;
                o.lightFog.a = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(c.a - 0.4h);
                return half4(MixFog(c.rgb * i.lightFog.rgb, i.lightFog.a), 1);
            }
            ENDHLSL
        }
    }
}
