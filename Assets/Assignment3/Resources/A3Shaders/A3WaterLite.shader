// Water for the Quest: one pass, no textures, no depth or colour copy of the screen. Colour from the depth stored in the
// mesh (uv.x, uv.y = share of swamp), three travelling waves for the light, sky in the reflection, a thin foam edge.
Shader "A3/WaterLite"
{
    Properties
    {
        _ShallowColor ("Shallow", Color) = (0.10, 0.30, 0.32, 1)
        _DeepColor ("Deep", Color) = (0.015, 0.085, 0.13, 1)
        _FoamColor ("Foam", Color) = (0.85, 0.9, 0.92, 1)
        _Smoothness ("Smoothness", Range(0,1)) = 0.9
        [NoScaleOffset][Normal] _NormalMap ("Ripples", 2D) = "bump" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor, _DeepColor, _FoamColor;
                half _Smoothness;
            CBUFFER_END
            float4 _A3Sea;
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            struct A { float3 p : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; half2 uv : TEXCOORD1; half fog : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i)
            {
                UNITY_SETUP_INSTANCE_ID(i); V o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.ws = TransformObjectToWorld(i.p); o.cs = TransformWorldToHClip(o.ws); o.uv = i.uv; o.fog = ComputeFogFactor(o.cs.z); return o;
            }
            half4 Frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float dist = distance(i.ws, GetCameraPositionWS()); half murk = saturate(i.uv.y);
                float t = _Time.y; float2 p = i.ws.xz;
                half3 w = half3(cos(dot(p, float2(0.31, 0.17)) + t * 1.5 + sin(p.y * 0.05) * 2.0), cos(dot(p, float2(-0.52, 0.61)) + t * 2.1), cos(dot(p, float2(1.15, 0.72)) + t * 3.0 + sin(p.x * 0.11)));
                half calm = saturate(1.0 - dist / 1400.0) * (1.0 - 0.85 * murk);
                half3 n = normalize(half3((w.x * 0.016 + w.z * 0.010) * calm, 1.0, (w.y * 0.017 + w.x * 0.007) * calm));
                // two sizes of ripples drifting across each other
                half3 r1 = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, p * 0.035 + t * float2(0.012, 0.007))) + UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, p.yx * 0.011 - t * float2(0.004, 0.006)));
                n = normalize(n + half3(r1.x, 0, r1.y) * 0.24 * (1.0 - 0.6 * murk) * saturate(1.3 - dist / 2600.0));
                half3 v = GetWorldSpaceNormalizeViewDir(i.ws);
                Light sun = GetMainLight();
                half3 body = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(i.uv.x * 0.22));
                // sunlight focused on the bottom: bright moving lines, only where it is shallow and close
                half net = 1.0 - saturate(abs(r1.x + r1.y) * 2.6); net *= net;
                body += net * exp2(-max(i.uv.x, 0.0) * 0.7) * saturate(1.0 - dist / 260.0) * half3(0.34, 0.50, 0.40) * saturate(sun.direction.y * 2.0);
                body = lerp(body, half3(0.030, 0.036, 0.016), murk * 0.9);
                half fres = pow(1.0 - saturate(dot(n, v)), 4.0);
                half3 amb = SampleSH(half3(0, 1, 0));
                half3 c = body * (amb + sun.color * 0.55) + lerp(amb, unity_FogColor.rgb, 0.5) * fres * (0.75 - 0.4 * murk);
                half3 h = normalize(sun.direction + v);
                c += sun.color * pow(saturate(dot(n, h)), 180.0) * 1.4 * (1.0 - murk);
                half edge = saturate(1.0 - i.uv.x * (1.1 + 1.6 * r1.x + 0.12 * w.y)) * step(0.0, i.uv.x) * (1.0 - murk) * saturate(1.0 - dist / 1200.0);
                c = lerp(c, _FoamColor.rgb * (amb + sun.color * 0.6), edge * 0.7);
                return half4(MixFog(c, i.fog), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor, _DeepColor, _FoamColor;
                half _Smoothness;
            CBUFFER_END
            struct A { float3 p : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 cs : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A i) { UNITY_SETUP_INSTANCE_ID(i); V o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.cs = TransformObjectToHClip(i.p); return o; }
            half4 Frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
