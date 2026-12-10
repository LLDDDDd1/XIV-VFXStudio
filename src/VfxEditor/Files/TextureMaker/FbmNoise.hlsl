float fbm(float2 uv) {
  float n = 0.5;
  float f = 1.0;
  float l = 0.2;
  for (int i=0; i<8; i++) {
    if (i >= cNoiseOctave) break;
    n += snoise(v3(uv*f, time))*l;
    f *= cNoiseFrequency * 8.0;
    l *= cNoiseAmplitude;
  }
  return n;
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
float2 p = pin.uv - time*0.1;
float lum = fbm(pin.uv);
pout.color = v3(lum);
float graph = fbm(pin.uv.xx);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
