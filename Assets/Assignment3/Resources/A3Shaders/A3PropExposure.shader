Shader "A3/PropExposure"
{
    Properties { _Exposure ("Sweep, temporal average, light, opacity", Vector) = (1,1,1,0.1) }
    SubShader
    {
        Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Exposure;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half oblique : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.uv = v.uv;
                // The pitched blade presents more of its chord to a side view.
                float3 eye = GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(float3(0,0,0)));
                o.oblique = 1.0 - abs(dot(eye, TransformObjectToWorldDir(float3(0,0,1))));
                return o;
            }
            // Overlap of shutter interval and projected blade chord in half turns.
            float overlap(float d, float sweep, float chord)
            {
                return clamp(0.5 * (sweep + chord) - d, 0.0, min(sweep, chord));
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r = 0.1 + i.uv.y * 0.9;
                float sweep = max(_Exposure.x, 0.001);
                float d = abs(frac(i.uv.x * 2.0 - 0.5 * sweep) - 0.5);
                float chord = lerp(0.058, 0.034, smoothstep(0.5,1.0,r)) / r;
                float sampleAlpha = (overlap(d,sweep,chord) + overlap(1.0-d,sweep,chord)) / sweep;
                float alpha = lerp(sampleAlpha, chord * (_Exposure.w * 12.0), _Exposure.y);
                float aa = max(fwidth(r), 0.012);
                float tip = smoothstep(0.91-aa,0.91+aa,r);
                float edge = 1.0 - smoothstep(0.985-aa,1.0,r);
                half3 colour = lerp(half3(0.20,0.215,0.24), half3(0.98,0.61,0.075),tip);
                alpha *= 1.0 + 1.75 * i.oblique * _Exposure.y;
                return half4(colour * (0.055 + 0.945 * _Exposure.z), saturate(alpha * edge));
            }
            ENDHLSL
        }
    }
}
