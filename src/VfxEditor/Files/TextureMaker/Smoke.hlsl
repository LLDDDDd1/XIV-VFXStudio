uniform float cVolume;
uniform float cBeta;
uniform float cDelta;
float hash(float n) { return frac(sin(n) * 783.5453123); }
float noise_(in float3 x) {
  float3 p = floor(x);
  float3 f = frac(x);
  f = f*f*(3.0-2.0*f);
  float n = p.x + p.y * 157.0 + 113.0 * p.z;
  return lerp(lerp(lerp(hash(n+  0.0), hash(n+  1.0), f.x),
                 lerp(hash(n+157.0), hash(n+158.0), f.x), f.y),
             lerp(lerp(hash(n+113.0), hash(n+114.0), f.x),
                 lerp(hash(n+270.0), hash(n+271.0), f.x), f.y), f.z);
}
float fbm(float3 p) {
  float f;
  f = 0.50000 * noise_(p); p = p*2.02;
  f += 0.2500 * noise_(p); p = p*2.03;
  f += 0.1250 * noise_(p); p = p*2.01;
  f += 0.0625 * noise_(p);
  return f;
}
float sdEllipsoid(in float3 p, in float3 r) {
  return (length(p/r) - 1.0) * min(min(r.x, r.y), r.z);
}
float map(in float3 p, float f, float3 r) {
  float den = sdEllipsoid(p, r);
  den = smoothstep(-0.1, 0.25, den);
  den = -den - (sin(0.0) + 1.0) * 0.3;
  return clamp(den + f, 0.0, 1.0);
}
float3 raymarch(in float3 ro, in float3 rd) {
  float4 sum = v4(0.0);
  float t = 0.0;
  for (int i=0; i<100; ++i) {
    if (sum.a > 0.99) break;
    float3 pos = ro + t*rd;
    float f = fbm(cBeta * pos + v3(0.0, 0.0, 0.25) * time);
    float d = map(pos, f, v3(1.0, 1.0, 0.5));
    float4 col = v4(lerp(v3(0.0), v3(1.5), d), 1.0);
    col *= d*cVolume;
    sum += col * (1.0 - sum.a);
    t += cDelta;
  }
  return clamp(lerp(sum.rgb, v3(0.0), 1.0 - sum.a), 0.0, 1.0);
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
float rot = -1.0 * time * 0.2;
float3 ro = v3(0.0, -0.0, -1.0); 
float3 ta = v3(0.0);
float3 ww = normalize(ta - ro);
float3 uu = normalize(cross(v3(0.0, 1.0, 0.0), ww));
float3 vv = normalize(cross(ww, uu));
float3 rd = normalize(pin.position.x*uu + pin.position.y*vv + 0.8*ww);
float circle_radius = 1.0;
float border = 0.015;
float4 bkg_color = v4(0.0);
float4 circle_color = v4(1.0);
float dist = sqrt(dot(pin.position, pin.position));
if ((dist > (circle_radius + border)) || (dist < (circle_radius - border))) {
  circle_color = bkg_color;
}
pout.color = raymarch(ro, rd);
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
