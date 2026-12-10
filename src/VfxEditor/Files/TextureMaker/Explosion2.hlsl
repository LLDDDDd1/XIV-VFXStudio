uniform float cCameraPan;
uniform float cExplosionSpeed;
uniform float cExplosionDensity;
uniform float cEmission;
uniform float cBloom;
uniform float cColor;
#define R(p, a) p=cos(a)*p + sin(a)*v2(p.y,-p.x)
float3 hash(float3 p) {
  p = v3(dot(p, v3(127.1, 311.7, 74.7)),
           dot(p, v3(269.5, 183.3, 246.1)),
           dot(p, v3(113.5, 271.9, 124.6)));
  return -1.0 + 2.0 * frac(sin(p)*43758.5453123);
}
float noise_(in float3 p) {
  float3 i = floor(p);
  float3 f = frac(p);
  float3 u = f*f*(3.0-2.0*f);
  return lerp(lerp(lerp(dot(hash(i + v3(0.0,0.0,0.0)), f-v3(0.0,0.0,0.0)),
                     dot(hash(i + v3(1.0,0.0,0.0)), f-v3(1.0,0.0,0.0)), u.x),
                 lerp(dot(hash(i + v3(0.0,1.0,0.0)), f-v3(0.0,1.0,0.0)),
                     dot(hash(i + v3(1.0,1.0,0.0)), f-v3(1.0,1.0,0.0)), u.x), u.y),
             lerp(lerp(dot(hash(i + v3(0.0,0.0,1.0)), f-v3(0.0,0.0,1.0)),
                     dot(hash(i + v3(1.0,0.0,1.0)), f-v3(1.0,0.0,1.0)), u.x),
                 lerp(dot(hash(i + v3(0.0,1.0,1.0)), f-v3(0.0,1.0,1.0)),
                     dot(hash(i + v3(1.0,1.0,1.0)), f-v3(1.0,1.0,1.0)), u.x), u.y), u.z);
}
float fbm(float3 p) {
  return noise_(p*0.6125)*0.5 + noise_(p*0.125)*0.25 + noise_(p*0.25)*0.125 + noise_(p*0.4)*0.2;
}
float sphere(float3 p, float r) {
  return length(p)-r;
}
static const float nudge = 4.0; 
static float normalizer = 1.0 / sqrt(1.0 + nudge*nudge); 
float spiralNoiseC(float3 p) {
  float n = -gmod(time * 0.8 * cExplosionSpeed, -2.1); 
  float iter = 2.0;
  for (int i=0; i<8; i++) {
    n += -abs(sin(p.y*iter) + cos(p.x*iter)) / iter; 
    p.xy += v2(p.y, -p.x) * nudge;
    p.xy *= normalizer;
    p.xz += v2(p.z, -p.x) * nudge;
    p.xz *= normalizer;
    iter *= 1.733733;
  }
  return n;
}
float volumetricExplosion(float3 p) {
  float final = sphere(p, 4.0);
  final += fbm(p*50.0 * cExplosionDensity);
  final += spiralNoiseC(p.zxy*0.4132+333.0)*3.0; 
  return final;
}
float map(float3 p) {
  R(p.xz, cCameraPan * PI2);
  return volumetricExplosion(p/0.6)*0.6; 
}
float3 computeColor(float density, float radius) {
  float3 result = lerp(v3(1.0, 0.9, 0.8), v3(0.4, 0.15, 0.1), density);
  float3 colCenter = 7.0 * v3(0.8, 1.0, 1.0);
  float3 colEdge = 1.5 * v3(0.48, 0.53, 0.5);
  result *= lerp(colCenter, colEdge, min((radius + 0.05)/0.9, 1.15));
  return result;
}
bool raySphereIntersect(float3 org, float3 dir, out float near, out float far) {
  float b = dot(dir, org);
  float c = dot(org, org) - 8.0;
  float delta = b*b - c;
  if (delta < 0.0) return false;
  float deltasqrt = sqrt(delta);
  near = -b - deltasqrt;
  far = -b + deltasqrt;
  return far > 0.0;
}
float3 toneMapFilmicALU(float3 c) {
  c = max(v3(0), c - v3(0.004));
  c = (c * (6.2*c + v3(0.5))) / (c * (6.2 * c + v3(1.7)) + v3(0.06));
  return c;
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
float3 rd = normalize(v3((pin.coord.xy - 0.5*resolution.xy) / resolution.y, 1.0));
float3 ro = v3(0.0, 0.0, -6.0);
#ifdef DITHERING
float2 seed = pin.uv + frac(time);
#endif
float ld = 0.0, td = 0.0, w = 0.0;
float d = 1.0, t = 0.0;
const float h = 0.1;
float4 sum = v4(0.0);
float min_dist = 0.0, max_dist = 0.0;
if (raySphereIntersect(ro, rd, min_dist, max_dist)) {
  t = min_dist * step(t, min_dist);
  for (int i=0; i<86; i++) {
    float3 pos = ro + t*rd;
    if (td > 0.9 || d < 0.12*t || t > 10.0 || sum.a > 0.99 || t > max_dist) break;
    float d = map(pos);
    d = abs(d) + 0.07;
    d = max(d, 0.03);
    float3 ldst = v3(0.0) - pos;
    float lDist = max(length(ldst), 0.001);
    float3 lightColor = v3(1.0, 0.5, 0.25);
    sum.rgb += (lightColor / exp(lDist*lDist*lDist*0.15)/(30.0 - 20.0 * cBloom));
    if (d < h) {
      ld = h - d;
      w = (1.0 - td) * ld;
      td += w + 1.0 / 200.0;
      float4 col = v4(computeColor(td, lDist), td);
      sum += sum.a * v4(sum.rgb, 0.0) * cEmission / lDist;
      col.a *= 0.2;
      col.rgb *= col.a;
      sum = sum + col*(1.0 - sum.a);
    }
    td += 1.0 / 70.0;
    #ifdef DITHERING
    d = abs(d) * (0.8 + 0.2*rand2(seed*v2(i)*0.123));
    #endif
    t += max(d * 0.08 * max(min(length(ldst), d), 2.0), 0.01);
  }
  sum *= 1.0 / exp(ld * 0.2) * 0.8;
  sum = clamp(sum, 0.0, 1.0);
  sum.xyz = sum.xyz * sum.xyz * (3.0 - 2.0 * sum.xyz);
}
float3 gray = v3(rgb2gray(sum.xyz));
sum.xyz = lerp(gray, sum.xyz, cColor);
#ifdef TOENMAPPING
pout.color = toneMapFilmicALU(sum.xyz*2.02);
#else
pout.color = sum.xyz;
#endif
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
