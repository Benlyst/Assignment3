// Textured version of the low-poly world: the palette colour of each face picks a ground layer (grass, dry grass,
// soil, rock, sand, snow, asphalt), the layer texture is projected in world space on the face's main plane and tinted
// so the palette colours (field patchwork etc.) survive; steep natural ground turns to rock. Walls, roofs, windows
// and other palette colours stay plain. Detail fades to the plain palette far away (no shimmer, cheaper).
Shader "A3/Terrain"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Palette", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Cutoff (unused)", Float) = 0.5
        _Smoothness ("Smoothness (plain faces)", Range(0, 1)) = 0.15
        _Tiling ("Texture tiling (per unit)", Float) = 0.09
        _MacroTiling ("Macro variation tiling", Float) = 0.0085
        _MacroStrength ("Macro variation", Range(0, 1)) = 0.45
        _NormalStrength ("Normal strength", Range(0, 2)) = 0.8
        _RawMix ("Real texture colour (0 = palette tint)", Range(0, 1)) = 0.3
        _FadeStart ("Detail fade start", Float) = 1800
        _FadeEnd ("Detail fade end", Float) = 4200
        [NoScaleOffset] _GrassTex ("Grass", 2D) = "grey" {}
        [NoScaleOffset][Normal] _GrassNrm ("Grass normal", 2D) = "bump" {}
        [NoScaleOffset] _DryTex ("Dry grass", 2D) = "grey" {}
        [NoScaleOffset][Normal] _DryNrm ("Dry grass normal", 2D) = "bump" {}
        [NoScaleOffset] _SoilTex ("Soil", 2D) = "grey" {}
        [NoScaleOffset][Normal] _SoilNrm ("Soil normal", 2D) = "bump" {}
        [NoScaleOffset] _RockTex ("Rock", 2D) = "grey" {}
        [NoScaleOffset][Normal] _RockNrm ("Rock normal", 2D) = "bump" {}
        [NoScaleOffset] _SandTex ("Sand", 2D) = "grey" {}
        [NoScaleOffset][Normal] _SandNrm ("Sand normal", 2D) = "bump" {}
        [NoScaleOffset] _SnowTex ("Snow", 2D) = "grey" {}
        [NoScaleOffset][Normal] _SnowNrm ("Snow normal", 2D) = "bump" {}
        [NoScaleOffset] _AsphaltTex ("Asphalt", 2D) = "grey" {}
        [NoScaleOffset][Normal] _AsphaltNrm ("Asphalt normal", 2D) = "bump" {}
        _GrassMean ("Grass mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _DryMean ("Dry mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _SoilMean ("Soil mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _RockMean ("Rock mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _SandMean ("Sand mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _SnowMean ("Snow mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _AsphaltMean ("Asphalt mean colour", Color) = (0.5, 0.5, 0.5, 1)
        _LayerSmoothnessA ("Smoothness grass/dry/soil/rock", Vector) = (0.08, 0.06, 0.1, 0.22)
        _LayerSmoothnessB ("Smoothness sand/snow/asphalt", Vector) = (0.15, 0.4, 0.28, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "A3TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float4 _A3MeadowScroll;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_TRANSFER_INSTANCE_ID(v, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // one ground layer: tinted towards the palette colour, macro variation against tiling, normal
            void Layer(TEXTURE2D_PARAM(tex, smp), TEXTURE2D_PARAM(nrm, smpN), half w, half3 mean, half smooth, half3 pal,
                       float2 uv, float2 dx, float2 dy, inout half3 col, inout half3 nts, inout half sm)
            {
                if (w < 0.002) return;
                half3 c = SAMPLE_TEXTURE2D_GRAD(tex, smp, uv, dx, dy).rgb;
                half macro = dot(SAMPLE_TEXTURE2D_GRAD(tex, smp, uv * (_MacroTiling / _Tiling), dx * (_MacroTiling / _Tiling), dy * (_MacroTiling / _Tiling)).rgb, half3(0.333, 0.333, 0.333));
                half meanL = max(dot(mean, half3(0.333, 0.333, 0.333)), 0.03);
                c *= lerp(1.0, macro / meanL, _MacroStrength);
                half3 tinted = c * pal / max(mean, 0.03);
                col += w * lerp(tinted, c, _RawMix);
                nts += w * UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nrm, smpN, uv, dx, dy), _NormalStrength);
                sm += w * smooth;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i); UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 nW = normalize(i.normalWS);
                half3 pal = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                int idx = (int)floor(saturate(i.uv.x) * 7.999) + 8 * (int)floor(saturate(i.uv.y) * 7.999);

                // palette index -> layer weights
                half wGrass = 0, wDry = 0, wSoil = 0, wRock = 0, wSand = 0, wSnow = 0, wAsph = 0;
                if (idx == 0 || idx == 1 || idx == 16 || idx == 17) wGrass = 1;          // grass, dark grass, leaves
                else if (idx == 4) wGrass = 1;                                            // green pasture
                else if (idx == 2 || idx == 24) wDry = 1;                                 // yellow / olive fields
                else if (idx == 3 || idx == 18) wSoil = 1;                                // ploughed field, trunks
                else if (idx == 25) wRock = 1;
                else if (idx == 26) wSand = 1;
                else if (idx == 27) wSnow = 1;
                else if (idx == 5 || idx == 6 || idx == 23) wAsph = 1;                    // asphalt, concrete, road lines
                half natural = wGrass + wDry + wSoil + wSand;
                half steep = natural * (1.0 - smoothstep(0.62, 0.80, nW.y));             // steep natural ground -> rock
                wGrass *= 1 - steep; wDry *= 1 - steep; wSoil *= 1 - steep; wSand *= 1 - steep; wRock += steep;

                float dist = distance(i.positionWS, GetCameraPositionWS());
                half detail = 1.0 - saturate((dist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                half3 albedo = pal; half smooth = _Smoothness; float3 nOut = nW;
                half total = (wGrass + wDry + wSoil + wRock + wSand + wSnow + wAsph) * detail;
                if (total > 0.002)
                {
                    // project on the face's main plane (faces are flat, so there is no seam inside a face)
                    float3 an = abs(nW);
                    float3 dpx = ddx(i.positionWS), dpy = ddy(i.positionWS);
                    float2 puv, dx, dy; float3 T, B;
                    if (an.y >= max(an.x, an.z)) { puv = i.positionWS.xz; dx = dpx.xz; dy = dpy.xz; T = float3(1, 0, 0); B = float3(0, 0, 1); }
                    else if (an.x > an.z)        { puv = i.positionWS.zy; dx = dpx.zy; dy = dpy.zy; T = float3(0, 0, 1); B = float3(0, 1, 0); }
                    else                         { puv = i.positionWS.xy; dx = dpx.xy; dy = dpy.xy; T = float3(1, 0, 0); B = float3(0, 1, 0); }
                    float2 uv = puv * _Tiling; dx *= _Tiling; dy *= _Tiling;
                    half3 col = 0, nts = 0; half sm = 0;
                    Layer(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), TEXTURE2D_ARGS(_GrassNrm, sampler_GrassTex), wGrass, _GrassMean.rgb, _LayerSmoothnessA.x, pal, uv, dx, dy, col, nts, sm);
                    Layer(TEXTURE2D_ARGS(_DryTex, sampler_GrassTex), TEXTURE2D_ARGS(_DryNrm, sampler_GrassTex), wDry, _DryMean.rgb, _LayerSmoothnessA.y, pal, uv, dx, dy, col, nts, sm);
                    Layer(TEXTURE2D_ARGS(_SoilTex, sampler_GrassTex), TEXTURE2D_ARGS(_SoilNrm, sampler_GrassTex), wSoil, _SoilMean.rgb, _LayerSmoothnessA.z, pal, uv, dx, dy, col, nts, sm);
                    half3 rockPal = lerp(_RockMean.rgb, pal, 0.35);                     // slopes keep a hint of the ground colour
                    Layer(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), wRock, _RockMean.rgb, _LayerSmoothnessA.w, rockPal, uv * 0.6, dx * 0.6, dy * 0.6, col, nts, sm);
                    Layer(TEXTURE2D_ARGS(_SandTex, sampler_GrassTex), TEXTURE2D_ARGS(_SandNrm, sampler_GrassTex), wSand, _SandMean.rgb, _LayerSmoothnessB.x, pal, uv, dx, dy, col, nts, sm);
                    Layer(TEXTURE2D_ARGS(_SnowTex, sampler_GrassTex), TEXTURE2D_ARGS(_SnowNrm, sampler_GrassTex), wSnow, _SnowMean.rgb, _LayerSmoothnessB.y, pal, uv * 0.5, dx * 0.5, dy * 0.5, col, nts, sm);
                    Layer(TEXTURE2D_ARGS(_AsphaltTex, sampler_GrassTex), TEXTURE2D_ARGS(_AsphaltNrm, sampler_GrassTex), wAsph, _AsphaltMean.rgb, _LayerSmoothnessB.z, pal, uv * 1.6, dx * 1.6, dy * 1.6, col, nts, sm);
                    half wsum = wGrass + wDry + wSoil + wRock + wSand + wSnow + wAsph;
                    col /= wsum; nts /= wsum; sm /= wsum;
                    // Broad swathes remain readable above the tuft draw distance. Sample
                    // one moving mask in world space so neighbouring chunks meet seamlessly.
                    if (idx == 0 || idx == 1 || idx == 4)
                    {
                        float2 meadowUV = float2(puv.x + 0.43 * puv.y, puv.y - 0.43 * puv.x) * float2(0.003,0.006);
                        half mask = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GrassTex, meadowUV - _A3MeadowScroll.xy,
                            dx * (0.005 / _Tiling), dy * (0.005 / _Tiling)).g;
                        half sunlit = smoothstep(0.55h,1.55h,mask / max(_GrassMean.g,0.03h));
                        col *= lerp(half3(0.72,0.83,0.78), half3(1.36,1.17,0.92),sunlit);
                    }
                    albedo = lerp(pal, col, detail);
                    smooth = lerp(_Smoothness, sm, detail);
                    float3 n = nW + (T * nts.x + B * nts.y) * detail;
                    nOut = normalize(n);
                }

                InputData id = (InputData)0;
                id.positionWS = i.positionWS;
                id.positionCS = i.positionCS;
                id.normalWS = nOut;
                id.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                id.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                id.fogCoord = i.fogFactor;
                id.bakedGI = SampleSH(nOut);
                id.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                id.shadowMask = half4(1, 1, 1, 1);

                SurfaceData sd = (SurfaceData)0;
                sd.albedo = saturate(albedo);
                sd.alpha = 1;
                sd.smoothness = smooth;
                sd.occlusion = 1;
                sd.normalTS = half3(0, 0, 1);

                half4 c = UniversalFragmentPBR(id, sd);
                c.rgb = MixFog(c.rgb, id.fogCoord);
                c.a = 1;
                return c;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "A3TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "A3TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing
            #include "A3TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}
