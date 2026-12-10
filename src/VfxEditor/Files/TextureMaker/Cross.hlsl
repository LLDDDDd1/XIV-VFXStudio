uniform float cIntensity;
uniform float cPowerExponent;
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
float minBright = 0.01;
float maxBright = 0.04;
float magnitude = (minBright + abs(sin(time) * (maxBright - minBright)));
float2 dist = abs(pin.position);
float longDist = max(dist.x, dist.y);
dist += longDist / 40.0 * (1.0 - cIntensity) * 10.0;
float2 uv = magnitude / dist;
float t = (uv.x + uv.y) / 2.0;
t = pow(t, cPowerExponent);
pout.color = v3(t);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
