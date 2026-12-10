uniform float cIntensity;
uniform float cDensity;
uniform float cThickness;
uniform float cColor;
static const float3 sunDir = normalize(v3(-0.6, 0.4, 0.6));
float cloudsHash(float n) { return frac(sin(n)*43578.5453123); }
float cloudsNoise(in float3 x) {
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float n = p.x + p.y*157.0 + 113.0*p.z;
  return 2.0 * lerp(lerp(lerp(cloudsHash(n+0.0), cloudsHash(n+1.0), f.x),
                       lerp(cloudsHash(n+157.0), cloudsHash(n+158.0), f.x), f.y),
                   lerp(lerp(cloudsHash(n+113.0), cloudsHash(n+114.0), f.x),
                       lerp(cloudsHash(n+270.0), cloudsHash(n+271.0), f.x), f.y), f.z)-1.0;
}
float cloudsFbm(in float3 pos, int layers, float AM, float FM) {
  float sum = 0.0;
  float amplitude = 1.0;
  for (int i=0; i<16; ++i) {
    if (i >= layers) break;
    sum += amplitude * cloudsNoise(pos);
    amplitude *= AM;
    pos *= FM;
  }
  return sum;
}
float clouds(in float3 p) {
  return 0.01 * cloudsFbm(0.9*v3(0.2,0.2,0.3)*(p+v3(0.0,0.0,3.0*time)), 7, 0.5, 4.0);
}
float2 renderNoise(in float3 ro, in float3 rd) {
  float tmin = 10.0;
  float tmax = 10.0 + 10.0*cDensity;
  float delta = 0.1;
  float sum = 0.0;
  float t = tmin;
  for (int i=0; i<100; ++i) {
    if (t >= tmax) break;
    float3 pos = ro + t*rd;
    float d = max(0.0, clouds(pos));
    sum = sum*(1.0-d)+d;
    if (sum > 0.99) break;
    t += delta;
  }
  return v2(sum, t);
}
float shadeClouds(in float3 ro, in float3 rd) {
  float sum = 0.0;
  float t = 0.0;
  float delta = 0.1;
  for (int i=0; i<5; ++i) {
    float3 pos = ro + rd*t;
    float d = max(0.0, clouds(pos));
    sum = sum*(1.0-d)+d;
    if (sum > 0.99) break;
    t += delta;
  }
  return sum;
}
float3 render(in float3 ro, in float3 rd) {
  const float3 sky = v3(0.0, 0.0, 0.0);
  float3 att = lerp(v3(0.0), v3(0.2, 0.5, 0.9), cColor);
  float2 ns = renderNoise(ro, rd);
  float3 pos = ro + rd*ns.y;
  float shad = 1.0; 
  float density = ns.x;
  float inv = 1.0 - density;
  float w = 1.8 * (0.5 * rd.y + 0.5) * cIntensity;
  float3 cl = shad * w * 1.0 * lerp(v3(1.0), inv*att, sqrt(density));
  if (density < 0.1) return lerp(sky, cl, max(0.0, density)*10.0*cThickness);
  return cl;
}
float3 render(float2 ndc, float aspectRatio) {
  float3 o = v3(0.0, 0.0, 0.0);
  const float fov = 2.0 * PI / 3.0;
  const float scaleX = tan(fov / 2.0);
  float3 right = v3(1.0, 0.0, 0.0) * scaleX;
  float3 forward = v3(0.0, 0.0, 1.0);
  float3 up = v3(0.0, 1.0, 0.0) * scaleX * aspectRatio;
  float3 rd = normalize(forward + ndc.x*right + ndc.y*up);
  return render(o, rd);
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
float2 ndc = 2.0 * pin.coord.xy / resolution.xy - 1.0;
float3 col = render(ndc, resolution.y / resolution.x);
pout.color = sqrt(col);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
