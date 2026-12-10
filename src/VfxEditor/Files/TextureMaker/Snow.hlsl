uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cSpeed;
uniform float cScale;
uniform float cDensity;
uniform float cRange;
static float t = 0.0;
float2 snowHash(in float2 p) {
  return cos(t + sin(mul(p, m2(17., 5., 3., 257.)) - p) * 1234.5678);
}
float snowNoise(in float2 p) {
  const float K1 = (sqrt(3.)-1.)/2.;
  const float K2 = (3.-sqrt(3.))/6.;
  float2 i = floor(p+(p.x + p.y)*K1);
  float2 a = p - i + (i.x + i.y)*K2;
  float2 o = (a.x > a.y) ? v2(1., 0.) : v2(0., 1.);
  float2 b = a - o + K2;
  float2 c = a - 1. + 2. * K2;
  float3 h = (.5 - v3(dot(a,a), dot(b,b), dot(c,c))) * 3.;
  float3 n = v3(dot(a,snowHash(i)), dot(b, snowHash(i+o)), dot(c, snowHash(i+1.)));
  return dot(n, h*h*h*h*h)*.5 + .5;
}
float snow(float2 uv, float scale) {
  float w = smoothstep(1., 0., -uv.y * (scale / 40.0));
  uv += t/scale;
  uv.y += t/scale;
  uv.x += sin(uv.y + t*.25)/scale;
  uv *= scale;
  float2 s = floor(uv);
  float2 f = frac(uv);
  float k = 4.;
  float2 p = .5 + .3 * sin(11. * frac(sin(mul(m2(7., 3., 6., 5.), (s+scale)))*5.)) - f;
  float d = length(p);
  k = min(d,k);
  k = smoothstep(0., k, sin(f.x + f.y)*.01);
  return w*k*(cScale*5.0);
}

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
t = time * cSpeed;
float c = .0;
if (cDensity > 4.) c += snow(pin.uv, 30.);
if (cDensity > 3.) c += snow(pin.uv, 15.);
if (cDensity > 2.) c += snow(pin.uv, 10.);
c += snow(pin.uv, 5.);
if (cDensity > 1. && cDensity < 5.5) c += snow(pin.uv, 3.);
float3 finalColor = v3(c*.6);
float2 v = pin.position;
finalColor *= (.5+cRange - sqrt((v.x*v.x) + (v.y*v.y)))*2.5;
pout.color = finalColor;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
