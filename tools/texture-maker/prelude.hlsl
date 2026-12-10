// Written by tools/texture-maker from EffectTextureMaker (https://github.com/mebiusbox/pixy.js, MIT, (c) 2017 mebiusbox software).
static float4 Frag, Out;
SamplerState Wrap : register(s0);
#define SAMPLE(t, uv) t.Sample(Wrap, (uv) * float2(1, -1))
#define gmod(x, y) ((x) - (y) * floor((x) / (y)))
float2 v2(float a) { return a.xx; } float2 v2(float a, float b) { return float2(a, b); } float2 v2(float2 a) { return a; } float2 v2(float3 a) { return a.xy; } float2 v2(float4 a) { return a.xy; }
float3 v3(float a) { return a.xxx; } float3 v3(float a, float b, float c) { return float3(a, b, c); } float3 v3(float2 a, float b) { return float3(a, b); } float3 v3(float a, float2 b) { return float3(a, b); } float3 v3(float3 a) { return a; } float3 v3(float4 a) { return a.xyz; }
float4 v4(float a) { return a.xxxx; } float4 v4(float a, float b, float c, float d) { return float4(a, b, c, d); } float4 v4(float3 a, float b) { return float4(a, b); } float4 v4(float a, float3 b) { return float4(a, b); } float4 v4(float2 a, float2 b) { return float4(a, b); }
float4 v4(float2 a, float b, float c) { return float4(a, b, c); } float4 v4(float a, float2 b, float c) { return float4(a, b, c); } float4 v4(float a, float b, float2 c) { return float4(a, b, c); } float4 v4(float4 a) { return a; }
int2 i2(int a, int b) { return int2(a, b); } int2 i2(float2 a) { return int2(a); } int3 i3(int a, int b, int c) { return int3(a, b, c); }
float2x2 m2(float a, float b, float c, float d) { return float2x2(a, b, c, d); } float2x2 m2(float2 a, float2 b) { return float2x2(a, b); } float2x2 m2(float2 a, float b, float c) { return float2x2(a, b, c); } float2x2 m2(float4 a) { return float2x2(a); }
float3x3 m3(float3 a, float3 b, float3 c) { return float3x3(a, b, c); } float3x3 m3(float a) { return float3x3(a, 0, 0, 0, a, 0, 0, 0, a); }
float3x3 m3(float a, float b, float c, float d, float e, float f, float g, float h, float i) { return float3x3(a, b, c, d, e, f, g, h, i); }
float gatan(float a) { return atan(a); } float2 gatan(float2 a) { return atan(a); } float gatan(float y, float x) { return atan2(y, x); } float2 gatan(float2 y, float2 x) { return atan2(y, x); }
// Stands in for the one picture a generator (Grunge) loads.
float spot(float2 p) { return frac(sin(dot(gmod(p, 64), float2(12.9898, 78.233))) * 43758.5453); }
float soft(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f); return lerp(lerp(spot(i), spot(i + float2(1, 0)), f.x), lerp(spot(i + float2(0, 1)), spot(i + 1), f.x), f.y); }
float4 stain(float2 p) { p *= 64; return float4((soft(p / 8) * 0.4 + soft(p / 4) * 0.3 + soft(p) * 0.3).xxx, 1); }
