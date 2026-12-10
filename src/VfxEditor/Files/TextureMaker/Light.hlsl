uniform float cRadius;
uniform float cPowerExponent;
uniform float cColor;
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
float size = 200.0 * cRadius;
float lum = size/length(pin.coord - resolution*0.5);
float3 c = v3(lum, pow(max(lum*0.9,0.0), 2.0)*0.4, pow(max(lum*0.8, 0.0), 3.0)*0.15);
c = pow(c, v3(cPowerExponent));
float3 g = v3(rgb2gray(c));
pout.color = lerp(g, c, cColor);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
