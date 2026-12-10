uniform float cNoiseScale;
uniform float cOffset;
float hash(float n) {
  return frac(sin(n)*758.5453);
}
float noise3d(in float3 x) {
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float n = p.x + p.y * 157.0 + 113.0 * p.z;
  return lerp(lerp(lerp(hash(n+0.0), hash(n+1.0), f.x),
                 lerp(hash(n+157.0), hash(n+158.0), f.x), f.y),
             lerp(lerp(hash(n+113.0), hash(n+114.0), f.x),
                 lerp(hash(n+270.0), hash(n+271.0), f.x), f.y), f.z);
}
float noise2d(in float2 x) {
  float2 p = floor(x);
  float2 f = smoothstep(0.0, 1.0, frac(x));
  float n = p.x + p.y * 57.0;
  return lerp(lerp(hash(n+0.0), hash(n+1.0), f.x), lerp(hash(n+57.0), hash(n+58.0), f.x), f.y);
}
float configurablenoise(float3 x, float c1, float c2) {
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float h2 = c1;
  float h1 = c2;
  float n = p.x + p.y*h1+h2*p.z;
  return lerp(lerp(lerp(hash(n+0.0), hash(n+1.0), f.x),
                 lerp(hash(n+h1), hash(n+h1+1.0), f.x), f.y),
             lerp(lerp(hash(n+h2), hash(n+h2+1.0), f.x),
                 lerp(hash(n+h1+h2), hash(n+h1+h2+1.0), f.x), f.y), f.z);
}
float supernoise3d(float3 p) {
  float a = configurablenoise(p, 883.0, 971.0);
  float b = configurablenoise(p+0.5, 113.0, 157.0);
  return (a+b)*0.5;
}
float supernoise3dX(float3 p) {
  float a = configurablenoise(p, 883.0, 971.0);
  float b = configurablenoise(p+0.5, 113.0, 157.0);
  return (a*b);
}
float fbmHI(float3 p, float dx) {
  p *= 1.2;
  float a = 0.0;
  float w = 1.0;
  float wc = 0.0;
  for (int i=0; i<8; i++) {
    if (i >= cNoiseOctave) break;
    a += clamp(2.0 * abs(0.5 - supernoise3dX(p)) * w, 0.0, 1.0);
    wc += w;
    w *= cNoiseFrequency;
    p = p * dx;
    a *= cNoiseAmplitude;
  }
  return a / wc;
}
#define clouds pow(smoothstep(0.36 - supernoise3d(mx * 0.3 + time * 0.1) * 1.0, 0.46, supernoise3d(mx * 2.0) * fbmHI(mx * 6.0 + 5.0*fbmHI(mx.yxz * 1.0 + time * 0.001, 2.0) * 0.5 - time * 0.01, 2.8)), 3.0);
float intersectcloudscovonly(float3 start) {
  float3 mx = start;
  return clouds
}
uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float2 position = pin.uv + cOffset;
position *= cNoiseScale * 10.0;
float color = intersectcloudscovonly(v3(position.x, time * 0.03, position.y));
pout.color = v3(color);
float graph = color;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
