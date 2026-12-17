// Downsampled Kawase blur of the rendered frame, used behind the HUD's glass panels.
Shader "Hidden/A3/GlassBlur"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        float4 _A3Texel;
        half4 Kawase(float2 uv, float o)
        {
            float2 t = _A3Texel.xy * o;
            half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(t.x, t.y));
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-t.x, t.y));
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(t.x, -t.y));
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-t.x, -t.y));
            return c * 0.25;
        }
        ENDHLSL
        Pass { HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment F
            half4 F(Varyings i) : SV_Target { return Kawase(i.texcoord, 1.5); }
            ENDHLSL }
        Pass { HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment F
            half4 F(Varyings i) : SV_Target { return Kawase(i.texcoord, 2.5); }
            ENDHLSL }
        Pass { HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment F
            half4 F(Varyings i) : SV_Target { return Kawase(i.texcoord, 3.5); }
            ENDHLSL }
    }
}
