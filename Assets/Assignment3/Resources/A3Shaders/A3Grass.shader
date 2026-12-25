Shader "A3/Grass"
{
    Properties
    {
        [MainTexture][NoScaleOffset] _MainTex ("Source meadow atlas", 2D) = "white" {}
        _TuftHeight ("Height", Float) = 0.7
        _GrassRadius ("Radius", Float) = 330
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _TuftHeight;
                float _GrassRadius;
                float4 _A3Wind;
            CBUFFER_END
            float4 _A3Downwash;      // rotor wash centre (xyz) and radius (w), set by R44Downwash
            float _A3DownwashK;      // 0..1 strength
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 colour : TEXCOORD0;
                half fog : TEXCOORD1;
                float2 uv : TEXCOORD2;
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
                float h = max(0, input.positionOS.y);
                output.uv = input.uv;
                float3 local = input.positionOS;
                local.y *= _TuftHeight;
                float3 pos = TransformObjectToWorld(local);
                float speed = length(_A3Wind.xz);
                float2 direction = _A3Wind.xz / max(speed, 0.01);
                float wave = sin(dot(root.xz, float2(0.19,0.13)) + tint
                               - _Time.y * (1.7 + speed * 0.045));
                float bend = saturate((speed + 0.4 * _A3Wind.w) / 32.0);
                pos.xz += direction * (0.21 + 0.17 * wave) * bend * h * _TuftHeight;
                // helicopter downwash: blades lie down away from the rotor and flutter fast
                float2 away = root.xz - _A3Downwash.xz;
                float awayD = length(away);
                float wash = _A3DownwashK * saturate(1 - awayD / max(_A3Downwash.w, 0.01)) * step(abs(root.y - _A3Downwash.y), 30);
                float flutter = sin(_Time.y * 34 + tint * 6.283 + awayD * 0.8);
                pos.xz += (away / max(awayD, 0.05)) * wash * (0.60 + 0.22 * flutter) * h * _TuftHeight;
                pos.y -= wash * (0.35 + 0.1 * flutter) * h * _TuftHeight;
                float edge = smoothstep(0, 48, _GrassRadius - distance(root.xz, _WorldSpaceCameraPos.xz));
                pos = lerp(root, pos, edge * saturate(_TuftHeight * 2.0));
                output.positionCS = TransformWorldToHClip(pos);
                output.fog = ComputeFogFactor(output.positionCS.z);
                Light sun = GetMainLight();
                half3 ambient = max(0, half3(unity_SHAr.w, unity_SHAg.w, unity_SHAb.w));
                half3 light = ambient + sun.color * (0.16h + 0.32h * saturate(sun.direction.y));
                // Dark, closely packed roots and sunlit yellow-green tips.
                output.colour = light * lerp(half3(0.33,0.47,0.28), half3(1.22,1.52,0.96),h)
                              * lerp(0.82,1.16,tint);
                // light through the blades when you look towards the sun
                half through = saturate(dot(normalize(pos - GetCameraPositionWS()), sun.direction)); through *= through; through *= through;
                output.colour += sun.color * half3(0.30h, 0.38h, 0.08h) * through * h;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 blades = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                clip(blades.a - 0.42h);
                return half4(MixFog(input.colour * blades.rgb, input.fog), 1);
            }
            ENDHLSL
        }
    }
}
