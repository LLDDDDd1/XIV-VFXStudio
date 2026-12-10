uniform float cNoiseScale;
uniform float cColor;
float3 normal(float3 v, float delta) {
  float2 coefficient = v2(
    snoise(v + v3(delta, 0.0, 0.0)) - snoise(v - v3(delta, 0.0, 0.0)),
    snoise(v + v3(0.0, delta, 0.0)) - snoise(v - v3(0.0, delta, 0.0))) / delta;
  coefficient *= 0.3;
  float3 req = v3(-coefficient.x, -coefficient.y, 1.0);
  return req / length(req);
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
float2 uv = pin.uv * cNoiseScale * 10.0;
float3 p = normal(v3(uv, time), 0.01);
p = (p + v3(1.0)) * 0.5;
float3 gray = v3(rgb2gray(p));
pout.color = lerp(gray, p, cColor);
float graph = gray.x;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
