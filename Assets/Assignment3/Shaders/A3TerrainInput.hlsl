#ifndef A3_TERRAIN_INPUT
#define A3_TERRAIN_INPUT
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

// _BaseMap = the 8 x 8 colour palette of the generated world; the mesh UVs point at a palette cell.
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half _Cutoff;
    half _Smoothness;
    float _Tiling;
    float _MacroTiling;
    half _MacroStrength;
    half _NormalStrength;
    half _RawMix;
    float _FadeStart;
    float _FadeEnd;
    half4 _GrassMean, _DryMean, _SoilMean, _RockMean, _SandMean, _SnowMean, _AsphaltMean;
    half4 _LayerSmoothnessA;   // grass, dry, soil, rock
    half4 _LayerSmoothnessB;   // sand, snow, asphalt, -
    float _GroundY;            // world height of the plain / water surface
    half _Cell;                // >= 0: use this palette cell everywhere (Unity Terrain has no palette UVs)
    half _Horizon;             // 1 = the far ring (uv2.x = height above the plain, water is painted on)
    half4 _WaterFar;           // water colour on the far ring
CBUFFER_END

TEXTURE2D(_GrassTex);   TEXTURE2D(_GrassNrm);
TEXTURE2D(_DryTex);     TEXTURE2D(_DryNrm);
TEXTURE2D(_SoilTex);    TEXTURE2D(_SoilNrm);
TEXTURE2D(_RockTex);    TEXTURE2D(_RockNrm);
TEXTURE2D(_SandTex);    TEXTURE2D(_SandNrm);
TEXTURE2D(_SnowTex);    TEXTURE2D(_SnowNrm);
TEXTURE2D(_AsphaltTex); TEXTURE2D(_AsphaltNrm);
SAMPLER(sampler_GrassTex);   // one repeat/trilinear sampler for every layer
#endif
