uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
Texture2D tGrunge;
uniform float cRadius;
uniform float cScale;

void effect() {
PSInput pin;
  pin.position = (Frag.xy * 2.0 - resolution) / min(resolution.x, resolution.y);
  pin.mouse = v2(mouse.x * 2.0 - 1.0, -mouse.y * 2.0 + 1.0);
  pin.coord = Frag.xy;
  pin.uv = Frag.xy / resolution;
  PSOutput pout;
  pout.color = v3(0.0);
  pout.opacity = 1.0;
float2 p = pin.uv;
float pixelSize = 1.0;
float dx = gmod(p.x, pixelSize) - pixelSize*0.5;
float dy = gmod(p.y, pixelSize) - pixelSize*0.5;
p.x -= dx;
p.y -= dy;
float3 col = stain( lerp(3.0, 0.1, cScale) * pin.uv + v2(time*0.1)).rgb;
float bright = 0.3333*(col.r + col.g + col.b);
float dist = sqrt(dx*dx + dy*dy);
float rad = bright * pixelSize * 0.8 * cRadius;
float m = step(dist, rad);
pout.color = lerp(v3(0.0), v3(1.0), m);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
