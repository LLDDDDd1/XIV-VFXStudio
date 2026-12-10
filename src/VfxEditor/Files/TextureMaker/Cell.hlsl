uniform float cIntensity;
uniform float cPowerExponent;
uniform float cSize;
float lengthSqr(float2 p) { return dot(p,p); }
float cellNoise(float2 p) {
  return frac(sin(frac(sin(p.x) * 43.13311) + p.y) * 31.0011);
}
float worley(float2 p) {
  float d = 1e30;
  for (int xo=-1; xo <= 1; ++xo) {
    for (int yo=-1; yo <= 1; ++yo) {
      float2 tp = floor(p) + v2(xo, yo);
      d = min(d, lengthSqr(p - tp - v2(cellNoise(tp))));
    }
  }
  return 5.0 * exp(-4.0 * abs(2.0*d - 1.0));
}
float fworley(float2 p) {
  return sqrt(sqrt(sqrt(
    1.0 * 
    sqrt(worley(p * 50.0 / cSize + 0.3 + time * -0.15)) * 
    1.0 )));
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
float t = fworley(pin.uv * resolution.xy / 1500.0) * cIntensity;
t = pow(t, cPowerExponent);
pout.color = v3(t);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
