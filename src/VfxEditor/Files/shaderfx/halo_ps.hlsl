// The picture of the sample shader effect: a burning ring drawn on one square.
// STEP 0: one flat colour, to see that the shader is used at all
// STEP 1: the ring, moving with the game's own time
// STEP 2: the same, filled as far as COLOR.a says (the clock bone, see clock_vs.hlsl)

cbuffer g_PbrParameterCommon : register(b1) { float4 pbr[5]; }; // pbr[0].x: the game's running time in seconds
Texture2D g_SamplerNormal : register(t0);                       // the material's "normal map" place holds our noise
SamplerState g_SamplerNormal_S : register(s0);

static const float TAU = 6.2831853;

float4 PS(float4 pos : SV_POSITION, float4 color : COLOR0, float4 uv : TEXCOORD0) : SV_TARGET {
#if STEP == 0
    return float4(float3(0.05, 0.45, 1.0) * 0.6, 0.6);
#else
    float time = pbr[0].x;
    float2 p = uv.xy * 2 - 1;
    float r = length(p);
    float turn = frac(atan2(p.x, -p.y) / TAU + 1); // 0 at the top, clockwise

    // The noise repeats, so whole numbers of repeats around the ring leave no seam
    float wide = g_SamplerNormal.SampleLevel(g_SamplerNormal_S, float2(turn * 3, r * 0.8 - time * 0.20), 0).r;
    float fine = g_SamplerNormal.SampleLevel(g_SamplerNormal_S, float2(turn * 5 + wide * 0.1, r * 1.5 - time * 0.45), 0).g;

    float band = exp(-pow((r - 0.60) * 26, 2)) * (0.7 + 0.6 * wide);
    float reach = 0.66 + 0.34 * wide;
    float flame = smoothstep(0.57, 0.62, r) * saturate((reach - r) / 0.16) * fine * 1.5;
    float marks = exp(-pow((r - 0.48) * 70, 2)) * step(frac(turn * 24 + time * 0.25), 0.55);
    float light = band + flame + marks * 0.8;
#if STEP == 2
    float filled = saturate((color.a * 1.02 - turn) * 60) * step(0.004, color.a);
    light *= lerp(0.10, 1.0, filled);
#endif
    light *= saturate((1 - r) * 12); // never touches the edge of the square
    clip(light - 0.004);
    float3 hue = lerp(float3(1.0, 0.16, 0.02), float3(1.0, 0.72, 0.28), saturate(light * 0.8));
    float a = saturate(light * 0.8);
    return float4(hue * light, a);
#endif
}

float4 Nothing(float4 pos : SV_POSITION) : SV_TARGET { discard; return 0; }
