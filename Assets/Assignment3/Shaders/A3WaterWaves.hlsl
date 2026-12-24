#ifndef A3_WATER_WAVES
#define A3_WATER_WAVES
// Wind waves for the generated lakes and rivers (used by the ShoreLine water shader).
// One set of six travelling waves drives everything: the vertices near the camera really move, and every pixel gets the
// matching slope, so the far water still shows moving swell, wind streaks and sun glitter after the geometry goes flat.
// Off (0) unless LowPolyWorld sets _A3Sea, so other scenes that use the same water are not affected.
float4 _A3Sea;      // x,y = wind direction, z = sea state (0 calm, 1 breezy, 1.8 storm), w = time

static const float A3_Len[6]   = { 96.0, 61.0, 38.0, 24.0, 14.5, 8.5 };     // wavelength, world units (2.4 = 1 m)
static const float A3_Slope[6] = { 0.050, 0.060, 0.066, 0.070, 0.074, 0.070 };
static const float A3_Turn[6]  = { 0.10, -0.42, 0.55, -0.85, 1.05, -1.35 };  // angle off the wind, radians

float A3SeaHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float A3SeaNoise(float2 p)
{
    float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(A3SeaHash(i), A3SeaHash(i + float2(1, 0)), f.x), lerp(A3SeaHash(i + float2(0, 1)), A3SeaHash(i + 1.0), f.x), f.y);
}

// Height (units) and slope of the surface. footprint = size of a pixel (or of the mesh grid) on the water: waves too short
// to be resolved are faded out instead of flickering, and the share that was lost is returned in 'lost'.
void A3SeaWaves(float2 p, float footprint, int count, out float height, out float2 slope, out float crest, out float lost)
{
    height = 0; slope = 0; crest = 0; lost = 0;
    float sum = 0;
    float2 q = p;
    // wind comes in patches: smoother and rougher areas drift slowly across the lake
    float gust = 0.55 + 0.9 * A3SeaNoise(p * 0.0042 - _A3Sea.xy * _A3Sea.w * 0.03);
    // each wave comes in groups and its crests wander a little, otherwise six straight waves add up to a woven pattern from the air
    float n1 = A3SeaNoise(p * 0.0085 - _A3Sea.xy * _A3Sea.w * 0.020), n2 = A3SeaNoise(p.yx * 0.021 + 40.0);
    for (int i = 0; i < count; i++)
    {
        float s, c; sincos(A3_Turn[i], s, c);
        float2 d = float2(_A3Sea.x * c - _A3Sea.y * s, _A3Sea.x * s + _A3Sea.y * c);
        float k = 6.2831853 / A3_Len[i];
        float speed = sqrt(23.5 * k);                                  // deep water, gravity in world units
        float phase = dot(d, q) * k - speed * _A3Sea.w + i * 1.7 + (n1 * 7.0 + n2 * 3.5) * cos(i * 1.9);
        float e = exp(sin(phase) - 1.0);                               // sharp crests, long flat troughs
        float w = 1.0 - smoothstep(0.16, 0.42, footprint / A3_Len[i]);
        float st = A3_Slope[i] * _A3Sea.z * (i < 2 ? 1.0 : gust) * (0.68 + 0.58 * sin(n1 * 11.0 + n2 * 6.0 + i * 2.4));
        float2 g = d * (st * cos(phase) * e * 1.6);
        height += st / k * (e - 0.47) * 1.6 * w;
        slope += g * w;
        crest += (e - 0.47) * w; sum += 1.0;
        lost += st * (1.0 - w);
        q -= g * A3_Len[i] * 0.35;                                     // small waves bunch up on the big ones
    }
    crest /= sum;
}

// Vertex: lifts the surface. depth = water depth under the vertex, so waves die out on the beach.
float A3SeaLift(float3 positionWS, float depth)
{
    if (_A3Sea.z <= 0.001) return 0;
    float fade = 1.0 - smoothstep(260.0, 700.0, distance(positionWS.xz, _WorldSpaceCameraPos.xz));
    fade *= smoothstep(0.2, 5.0, depth);
    if (fade <= 0.001) return 0;
    float h, c, l; float2 s;
    A3SeaWaves(positionWS.xz, 7.8, 4, h, s, c, l);
    return h * fade;
}

// Pixel: normal, whitecaps, and how much smoothness to take away for the ripples that are too small to see.
void A3SeaSurface(float3 positionWS, float depth, inout half3 normalWS, out half foam, out half crestOut, out half rough)
{
    foam = 0; crestOut = 0; rough = 0;
    if (_A3Sea.z <= 0.001) return;
    float2 p = positionWS.xz;
    float footprint = max(length(ddx(p)), length(ddy(p)));
    float h, crest, lost; float2 slope;
    A3SeaWaves(p, footprint, 6, h, slope, crest, lost);
    float shallow = smoothstep(0.0, 3.5, depth);
    slope *= lerp(0.35, 1.0, shallow);
    normalWS = normalize(normalWS + half3(-slope.x, 0.0, -slope.y) * 1.35);
    crestOut = saturate(crest * 1.6 + 0.35) * shallow;
    // whitecaps: only on the tops, broken up, more of them as the wind gets up
    float tear = A3SeaNoise(p * 0.33 + _A3Sea.w * 0.25) * 0.6 + A3SeaNoise(p * 0.9 - _A3Sea.w * 0.4) * 0.4;
    float cap = smoothstep(0.20, 0.34, crest - 0.16 * (1.35 - _A3Sea.z)) * smoothstep(0.42, 0.75, tear);
    foam = cap * shallow * (1.0 - smoothstep(1.5, 6.0, footprint)) * saturate(_A3Sea.z);
    rough = saturate(lost * 1.1);
}
#endif
