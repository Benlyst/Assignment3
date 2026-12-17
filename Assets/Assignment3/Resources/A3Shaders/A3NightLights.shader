Shader "A3/NightLights"
{
    Properties
    {
        [HDR] _EmissionColor ("Light", Color) = (0,0,0,1)
        _MainTex ("Falloff", 2D) = "white" {}
        _Size ("Width in world units", Float) = 1
        _DistanceScale ("Aircraft distance scaling", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "DisableBatching"="True" }
        Cull Off ZWrite Off Blend One One ColorMask RGB
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _EmissionColor;
                float _Size, _DistanceScale;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float fade : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 pos = TransformWorldToView(TransformObjectToWorld(v.positionOS));
                float d = length(pos);
                float scale = lerp(1.0,clamp(d / 26.4,0.5,2.0),_DistanceScale);
                pos.xy += (v.uv - 0.5) * _Size * scale;
                o.positionCS = mul(UNITY_MATRIX_P,float4(pos,1.0));
                o.uv = v.uv;
                // WeatherSystem uses linear fog. Additive lights fade to black.
                float fog = unity_FogParams.z < 0.0 ? saturate(d * unity_FogParams.z + unity_FogParams.w) : 1.0;
                o.fade = fog * (1.0 - smoothstep(1500.0,2400.0,d));
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half falloff = SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).r;
                return half4(_EmissionColor.rgb * (falloff * i.fade),0);
            }
            ENDHLSL
        }
    }
}
