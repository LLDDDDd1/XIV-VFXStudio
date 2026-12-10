uniform bool cToonEnable;
uniform float cToonDark;
uniform float cToonLight;
uniform float cScale;
uniform float cWidth;
uniform float cRadius;
uniform float cDiamondGearTeeth;
uniform float cDiamondGearMid;
float2 sd_line(float2 pos, float2 a, float2 b) {
  pos -= a;
  float2 d = b-a;
  float l = length(d);
  d /= l;
  float t = dot(d,pos);
  float2 p = d * clamp(t, 0.0, l);
  float2 perp = v2(d.y, -d.x);
  return v2(length(pos-p), dot(pos,perp));
}
float abs_min(float a, float b) {
  return abs(a) < abs(b) ? a : b;
}
float2 lmin(float2 a, float2 b) {
  if (abs(a.x-b.x) < 0.0001) {
    return a.y > b.y ? a : b;
  }
  return a.x < b.x ? a : b;
}
float to_sd(float2 x) {
  return x.x * sign(x.y);
}
float sd_diamond(float2 pos, float2 tail, float2 tip, float width, float mid) {
  float2 d = tip-tail;
  float2 p = v2(d.y,-d.x) * width * 0.5;
  float2 m = d*mid + tail;
  float2 la = sd_line(pos, tail, m+p);
  float2 lb = sd_line(pos, m+p, tip);
  float2 lc = sd_line(pos, tip, m-p);
  float2 ld = sd_line(pos, m-p, tail);
  return to_sd(lmin(lmin(la,lb), lmin(lc,ld)));
}
float2 to_polar(float2 x) {
  return v2(length(x), gatan(-x.y,-x.x) + 3.14159);
}
float2 from_polar(float2 x) {
  return v2(cos(x.y), sin(x.y)) * x.x;
}
float2 radial_repeat(float2 pos, float count) {
  float offset = 0.5/count;
  pos = to_polar(pos);
  pos.y /= 2.0*3.14159;
  pos.y += offset;
  pos.y *= count;
  pos.y = frac(pos.y);
  pos.y /= count;
  pos.y -= offset;
  pos.y *= 2.0*3.14159;
  pos = from_polar(pos);
  return pos;
}
float2 rotate(float2 pos, float turns) {
  pos = to_polar(pos);
  pos.y += turns * 2.0 * 3.14159;
  return from_polar(pos);
}
float gear(float2 uv, float teeth, float turns) {
  uv = rotate(uv, turns);
  uv = radial_repeat(uv, teeth);
  return sd_diamond(uv, v2(0.0+cRadius,0.0), v2(1.0,0.0), cWidth/teeth, cDiamondGearMid);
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
float g0 = gear(pin.position * lerp(8.0, 1.0, cScale), cDiamondGearTeeth, time*0.1);
float val = smoothstep(0.0, 0.01, g0);
pout.color = v3(clamp(1.0 - 1.0*val, 0.0, 1.0));
if (cToonEnable) {
  float3 dark = lerp( v3(0.0), v3(0.5),  step(cToonDark, pout.color) ) ;
  float3 light = lerp( dark, v3(1.0),  step(cToonLight, pout.color) ) ;
  pout.color = light;
}
Out = v4(pout.color, pout.opacity);
}
