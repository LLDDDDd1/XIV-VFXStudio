float fbm(float3 v) {
  float n = 0.0;
  n += 1.0000 * abs(snoise(v));
  n += 0.5000 * abs(snoise(v*2.0));
  n += 0.2500 * abs(snoise(v*4.0));
  n += 0.1250 * abs(snoise(v*8.0));
  float rn = 1.0 - n;
  return rn*rn;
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
float lum = fbm(v3(pin.uv * 16.0 * cNoiseFrequency, time));
pout.color = v3(lum);
float graph = fbm(v3(pin.uv.xx * 16.0 * cNoiseFrequency, time));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
