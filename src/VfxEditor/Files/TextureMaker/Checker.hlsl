uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cWidth;
uniform float cHeight;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float scale = min(resolution.x, resolution.y);
float width = resolution.x / scale;
float height = resolution.y / scale;
float2 xy = pin.coord / scale - v2(width/2.0, height/2.0);
xy = mul(rotate2d(radians(time*5.0)), v2(xy));
float tile = floor(sin(xy.x*cWidth) * sin(xy.y*cHeight) + 1.0);
pout.color = v3(tile);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
