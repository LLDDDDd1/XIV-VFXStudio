uniform float2 cDirection;
uniform float cPowerExponent;
uniform float cOffset;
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
float len = length(cDirection);
if (len == 0.0) {
  pout.color = v3(1.0);
} else {
  float2 n = normalize(cDirection);
  float2 pos = pin.position - (-cDirection);
  float t = (dot(pos, n) * 0.5 + cOffset) / len;
  float r = rand(v2(pin.uv.x, 0.0)) + 1e-6;
  float a = 1.0 / (1.0 - r);
  t = a*t - a*r;
  t = pow(t, cPowerExponent);
  pout.color = v3(t);
}
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
