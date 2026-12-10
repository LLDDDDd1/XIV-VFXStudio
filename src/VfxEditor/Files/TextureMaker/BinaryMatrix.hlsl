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
float2 I = pin.coord+v2(16,32);
float g = 3.0 - length((modf(I/v2(16,32),I)-0.5)*m2(12,12,32,12)[int(length(I)*1e5-time)&1]); 
float3 o = v3(g, g, g);
o *= m3(2.0,2.0,2.0, 2.8,2.8,2.8, 2.0,2.0,2.0)[int(length(I)*1e5-time)&1] - o;
pout.color = o;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
