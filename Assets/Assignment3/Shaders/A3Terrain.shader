// Textured version of the low-poly world: the palette colour of each face picks a ground layer (grass, dry grass,
// soil, rock, sand, snow, asphalt), the layer texture is projected in world space on the face's main plane and tinted
// so the palette colours (field patchwork etc.) survive; steep natural ground turns to rock. Walls, roofs, windows
// and other palette colours stay plain.
// Distance: natural ground never falls back to flat colour. The texture scale doubles every time the distance
// doubles (two scales cross-faded), so a far mountain shows crags the way a near one shows stones. Rock, snow and
// beaches are picked per pixel from height / slope / noise, not per triangle, and far ground fades into the colour
// of the sky behind it (aerial perspective).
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
        _GroundY ("Plain height (set by LowPolyWorld)", Float) = -1.2
        _Cell ("Fixed palette cell (-1 = from UV)", Float) = -1
        _Horizon ("Far ring", Float) = 0
        _WaterFar ("Far water", Color) = (0.05, 0.10, 0.14, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "TerrainCompatible" = "True" }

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
            #pragma multi_compile_fragment _ _A3_LITE
            #include "A3TerrainInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float4 _A3MeadowScroll;
            // sky colours behind the terrain, set by WeatherSystem (w of _A3SkyMid = 1 when valid)
            float4 _A3SkyMid, _A3SkyTop;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                float rel : TEXCOORD4;
                half4 mix : TEXCOORD5;       // ground colour (linear), share of woodland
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
                // uv.x >= 10: natural ground. x - 10 = share of desert, y = share of swamp, vertex colour = ground tint.
                o.uv = v.uv;
                o.mix = half4(SRGBToLinear(v.color.rgb), v.color.a);
                if (_Cell > -0.5)
                {
                    float2 cell = (float2(fmod(_Cell, 8.0), floor(_Cell / 8.0)) + 0.5) / 8.0;
                    o.uv = float2(10, 0);
                    o.mix = half4(SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, cell, 0).rgb, 0);
                }
                o.rel = _Horizon > 0.5 ? v.uv2.x : p.positionWS.y - _GroundY;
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

            // ---- natural ground -------------------------------------------------------------------------------
            struct Scale { float a, b; half f; };        // two texture scales and their cross-fade
            Scale DistanceScale(float dist)
            {
                float k = clamp(log2(max(dist, 1.0) / 260.0), 0.0, 5.0);
                Scale s; s.a = exp2(-floor(k)); s.b = s.a * 0.5; s.f = smoothstep(0.35, 0.9, frac(k));
                return s;
            }
            // One layer on one projection plane: colour relative to the layer's mean, and the tangent normal.
            void Ground(TEXTURE2D_PARAM(tex, smp), TEXTURE2D_PARAM(nrm, smpN), half3 mean, float2 uv, float2 dx, float2 dy, Scale s,
                        out half3 rel, out half3 nts)
            {
                half3 c0 = SAMPLE_TEXTURE2D_GRAD(tex, smp, uv * s.a, dx * s.a, dy * s.a).rgb;
                half3 c1 = SAMPLE_TEXTURE2D_GRAD(tex, smp, uv * s.b + 0.37, dx * s.b, dy * s.b).rgb;
                half3 n0 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nrm, smpN, uv * s.a, dx * s.a, dy * s.a), _NormalStrength);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nrm, smpN, uv * s.b + 0.37, dx * s.b, dy * s.b), _NormalStrength);
                // a much larger copy breaks up the tiling
                float m = s.b * 0.19;
                half macro = dot(SAMPLE_TEXTURE2D_GRAD(tex, smp, uv.yx * m, dx.yx * m, dy.yx * m).rgb, half3(0.333, 0.333, 0.333));
                rel = lerp(c0, c1, s.f) / max(mean, 0.03);
                rel *= lerp(1.0, macro / max(dot(mean, half3(0.333, 0.333, 0.333)), 0.03), _MacroStrength);
                nts = lerp(n0, n1, s.f);
            }
            float ValueNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                float4 h = frac(sin(float4(dot(i, float2(127.1, 311.7)), dot(i + float2(1, 0), float2(127.1, 311.7)),
                                           dot(i + float2(0, 1), float2(127.1, 311.7)), dot(i + 1, float2(127.1, 311.7)))) * 43758.5453);
                return lerp(lerp(h.x, h.y, f.x), lerp(h.z, h.w, f.x), f.y);
            }

            void NaturalGround(half desert, half swamp, half wood, half3 pal, float3 P, float3 nW, float rel, float dist, out half3 albedo, out half smooth, out float3 nOut)
            {
                float n1 = ValueNoise(P.xz * 0.021) , n2 = ValueNoise(P.xz * 0.0063 + 17.0);
                float noise = (n1 * 0.4 + n2 * 0.6) * 2.0 - 1.0;

                // farmland colours give way to hillside grass and heather with height
                half3 hill = lerp(half3(0.150, 0.205, 0.075), half3(0.235, 0.215, 0.100), saturate(n2 * 1.3 - 0.15));
                half high = smoothstep(45.0, 115.0, rel + noise * 28.0);
                high *= 1.0 - desert;
                pal = lerp(pal, hill, high * 0.85);

                half sand = 0.0;
                // beaches: only where the ground really dips towards the water, with a soft irregular edge
                sand = max(sand, (1.0 - smoothstep(0.5, 2.0, rel + noise * 0.7)) * smoothstep(0.0004, 0.004, 1.0 - nW.y)) * (1.0 - swamp);
                sand = max(sand, (1.0 - smoothstep(-0.6, 0.0, rel)) * (1.0 - swamp));

                half rock = 1.0 - smoothstep(0.66, 0.83, nW.y + noise * 0.05);
                rock = max(rock, smoothstep(190.0, 270.0, rel + noise * 45.0) * 0.92);
                half snow = smoothstep(300.0, 375.0, rel + noise * 55.0) * smoothstep(0.52, 0.74, nW.y + noise * 0.06);
                rock *= lerp(1.0, smoothstep(0.80, 0.70, nW.y), saturate(desert * 1.5) * step(rel, 60.0));     // dunes are steep sand, not rock
                sand *= 1.0 - rock;

                Scale sc = DistanceScale(dist);
                float3 dpx = ddx(P), dpy = ddy(P);
                float t = _Tiling;
                half3 col = 0; float3 nd = 0; half sm = 0;
                half rest = saturate(1.0 - rock) * (1.0 - snow);

                // soft ground: projected from above
                if (rest > 0.004)
                {
                    float2 uv = P.xz * t, dx = dpx.xz * t, dy = dpy.xz * t;
                    // Where two fields meet, the border is ragged: noise pushes each share up or down before mixing, more so
                    // in the middle of the transition, and the taller texture (grass blades, clods) pokes through first.
                    float fray = ValueNoise(P.xz * 0.16) * 0.55 + ValueNoise(P.xz * 0.47 + 9.0) * 0.45 - 0.5;
                    // Biomes: grass gives way to dry steppe and then to sand; in the swamp dark mud shows between the grass,
                    // most of it low down by the pools.
                    float edge = desert + fray * 0.34 * saturate(desert * 6.0) * saturate((1.0 - desert) * 6.0);
                    half dune = smoothstep(0.42, 0.78, edge);
                    half dry = smoothstep(0.03, 0.40, edge) * (1.0 - dune);
                    half soil = saturate(swamp * (0.30 + 0.9 * smoothstep(0.35, 0.75, n1 + fray * 0.5) + 0.8 * (1.0 - smoothstep(0.2, 1.6, rel))));
                    soil *= 1.0 - dune; dry *= 1.0 - soil;
                    half green = saturate(1.0 - dry - soil - dune);
                    half3 w = max(half3(green, dry, soil), 0.0001 * dune);
                    half meet = saturate((1.0 - max(green, max(dry, soil))) * 2.2) * (1.0 - dune);
                    half3 rg = 1, rd = 1, rs = 1, ng = half3(0,0,1), nd3 = ng, ns = ng;
                    if (w.x > 0.01) Ground(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), TEXTURE2D_ARGS(_GrassNrm, sampler_GrassTex), _GrassMean.rgb, uv, dx, dy, sc, rg, ng);
                    if (w.y > 0.01) Ground(TEXTURE2D_ARGS(_DryTex, sampler_GrassTex), TEXTURE2D_ARGS(_DryNrm, sampler_GrassTex), _DryMean.rgb, uv, dx, dy, sc, rd, nd3);
                    if (w.z > 0.01) Ground(TEXTURE2D_ARGS(_SoilTex, sampler_GrassTex), TEXTURE2D_ARGS(_SoilNrm, sampler_GrassTex), _SoilMean.rgb, uv, dx, dy, sc, rs, ns);
                    w *= lerp(1.0, half3(dot(rg, 0.333), dot(rd, 0.333), dot(rs, 0.333)), 0.7);
                    w = max(w, 0.0001); w /= w.x + w.y + w.z;
                    half rawMix = (_RawMix + 0.25 * meet) * (1.0 - high) * (1.0 - 0.6 * swamp);
                    // Broad swathes remain readable above the tuft draw distance. Sample
                    // one moving mask in world space so neighbouring chunks meet seamlessly.
                    float2 meadowUV = float2(P.x + 0.43 * P.z, P.z - 0.43 * P.x) * float2(0.003,0.006);
                    half mask = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GrassTex, meadowUV - _A3MeadowScroll.xy,
                        dpx.xz * 0.005, dpy.xz * 0.005).g;
                    half sunlit = smoothstep(0.55h,1.55h,mask / max(_GrassMean.g,0.03h));
                    half3 swathe = lerp(1.0, lerp(half3(0.72,0.83,0.78), half3(1.36,1.17,0.92),sunlit), (1.0 - high) * (1.0 - swamp));
                    half3 c = rg * lerp(pal, _GrassMean.rgb, rawMix) * swathe * w.x
                            + rd * lerp(pal, _DryMean.rgb, rawMix) * w.y
                            + rs * lerp(pal, half3(0.098, 0.080, 0.045), 0.72) * w.z;
                    half3 nts = ng * w.x + nd3 * w.y + ns * w.z;
                    half s0 = dot(w, _LayerSmoothnessA.xyz);
                    // woodland seen from far away: dark canopy clumps instead of a flat green sheet
                    if (_Horizon > 0.5) c *= lerp(1.0, lerp(0.45, 0.95, ValueNoise(P.xz * 0.045)), wood);
                    s0 = lerp(s0, 0.42, w.z * swamp * (1.0 - smoothstep(0.6, 2.4, rel)));           // wet mud shines
                    // dunes: sand with wind ripples, lighter on the crests
                    if (dune > 0.004)
                    {
                        half3 rsa, nsa;
                        Ground(TEXTURE2D_ARGS(_SandTex, sampler_GrassTex), TEXTURE2D_ARGS(_SandNrm, sampler_GrassTex), _SandMean.rgb, uv, dx, dy, sc, rsa, nsa);
                        float along = dot(P.xz, float2(0.87, 0.49));
                        float phase = along * 1.35 + n1 * 5.0 + ValueNoise(P.xz * 0.11) * 3.0 + ValueNoise(P.xz * 0.034 + 5.0) * 15.0;
                        float px = length(ddx(P.xz)) + length(ddy(P.xz));
                        half ripple = (1.0 - smoothstep(0.08, 0.42, px)) * 0.15 * smoothstep(0.25, 0.6, ValueNoise(P.xz * 0.018 + 31.0));
                        nsa.xy += float2(0.87, 0.49) * cos(phase) * ripple;
                        half3 sandTint = lerp(half3(0.62, 0.42, 0.205), half3(0.76, 0.565, 0.315), saturate(n2 * 0.8 + rel * 0.012));
                        c = lerp(c, lerp(rsa, dot(rsa, 0.333), 0.5) * sandTint * (1.0 + 0.06 * sin(phase) * saturate(ripple * 8.0)), dune);
                        nts = lerp(nts, nsa, dune); s0 = lerp(s0, 0.10, dune);
                    }
                    if (sand > 0.004)
                    {
                        half3 rsa, nsa;
                        Ground(TEXTURE2D_ARGS(_SandTex, sampler_GrassTex), TEXTURE2D_ARGS(_SandNrm, sampler_GrassTex), _SandMean.rgb, uv, dx, dy, sc, rsa, nsa);
                        c = lerp(c, rsa * lerp(half3(0.62, 0.54, 0.40), half3(0.36, 0.31, 0.23), 1.0 - smoothstep(-0.2, 0.5, rel)), sand);
                        nts = lerp(nts, nsa, sand); s0 = lerp(s0, _LayerSmoothnessB.x, sand);
                    }
                    col += c * rest; sm += s0 * rest; nd += float3(nts.x, 0, nts.y) * rest;
                }
                // rock: three projections, so cliffs are not smeared
                half rk = rock * (1.0 - snow);
                if (rk > 0.004)
                {
                    float3 w = pow(abs(nW), 4.0); w /= w.x + w.y + w.z;
                    float rt = t * 0.55; half3 c = 0; half3 r, nts; float3 nn = 0;
                    if (w.y > 0.03) { Ground(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), _RockMean.rgb, P.xz * rt, dpx.xz * rt, dpy.xz * rt, sc, r, nts); c += r * w.y; nn += float3(nts.x, 0, nts.y) * w.y; }
                    if (w.x > 0.03) { Ground(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), _RockMean.rgb, P.zy * rt, dpx.zy * rt, dpy.zy * rt, sc, r, nts); c += r * w.x; nn += float3(0, nts.y, nts.x) * w.x; }
                    if (w.z > 0.03) { Ground(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), _RockMean.rgb, P.xy * rt, dpx.xy * rt, dpy.xy * rt, sc, r, nts); c += r * w.z; nn += float3(nts.x, nts.y, 0) * w.z; }
                    // strata and warm / cool patches
                    half band = ValueNoise(float2(rel * 0.06 + n2 * 5.0, 3.0 + n1 * 1.5));
                    half3 tint = lerp(half3(0.255, 0.235, 0.205), half3(0.335, 0.325, 0.315), band);
                    tint = lerp(tint, half3(0.215, 0.215, 0.130), smoothstep(0.55, 0.85, nW.y) * (1.0 - smoothstep(180.0, 260.0, rel)) * 0.6);  // moss on ledges
                    tint = lerp(tint, lerp(half3(0.40, 0.225, 0.125), half3(0.53, 0.345, 0.205), band), desert);          // red sandstone
                    c = pow(max(c, 0.0), 1.45);                    // deeper cracks
                    col += c * tint * rk; sm += _LayerSmoothnessA.w * rk; nd += nn * 2.5 * rk;
                }
                if (snow > 0.004)
                {
                    float2 uv = P.xz * t * 0.5; half3 r, nts;
                    Ground(TEXTURE2D_ARGS(_SnowTex, sampler_GrassTex), TEXTURE2D_ARGS(_SnowNrm, sampler_GrassTex), _SnowMean.rgb, uv, dpx.xz * t * 0.5, dpy.xz * t * 0.5, sc, r, nts);
                    col += r * half3(0.80, 0.83, 0.88) * snow; sm += _LayerSmoothnessB.y * snow; nd += float3(nts.x, 0, nts.y) * snow;
                }
                albedo = col; smooth = sm;
                nOut = normalize(nW + nd);
            }

            #if defined(_A3_LITE)
            // Quest: the same biomes, borders and colours as the full version, with fewer texture reads. Usually one ground layer
            // is mixed from two sizes, with its surface relief up close; plain sunlight instead of full reflections.
            half3 QuestLayer(TEXTURE2D_PARAM(tex, smp), TEXTURE2D_PARAM(nrm, smpN), half3 mean, float2 uv, float2 dx, float2 dy, Scale s, half near, inout half3 nts, half w)
            {
                half3 c = lerp(SAMPLE_TEXTURE2D_GRAD(tex, smp, uv * s.a, dx * s.a, dy * s.a).rgb, SAMPLE_TEXTURE2D_GRAD(tex, smp, uv * s.b + 0.37, dx * s.b, dy * s.b).rgb, s.f);
                [branch] if (near > 0.01) nts += UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(nrm, smpN, uv * s.a, dx * s.a, dy * s.a), _NormalStrength) * w * near;
                float m = s.b * 0.19;            // a much larger copy: light and dark patches instead of one even colour
                half macro = dot(SAMPLE_TEXTURE2D_GRAD(tex, smp, uv.yx * m, dx.yx * m, dy.yx * m).rgb, half3(0.333, 0.333, 0.333));
                return c / max(mean, 0.03) * lerp(1.0, macro / max(dot(mean, half3(0.333, 0.333, 0.333)), 0.03), _MacroStrength);
            }
            half4 QuestGround(Varyings i, float3 nW, half3 pal, int idx)
            {
                float3 P = i.positionWS; float far = distance(P, GetCameraPositionWS());
                half3 a = pal; float3 n = nW; half gloss = 0;
                half near = saturate(1.5 - far / 620.0);
                float3 dpx = ddx(P), dpy = ddy(P);
                if (i.uv.x > 5.0)
                {
                    half desert = saturate(i.uv.x - 10.0), swamp = saturate(i.uv.y); float rel = i.rel;
                    if (_Horizon > 0.5 && rel < 0.0) { a = lerp(_WaterFar.rgb, half3(0.030, 0.036, 0.018), swamp); n = float3(0, 1, 0); gloss = 0.6; }
                    else
                    {
                        float n1 = ValueNoise(P.xz * 0.021), n2 = ValueNoise(P.xz * 0.0063 + 17.0); float noise = (n1 * 0.4 + n2 * 0.6) * 2.0 - 1.0;
                        half3 tint = i.mix.rgb * _BaseColor.rgb;
                        half high = smoothstep(45.0, 115.0, rel + noise * 28.0) * (1.0 - desert);
                        tint = lerp(tint, lerp(half3(0.150, 0.205, 0.075), half3(0.235, 0.215, 0.100), saturate(n2 * 1.3 - 0.15)), high * 0.85);
                        half sand = max((1.0 - smoothstep(0.5, 2.0, rel + noise * 0.7)) * smoothstep(0.0004, 0.004, 1.0 - nW.y), 1.0 - smoothstep(-0.6, 0.0, rel)) * (1.0 - swamp);
                        half rock = max(1.0 - smoothstep(0.66, 0.83, nW.y + noise * 0.05), smoothstep(190.0, 270.0, rel + noise * 45.0) * 0.92);
                        half snow = smoothstep(300.0, 375.0, rel + noise * 55.0) * smoothstep(0.52, 0.74, nW.y + noise * 0.06);
                        rock *= lerp(1.0, smoothstep(0.80, 0.70, nW.y), saturate(desert * 1.5) * step(rel, 60.0));
                        sand *= 1.0 - rock;
                        float fray = n1 - 0.5; float edge = desert + fray * 0.34 * saturate(desert * 6.0) * saturate((1.0 - desert) * 6.0);
                        half dune = max(smoothstep(0.42, 0.78, edge), sand), dry = smoothstep(0.03, 0.40, edge) * (1.0 - dune);
                        half soil = saturate(swamp * (0.30 + 0.9 * smoothstep(0.35, 0.75, n1 + (ValueNoise(P.xz * 0.16) - 0.5) * 0.5) + 0.8 * (1.0 - smoothstep(0.2, 1.6, rel)))) * (1.0 - dune); dry *= 1.0 - soil;
                        half green = saturate(1.0 - dry - soil - dune), rest = saturate(1.0 - rock) * (1.0 - snow);

                        Scale sc = DistanceScale(far); float t = _Tiling; float2 uv = P.xz * t, dx = dpx.xz * t, dy = dpy.xz * t;
                        half3 nts = 0, c = 0; half raw = _RawMix * (1.0 - high) * (1.0 - 0.6 * swamp);
                        [branch] if (rest > 0.02)
                        {
                            // where two kinds of ground meet, the higher one (blades, clods) shows through, as in the full version
                            half3 rg = 1, rd = 1, rs = 1, share = half3(green, dry, soil), swathe = 1;
                            half meet = saturate((1.0 - max(green, max(dry, soil))) * 2.2) * (1.0 - dune), mixRaw = saturate(raw + 0.25 * meet * (1.0 - high));
                            [branch] if (green > 0.02)
                            {
                                half mask = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GrassTex, float2(P.x + 0.43 * P.z, P.z - 0.43 * P.x) * float2(0.003, 0.006) - _A3MeadowScroll.xy, dpx.xz * 0.005, dpy.xz * 0.005).g;
                                swathe = lerp(1.0, lerp(half3(0.72, 0.83, 0.78), half3(1.36, 1.17, 0.92), smoothstep(0.55, 1.55, mask / max(_GrassMean.g, 0.03))), (1.0 - high) * (1.0 - swamp));
                                rg = QuestLayer(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), TEXTURE2D_ARGS(_GrassNrm, sampler_GrassTex), _GrassMean.rgb, uv, dx, dy, sc, near, nts, green);
                            }
                            [branch] if (dry > 0.02) rd = QuestLayer(TEXTURE2D_ARGS(_DryTex, sampler_GrassTex), TEXTURE2D_ARGS(_DryNrm, sampler_GrassTex), _DryMean.rgb, uv, dx, dy, sc, near, nts, dry);
                            [branch] if (soil > 0.02) rs = QuestLayer(TEXTURE2D_ARGS(_SoilTex, sampler_GrassTex), TEXTURE2D_ARGS(_SoilNrm, sampler_GrassTex), _SoilMean.rgb, uv, dx, dy, sc, near, nts, soil);
                            half sum = share.x + share.y + share.z; share *= lerp(1.0, half3(dot(rg, 0.333), dot(rd, 0.333), dot(rs, 0.333)), 0.7); share *= sum / max(share.x + share.y + share.z, 0.001);
                            c += rg * lerp(tint, _GrassMean.rgb, mixRaw) * swathe * share.x + rd * lerp(tint, _DryMean.rgb, mixRaw) * share.y + rs * lerp(tint, half3(0.098, 0.080, 0.045), 0.72) * share.z;
                            [branch] if (dune > 0.02)
                            {
                                half3 beach = lerp(half3(0.62, 0.54, 0.40), half3(0.36, 0.31, 0.23), 1.0 - smoothstep(-0.2, 0.5, rel)), dunes = lerp(half3(0.62, 0.42, 0.205), half3(0.76, 0.565, 0.315), saturate(n2 * 0.8 + rel * 0.012));
                                c += dune * QuestLayer(TEXTURE2D_ARGS(_SandTex, sampler_GrassTex), TEXTURE2D_ARGS(_SandNrm, sampler_GrassTex), _SandMean.rgb, uv, dx, dy, sc, near, nts, dune) * lerp(beach, dunes, desert);
                            }
                            if (_Horizon > 0.5) c *= lerp(1.0, lerp(0.45, 0.95, ValueNoise(P.xz * 0.045)), i.mix.a);
                            c *= rest; nts *= rest;
                        }
                        n = nW + float3(nts.x, 0, nts.y);
                        half rk = rock * (1.0 - snow);
                        [branch] if (rk > 0.02)
                        {
                            // cliffs: two of the three sides, the ones that face you most
                            float3 an = abs(nW); float rt = t * 0.55; half3 rn = 0, dummy = 0;
                            float2 su = an.x > an.z ? P.zy : P.xy, sx = an.x > an.z ? dpx.zy : dpx.xy, sy = an.x > an.z ? dpy.zy : dpy.xy;
                            half top = smoothstep(0.55, 0.85, an.y); half3 r = 0;
                            [branch] if (top < 0.98) r += (1.0 - top) * QuestLayer(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), _RockMean.rgb, su * rt, sx * rt, sy * rt, sc, max(near, 0.5), rn, 1.0 - top);
                            [branch] if (top > 0.02) r += top * QuestLayer(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), TEXTURE2D_ARGS(_RockNrm, sampler_GrassTex), _RockMean.rgb, P.xz * rt, dpx.xz * rt, dpy.xz * rt, sc, near, dummy, top);
                            half band = ValueNoise(float2(rel * 0.06 + n2 * 5.0, 3.0 + n1 * 1.5)); half3 st = lerp(half3(0.255, 0.235, 0.205), half3(0.335, 0.325, 0.315), band);
                            st = lerp(st, half3(0.215, 0.215, 0.130), smoothstep(0.55, 0.85, nW.y) * (1.0 - smoothstep(180.0, 260.0, rel)) * 0.6);
                            st = lerp(st, lerp(half3(0.40, 0.225, 0.125), half3(0.53, 0.345, 0.205), band), desert);
                            c += pow(max(r, 0.0), 1.45) * st * rk;
                            n += ((an.x > an.z ? float3(0, rn.y, rn.x) : float3(rn.x, rn.y, 0)) + float3(dummy.x, 0, dummy.y)) * 2.0 * rk;
                        }
                        [branch] if (snow > 0.02) { half3 sn = 0; c += snow * half3(0.80, 0.83, 0.88) * QuestLayer(TEXTURE2D_ARGS(_SnowTex, sampler_GrassTex), TEXTURE2D_ARGS(_SnowNrm, sampler_GrassTex), _SnowMean.rgb, uv * 0.5, dx * 0.5, dy * 0.5, sc, near, sn, 1.0); n += float3(sn.x, 0, sn.y) * snow; }
                        a = c; n = normalize(n); gloss = soil * swamp * 0.35 + snow * 0.25;
                    }
                }
                else if (idx == 5 || idx == 6 || idx == 23)
                {
                    float2 uv = P.xz * _Tiling * 1.6; half3 r = SAMPLE_TEXTURE2D_GRAD(_AsphaltTex, sampler_GrassTex, uv, dpx.xz * _Tiling * 1.6, dpy.xz * _Tiling * 1.6).rgb;
                    half fade = saturate(1.5 - far / 1400.0);      // part of the texture's own light grey, or roads look like tar
                    a = lerp(pal, lerp(pal * r / max(_AsphaltMean.rgb, 0.03), r, _RawMix), fade); gloss = 0.2;
                }
                else if (idx <= 4 || idx == 24)
                {
                    float2 uv = P.xz * _Tiling, dx = dpx.xz * _Tiling, dy = dpy.xz * _Tiling; half3 r, mean; half fade = saturate(1.5 - far / 1400.0);
                    if (idx == 3) { mean = _SoilMean.rgb; r = SAMPLE_TEXTURE2D_GRAD(_SoilTex, sampler_GrassTex, uv, dx, dy).rgb; }
                    else if (idx == 2 || idx == 24) { mean = _DryMean.rgb; r = SAMPLE_TEXTURE2D_GRAD(_DryTex, sampler_GrassTex, uv, dx, dy).rgb; }
                    else { mean = _GrassMean.rgb; r = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GrassTex, uv, dx, dy).rgb; }
                    a = lerp(pal, lerp(pal * r / max(mean, 0.03), r, _RawMix), fade);
                }
                Light sun = GetMainLight(TransformWorldToShadowCoord(P));
                float3 V = GetWorldSpaceNormalizeViewDir(P); half3 lit = sun.color * saturate(dot(n, sun.direction)) * sun.shadowAttenuation;
                half3 c = a * (SampleSH(n) + lit) + lit * pow(saturate(dot(n, normalize(sun.direction + V))), 28.0) * gloss * 0.5;
                half flat5 = pow(1.0 - saturate(dot(n, V)), 5.0); if (_A3SkyMid.w > 0.5) c += _A3SkyMid.rgb * (0.025 + (0.05 + 0.25 * gloss) * flat5);      // the sky shines on the ground, most at a flat angle
                #if defined(_CLUSTER_LIGHT_LOOP)
                // the moon (NightWindows) is a second sun: it shines everywhere, so it is not in the list of nearby lamps below
                for (uint m = 0; m < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); m++) { Light l = GetAdditionalLight(m, P); c += a * l.color * saturate(dot(n, l.direction)); }
                #endif
                #if defined(_ADDITIONAL_LIGHTS) || defined(_CLUSTER_LIGHT_LOOP)
                [branch] if (far < 420.0)                                       // lamps and landing lights on the ground
                {
                    InputData inputData = (InputData)0; inputData.positionWS = P; inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                    uint count = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(count)
                        Light l = GetAdditionalLight(lightIndex, P); c += a * l.color * (l.distanceAttenuation * saturate(dot(n, l.direction)));
                    LIGHT_LOOP_END
                }
                #endif
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                half h = 1.0 - ComputeFogIntensity(i.fogFactor);
                #if defined(FOG_LINEAR)
                h = max(h, smoothstep(0.80, 0.985, far * min(unity_FogParams.z, -1e-6) / -unity_FogParams.w));
                #endif
                float rise = saturate((P.y - GetCameraPositionWS().y) / max(far, 1.0)); half3 back = unity_FogColor.rgb;
                if (_A3SkyMid.w > 0.5) back = lerp(back, lerp(_A3SkyMid.rgb, _A3SkyTop.rgb, smoothstep(0.10, 0.68, rise)), smoothstep(0.0, 0.19, rise));
                h *= lerp(1.0, 0.86, smoothstep(120.0, 420.0, i.rel) * (1.0 - smoothstep(0.6, 0.95, h)));
                c = lerp(c, back, h);
                #endif
                return half4(c, 1);
            }
            #endif

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i); UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 nW = normalize(i.normalWS);
                half3 pal = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                int idx = (int)floor(saturate(i.uv.x) * 7.999) + 8 * (int)floor(saturate(i.uv.y) * 7.999);

                #if defined(_A3_LITE)
                return QuestGround(i, nW, pal, idx);
                #endif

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
                bool ground = i.uv.x > 5.0;
                if (ground)
                {
                    detail = 0;                                   // handled here, at every distance
                    if (_Horizon > 0.5 && i.rel < 0.0)
                    { albedo = lerp(_WaterFar.rgb, half3(0.030, 0.036, 0.018), saturate(i.uv.y)); smooth = 0.86; nOut = float3(0, 1, 0); }
                    else NaturalGround(saturate(i.uv.x - 10.0), saturate(i.uv.y), i.mix.a, i.mix.rgb * _BaseColor.rgb, i.positionWS, nW, i.rel, dist, albedo, smooth, nOut);
                }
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
                // Aerial perspective: the haze takes the colour of the sky behind the pixel, so far ridges
                // melt into the sky instead of ending in a hard edge.
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                {
                    half haze = 1.0 - ComputeFogIntensity(id.fogCoord);
                    #if defined(FOG_LINEAR)
                    float fogEnd = -unity_FogParams.w / min(unity_FogParams.z, -1e-6);
                    haze = max(haze, smoothstep(0.80, 0.985, dist / fogEnd));      // radial, so nothing shows at the screen edges
                    #endif
                    float up = saturate((i.positionWS.y - GetCameraPositionWS().y) / max(dist, 1.0));
                    half3 sky = unity_FogColor.rgb;
                    if (_A3SkyMid.w > 0.5)
                        sky = lerp(sky, lerp(_A3SkyMid.rgb, _A3SkyTop.rgb, smoothstep(0.10, 0.68, up)), smoothstep(0.0, 0.19, up));
                    // haze is thinner above the valleys, but never so thin that the far edge shows
                    haze *= lerp(1.0, 0.86, smoothstep(120.0, 420.0, i.rel) * (1.0 - smoothstep(0.6, 0.95, haze)));
                    c.rgb = lerp(c.rgb, sky, haze);
                }
                #endif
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
