uniform float cIntensity;
uniform float cPowerExponent;
float noise_(float x) {
  return pnoise(v2(x,0.0), 1, 2.0, 0.5);
}
float noise_(float2 x) {
  return iqnoise(x*512.0, 0.0, 0.0);
}
float3 cc(float3 color, float factor, float factor2) {
  float w = color.x + color.y + color.z;
  return lerp(color, v3(w)*factor, w*factor2);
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
float2 pos = v2(0.5);
float2 uv = pin.uv - 0.5;
float2 uvd = uv * length(uv);
float2 p = v2(0.0) - uv;
float ang = gatan(p.x, p.y);
float dist = length(p); dist = pow(dist, 0.1);
float f0 = cIntensity / (length(uv-p)*16.0+1.0);
f0 = f0+f0*(sin(noise_(time + (pos.x+pos.y)*2.2 + ang*4.0+5.954)*16.0)*0.1+dist*0.1+0.8);
float3 c = v3(.0);
c+=v3(f0);
c *= v3(1.4, 1.2, 1.0);
c -= noise_(pin.uv) * 0.015;
c = cc(c, 0.5, 0.1);
float t = c.x;
t = pow(t, cPowerExponent);
pout.color = v3(t);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
