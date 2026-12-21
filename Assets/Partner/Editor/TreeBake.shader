Shader "Hidden/A3/TreeBake"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            float3 _Centre, _Size;
            float _ViewIndex;
            struct Varyings { float4 clipPos : SV_POSITION; float2 uv : TEXCOORD0; float shade : TEXCOORD1; };
            Varyings Vert(float4 pos : POSITION, float2 uv : TEXCOORD0, float3 normal : NORMAL)
            {
                Varyings o;
                float3 p = (pos.xyz - _Centre) / _Size;
                float3 v = _ViewIndex < 0.5 ? p.xyz : (_ViewIndex < 1.5 ? p.zyx : p.xzy);
                float depth = _ViewIndex > 1.5 ? 0.5 - v.z : v.z + 0.5;
                #if UNITY_REVERSED_Z
                    depth = 1.0 - depth;
                #endif
                o.clipPos = float4(v.xy * 1.94, depth, 1);
                #if UNITY_UV_STARTS_AT_TOP
                    o.clipPos.y = -o.clipPos.y;
                #endif
                o.uv = uv;
                o.shade = (0.72 + 0.36 * p.y) * (0.82 + 0.28 * abs(normal.y));
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(c.a - 0.48);
                return half4(c.rgb * i.shade, 1);
            }
            ENDHLSL
        }
    }
}
