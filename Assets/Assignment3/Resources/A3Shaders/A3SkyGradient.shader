Shader "A3/SkyGradient"
{
    Properties
    {
        _TopColor ("Zenith", Color) = (0.1,0.1,0.3,1)
        _MidColor ("Mid sky", Color) = (0.35,0.2,0.4,1)
        _HorizonColor ("Horizon and ground", Color) = (1,0.45,0.18,1)
        _HorizonBand ("Band width", Range(0.02,0.5)) = 0.19
        _Cirrus ("High cloud density", 2D) = "black" {}
        _Weather ("Dusk, night, visibility, storm", Vector) = (0,0,1,0)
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
            TEXTURE2D(_Cirrus);
            SAMPLER(sampler_Cirrus);
            CBUFFER_START(UnityPerMaterial)
                float4 _TopColor, _MidColor, _HorizonColor, _Sun, _Weather;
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
                float dusk = _Weather.x, night = _Weather.y, visibility = _Weather.z;
                float facing = saturate(dot(dir, _Sun.xyz));
                float angle2 = 2.0 * (1.0 - facing);
                float haze = smoothstep(0.0, _HorizonBand, h);
                float3 sky = lerp(_MidColor.rgb, _TopColor.rgb, smoothstep(0.10, 0.68, h));
                sky = lerp(_HorizonColor.rgb, sky, haze);

                // Keep the exact fog colour at the skyline. The afterglow peaks just above it.
                float band = smoothstep(0.0, 0.055, h) * (1.0 - smoothstep(0.055, 0.24, h));
                float west = facing * facing;
                sky += visibility * band * (dusk * float3(0.15,0.06,0.035)
                    + night * float3(0.32,0.043,0.015) * (0.16 + 0.84 * west));
                float glow = exp2(-5.0 * angle2) + 0.65 * exp2(-68.0 * angle2);
                float sunLight = _Sun.w * smoothstep(0.0, 0.055, h);
                sky += sunLight * glow * lerp(float3(0.65,0.56,0.42), float3(1.15,0.66,0.28), dusk);

                // Project onto a high layer in world space, shared by both eyes.
                float2 uv = dir.xz / max(0.06, h);
                uv.y += 0.24 * uv.x;
                uv = uv * float2(0.072,0.29) + _Time.y * float2(0.0013,0.0004);
                float veil = SAMPLE_TEXTURE2D(_Cirrus, sampler_Cirrus, uv).r;
                veil *= smoothstep(0.05, 0.22, h) * visibility;
                float3 ice = lerp(float3(0.84,0.88,0.96), float3(0.12,0.09,0.21), night);
                ice += west * dusk * float3(0.35,0.13,0.02);
                sky = lerp(sky, ice, veil * (0.26 + 0.36 * _Weather.w));
                float aa = clamp(fwidth(angle2), 0.000015, 0.00021);
                float disc = 1.0 - smoothstep(0.00027 - aa, 0.00027 + aa, angle2);
                sky += float3(5.0,3.8,2.4) * disc * sunLight * (1.0 - veil * 0.65);

                if (_StarAmount > 0.001)
                {
                    float3 grid = dir * 180.0;
                    float r = length(frac(grid) - 0.5);
                    float star = smoothstep(0.978,1.0,StarHash(floor(grid))) * (1.0 - smoothstep(0.025,0.19,r));
                    sky += star * _StarAmount * smoothstep(0.06,0.28,h) * (1.0 - veil);
                }
                return half4(sky,1);
            }
            ENDHLSL
        }
    }
}
