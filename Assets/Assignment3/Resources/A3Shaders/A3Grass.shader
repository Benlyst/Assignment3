Shader "A3/Grass"
{
    Properties
    {
        _TuftHeight ("Height", Float) = 0.7
        _GrassRadius ("Radius", Float) = 330
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _TuftHeight;
                float _GrassRadius;
            CBUFFER_END
            float4 _A3Wind;

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 colour : TEXCOORD0;
                half fog : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 root = TransformObjectToWorld(float3(0,0,0));
                float2 hash = frac(root.xz * float2(0.1031, 0.11369));
                hash += dot(hash, hash.yx + 19.19);
                float tint = frac(hash.x * hash.y);
                float h = input.positionOS.y;
                float3 local = input.positionOS;
                local.y *= _TuftHeight;
                float3 pos = TransformObjectToWorld(local);
                float speed = length(_A3Wind.xz);
                float2 direction = _A3Wind.xz / max(speed, 0.01);
                float wave = sin(dot(root.xz, float2(0.19, 0.13)) + tint * 0.6
                               - _Time.y * (1.7 + speed * 0.045));
                float bend = saturate((speed + 0.4 * _A3Wind.w) / 45.0);
                pos.xz += direction * (0.23 + 0.17 * wave) * bend * h * h * _TuftHeight;
                float edge = saturate((_GrassRadius - distance(root.xz, _WorldSpaceCameraPos.xz)) / 15.0);
                pos = lerp(root, pos, edge);
                output.positionCS = TransformWorldToHClip(pos);
                output.fog = ComputeFogFactor(output.positionCS.z);
                half3 green = lerp(half3(0.035, 0.09, 0.015), half3(0.24, 0.44, 0.085), h);
                green *= lerp(0.78, 1.18, tint);
                Light sun = GetMainLight();
                half3 normalWS = normalize(half3((input.positionOS.xz * 2.0), 1.0).xzy);
                half diffuse = saturate(dot(normalWS, sun.direction));
                output.colour = green * (EvaluateAmbientProbeSRGB(normalWS) + sun.color * diffuse);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return half4(MixFog(input.colour, input.fog), 1);
            }
            ENDHLSL
        }
    }
}
