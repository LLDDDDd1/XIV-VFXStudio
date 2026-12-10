uniform float cIntensity;
uniform float cFrequency;
uniform float cWidth;
float hash(float2 p) {
  return frac(sin(dot(v3(p.xy,1.0), v3(37.1, 61.7, 12.4))) * 3758.5453123);
}
float noise_(in float2 p) {
  float2 i = floor(p);
  float2 f = frac(p);
  f *= f * (3.0 - 2.0 * f);
  return lerp(lerp(hash(i+v2(0.0,0.0)), hash(i+v2(1.0,0.0)), f.x),
             lerp(hash(i+v2(0.0,1.0)), hash(i+v2(1.0,1.0)), f.x),
             f.y);
}
float fbm(float2 p) {
  float v = 0.0;
  v += noise_(p*1.0) * 0.5;
  v += noise_(p*2.0) * 0.25;
  v += noise_(p*4.0) * 0.125;
  return v;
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
float2 uv = pin.uv * 2.0111 - 1.5;
float3 finalColor = v3(0.0);
for (int i=0; i<3; ++i) {
  float amp = 80.0 + float(i) * 5.0;
  float period = 0.4;
  float thickness = lerp(0.9, 1.0, noise_(uv*10.0));
  float t = abs(cWidth / (sin(uv.x + fbm(uv * cFrequency + 4.0*time*period)) * amp) * thickness);
  finalColor += t * v3(0.1) * cIntensity;
}
pout.color = finalColor;
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
