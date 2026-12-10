uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform int cSplatLines;
uniform float cSplatSpotStep;
float2 splatHash(in float2 p) {
  return frac(sin(mul(m2(63.31,127.63,395.467,213.799), p))*43141.59265);
}
float splat(in float2 p) {
  float v = length(p);
  float2 h = v2(ceil(3.0*time));
  float a, w;
  for (int i=0; i<100; i++) {
    if (i>=cSplatLines) break;
    h = splatHash(h);
    w = 0.03;
    a = (gatan(p.x, p.y)+3.14)/6.28*(1.0+w);
    v -= sin(smoothstep(h.x, h.x+w, a)*3.14);
  }
  float s = 3.0;
  for (int i=0; i<100; i++) {
    h = (splatHash(h)*2.0-1.0)*s;
    v -= (1.01-smoothstep(0.0,0.5*(3.0-s), length(p-h)));
    s -= cSplatSpotStep;
    if (s <= 0.5) break;
  }
  return v;
}
float2 splat_uv(in float2 coord) {
  return 8.0 * (coord - 0.5*resolution.xy) / min(resolution.x, resolution.y);
}
float splat_fwidth(in float2 coord, in float v11) {
  float v10 = splat(splat_uv(coord + v2(0.0,1.0)));
  float v01 = splat(splat_uv(coord + v2(-1.0,0.0)));
  return abs(v11-v01) + abs(v10-v11);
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
float3 xyz = fwidth(v3(0,0,0));
float2 uv = 6.0*pin.position;
float v = splat(splat_uv(pin.coord));
float w = 0.75*fwidth(v);
v = 1.0 - smoothstep(-w,w,v);
pout.color = v3(v,v,v);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
