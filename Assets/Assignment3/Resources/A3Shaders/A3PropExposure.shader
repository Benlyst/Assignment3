Shader "A3/PropExposure"
{
    // Blades photographed with an open shutter. Each pixel integrates how long a blade covered it while the shaft
    // turned through 'sweep': slow = a sharp blade, faster = a ghosted fan, flat out = an even disc.
    // Used by the Cessna propeller and both R44 rotors (R44Rotor.cs fills in the blade shape and colours).
    Properties
    {
        _Exposure ("Sweep, temporal average, light, opacity", Vector) = (1,1,1,0.1)
        _Shape ("Inner radius, chord root, chord tip (half turns x radius), tip start", Vector) = (0.1,0.058,0.034,0.91)
        _BladeColor ("Blade", Color) = (0.485,0.501,0.527,1)
        _TipColor ("Tip", Color) = (0.991,0.803,0.304,1)
        _Bands ("Stripe start, stripe width, on", Vector) = (0,1,0,0)
        _StripeColor ("Stripe", Color) = (0.9,0.9,0.9,1)
        _Glint ("Sun glint", Float) = 0
    }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Exposure;
                float4 _Shape;
                float4 _Bands;
                half4 _BladeColor, _TipColor, _StripeColor;
                float _Glint;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half oblique : TEXCOORD1; half glint : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.uv = v.uv;
                // The pitched blade presents more of its chord to a side view.
                float3 eye = GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(float3(0,0,0)));
                o.oblique = 1.0 - abs(dot(eye, TransformObjectToWorldNormal(v.normalOS)));
                // sun flash off the top of the disc
                Light sun = GetMainLight();
                half3 nw = TransformObjectToWorldNormal(v.normalOS);
                half3 hv = normalize(sun.direction + eye);
                o.glint = pow(saturate(abs(dot(nw, hv))), 90.0) * _Glint;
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
                float r = _Shape.x + i.uv.y * (1.0 - _Shape.x);
                float sweep = max(_Exposure.x, 0.001);
                float d = abs(frac(i.uv.x * 2.0 - 0.5 * sweep) - 0.5);
                float chord = lerp(_Shape.y, _Shape.z, smoothstep(0.5,1.0,r)) / r;
                float sampleAlpha = (overlap(d,sweep,chord) + overlap(1.0-d,sweep,chord)) / sweep;
                float alpha = lerp(sampleAlpha, chord * (_Exposure.w * 12.0), _Exposure.y);
                // a camera sees the smear a little stronger than its share of the exposure
                alpha = 1.0 - pow(1.0 - saturate(alpha), 1.9);
                float aa = max(fwidth(r), 0.012);
                float tip = smoothstep(_Shape.w-aa,_Shape.w+aa,r);
                float edge = (1.0 - smoothstep(0.985-aa,1.0,r)) * smoothstep(_Shape.x, _Shape.x + 0.14, r);   // soft at the hub
                half3 body = _BladeColor.rgb;
                if (_Bands.z > 0.5)
                {
                    // Painted stripes read as stripes only while a blade can still be followed. In a fast rotor they would add up
                    // to a target of white rings, which no eye or camera sees: they melt into one pale grey.
                    float phase = (r - _Bands.x) / (2.0 * _Bands.y), soft = max(fwidth(phase), 0.02);
                    float stripe = 1.0 - smoothstep(0.25 - soft, 0.25 + soft, abs(frac(phase + 0.25) - 0.5));
                    float on = smoothstep(_Bands.x - 0.01, _Bands.x + 0.01, r);
                    float melt = smoothstep(0.10, 0.42, sweep);
                    body = lerp(lerp(body, _StripeColor.rgb, on * stripe), _StripeColor.rgb * lerp(0.42, 0.60, on), melt);
                }
                half3 colour = lerp(body, _TipColor.rgb, tip);
                alpha *= 1.0 + 1.75 * i.oblique * _Exposure.y;
                if (_Bands.z > 0.5) alpha *= lerp(1.0, 0.55 + 0.45 * r + 0.55 * smoothstep(0.90, 0.955, r), _Exposure.y);     // the pale tips leave a faint rim
                colour = colour * (0.055 + 0.945 * _Exposure.z) + i.glint * _Exposure.z;
                return half4(colour, saturate(alpha * edge * (1.0 + 1.5 * i.glint)));
            }
            ENDHLSL
        }
    }
}
