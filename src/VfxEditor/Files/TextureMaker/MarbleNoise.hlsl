uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cScale;
uniform float cFrequency;
float combinedNoise(float2 p) {
  float s = 0.5;
  float v = 0.0;
  for (int i=0; i<3; i++) {
    v += s*snoise(p/s);
    s *= 0.4;
  }
  return v;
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
float2 pos = pin.coord / cScale;
float2 dpos = v2(pos.x - pos.y, pos.x + pos.y);
dpos = mul(rotate2d(radians(time*5.0)), dpos);
dpos += 0.12 * combinedNoise(dpos);
dpos += 0.25 * snoise(0.5*dpos*v2(0.5,1.0));
float graph = 0.5 + sin(dpos.x * cFrequency) / 2.0;
pout.color = v3(graph);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
