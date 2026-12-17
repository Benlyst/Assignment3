Shader "A3/SkyGradient"
{
    Properties
    {
        _TopColor ("Zenith", Color) = (0.1,0.1,0.3,1)
        _MidColor ("Mid sky", Color) = (0.35,0.2,0.4,1)
        _HorizonColor ("Horizon and ground", Color) = (1,0.45,0.18,1)
        _HorizonBand ("Band width", Range(0.02,0.5)) = 0.19
        _StarAmount ("Stars", Range(0,1)) = 0
        _Sun ("Sun direction and brightness", Vector) = (0,1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _TopColor, _MidColor, _HorizonColor, _Sun;
                float _HorizonBand, _StarAmount;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 ray : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.ray = v.positionOS;
                return o;
            }
            float StarHash(float3 p)
            {
                p = frac(p * float3(0.1031,0.1030,0.0973));
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.ray);
                float h = saturate(dir.y);
                float3 sky = lerp(_MidColor.rgb, _TopColor.rgb, smoothstep(0.09,0.82,h));
                sky = lerp(_HorizonColor.rgb, sky, smoothstep(0.0,_HorizonBand,h));
                float angle2 = max(0.0, 2.0 - 2.0 * dot(dir,_Sun.xyz));
                float sun = 5.0 * (1.0 - smoothstep(0.00032,0.00045,angle2)) + 0.8 * exp(-90.0 * angle2);
                sky += float3(1,0.55,0.22) * sun * _Sun.w * smoothstep(0.0,0.08,h);
                // Sample a sphere through a sparse 3D grid to avoid skybox seams.
                float3 grid = dir * 180.0;
                float r = length(frac(grid) - 0.5);
                float star = smoothstep(0.978,1.0,StarHash(floor(grid))) * (1.0 - smoothstep(0.025,0.19,r));
                sky += star * _StarAmount * smoothstep(0.06,0.28,h);
                return half4(sky,1);
            }
            ENDHLSL
        }
    }
}
