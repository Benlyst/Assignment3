// Cables and far-away lattice steel: each piece is a camera-facing ribbon that never gets thinner than about one pixel.
// Once the real thing would be thinner than that, it turns more transparent instead, so it neither flickers nor vanishes.
Shader "A3/ThinLine"
{
    Properties
    {
        _Color ("Colour", Color) = (0.4, 0.4, 0.4, 1)
        _RadiusScale ("Radius scale", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+2" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _RadiusScale;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float3 along : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half4 colour : TEXCOORD0; float2 edge : TEXCOORD1; half fog : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = mul(UNITY_MATRIX_M, float4(v.positionOS, 1)).xyz;
                float3 t = normalize(mul((float3x3)UNITY_MATRIX_M, v.along));
                float depth = max(TransformWorldToHClip(p).w, 0.05);
                float pixel = 2.0 * depth / (_ScreenParams.y * abs(UNITY_MATRIX_P._m11));      // size of one pixel out there
                float actual = v.uv.y * _RadiusScale;
                float r = max(actual, 0.6 * pixel);
                float3 eye = GetWorldSpaceNormalizeViewDir(p);
                float3 s = cross(t, eye); s /= max(length(s), 1e-3);
                float wide = r + 0.75 * pixel;                                                // room for the soft edge
                o.positionCS = TransformWorldToHClip(p + s * v.uv.x * wide);
                o.edge = float2(v.uv.x * wide, r) / pixel;
                Light sun = GetMainLight();
                half lit = sqrt(saturate(1.0 - pow(dot(t, sun.direction), 2.0)));             // a thin round wire
                o.colour.rgb = _Color.rgb * (SampleSH(half3(0, 1, 0)) + sun.color * (0.42 * lit + 0.08));
                o.colour.a = pow(saturate(actual / r), 0.62);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half cover = saturate(i.edge.y + 0.5 - abs(i.edge.x));
                return half4(MixFog(i.colour.rgb, i.fog), i.colour.a * cover);
            }
            ENDHLSL
        }
    }
}
